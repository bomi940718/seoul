using System.Text.Json;
using System.Text.RegularExpressions;

namespace LawReview.Core.LawApi;

/// <summary>
/// 법령 조문 ↔ 자치법규 조문 연계(target=lnkLsOrdJo)와 자치법규ID 본문 조회.
///
/// 조례는 지자체마다 이름도 조문 위치도 다르다(11-23 사용자 지적: "모법 말고 지자체 법은 다 위치가 다르다").
/// 법제처는 "어느 법령 조문을 받아 어느 조례 조문을 만들었는지"를 이어 두었으므로, 이름을 추측하지 않고
/// 모법 조문에서 출발해 그 지자체 조례 조문으로 바로 간다.
///
/// 2026-11-23 실측:
///  · knd=법령ID, JO=조번호 4자리, JOBR=가지번호 2자리. **가지번호를 빼면 가지 조문까지 함께 온다**
///    (제27조 → 제27조의2도, 주차장법 제19조 → 제19조의5·제19조의13도) → 법령조번호로 다시 거른다.
///  · 지자체로 좁히는 인자가 없다(query는 0건, org는 무시). 자치법규명 가나다순, 한 쪽 최대 100건.
///    건축법 시행령 제5조의5는 1,750건(18쪽), 국토계획법 시행령 제84조는 1,024건(11쪽).
///  · 자치구·군 조례도 섞여 온다("서울특별시 강남구 주차장 설치 및 관리 조례").
///  · 조문 단위까지만 잇는다(별표 비고는 아니다). 빠진 연계도 있다(대전 주차장 조례 제18조 장애인 비율).
/// </summary>
public sealed partial class MolegClient
{
    internal const int LinkPageSize = 100;
    private const int MaxLinkPages = 40;

    /// <summary>모법 조문(예: "84", "27의2")을 받아 정한 자치법규 조문 목록 — 전국 전체.</summary>
    public async Task<IReadOnlyList<OrdinanceLink>> GetOrdinanceLinksAsync(
        string lawId, string article, CancellationToken ct = default)
    {
        var (jo, branch) = LinkArticleCode(article);
        var first = await GetLinkPageAsync(lawId, jo, branch, 1, ct);
        var all = new List<OrdinanceLink>(first.Items);

        var pages = Math.Min(MaxLinkPages, (first.Total + LinkPageSize - 1) / LinkPageSize);
        if (pages > 1)
        {
            // 쪽이 많아(최대 18쪽) 몇 개씩 함께 받는다. 법제처가 막지 않을 만큼만.
            using var gate = new SemaphoreSlim(4);
            var rest = await Task.WhenAll(Enumerable.Range(2, pages - 1).Select(async p =>
            {
                await gate.WaitAsync(ct);
                try { return await GetLinkPageAsync(lawId, jo, branch, p, ct); }
                finally { gate.Release(); }
            }));
            foreach (var page in rest) all.AddRange(page.Items);
        }

        var want = ArticleLabel(article);
        return all.Where(l => l.LawArticle.Replace(" ", "") == want).ToList();
    }

    private async Task<(IReadOnlyList<OrdinanceLink> Items, int Total)> GetLinkPageAsync(
        string lawId, string jo, string? branch, int page, CancellationToken ct)
    {
        using var doc = await GetJsonAsync(BuildLinkUri(lawId, jo, branch, page), ct);
        return ParseOrdinanceLinks(doc.RootElement);
    }

    /// <summary>자치법규ID로 **현행** 조례 본문을 받는다(연계 목록의 자치법규ID — 개정돼도 같다).</summary>
    public async Task<LawText> GetOrdinanceByIdAsync(string ordinanceId, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync(BuildOrdinanceIdUri(ordinanceId), ct);
        return ParseLawText(doc.RootElement);
    }

    internal Uri BuildLinkUri(string lawId, string jo, string? branch, int page) =>
        new($"{BaseUrl}/lawSearch.do?OC={Uri.EscapeDataString(_oc)}&target=lnkLsOrdJo&type=JSON" +
            $"&display={LinkPageSize}&page={page}&knd={Uri.EscapeDataString(lawId)}&JO={jo}" +
            (branch is null ? "" : $"&JOBR={branch}"));

    internal Uri BuildOrdinanceIdUri(string ordinanceId) =>
        new($"{BaseUrl}/lawService.do?OC={Uri.EscapeDataString(_oc)}&target=ordin&type=JSON&ID={Uri.EscapeDataString(ordinanceId)}");

    /// <summary>"84" → ("0084", null), "27의2" → ("0027", "02").</summary>
    internal static (string Jo, string? Branch) LinkArticleCode(string article)
    {
        var parts = Regex.Replace(article ?? "", @"[\s제조]", "").Split('의', 2);
        var jo = int.Parse(parts[0]).ToString("0000");
        return (jo, parts.Length == 2 ? int.Parse(parts[1]).ToString("00") : null);
    }

    /// <summary>"84" → "제84조", "27의2" → "제27조의2".</summary>
    internal static string ArticleLabel(string article)
    {
        var parts = Regex.Replace(article ?? "", @"[\s제조]", "").Split('의', 2);
        return parts.Length == 2 ? $"제{parts[0]}조의{parts[1]}" : $"제{parts[0]}조";
    }

    internal static (IReadOnlyList<OrdinanceLink> Items, int Total) ParseOrdinanceLinks(JsonElement root)
    {
        var items = new List<OrdinanceLink>();
        var total = 0;
        foreach (var container in root.EnumerateObject())
        {
            var body = container.Value;
            if (body.ValueKind != JsonValueKind.Object) continue;
            if (body.TryGetProperty("totalCnt", out var tc))
                total = tc.ValueKind == JsonValueKind.Number ? tc.GetInt32()
                      : int.TryParse(tc.GetString(), out var n) ? n : 0;
            if (!body.TryGetProperty("law", out var list)) continue;
            foreach (var it in EnumerateArrayOrSingle(list))
            {
                var name = GetString(it, "자치법규명") ?? "";
                if (name.Length == 0) continue;
                items.Add(new OrdinanceLink(
                    LawName: GetString(it, "법령명한글") ?? "",
                    LawArticle: GetString(it, "법령조번호") ?? "",
                    OrdinanceName: name,
                    OrdinanceId: GetString(it, "자치법규ID") ?? "",
                    OrdinanceSerial: GetString(it, "자치법규일련번호") ?? "",
                    OrdinanceArticle: GetString(it, "자치법규조번호") ?? "",
                    Kind: GetString(it, "자치법규종류") ?? "",
                    EffectiveDate: GetString(it, "시행일자") ?? ""));
            }
        }
        return (items, total);
    }
}

/// <summary>
/// 법령 조문 하나와 그것을 받은 자치법규 조문 하나의 연계.
/// <see cref="OrdinanceArticle"/>은 "제16조" / "제17조의2" / "전체"(조례 전체가 그 조문을 받은 경우).
/// </summary>
public sealed record OrdinanceLink(string LawName, string LawArticle, string OrdinanceName, string OrdinanceId,
    string OrdinanceSerial, string OrdinanceArticle, string Kind, string EffectiveDate)
{
    /// <summary>"제17조의2" → "17의2". 조문이 아니면("전체") null.</summary>
    public string? ArticleNumber
    {
        get
        {
            var m = Regex.Match(OrdinanceArticle ?? "", @"^제\s*(\d+)\s*조(?:\s*의\s*(\d+))?$");
            if (!m.Success) return null;
            return m.Groups[2].Success ? $"{m.Groups[1].Value}의{m.Groups[2].Value}" : m.Groups[1].Value;
        }
    }
}

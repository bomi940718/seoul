using System.Text.Json;

namespace LawReview.Core.LawApi;

/// <summary>법령 판(版) 하나 — 법제처 연혁 목록 한 줄.</summary>
/// <param name="SerialNo">법령일련번호(MST)</param>
/// <param name="EffectiveDate">시행일자(yyyyMMdd)</param>
/// <param name="PromulgationDate">공포일자(yyyyMMdd)</param>
/// <param name="Kind">제개정구분(제정·일부개정·전부개정·타법개정 …)</param>
public sealed record LawVersion(string Name, string SerialNo, string EffectiveDate, string PromulgationDate, string Kind);

/// <summary>
/// 허가 당시 법령(6단계 6-B) — 법령의 판 목록과 그날 시행 중이던 판.
/// 실측(2026-11-27): <c>lawSearch target=eflaw&amp;LID=법령ID&amp;nw=1</c> = 그 법령의 연혁 판 전부(건축법 157판, 1962 제정부터),
/// <c>nw=3</c> = 현행. 판 본문은 <c>lawService target=eflaw&amp;MST=&amp;efYd=그 판의 시행일</c>(시행일이 정확해야 온다).
/// </summary>
public sealed partial class MolegClient
{
    /// <summary>법령 이름 → 법령ID(같은 이름이 정확히 맞는 것만). 못 찾으면 null.</summary>
    public async Task<string?> FindLawIdAsync(string lawName, CancellationToken ct = default)
    {
        var uri = new Uri($"{BaseUrl}/lawSearch.do?OC={Uri.EscapeDataString(_oc)}&target=law&type=JSON&display=20&query={Uri.EscapeDataString(lawName)}");
        using var doc = await GetJsonAsync(uri, ct);
        foreach (var container in doc.RootElement.EnumerateObject())
            if (container.Value.ValueKind == JsonValueKind.Object && container.Value.TryGetProperty("law", out var items))
                foreach (var item in EnumerateArrayOrSingle(items))
                    if ((GetString(item, "법령명한글") ?? "").Replace(" ", "") == lawName.Replace(" ", ""))
                        return GetString(item, "법령ID");
        return null;
    }

    /// <summary>법령의 모든 판(연혁 + 현행), 시행일 내림차순.</summary>
    public async Task<IReadOnlyList<LawVersion>> GetLawVersionsAsync(string lawId, CancellationToken ct = default)
    {
        var all = new List<LawVersion>();
        foreach (var nw in new[] { 3, 1 })
            for (var page = 1; page <= 10; page++)
            {
                var uri = new Uri($"{BaseUrl}/lawSearch.do?OC={Uri.EscapeDataString(_oc)}&target=eflaw&type=JSON&LID={Uri.EscapeDataString(lawId)}" +
                                  $"&nw={nw}&display=100&page={page}");
                using var doc = await GetJsonAsync(uri, ct);
                var total = 0;
                var got = 0;
                foreach (var container in doc.RootElement.EnumerateObject())
                {
                    if (container.Value.ValueKind != JsonValueKind.Object) continue;
                    if (GetString(container.Value, "totalCnt") is { } tc) int.TryParse(tc, out total);
                    if (!container.Value.TryGetProperty("law", out var items)) continue;
                    foreach (var item in EnumerateArrayOrSingle(items))
                    {
                        got++;
                        all.Add(new LawVersion(GetString(item, "법령명한글") ?? "", GetString(item, "법령일련번호") ?? "",
                            GetString(item, "시행일자") ?? "", GetString(item, "공포일자") ?? "", GetString(item, "제개정구분명") ?? ""));
                    }
                }
                if (got == 0 || page * 100 >= total) break;
            }
        return all.Where(v => v.SerialNo.Length > 0 && v.EffectiveDate.Length == 8)
            .GroupBy(v => v.SerialNo + v.EffectiveDate).Select(g => g.First())
            .OrderByDescending(v => v.EffectiveDate, StringComparer.Ordinal).ToList();
    }

    /// <summary>그날(yyyyMMdd) 시행 중이던 판 = 시행일이 그날 이하인 판 중 가장 늦은 것. 그 전이면 null.</summary>
    public static LawVersion? VersionAt(IReadOnlyList<LawVersion> versions, string date) =>
        versions.Where(v => string.CompareOrdinal(v.EffectiveDate, date) <= 0)
            .OrderByDescending(v => v.EffectiveDate, StringComparer.Ordinal).ThenByDescending(v => v.PromulgationDate, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>판 하나의 본문(조문·별표).</summary>
    public async Task<LawText> GetLawVersionTextAsync(LawVersion v, CancellationToken ct = default)
    {
        var uri = new Uri($"{BaseUrl}/lawService.do?OC={Uri.EscapeDataString(_oc)}&target=eflaw&type=JSON" +
                          $"&MST={Uri.EscapeDataString(v.SerialNo)}&efYd={Uri.EscapeDataString(v.EffectiveDate)}");
        using var doc = await GetJsonAsync(uri, ct);
        return ParseLawText(doc.RootElement);
    }
}

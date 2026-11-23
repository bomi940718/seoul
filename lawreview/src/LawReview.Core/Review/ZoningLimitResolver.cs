using System.Globalization;
using System.Text.RegularExpressions;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>
/// 용도지역별 법정 건폐율·용적률을 지자체 **도시계획 조례**에서 뽑아낸다.
///
/// 지구단위계획이 없어도 검토가 되어야 한다 — 국토계획법 제77·78조가 시행령을 거쳐
/// 지자체 도시계획조례로 위임되고, 조례에 용도지역별 한도가 호(號)로 나열되어 있다.
/// (예: 대전광역시 도시계획 조례 제45조 "12. 일반공업지역: 70퍼센트 이하")
///
/// 지구단위계획이 있으면 그 값이 우선하므로, 여기서 얻은 값은 "조례 기준"으로만 쓰고
/// 사용자가 덮어쓸 수 있게 둔다 (적용 우선순위: 지구단위계획 &gt; 조례 &gt; 시행령).
/// </summary>
public static class ZoningLimitResolver
{
    /// <summary>
    /// 조문 제목의 핵심어. **제목 표기가 지자체마다 다르다** — 대전 "용도지역 안에서의 건폐율",
    /// 안양 "용도지역에서의 건폐율". 예전에는 앞의 것만 정확히 찾아서 안양에서는 법정 한도가
    /// 통째로 비었다("조례에서 찾지 못했습니다"). 그래서 "용도지역"과 "건폐율"이 함께 든 제목을 찾되,
    /// 같은 말이 들어가는 완화·특례 조문에는 걸리지 않게 뺀다.
    /// </summary>
    private const string CoverageWord = "건폐율";
    private const string FarWord = "용적률";
    private static readonly string[] ExcludedTitleWords = { "완화", "특례", "강화", "경관지구", "예외" };

    public static ZoningLimitLookup Resolve(LawText? ordinance, IEnumerable<string> useZones) =>
        ordinance is null ? new ZoningLimitLookup() : Resolve(ordinance, null, ordinance, null, useZones);

    /// <summary>
    /// 법제처 연계로 찾은 조례(3-A)로 읽는다. 건폐율은 국토계획법 시행령 제84조, 용적률은 제85조를 받은 조문을 먼저 본다.
    /// 두 값이 다른 조례에서 올 수도 있어(연계가 한쪽만 있을 때) 따로 받는다.
    /// </summary>
    public static ZoningLimitLookup Resolve(LocatedOrdinance? coverage, LocatedOrdinance? floorArea, IEnumerable<string> useZones)
    {
        var lookup = coverage is null && floorArea is null ? new ZoningLimitLookup()
            : Resolve(coverage?.Text, coverage?.Linked, floorArea?.Text, floorArea?.Linked, useZones,
                coverage?.AnnexTexts, floorArea?.AnnexTexts);
        lookup.Trail = string.Join("\n", new[] { coverage?.Trail, floorArea?.Trail }.OfType<string>().Distinct());
        return lookup;
    }

    /// <summary>
    /// 조문에서 값을 못 읽었고 연계 조문이 별표를 가리키면(울산 "별표 24에 따른다") 그 별표를 받아 다시 읽는다.
    /// 조문에 값이 있으면 별표는 받지 않는다.
    /// </summary>
    public static async Task<ZoningLimitLookup> ResolveAsync(OrdinanceLocator locator, LocatedOrdinance? coverage,
        LocatedOrdinance? floorArea, IReadOnlyList<string> useZones, CancellationToken ct = default)
    {
        var lookup = Resolve(coverage, floorArea, useZones);
        var needCov = lookup.CoverageRatio is null && coverage is { ReferencedAnnexes.Count: > 0 };
        var needFar = lookup.FloorAreaRatio is null && floorArea is { ReferencedAnnexes.Count: > 0 };
        if (!needCov && !needFar) return lookup;
        if (needCov) coverage = await locator.WithReferencedAnnexesAsync(coverage!, ct);
        if (needFar) floorArea = await locator.WithReferencedAnnexesAsync(floorArea!, ct);
        return Resolve(coverage, floorArea, useZones);
    }

    private static ZoningLimitLookup Resolve(LawText? covText, IReadOnlyList<Article>? covLinked,
        LawText? farText, IReadOnlyList<Article>? farLinked, IEnumerable<string> useZones,
        IReadOnlyList<AnnexLines>? covAnnexes = null, IReadOnlyList<AnnexLines>? farAnnexes = null)
    {
        var zones = useZones.Select(z => z.Trim()).Where(z => z.Length > 0).ToList();
        if (zones.Count == 0) return new ZoningLimitLookup();

        var coverage = covText is null ? null : Find(covText, CoverageWord, zones, covLinked, covAnnexes);
        var far = farText is null ? null : Find(farText, FarWord, zones, farLinked, farAnnexes);

        return new ZoningLimitLookup
        {
            CoverageRatio = coverage?.Value,
            CoverageBasis = covText is null ? null : Basis(covText, coverage),
            FloorAreaRatio = far?.Value,
            FloorAreaBasis = farText is null ? null : Basis(farText, far),
            MatchedZone = coverage?.Zone ?? far?.Zone,
        };
    }

    /// <summary>"안양시 도시계획 조례 제50조"(별표에서 읽었으면 "울산광역시 도시계획 조례 제46조 [별표 24]") + 단서가 있으면 다음 줄에 "※ 단서: …".</summary>
    private static string? Basis(LawText ordinance, Hit? hit) => hit is null ? null
        : $"{ordinance.Name} {hit.Part ?? $"제{hit.ArticleNo}조"}" + (hit.Proviso is null ? "" : $"\n※ 단서: {hit.Proviso}");

    private static Hit? Find(LawText ordinance, string word, List<string> zones, IReadOnlyList<Article>? linked = null,
        IReadOnlyList<AnnexLines>? annexes = null)
    {
        var inArticles = FindInArticles(ordinance, word, zones, linked);
        if (inArticles is not null) return inArticles;

        // 조문이 "…건폐율 및 용적률은 별표 24에 따른다"로 값을 별표에 둔 조례(울산 제46조, 창원 제58조 — 2026-11-23 확인).
        // 목록("1. 제1종 전용주거지역 : 50퍼센트")이든 표(칸이 한 줄씩: 용도지역 / 건폐율 / 용적률)이든 읽는다.
        foreach (var annex in annexes ?? Array.Empty<AnnexLines>())
        {
            var hit = MatchZone(string.Join("\n", annex.Lines), zones) ?? MatchZoneTable(annex.Lines, zones, word);
            if (hit is null) continue;
            var no = annex.Label.Replace("별표", "").Trim();
            var from = (linked ?? Array.Empty<Article>()).FirstOrDefault(a => OrdinanceLocator.AnnexRefs(a.Body).Contains(no));
            return hit with { Part = (from is null ? "" : $"제{from.Number}조 ") + $"[{annex.Label}]" };
        }
        return null;
    }

    private static Hit? FindInArticles(LawText ordinance, string word, List<string> zones, IReadOnlyList<Article>? linked)
    {
        // 연계 조문 중 "용도지역" 제목을 먼저(완화·특례 조문은 빼고), 그다음 나머지 연계 조문, 마지막으로 지금까지의 제목 검색.
        // 연계 조문은 제목이 달라도 후보가 된다 — 제목 표기가 지자체마다 다르기 때문이다(11-23 사용자 지적).
        // 용도지구·구역 조문("자연취락지구: 60퍼센트")은 용도지역 값이 아니므로 연계여도 뺀다.
        var linkedOk = (linked ?? Array.Empty<Article>())
            .Where(a => !ExcludedTitleWords.Any(a.Title.Contains)
                        && (a.Title.Contains("용도지역") || !(a.Title.Contains("지구") || a.Title.Contains("구역"))))
            .ToList();
        var candidates = linkedOk.Where(a => a.Title.Contains("용도지역"))
            .Concat(linkedOk)
            .Concat(ordinance.FindArticlesByTitle(word).Where(IsZoneArticle))
            .DistinctBy(a => a.Number);
        foreach (var article in candidates)
        {
            var hit = MatchZone(article.Body, zones);
            if (hit is not null) return hit with { ArticleNo = article.Number };
        }
        return null;
    }

    /// <summary>용도지역별 한도를 정하는 본 조문인지 (완화·특례·경관지구 조문 제외).</summary>
    internal static bool IsZoneArticle(Article article) =>
        article.Title.Contains("용도지역") && !ExcludedTitleWords.Any(article.Title.Contains);

    // "12. 일반공업지역: 70퍼센트 이하" / "8. 일반상업지역: 1,100퍼센트 이하"
    // "1. 제1종전용주거지역：100분의 40"(전주 — 전각 쌍점, 100분의) / "4. 제2종일반주거지역 : 일반건축은 250퍼센트 이하(다만, …)"(수원)
    private static readonly Regex ZoneLine = new(
        @"\d+\.\s*(?<zone>[가-힣0-9·ㆍ\s]+?)\s*[:：]\s*(?:[가-힣]{1,8}\s+)?" +
        @"(?:(?<pct>[\d,]+(?:\.\d+)?)\s*퍼센트|100분의\s*(?<frac>[\d,]+(?:\.\d+)?))", RegexOptions.Compiled);

    /// <summary>
    /// 조문 본문의 호 목록에서 프로젝트 용도지역과 일치하는 줄을 찾는다.
    /// 용도지역이 여러 개면(도시지역 + 일반공업지역 등) 가장 구체적인 것,
    /// 즉 조례 목록에 실제로 등장하는 것을 쓴다.
    ///
    /// 호를 먼저 **번호 순서대로** 다시 끊는다(<see cref="ArticleText.Clauses"/>) — 조례 본문은 줄바꿈 없이
    /// 값에 다음 호 번호가 붙어 오기도 한다("100분의 402. 제2종…" = 40과 "2." — 전주 제45조, 2026-11-23 확인).
    /// </summary>
    internal static Hit? MatchZone(string body, List<string> zones)
    {
        var text = body ?? "";
        var clauses = ArticleText.Clauses(text);
        var normalized = clauses.Count > 1 ? string.Join("\n", clauses.Select((c, i) => $"{i + 1}. {c}")) : null;
        return (normalized is null ? null : MatchZoneIn(normalized, zones)) ?? MatchZoneIn(text, zones);
    }

    private static Hit? MatchZoneIn(string body, List<string> zones)
    {
        foreach (Match m in ZoneLine.Matches(body))
        {
            var listed = m.Groups["zone"].Value.Replace(" ", "");
            foreach (var zone in zones)
            {
                var z = zone.Replace(" ", "");
                // 조례의 표기와 입력이 정확히 같을 때만 인정한다.
                // ("도시지역"이 "생산녹지지역" 같은 줄에 부분 일치하는 사고를 막는다)
                if (listed != z) continue;
                var raw = (m.Groups["pct"].Success ? m.Groups["pct"] : m.Groups["frac"]).Value.Replace(",", "");
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                    return new Hit(v, zone, "", ProvisoAfter(body, m.Index + m.Length));
            }
        }
        return null;
    }

    /// <summary>
    /// 별표 표 — 칸이 한 줄씩 나온다(울산 [별표 24]: "제2종 일반주거지역 / 60 / 200", 머리글 "건폐율(%) / 용적률(%)").
    /// 머리글이 나온 순서로 값의 자리를 정하고, 용도지역 칸 바로 뒤의 숫자 두 칸만 읽는다.
    /// 숫자 칸이 둘이 아니면(빈칸·단서 글이 섞임) 읽지 않는다 — 옆 칸 값을 잘못 집지 않게.
    /// </summary>
    internal static Hit? MatchZoneTable(IReadOnlyList<string> lines, List<string> zones, string word)
    {
        var norm = lines.Select(l => Regex.Replace(l ?? "", @"\s", "")).ToList();
        int hc = norm.FindIndex(l => l.StartsWith(CoverageWord)), hf = norm.FindIndex(l => l.StartsWith(FarWord));
        if (hc < 0 || hf < 0) return null;
        var slot = (word == CoverageWord) == (hc < hf) ? 0 : 1;

        for (var i = 0; i < norm.Count; i++)
        {
            var zone = zones.FirstOrDefault(z => norm[i] == z.Replace(" ", ""));
            if (zone is null) continue;
            var values = new List<double>();
            for (var j = i + 1; j < norm.Count && values.Count < 2; j++)
            {
                var m = Regex.Match(norm[j], @"^([\d,]+(?:\.\d+)?)(?:%|퍼센트)?(?:이하)?$");
                if (!m.Success) break;
                values.Add(double.Parse(m.Groups[1].Value.Replace(",", ""), CultureInfo.InvariantCulture));
            }
            return values.Count == 2 ? new Hit(values[slot], zone, "") : null;
        }
        return null;
    }

    /// <summary>
    /// 값 바로 뒤에 붙은 단서를 꺼낸다. 없으면 null.
    ///
    /// 안양 조례: "13. 준공업지역: 300퍼센트 이하(「건축법 시행령」 별표 1 제17호의 공장 및 …
    /// 지식산업센터의 경우에는 350퍼센트 이하로 한다)". 앞의 300만 집으면 **공장 프로젝트의 법정
    /// 용적률이 틀린 값으로 채워진다.** 용도 판단은 코드가 단정하지 않고(원칙 5) 단서를 그대로 보여준다.
    /// </summary>
    internal static string? ProvisoAfter(string body, int from)
    {
        // 다음 호("14. …")가 시작되기 전까지가 이 호의 나머지다.
        var next = NextClause.Match(body, from);
        var rest = body[from..(next.Success ? next.Index : Math.Min(body.Length, from + 300))].Trim();
        var open = rest.IndexOf('(');
        if (open < 0) return null;

        var proviso = rest[(open + 1)..].TrimEnd(')', ' ', '.');
        // 다른 한도 값이 들어 있어야 단서다 — "(…를 제외한다)" 같은 설명은 값이 바뀌지 않는다.
        return proviso.Contains("퍼센트") ? proviso : null;
    }

    private static readonly Regex NextClause = new(@"\d+\.\s*[가-힣「]", RegexOptions.Compiled);

    /// <summary><paramref name="Part"/>는 별표에서 읽었을 때의 근거 자리("제46조 [별표 24]").</summary>
    internal sealed record Hit(double Value, string Zone, string ArticleNo, string? Proviso = null, string? Part = null);
}

/// <summary>도시계획조례에서 찾은 법정 한도. 못 찾으면 각 값이 null이다.</summary>
public sealed class ZoningLimitLookup
{
    public double? CoverageRatio { get; set; }
    public string? CoverageBasis { get; set; }
    public double? FloorAreaRatio { get; set; }
    public string? FloorAreaBasis { get; set; }
    /// <summary>실제로 매칭된 용도지역 (예: 일반공업지역).</summary>
    public string? MatchedZone { get; set; }
    /// <summary>조례를 찾은 길(법제처 연계 / 이름 검색) — 점검용. 근거 칸에는 싣지 않는다.</summary>
    public string? Trail { get; set; }
}

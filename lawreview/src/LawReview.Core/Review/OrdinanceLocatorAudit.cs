using System.Net;
using System.Text;
using LawReview.Core.LawApi;
using LawReview.Core.Models;

namespace LawReview.Core.Review;

/// <summary>
/// 조례 위치 찾기 점검표(3-A) — 지자체마다 항목별로 **예전 방식**(조례 이름 짐작 + 조문 제목 낱말)과
/// **새 방식**(법제처 연계: 모법 조문 → 조례 조문)의 결과를 나란히 적는다. 검토·AI 없이 법제처 원문만 본다.
/// CLI <c>--check-locator</c>가 쓴다.
/// </summary>
public static class OrdinanceLocatorAudit
{
    public sealed record Cell(string Old, string New, string Mark, string? Trail = null);
    public sealed record Row(string Place, string Authority, IReadOnlyDictionary<string, Cell> Cells);

    public static readonly string[] Items =
        { "건폐율", "용적률", "주차 설치기준", "조경", "공개공지", "일조", "대지 안의 공지", "건축위원회 심의", "친환경 주차" };

    // 체크리스트(standard.json) "deliberation" 항목의 조례 찾기 낱말과 같다.
    private const string DeliberationTitle = "심의사항|심의대상";
    private const string DeliberationBody = "심의사항|제5조의5제1항제8호|건축조례로 정하는";

    /// <summary>표에 쓰는 용도지역 — 거의 모든 시·군 조례에 있는 것.</summary>
    private static readonly string[] SampleZones = { "제2종일반주거지역" };

    public static async Task<Row> RunAsync(MolegClient law, string province, string city, CancellationToken ct = default)
    {
        var a = Municipality.OrdinanceAuthority(province, city);
        var locator = new OrdinanceLocator(law);
        var cells = new Dictionary<string, Cell>();

        // ── 건폐율·용적률 (도시계획 조례)
        var urbanOld = await Try(() => OrdinanceLocator.ByName(law, $"{a} 도시계획 조례")(ct));
        var cov = await First(locator, ParentArticles.Coverage, a, null, "계획", ct);
        var far = await First(locator, ParentArticles.FloorArea, a, null, "계획", ct);
        var oldLimits = urbanOld is null ? null : ZoningLimitResolver.Resolve(urbanOld, SampleZones);
        var newLimits = await ZoningLimitResolver.ResolveAsync(locator, cov, far, SampleZones, ct);
        cells["건폐율"] = Compare(Limit(oldLimits?.CoverageBasis, oldLimits?.CoverageRatio), Limit(newLimits.CoverageBasis, newLimits.CoverageRatio), cov);
        cells["용적률"] = Compare(Limit(oldLimits?.FloorAreaBasis, oldLimits?.FloorAreaRatio), Limit(newLimits.FloorAreaBasis, newLimits.FloorAreaRatio), far);

        // ── 주차 설치기준 (주차장 조례)
        var parkOld = await Try(() => ParkingRatioResolver.FindParkingOrdinanceByNameAsync(law, a, ct));
        var park = await First(locator, ParentArticles.ParkingStandard, a, null, "주차장", ct);
        cells["주차 설치기준"] = Compare(
            parkOld is null ? "" : Arts(parkOld, parkOld.FindArticlesByTitle("부설주차장의 설치기준")),
            park is null ? "" : Arts(park.Text, park.Linked) + Annexes(park),
            park);

        // ── 건축 조례 항목
        var bOld = await Try(() => OrdinanceLocator.ByName(law, $"{a} 건축 조례")(ct));
        var land = await First(locator, ParentArticles.Landscape, a, null, "건축", ct);
        cells["조경"] = Compare(bOld is null ? "" : LandscapeRatioResolver.Resolve(bOld).Basis ?? "",
            land is null ? "" : LandscapeRatioResolver.Resolve(land.Text, land.Linked).Basis ?? "", land);

        var open = await First(locator, ParentArticles.OpenSpace, a, null, "건축", ct);
        cells["공개공지"] = Compare(bOld is null ? "" : OpenSpace(OpenSpaceRatioResolver.Resolve(bOld)),
            open is null ? "" : OpenSpace(OpenSpaceRatioResolver.Resolve(open.Text, open.Linked)), open);

        var sun = await First(locator, ParentArticles.Sunlight, a, null, "건축", ct);
        cells["일조"] = Compare(bOld is null ? "" : Sun(SunlightHeightResolver.Resolve(bOld)),
            sun is null ? "" : Sun(SunlightHeightResolver.Resolve(sun.Text, sun.Linked)), sun);

        var setback = await First(locator, ParentArticles.Setback, a, null, "건축", ct);
        cells["대지 안의 공지"] = Compare(bOld is null ? "" : Arts(bOld, bOld.FindArticlesByTitle("대지 안의 공지")),
            setback is null ? "" : Arts(setback.Text, ReviewEngine.PickOrdinanceArticles(setback.Text, setback.Linked, "대지 안의 공지", null)) + Annexes(setback),
            setback);

        var com = await First(locator, ParentArticles.Committee, a, null, "건축", ct);
        cells["건축위원회 심의"] = Compare(bOld is null ? "" : Arts(bOld, ReviewEngine.PickOrdinanceArticles(bOld, null, DeliberationTitle, DeliberationBody)),
            com is null ? "" : Arts(com.Text, ReviewEngine.PickOrdinanceArticles(com.Text, com.Linked, DeliberationTitle, DeliberationBody)), com);

        // ── 친환경 주차 (시·도 조례)
        var p = (province ?? "").Trim();
        var ecoOld = await Try(() => ParkingRatioResolver.FindEcoOrdinanceByNameAsync(law, p, ct));
        var ecoNew = await Try(() => ParkingRatioResolver.FindEcoOrdinanceAsync(law, p, ct));
        cells["친환경 주차"] = Compare(ecoOld?.Name ?? "", ecoNew?.Name ?? "", ecoNew?.Located);

        return new Row($"{province} {city}".Trim(), a, cells);
    }

    private static async Task<LocatedOrdinance?> First(OrdinanceLocator locator, ParentArticle parent, string authority,
        Func<CancellationToken, Task<LawText?>>? byName, string hint, CancellationToken ct) =>
        (await locator.LocateAsync(parent, authority, byName, hint, ct)).FirstOrDefault();

    /// <summary>예전/새 결과를 견준다. ✓ 같음 · ★ 새 방식만 찾음 · ≠ 다름 · ▽ 예전만 찾음 · ✗ 둘 다 못 찾음.</summary>
    private static Cell Compare(string old, string now, LocatedOrdinance? located)
    {
        var mark = (old.Length > 0, now.Length > 0) switch
        {
            (false, false) => "✗",
            (false, true) => "★",
            (true, false) => "▽",
            _ => Same(old, now) ? "✓" : "≠",
        };
        return new Cell(old, now, mark, located?.Trail);
    }

    // 별표 표기는 새 방식에만 붙으므로 견줄 때는 뺀다.
    private static bool Same(string a, string b) => Strip(a) == Strip(b);
    private static string Strip(string s) => s.Split(" → ", 2)[0].Trim();

    private static string Limit(string? basis, double? value) =>
        basis is null || value is null ? "" : $"{basis.Split('\n')[0]} · {value:0.##}%";

    private static string Arts(LawText text, IEnumerable<Article> articles)
    {
        var list = articles.Select(x => ParkingRatioResolver.JoLabel(x.Number)).Distinct().ToList();
        return list.Count == 0 ? "" : $"{text.Name} {string.Join("·", list)}";
    }

    private static string Annexes(LocatedOrdinance o) =>
        o.ReferencedAnnexes.Count == 0 ? "" : $" → 별표 {string.Join("·", o.ReferencedAnnexes)}";

    private static string OpenSpace(OpenSpaceStandard s) =>
        s.Rules.Count == 0 && s.Note is null ? "" : $"{s.SourceName} {ParkingRatioResolver.JoLabel(s.ArticleNo)}" + (s.Rules.Count > 0 ? $" · {s.Rules.Count}개 구간" : " · 표 이미지");

    private static string Sun(SunlightStandard s) =>
        s.CriterionText() is null ? "" : $"{s.SourceName} {ParkingRatioResolver.JoLabel(s.ArticleNo)}";

    private static async Task<T?> Try<T>(Func<Task<T>> f)
    {
        try { return await f(); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException
                                       or TaskCanceledException)
        { return default; }
    }

    /// <summary>점검표 HTML — 칸마다 새 방식 결과, 다르면 예전 결과도. 맨 위에 표시 뜻과 합계.</summary>
    public static string ToHtml(IReadOnlyList<Row> rows, DateTime when)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var marks = rows.SelectMany(r => r.Cells.Values).GroupBy(c => c.Mark).ToDictionary(g => g.Key, g => g.Count());
        int M(string k) => marks.TryGetValue(k, out var n) ? n : 0;

        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"ko\"><head><meta charset=\"utf-8\"><title>조례 위치 찾기 점검표</title><style>")
          .Append("body{font-family:'Malgun Gothic',sans-serif;margin:16px;color:#222;font-size:12px}h1{font-size:18px;margin:0 0 4px}")
          .Append(".sum{margin:6px 0 12px;font-size:13px}.sum b{margin-right:14px}table{border-collapse:collapse;width:100%}")
          .Append("th,td{border:1px solid #bbb;padding:4px 5px;vertical-align:top}th{background:#eef1f5;position:sticky;top:0}")
          .Append("td.place{white-space:nowrap;font-weight:bold;background:#fafafa}.m{font-weight:bold;margin-right:3px}")
          .Append(".ok .m{color:#1a7f37}.new{background:#eaf6ec}.new .m{color:#0a58ca}.diff{background:#fff6dd}.diff .m{color:#b26b00}")
          .Append(".old{background:#fdecec}.none{background:#f3f3f3;color:#888}.was{color:#8a5a00;display:block;margin-top:2px}")
          .Append(".trail{color:#777;display:block;margin-top:2px;font-size:11px}</style></head><body>")
          .Append($"<h1>조례 위치 찾기 점검표 — 예전(이름 짐작 + 조문 제목) / 새(법제처 연계)</h1>")
          .Append($"<div>{when:yyyy-MM-dd HH:mm} 법제처 현행 원문 · 지자체 {rows.Count}곳 · 건폐율·용적률은 제2종일반주거지역 값</div>")
          .Append($"<div class=\"sum\"><b>✓ 같음 {M("✓")}</b><b style=\"color:#0a58ca\">★ 새 방식으로 새로 찾음 {M("★")}</b>")
          .Append($"<b style=\"color:#b26b00\">≠ 다름 {M("≠")}</b><b style=\"color:#c00\">▽ 예전만 찾음 {M("▽")}</b><b style=\"color:#888\">✗ 둘 다 못 찾음 {M("✗")}</b></div>")
          .Append("<table><tr><th>지자체 (조례 제정)</th>");
        foreach (var i in Items) sb.Append($"<th>{E(i)}</th>");
        sb.Append("</tr>");
        foreach (var r in rows)
        {
            sb.Append($"<tr><td class=\"place\">{E(r.Place)}<br><span style=\"font-weight:normal;color:#666\">{E(r.Authority)}</span></td>");
            foreach (var i in Items)
            {
                if (!r.Cells.TryGetValue(i, out var c)) { sb.Append("<td></td>"); continue; }
                var cls = c.Mark switch { "✓" => "ok", "★" => "new", "≠" => "diff", "▽" => "old", _ => "none" };
                var main = c.New.Length > 0 ? c.New : c.Old.Length > 0 ? c.Old : "못 찾음";
                sb.Append($"<td class=\"{cls}\"><span class=\"m\">{c.Mark}</span>{E(main)}");
                if (c.Mark is "≠" or "▽") sb.Append($"<span class=\"was\">예전: {E(c.Old)}</span>");
                if (c.Mark is "★") sb.Append("<span class=\"was\">예전: 못 찾음</span>");
                if (c.Trail is { Length: > 0 } t && !t.StartsWith("법제처 연계")) sb.Append($"<span class=\"trail\">{E(t)}</span>");
                sb.Append("</td>");
            }
            sb.Append("</tr>");
        }
        return sb.Append("</table></body></html>").ToString();
    }
}

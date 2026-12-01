using System.Text.RegularExpressions;
using LawReview.Core.LawApi;
using LawReview.Core.Models;

namespace LawReview.Core.Review;

/// <summary>
/// 조례 한 건 — 본문 조문과, 있으면 별표(HWP)에서 뽑은 줄.
/// <paramref name="AnnexSpans"/>는 각 별표가 몇째 줄부터 시작하는지다. 근거 위치를 "[별표 2] 비고 제10호"처럼 적는 데 쓴다.
/// 비율을 정한 자리가 지자체마다 다르다(대전 조례 제18조, 서울 제25조, 수원 [별표 2] 비고 제10호 — 2026-11-23 확인).
/// </summary>
/// <paramref name="Located"/>는 조례를 찾은 길(법제처 연계 조문 / 이름 검색)이다(3-A).
public sealed record OrdinanceSource(string Name, LawText? Text, IReadOnlyList<string> AnnexLines, string Link = "",
    IReadOnlyList<AnnexSpan>? AnnexSpans = null, LocatedOrdinance? Located = null);

/// <summary>별표 하나가 <see cref="OrdinanceSource.AnnexLines"/>에서 시작하는 줄과 그 표기("별표 2").</summary>
public sealed record AnnexSpan(string Label, int FirstLine);

/// <summary>원문에서 읽은 주차 비율 세 가지와 읽은 법령 목록.</summary>
public sealed class ParkingRatios
{
    public ParkingRatio Disabled { get; init; } = new();
    public ParkingRatio Expanded { get; init; } = new();
    public EcoParkingRatio Eco { get; init; } = new();
    public List<LawRef> ReadLaws { get; init; } = new();

    public void ApplyTo(ParkingRule rule)
    {
        rule.Disabled = Disabled;
        rule.Expanded = Expanded;
        rule.Eco = Eco;
        rule.ReadLaws = ReadLaws;
    }
}

/// <summary>
/// **장애인전용·확장형·친환경 주차 비율을 현행 원문에서 읽는다** (대원칙 3 — 숫자를 코드에 박지 않는다).
///
/// 원문 구조(2026-11-23 법제처 원문 확인):
///  · 장애인전용 — 주차장법 시행령 [별표 1] 비고: "부설주차장 주차대수의 2퍼센트부터 4퍼센트까지의 범위에서
///    … 지방자치단체의 조례로 정하는 비율 이상 … 주차대수가 10대 미만인 경우에는 그러하지 아니하다".
///    비율은 **조례**(예: 대전광역시 주차장 조례 제18조 "100분의 3 이상")에서, 끝수는 편의증진법 시행령 [별표 2]
///    "소수점이하의 끝수는 이를 1대로 본다"(올림)에서 읽는다.
///  · 확장형 — 주차장법 시행규칙 제11조제4항 "주차대수 50대 이상의 부설주차장 … 제6조제1항제14호를 준용"
///    → 제6조제1항제14호 "주차단위구획 총수(평행주차형식 … 제외)의 30퍼센트 이상". 끝수 규정은 원문에 없다 —
///    "이상"을 채우는 최소 대수(올림)로 내고 그 사실을 적는다. 조례가 달리 정하면(주차장법 제6조제2항) 조례.
///  · 친환경 — 환경친화적자동차법 시행령 제18조의5(대상: 용도 목록 + 총주차대수 50개 이상 + 시·도 조례),
///    제18조의6(비율: "100분의 5 이상의 범위에서 시ㆍ도의 조례로", 기축시설 "100분의 2 이상의 범위에서",
///    끝수 "반올림"). 비율·대상은 **시·도 조례**(예: 대전 제4조의2·제4조의3, 경기 제9조·제10조)에서 읽는다.
///
/// 조례에서 비율을 못 찾으면 비율은 null로 두고 법령 하한(<see cref="ParkingRatio.FloorRatio"/>)만 채운다 —
/// 산정식에는 "시행령 하한 적용 · 조례 비율 확인 필요"가 붙는다.
/// </summary>
public static class ParkingRatioResolver
{
    public const string ParkingDecreeId = "004946";   // 주차장법 시행령
    public const string ParkingRulesId = "008238";    // 주차장법 시행규칙
    public const string EcoDecreeId = "009947";       // 환경친화적 자동차의 개발 및 보급 촉진에 관한 법률 시행령
    public const string BfDecreeId = "004627";        // 장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률 시행령

    private const string R = CriterionReader.RatioPattern;

    // ── 장애인전용 ────────────────────────────────────────────────
    internal const string DisabledRangePattern =
        @"(?:「[^」]{0,40}」제[0-9]+조(?:또는「[^」]{0,40}」제[0-9]+조)?에따라)?"
        + @"장애인전용주차구역을설치해야하는시설물에는.{0,60}?주차대수의(?<lo>[0-9.]+)퍼센트부터(?<hi>[0-9.]+)퍼센트까지의범위에서"
        + @".{0,60}?조례로정하는비율이상.{0,160}?주차대수가(?<min>[0-9]+)대미만인경우에는그러하지아니하다";
    internal const string DisabledRoundingPattern = @"장애인전용주차구역의주차대수중소수점이하의끝수는이를1대로본다";
    /// <summary>
    /// 조례의 부설주차장 장애인 비율 — "부설주차장 주차대수의 100분의 3 이상을 장애인 전용주차구획으로"(대전 제18조),
    /// "부설주차장의 설치기준에 따른 주차대수의 3퍼센트 이상을 장애인전용주차구획으로"(서울 제25조) 꼴과 그 역순.
    /// 앞의 "「주차장법 시행령」 별표 1 비고 제10호에 따라 …" / "「…법률」 제17조에 따라 …"도 발췌에 넣는다.
    /// </summary>
    internal static readonly string[] DisabledOrdinancePatterns =
    {
        @"(?:(?:(?:「주차장법시행령」)?별표1비고제[0-9]+호|「[^」]{0,40}」제[0-9]+조(?:또는「[^」]{0,40}」제[0-9]+조)?)에따라.{0,60}?)?부설주차장(?:의)?(?:설치기준에따른)?(?:부설주차장(?:의)?)?(?:총)?주차대수의" + R + @"이상.{0,30}?장애인전용주차(?:구획|구역|장)?",
        @"장애인전용주차.{0,80}?부설주차장(?:의)?(?:설치기준에따른)?(?:부설주차장(?:의)?)?(?:총)?주차대수의" + R + @"이상",
    };

    // ── 확장형 ────────────────────────────────────────────────────
    internal const string ExpandedScopePattern =
        @"주차대수(?<min>[0-9]+)대이상의부설주차장에설치되는확장형주차단위구역에관하여는제(?<jo>[0-9]+)조제1항제(?<ho>[0-9]+)호를준용한다";
    internal const string ExpandedRatioPattern =
        @"확장형주차단위구획을주차단위구획총수.{0,40}?의(?<pct>[0-9.]+)퍼센트이상";
    /// <summary>조례가 부설주차장 확장형 비율을 달리 정한 문구 — "부설주차장"이 붙은 것만(노외주차장 조항을 잡지 않게).</summary>
    internal static readonly string[] ExpandedOrdinancePatterns =
    {
        @"부설주차장.{0,60}?확장형주차단위구획.{0,40}?" + R + @"이상",
        @"확장형주차단위구획.{0,40}?부설주차장.{0,40}?" + R + @"이상",
    };

    // ── 친환경 ────────────────────────────────────────────────────
    internal const string EcoScopePattern =
        @"다음각호에해당하는시설로서.{0,80}?총주차대수.{0,2}라한다.{0,2}가(?<min>[0-9]+)개이상인시설중.{0,120}?조례로정하는시설";
    internal const string EcoFloorPattern =
        @"전용주차구역.{0,20}?의수는해당시설의총주차대수의(?<den>[0-9]+)분의(?<num>[0-9.]+)이상의범위에서시.도의조례로정한다";
    internal const string EcoExistingFloorPattern =
        @"(?<y>[0-9]{4})년(?<m>[0-9]{1,2})월(?<d>[0-9]{1,2})일전에건축허가를받은시설.{0,160}?이아닌기축시설의경우에는"
        + @"해당시설의총주차대수의(?<den>[0-9]+)분의(?<num>[0-9.]+)이상의범위에서";
    internal const string EcoRoundingPattern = @"설치수를산정할때소수점이하는반올림하여계산한다";
    /// <summary>
    /// 조례 본문 비율 — 대전 "영 제18조의6제1항 본문에서 '조례로 정하는 범위'란 100분의 5 이상" /
    /// 경기 "전용주차구역의 수는 … 총주차대수의 100분의 5 이상으로 한다" / 서울 "전용주차구역은 총주차대수의 100분의 5 이상으로 한다".
    /// </summary>
    internal static readonly string[] EcoOrdinanceNewPatterns =
    {
        @"(?:영제18조의6제1항)?본문에서.{0,20}?조례로정하는범위.{0,3}란" + R + @"이상",
        @"전용주차구역(?:의수는|은).{0,30}?총주차대수의" + R + @"이상",
    };
    /// <summary>
    /// 조례 기축시설 비율 — 대전 "같은 항 단서에서 … 100분의 2 이상" / 경기 "… 기축시설이 아닌 기축시설의 경우에는 … 100분의 2 이상" /
    /// 서울 "기축시설은 다음 각 호에 따른다. … 2. 제1호 이외의 시설 : 대상시설 총주차대수의 100분의 2 이상".
    /// </summary>
    internal static readonly string[] EcoOrdinanceExistingPatterns =
    {
        @"(?:같은항)?단서에서.{0,20}?조례로정하는범위.{0,3}는" + R + @"이상",
        @"(?:다만,[0-9]{4}년[0-9]{1,2}월[0-9]{1,2}일전에건축허가를받은시설.{0,120}?)?이아닌기축시설의경우에는.{0,30}?총주차대수의" + R + @"이상",
        @"(?:다만,[0-9]{4}년[0-9]{1,2}월[0-9]{1,2}일전에건축허가를받은시설.{0,200}?)?제1호이외의시설.{0,10}?총주차대수의" + R + @"이상",
    };

    // ═════════════════════════════════════════════════════════════
    //  원문 읽기 (순수 함수 — 테스트 대상)
    // ═════════════════════════════════════════════════════════════

    /// <summary>장애인전용 비율: 시행령 별표 1 비고(범위·대상 규모) → 조례(비율, 기초 → 광역 순) → 편의증진법 시행령 별표 2(끝수).</summary>
    public static ParkingRatio ReadDisabled(LawText? parkingDecree, LawText? bfDecree, IReadOnlyList<OrdinanceSource> ordinances)
    {
        var r = new ParkingRatio();
        var excerpts = new List<string>();
        var notes = new List<string>();
        var basis = new List<(string Law, string Part)>();
        double? lo = null, hi = null;

        var annex1 = AnnexOf(parkingDecree, "1");
        if (annex1 is not null && CriterionReader.FindGroups(annex1.Content, DisabledRangePattern) is { } range)
        {
            lo = Num(range, "lo") / 100.0;
            hi = Num(range, "hi") / 100.0;
            r.FloorRatio = lo;
            r.MinTotal = (int?)Num(range, "min");
            var part = $"[별표 1]{NoteItem(annex1.Content, range.Start)}";
            basis.Add((parkingDecree!.Name, part));
            excerpts.Add($"{range.Excerpt} ({parkingDecree.Name} {part})");
            r.RatioExcerpt = excerpts[^1];   // 조례 비율을 못 찾으면 이 범위 문구가 기준이다
        }
        else
            notes.Add(parkingDecree is null
                ? "주차장법 시행령을 법제처에서 받지 못했습니다"
                : "주차장법 시행령 [별표 1]에서 장애인전용 주차구획 기준 문구를 찾지 못했습니다 — 법령이 바뀌었을 수 있습니다");

        // 조례 비율 — 시행령이 "지방자치단체의 조례로 정하는 비율"로 맡겼다(기초 → 광역 순으로 먼저 찾은 것).
        foreach (var o in ordinances)
        {
            if (FindInOrdinance(o, DisabledOrdinancePatterns, mustContain: "부설") is not { } hit) continue;
            if (CriterionReader.ReadRatio(hit.Match.Groups) is not double ratio) continue;
            if (lo is double l && hi is double h && (ratio < l - 1e-9 || ratio > h + 1e-9))
            {
                notes.Add($"{o.Name} {hit.Part}의 비율 {ratio * 100:0.##}%가 시행령 범위({l * 100:0.##}~{h * 100:0.##}%) 밖입니다 — 원문 확인 필요");
                continue;
            }
            r.Ratio = ratio;
            basis.Add((o.Name, hit.Part));
            excerpts.Add($"{hit.Match.Excerpt} ({o.Name} {hit.Part})");
            r.RatioExcerpt = excerpts[^1];
            break;
        }
        if (r.Ratio is null)
            notes.Add(ordinances.Count == 0
                ? "주차장 조례를 찾지 못해 조례 비율을 확인하지 못했습니다"
                : $"{string.Join("·", ordinances.Select(o => o.Name))}(별표 포함)에서 부설주차장 장애인전용 비율을 찾지 못했습니다");

        // 끝수
        if (AnnexOf(bfDecree, "2") is { } bf2 && CriterionReader.FindGroups(bf2.Content, DisabledRoundingPattern) is { } rd)
        {
            r.Rounding = "ceil";
            r.RoundingBasis = $"{rd.Excerpt} ({bfDecree!.Name} [별표 2])";
            basis.Add((bfDecree.Name, "[별표 2]"));
            excerpts.Add(r.RoundingBasis);
        }
        else
            notes.Add("편의증진법 시행령 [별표 2]에서 끝수 처리 문구를 찾지 못했습니다");

        return Finish(r, basis, excerpts, notes);
    }

    /// <summary>확장형 비율: 시행규칙 제11조(대상 규모·준용 조문) → 준용 조문(비율). 조례가 달리 정하면 조례.</summary>
    public static ParkingRatio ReadExpanded(LawText? parkingRules, IReadOnlyList<OrdinanceSource> ordinances)
    {
        var r = new ParkingRatio();
        var excerpts = new List<string>();
        var notes = new List<string>();
        var basis = new List<(string Law, string Part)>();

        var refJo = "6";
        string? refHo = null;
        if (parkingRules?.FindArticle("11") is { } a11 && CriterionReader.FindGroups(a11.Body, ExpandedScopePattern) is { } scope)
        {
            r.MinTotal = (int?)Num(scope, "min");
            refJo = scope.Groups["jo"];
            refHo = scope.Groups["ho"];
            var part = $"제11조{Paragraph(a11.Body, scope.Start)}";
            basis.Add((parkingRules.Name, part));
            excerpts.Add($"{scope.Excerpt} ({parkingRules.Name} {part})");
        }
        else
            notes.Add(parkingRules is null
                ? "주차장법 시행규칙을 법제처에서 받지 못했습니다"
                : "주차장법 시행규칙 제11조에서 확장형 대상 규모 문구를 찾지 못했습니다 — 법령이 바뀌었을 수 있습니다");

        if (parkingRules?.FindArticle(refJo) is { } aRef && CriterionReader.FindGroups(aRef.Body, ExpandedRatioPattern) is { } ratio)
        {
            r.Ratio = CriterionReader.ReadRatio(ratio.Groups);
            var part = $"제{refJo}조{Paragraph(aRef.Body, ratio.Start)}{(refHo is null ? "" : $"제{refHo}호")}";
            basis.Add((parkingRules.Name, part));
            excerpts.Add($"{ratio.Excerpt} ({parkingRules.Name} {part})");
            r.RatioExcerpt = excerpts[^1];
        }
        else if (parkingRules is not null)
            notes.Add($"주차장법 시행규칙 제{refJo}조에서 확장형 비율 문구를 찾지 못했습니다 — 법령이 바뀌었을 수 있습니다");

        // 조례가 구조·설비기준을 달리 정한 경우(주차장법 제6조제2항) — 조례 값을 쓴다.
        foreach (var o in ordinances)
        {
            if (FindInOrdinance(o, ExpandedOrdinancePatterns, mustContain: "부설") is not { } hit) continue;
            if (CriterionReader.ReadRatio(hit.Match.Groups) is not double v) continue;
            r.Ratio = v;
            basis.Add((o.Name, hit.Part));
            excerpts.Add($"{hit.Match.Excerpt} ({o.Name} {hit.Part})");
            r.RatioExcerpt = excerpts[^1];
            break;
        }

        // 끝수: 원문에 규정이 없다 — "N퍼센트 이상"을 채우는 최소 대수.
        r.Rounding = "ceil";
        r.RoundingBasis = "원문에 끝수 처리 규정 없음 — \"이상\"을 채우는 최소 대수(올림)";
        return Finish(r, basis, excerpts, notes);
    }

    /// <summary>친환경 전용주차구역: 시행령 제18조의5(대상)·제18조의6(비율·기축·끝수) → 시·도 조례(대상·비율).</summary>
    public static EcoParkingRatio ReadEco(LawText? ecoDecree, OrdinanceSource? ordinance)
    {
        var r = new EcoParkingRatio();
        var excerpts = new List<string>();
        var notes = new List<string>();
        var basis = new List<(string Law, string Part)>();

        if (ecoDecree?.FindArticle("18의5") is { } a5)
        {
            if (CriterionReader.FindGroups(a5.Body, EcoScopePattern) is { } scope)
            {
                r.MinTotal = (int?)Num(scope, "min");
                excerpts.Add($"{scope.Excerpt} ({ecoDecree.Name} 제18조의5)");
            }
            else notes.Add("시행령 제18조의5에서 대상 규모(총주차대수) 문구를 찾지 못했습니다");
            r.TargetUses = ParseTargetUses(a5.Body);
            r.TargetBasis = $"{ecoDecree.Name} 제18조의5";
            if (r.TargetUses.Count == 0) notes.Add("시행령 제18조의5에서 대상 용도 목록을 읽지 못했습니다");
            basis.Add((ecoDecree.Name, "제18조의5"));
        }
        else notes.Add(ecoDecree is null
            ? "환경친화적자동차법 시행령을 법제처에서 받지 못했습니다"
            : "환경친화적자동차법 시행령 제18조의5를 찾지 못했습니다 — 법령이 바뀌었을 수 있습니다");

        if (ecoDecree?.FindArticle("18의6") is { } a6)
        {
            var law = ecoDecree.Name;
            if (CriterionReader.FindGroups(a6.Body, EcoFloorPattern) is { } fl)
            {
                r.FloorRatio = CriterionReader.ReadRatio(fl.Groups);
                excerpts.Add($"{fl.Excerpt} ({law} 제18조의6{Paragraph(a6.Body, fl.Start)})");
                r.RatioExcerpt = excerpts[^1];
            }
            else notes.Add("시행령 제18조의6에서 전용주차구역 비율 문구를 찾지 못했습니다");
            if (CriterionReader.FindGroups(a6.Body, EcoExistingFloorPattern) is { } ex)
            {
                r.ExistingFloorRatio = CriterionReader.ReadRatio(ex.Groups);
                r.ExistingCutoff = $"{ex.Groups["y"]}-{int.Parse(ex.Groups["m"]):00}-{int.Parse(ex.Groups["d"]):00}";
                excerpts.Add($"{ex.Excerpt} ({law} 제18조의6{Paragraph(a6.Body, ex.Start)} 단서)");
            }
            else notes.Add("시행령 제18조의6에서 기축시설 비율 문구를 찾지 못했습니다");
            if (CriterionReader.FindGroups(a6.Body, EcoRoundingPattern) is { } rd)
            {
                r.Rounding = "round";
                r.RoundingBasis = $"{rd.Excerpt} ({law} 제18조의6{Paragraph(a6.Body, rd.Start)})";
                excerpts.Add(r.RoundingBasis);
            }
            else notes.Add("시행령 제18조의6에서 끝수 처리 문구를 찾지 못했습니다");
            basis.Add((law, "제18조의6"));
        }
        else if (ecoDecree is not null) notes.Add("환경친화적자동차법 시행령 제18조의6을 찾지 못했습니다 — 법령이 바뀌었을 수 있습니다");

        // 시·도 조례 — 시행령이 대상 시설과 비율을 "시ㆍ도의 조례로" 맡겼다.
        if (ordinance?.Text is { } ot)
        {
            var target = ot.Articles.FirstOrDefault(a => Nospace(a.Title).Contains("설치대상") && Nospace(a.Title).Contains("전용주차구역"));
            if (target is not null)
            {
                var part = JoLabel(target.Number);
                if (CriterionReader.FindGroups(target.Body, @"(?<min>[0-9]+)개이상(?:인|을갖춘)시설") is { } tm && Num(tm, "min") is double tmin)
                    r.MinTotal = (int)tmin;
                // 조례가 용도를 직접 나열했으면 조례 목록, "영 제18조의5제1호 및 제2호에 따른 시설"처럼 시행령을 가리키면 시행령 목록.
                if (target.Body.Contains("근린생활시설") && ParseTargetUses(target.Body) is { Count: > 0 } list)
                {
                    r.TargetUses = list;
                    r.TargetBasis = $"{ordinance.Name} {part}";
                }
                basis.Add((ordinance.Name, part));
            }

            // 비율 조문: 제목에 "전용주차구역"이 있고 "대상"이 아닌 것(대전 "전용주차구역의 설치기준", 경기 "전용주차구역 설치기준",
            // 서울 "전용주차구역 설치") 중 "설치기준"을 먼저, 없으면 영 제18조의6을 인용한 조문.
            // (서울 제7조 "전용주차구역 및 충전시설 등에 대한 지원"처럼 사용료 비율만 있는 조문은 빼야 한다)
            bool IsStd(Article a) => Nospace(a.Title).Contains("전용주차구역") && !Nospace(a.Title).Contains("대상")
                                     && (a.Body.Contains("총주차대수") || a.Body.Contains("18조의6"));
            var std = ot.Articles.FirstOrDefault(a => IsStd(a) && Nospace(a.Title).Contains("설치기준"))
                      ?? ot.Articles.FirstOrDefault(IsStd)
                      ?? ot.Articles.FirstOrDefault(a => a.Body.Contains("18조의6"));
            if (std is not null)
            {
                var text = $"{std.Title}\n{std.Body}";
                var part = JoLabel(std.Number);
                if (FirstMatch(text, EcoOrdinanceNewPatterns) is { } nw && CriterionReader.ReadRatio(nw.Groups) is double nv)
                {
                    if (r.FloorRatio is double f && nv < f - 1e-9)
                        notes.Add($"{ordinance.Name} {part}의 비율 {nv * 100:0.##}%가 시행령 하한({f * 100:0.##}%)보다 낮습니다 — 원문 확인 필요");
                    else { r.Ratio = nv; excerpts.Add($"{nw.Excerpt} ({ordinance.Name} {part})"); r.RatioExcerpt = excerpts[^1]; }
                }
                if (FirstMatch(text, EcoOrdinanceExistingPatterns) is { } ow && CriterionReader.ReadRatio(ow.Groups) is double ov)
                {
                    if (r.ExistingFloorRatio is double f && ov < f - 1e-9)
                        notes.Add($"{ordinance.Name} {part}의 기축시설 비율 {ov * 100:0.##}%가 시행령 하한({f * 100:0.##}%)보다 낮습니다 — 원문 확인 필요");
                    else { r.ExistingRatio = ov; excerpts.Add($"{ow.Excerpt} ({ordinance.Name} {part})"); }
                }
                basis.Add((ordinance.Name, part));
            }
            if (r.Ratio is null) notes.Add($"{ordinance.Name}에서 전용주차구역 비율을 찾지 못했습니다");
        }
        else notes.Add("시ㆍ도 환경친화적 자동차 조례를 찾지 못했습니다 — 대상 시설과 비율은 시ㆍ도 조례로 정합니다");

        return Finish(r, basis, excerpts, notes);
    }

    /// <summary>
    /// 대상 용도 목록을 원문 그대로 읽는다: "공공건물 및 공중이용시설로서 … 다음 각 목의 시설" 아래 목(가. 나. …)과
    /// "공동주택 중 다음 각 목의 시설" 아래 목. 목 기호를 가나다 순서대로 따라가며 자른다(문장 끝 "…한다."의 "다."에 속지 않게).
    /// </summary>
    internal static List<string> ParseTargetUses(string body)
    {
        var list = new List<string>();
        foreach (var head in new[] { "공중이용시설", "공동주택" })
        {
            var h = body.IndexOf(head, StringComparison.Ordinal);
            if (h < 0) continue;
            var s = body.IndexOf("다음 각 목의 시설", h, StringComparison.Ordinal);
            if (s < 0 || s - h > 120) continue;
            s += "다음 각 목의 시설".Length;
            // 다음 호("2. 「…" / "3. 시ㆍ도…")가 나오면 거기서 끝난다.
            var endMatch = Regex.Match(body[s..], @"(?<![0-9제])[0-9]+\.\s*(?=[「가-힣])");
            var seg = endMatch.Success ? body.Substring(s, endMatch.Index) : body[s..];
            list.AddRange(SplitItems(seg));
        }
        return list.Select(x => Regex.Replace(x, @"\s+", " ").Trim()).Where(x => x.Length > 0).Distinct().ToList();
    }

    private const string ItemMarks = "가나다라마바사아자차카타파하거너더러머버서어저처커터퍼허";

    private static IEnumerable<string> SplitItems(string seg)
    {
        var pos = seg.IndexOf("가.", StringComparison.Ordinal);
        if (pos < 0) yield break;
        for (var k = 0; k < ItemMarks.Length; k++)
        {
            var start = pos + 2;
            var next = k + 1 < ItemMarks.Length ? seg.IndexOf(ItemMarks[k + 1] + ".", start, StringComparison.Ordinal) : -1;
            yield return seg[start..(next >= 0 ? next : seg.Length)];
            if (next < 0) yield break;
            pos = next;
        }
    }

    /// <summary>
    /// 프로젝트 용도가 친환경 대상 용도인가. 원문 목 항목을 그대로 맞춰 본다(공백 무시, 조례의 "휴계" 오기는 "휴게"로 본다).
    /// "100세대 이상의 아파트"처럼 조건이 붙은 항목은 조건을 입력으로 알 수 없으므로 "확인 필요"로 둔다.
    /// </summary>
    /// <returns>(대상: true/false/null=모름, 설명)</returns>
    public static (bool? Target, string Detail) MatchTargetUse(EcoParkingRatio rule, IEnumerable<string> uses)
    {
        var list = uses.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()).Distinct().ToList();
        if (rule.TargetUses.Count == 0) return (null, "대상 용도 목록을 원문에서 읽지 못함");
        if (list.Count == 0) return (null, "용도 미입력");

        static string N(string s) => Regex.Replace(s, @"\s", "").Replace("휴계", "휴게");
        var hits = new List<string>();
        var conditional = new List<string>();
        var misses = new List<string>();
        foreach (var use in list)
        {
            var nu = N(use);
            string? matched = null, condition = null;
            foreach (var item in rule.TargetUses)
            {
                var i = item.IndexOf("이상의", StringComparison.Ordinal);
                var name = i > 0 ? item[(i + 3)..] : item;
                if (N(name).Length > 0 && nu.Contains(N(name), StringComparison.Ordinal))
                {
                    matched = item;
                    condition = i > 0 ? item[..(i + 2)].Trim() : null;
                    break;
                }
            }
            if (matched is null) misses.Add(use);
            else if (condition is not null) conditional.Add($"{use}({condition} 조건)");
            else hits.Add(use);
        }
        if (hits.Count == 0 && conditional.Count == 0)
            return (false, $"{string.Join("·", misses)} — 대상 용도 아님");
        if (conditional.Count > 0)
            return (null, $"{string.Join("·", conditional)} — 조건 확인 필요");
        if (misses.Count > 0)
            return (null, $"대상 용도({string.Join("·", hits)})와 대상 아닌 용도({string.Join("·", misses)})가 섞임 — 대상 여부 확인 필요");
        return (true, $"{string.Join("·", hits)} — 대상 용도");
    }

    // ═════════════════════════════════════════════════════════════
    //  법제처 조회 (조례 찾기 포함)
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// 법령·조례를 받아 세 비율을 읽는다. <paramref name="parkingOrdinances"/>를 주면(설치기준 조회에서 이미 받은 것) 다시 받지 않는다.
    /// 조회 실패는 삼키고 해당 비율의 <see cref="ParkingRatio.Note"/>에 남긴다 — 자동조회·검토 자체는 살린다.
    /// </summary>
    public static async Task<ParkingRatios> ResolveAsync(MolegClient moleg, string province, string city,
        IReadOnlyList<OrdinanceSource>? parkingOrdinances = null, LawText? parkingDecree = null,
        CancellationToken ct = default)
    {
        parkingDecree ??= await TryGetAsync(() => moleg.GetLawTextByIdAsync(ParkingDecreeId, ct));
        var rules = await TryGetAsync(() => moleg.GetLawTextByIdAsync(ParkingRulesId, ct));
        var eco = await TryGetAsync(() => moleg.GetLawTextByIdAsync(EcoDecreeId, ct));
        var bf = await TryGetAsync(() => moleg.GetLawTextByIdAsync(BfDecreeId, ct));
        if (parkingOrdinances is null)
        {
            var list = new List<OrdinanceSource>();
            foreach (var authority in Municipality.OrdinanceHierarchy(province, city))
                if (await TryGetAsync(() => FindParkingOrdinanceAsync(moleg, authority, ct)) is { } o) list.Add(o);
            parkingOrdinances = list;
        }
        var ecoOrd = await TryGetAsync(() => FindEcoOrdinanceAsync(moleg, province, ct));

        var result = new ParkingRatios
        {
            Disabled = ReadDisabled(parkingDecree, bf, parkingOrdinances),
            Expanded = ReadExpanded(rules, parkingOrdinances),
            Eco = ReadEco(eco, ecoOrd),
        };
        foreach (var t in new[] { parkingDecree, rules, eco, bf }.Concat(parkingOrdinances.Select(o => o.Text)).Append(ecoOrd?.Text))
            if (t is { Name.Length: > 0 } && result.ReadLaws.All(x => x.Name != t.Name))
                result.ReadLaws.Add(new LawRef { Name = t.Name, EffectiveDate = t.EffectiveDate });
        return result;
    }

    /// <summary>
    /// 지자체 주차장 조례(본체)를 찾아 본문과 별표(HWP) 줄을 함께 받는다.
    /// ① 법제처 연계(주차장법 시행령 제6조 → 조례 조문)로 찾고, 그 조문이 가리키는 별표("설치기준은 별표 2와 같다")를 먼저 읽는다.
    /// ② 연계가 없으면 이름 검색 — 이름이 지자체마다 달라("○○시 주차장 조례" / "○○시 주차장 설치 및 관리 조례" /
    ///    "성남시 주차장 설치 및 관리 운영에 관한 조례") 짐작한 이름부터 검색한다.
    /// </summary>
    public static async Task<OrdinanceSource?> FindParkingOrdinanceAsync(MolegClient moleg, string authority,
        CancellationToken ct = default)
    {
        if (authority.Length == 0) return null;
        var located = (await new OrdinanceLocator(moleg).LocateAsync(ParentArticles.ParkingStandard, authority,
            c => FindParkingOrdinanceByNameAsync(moleg, authority, c), "주차장", ct)).FirstOrDefault();
        if (located is null) return null;

        var text = located.Text;
        // 별표 본문이 응답에 텍스트로 들어 있으면(서울 등) 그것을, 없으면 첨부(HWP)를 받아 읽는다.
        // 연계 조문이 가리킨 별표를 앞에 둔다 — 같은 용도 이름이 다른 별표(주차요금표 등)에 먼저 나와도 설치기준 표를 먼저 본다.
        var annexes = OrdinanceLocator.ReferencedFirst(
            (text.Annexes ?? Array.Empty<Annex>()).Where(a => !a.Title.Contains("서식")), located.ReferencedAnnexes);
        var lines = new List<string>();
        var spans = new List<AnnexSpan>();
        foreach (var a in annexes)
        {
            var start = lines.Count;
            if (a.Content.Length > 0) lines.AddRange(a.Content.Split('\n'));
            else if (a.Link.Length > 0) lines.AddRange(await moleg.DownloadAnnexTextAsync(a.Link, ct));
            if (lines.Count > start) spans.Add(new AnnexSpan(AnnexLabel(a), start));
        }
        var link = annexes.Select(a => a.Link).FirstOrDefault(l => l.Length > 0) ?? "";
        return new OrdinanceSource(text.Name, text, lines, link, spans, located);
    }

    /// <summary>이름 검색(연계가 없을 때) — 지금까지의 방식.</summary>
    internal static async Task<LawText?> FindParkingOrdinanceByNameAsync(MolegClient moleg, string authority, CancellationToken ct)
    {
        static bool IsSide(string n) =>
            n.Contains("개방") || n.Contains("지원") || n.Contains("특별회계") || n.Contains("기금") || n.Contains("시행규칙")
            || n.Contains("청사") || n.Contains("전용주차") || n.Contains("운영");

        LawSummary? best = null;
        foreach (var q in new[] { $"{authority} 주차장 조례", $"{authority} 주차장 설치 및 관리 조례", $"{authority} 주차장" })
        {
            var hits = await moleg.SearchAsync(q, LawTarget.Ordinance, ct);
            best = hits.FirstOrDefault(h => h.Name == $"{authority} 주차장 조례")
                   ?? hits.FirstOrDefault(h => h.Name == $"{authority} 주차장 설치 및 관리 조례")
                   ?? hits.FirstOrDefault(h => h.Name.StartsWith($"{authority} 주차장", StringComparison.Ordinal)
                                               && h.Name.EndsWith("조례") && !IsSide(h.Name));
            if (best is not null) break;
        }
        if (best is null) return null;
        var text = await moleg.GetLawTextAsync(best.SerialNo, LawTarget.Ordinance, ct);
        return text.Name.Length > 0 ? text : text with { Name = best.Name };
    }

    /// <summary>
    /// 별표 표기 — 제목 머리("별표 5 교통약자 …" → "별표 5")를 쓴다. 조례는 응답의 별표번호가 제목과 다를 때가 있다
    /// (수원 주차장 조례: 번호 4, 제목 "별표 5 …" — 2026-11-23 확인). 제목에 없으면 번호.
    /// </summary>
    public static string AnnexLabel(Annex a)
    {
        var m = Regex.Match(a.Title ?? "", @"^\s*\[?\s*별표\s*(?<n>[0-9]+(?:\s*의\s*[0-9]+)?)");
        return m.Success ? $"별표 {Regex.Replace(m.Groups["n"].Value, @"\s", "")}" : $"별표 {a.Number}";
    }

    /// <summary>
    /// 시·도 환경친화적 자동차 조례를 찾는다(전용주차구역 대상·비율을 정한 것). 이름이 시·도마다 다르다:
    /// "대전광역시 환경친화적 자동차 보급 촉진 조례", "경기도 환경친화적 자동차의 보급 및 이용 활성화를 위한 조례" 등.
    /// 자치구·시·군 조례(지원 조례)와 정비업·화재예방·선박 조례는 뺀다. 전용주차구역 조문이 있는 첫 조례를 쓴다.
    /// </summary>
    public static async Task<OrdinanceSource?> FindEcoOrdinanceAsync(MolegClient moleg, string province, CancellationToken ct = default)
    {
        var p = (province ?? "").Trim();
        if (p.Length == 0) return null;

        // ① 법제처 연계 — 시행령 제18조의6(비율)·제18조의5(대상)를 받은 시·도 조례. 서울은 주차장 조례(제25조의3)도 이어져 있어
        //    이름에 "자동차"가 든 조례를 먼저 본다(2026-11-23 확인).
        var locator = new OrdinanceLocator(moleg);
        foreach (var parent in new[] { ParentArticles.EcoRatio, ParentArticles.EcoTarget })
            foreach (var o in await locator.LocateAsync(parent, p, null, "자동차", ct))
                if (HasEcoArticles(o.Text)) return new OrdinanceSource(o.Text.Name, o.Text, Array.Empty<string>(), Located: o);

        // ② 이름 검색 — 지금까지의 방식.
        return await FindEcoOrdinanceByNameAsync(moleg, p, ct);
    }

    /// <summary>시·도 환경친화적 자동차 조례 이름 검색(연계가 없을 때) — 지금까지의 방식.</summary>
    internal static async Task<OrdinanceSource?> FindEcoOrdinanceByNameAsync(MolegClient moleg, string p, CancellationToken ct = default)
    {
        var names = new List<LawSummary>();
        foreach (var q in new[] { $"{p} 환경친화적 자동차", $"{p} 친환경자동차", $"{p} 전기자동차" })
            foreach (var h in await moleg.SearchAsync(q, LawTarget.Ordinance, ct))
                if (IsProvinceEcoOrdinance(h.Name, p) && names.All(x => x.Name != h.Name)) names.Add(h);

        foreach (var h in names.Take(4))
        {
            var text = await moleg.GetLawTextAsync(h.SerialNo, LawTarget.Ordinance, ct);
            if (HasEcoArticles(text))
                return new OrdinanceSource(h.Name, text, Array.Empty<string>(),
                    Located: new LocatedOrdinance(text, p, "", Array.Empty<Article>(), ParentArticles.EcoRatio, OrdinanceLocator.RouteName,
                        $"{ParentArticles.EcoRatio.Label} 연계 없음"));
        }
        return null;
    }

    private static bool HasEcoArticles(LawText text) =>
        text.Articles.Any(a => Nospace(a.Title).Contains("전용주차구역")
                               && (Nospace(a.Title).Contains("설치기준") || Nospace(a.Title).Contains("설치대상")));

    internal static bool IsProvinceEcoOrdinance(string name, string province)
    {
        if (!name.StartsWith(province + " ", StringComparison.Ordinal) || !name.EndsWith("조례")) return false;
        var rest = name[(province.Length + 1)..];
        var first = rest.Split(' ', 2)[0];
        // "대전광역시 대덕구 …", "경기도 수원시 …" 같은 기초 조례는 뺀다.
        if (first.EndsWith("구") || first.EndsWith("군") || first.EndsWith("시")) return false;
        if (!(rest.Contains("환경친화적 자동차") || rest.Contains("친환경자동차") || rest.Contains("친환경 자동차") || rest.Contains("전기자동차")))
            return false;
        return !(rest.Contains("정비") || rest.Contains("화재") || rest.Contains("소재") || rest.Contains("선박") || rest.Contains("버스")
                 || rest.Contains("교통약자") || rest.Contains("시행규칙"));
    }

    // ═════════════════════════════════════════════════════════════
    //  도우미
    // ═════════════════════════════════════════════════════════════

    private sealed record OrdinanceHit(CriterionGroups Match, string Part);

    /// <summary>조례 본문(조문 단위) → 별표 줄 순서로 패턴을 찾는다. <paramref name="mustContain"/>이 그 조문(또는 별표)에 있어야 한다.</summary>
    private static OrdinanceHit? FindInOrdinance(OrdinanceSource o, string[] patterns, string mustContain)
    {
        foreach (var a in o.Text?.Articles ?? Array.Empty<Article>())
        {
            var text = $"{a.Title}\n{a.Body}";
            if (!text.Contains(mustContain)) continue;
            if (FirstMatch(text, patterns) is { } m) return new OrdinanceHit(m, JoLabel(a.Number));
        }
        if (o.AnnexLines.Count > 0)
        {
            var annex = string.Join("\n", o.AnnexLines);
            if (annex.Contains(mustContain) && FirstMatch(annex, patterns) is { } m)
                return new OrdinanceHit(m, AnnexPart(o, annex, m.Start));
        }
        return null;
    }

    /// <summary>별표 줄에서 찾은 위치 → "[별표 2] 비고 제10호". 별표 경계를 모르면 "별표".</summary>
    internal static string AnnexPart(OrdinanceSource o, string joined, int start)
    {
        var line = joined.AsSpan(0, Math.Min(start, joined.Length)).Count('\n');
        var span = o.AnnexSpans?.LastOrDefault(s => s.FirstLine <= line);
        if (span is null) return "별표";
        var offset = 0;
        for (var i = 0; i < span.FirstLine && i < o.AnnexLines.Count; i++) offset += o.AnnexLines[i].Length + 1;
        offset = Math.Min(offset, joined.Length);
        return $"[{span.Label}]{NoteItem(joined[offset..], start - offset)}";
    }

    private static CriterionGroups? FirstMatch(string text, IEnumerable<string> patterns)
    {
        foreach (var p in patterns)
            if (CriterionReader.FindGroups(text, p) is { } m) return m;
        return null;
    }

    private static Annex? AnnexOf(LawText? law, string no) =>
        law?.Annexes?.FirstOrDefault(a => a.Number == no && a.Content.Length > 0);

    private static double? Num(CriterionGroups g, string name) =>
        g.Groups.TryGetValue(name, out var v) ? CriterionReader.ParseKoreanNumber(v) : null;

    /// <summary>근거를 법령별로 묶는다: "주차장법 시행규칙 제11조제4항·제6조제1항제14호".</summary>
    private static T Finish<T>(T r, List<(string Law, string Part)> basis, List<string> excerpts, List<string> notes)
        where T : ParkingRatio
    {
        r.Basis = string.Join("\n", basis.GroupBy(b => b.Law)
            .Select(g => $"{g.Key} {string.Join("·", g.Select(x => x.Part).Distinct())}"));
        r.Excerpt = string.Join("\n", excerpts.Distinct());
        r.Note = notes.Count > 0 ? string.Join(". ", notes) : null;
        return r;
    }

    /// <summary>발췌 위치 앞의 가장 가까운 항 번호(①…⑳) → "제4항". 없으면 "".</summary>
    internal static string Paragraph(string body, int index)
    {
        for (var i = Math.Min(index, body.Length - 1); i >= 0; i--)
            if (body[i] >= '①' && body[i] <= '⑳') return $"제{body[i] - '①' + 1}항";
        return "";
    }

    /// <summary>별표 비고의 호 번호 — 발췌 앞 가장 가까운 줄머리 "10." → " 비고 제10호". 비고가 아니면 "".</summary>
    internal static string NoteItem(string annex, int index)
    {
        var before = annex[..Math.Min(index, annex.Length)];
        var noteAt = before.LastIndexOf("비고", StringComparison.Ordinal);
        if (noteAt < 0) return "";
        var m = Regex.Matches(before[noteAt..], @"(?:^|\n)\s*([0-9]+)\.\s").LastOrDefault();
        return m is null ? " 비고" : $" 비고 제{m.Groups[1].Value}호";
    }

    private static string Nospace(string s) => Regex.Replace(s ?? "", @"\s", "");

    /// <summary>조문 번호 표기: "18" → "제18조", "4의2" → "제4조의2".</summary>
    internal static string JoLabel(string number)
    {
        var parts = (number ?? "").Split('의', 2);
        return parts.Length == 2 ? $"제{parts[0]}조의{parts[1]}" : $"제{number}조";
    }

    private static async Task<T?> TryGetAsync<T>(Func<Task<T>> f)
    {
        // 법제처 응답이 비정상(키 오류 안내문 등)이어도 검토는 계속한다 — 못 읽은 비율은 Note로 남는다.
        try { return await f(); }
        catch (Exception ex) when (ex is not OperationCanceledException || ex is TaskCanceledException { CancellationToken.IsCancellationRequested: false })
        { return default; }
    }
}

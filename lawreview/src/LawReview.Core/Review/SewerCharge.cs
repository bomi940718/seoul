using System.Globalization;
using System.Text.RegularExpressions;
using LawReview.Core.LawApi;
using LawReview.Core.Models;

namespace LawReview.Core.Review;

/// <summary>원인자부담금 기준 — 지자체 하수도 (사용) 조례(하수도법 제61조③이 위임)의 원문에서 읽은 것.</summary>
/// <param name="Ordinance">조례 이름 — "서울특별시 하수도 사용 조례"</param>
/// <param name="Article">기준을 읽은 곳 — "제29조" 또는 "제18조 · 별표 4"</param>
/// <param name="Threshold">부과 기준 오수량(㎥/일). 조문은 찾았는데 숫자를 못 읽었으면 null</param>
/// <param name="Whole">기준 이상이면 그 행위의 오수량 전체에 부과("전체 오수발생량")</param>
/// <param name="UnitPrice">조례 원문에 적힌 단위단가(원/㎥/일). 서울·안양·수원처럼 "매년 공고"면 null</param>
/// <param name="Quote">기준을 읽은 원문 구절</param>
public sealed record SewerChargeRule(string Ordinance, string Article, double? Threshold, bool Whole, double? UnitPrice, string Quote)
{
    public string Where => $"{Ordinance} {Article}";
}

/// <summary>
/// 하수도 원인자부담금(11-28 사용자 지시 "오수량 산정해서 하수도원인자부담금까지") — 하수도법 제61조①(신축·증축·용도변경으로 오수를
/// 늘리는 자에게 부담)·③(산정기준은 조례). 법제처 연계로 그 지자체 조례 조문을 찾아 부과 기준 오수량과 단가를 원문에서 읽는다.
/// 2026-11-28 실측: 서울 제29조 "오수발생량이 10㎥/일 이상인 경우 전체 오수발생량", 안양 제17조 "1일 10세제곱미터이상의 오수가 발생할 경우에는
/// 전체 오수발생량", 수원 제21조 "오수발생량 1일 10세제곱미터 이상인 경우 전체 오수발생량", 대전 제18조 "산정기준은 별표 4와 같다".
/// 단위단가는 네 곳 모두 조례가 아니라 해마다 공고하는 값이라 금액은 내지 않고 그 사실을 적는다(조례에 금액이 적혀 있으면 곱한다).
/// </summary>
public static class SewerCharge
{
    /// <summary>하수도법 제61조 — 조례 연계 조회의 모법 조문(법령ID 001815).</summary>
    public static readonly ParentArticle Parent = new("001815", "61", "하수도법");

    // "1일 10세제곱미터 이상" · "10㎥/일 이상" · "1일 10㎥ 이상" — 숫자와 "이상" 사이에 "의 오수가"가 끼지 않는 것만(그건 아래에서 따로).
    private static readonly Regex ThresholdRx = new(
        // "1일 10세제곱미터"(안양) · "1일 오수발생량이 10세제곱미터"(인천) · "1일 오수 발생량의 증가분이 10세제곱미터"(용인) — "1일" 뒤 숫자 없이 20자 안
        @"1일[^\d.]{0,20}?(?<n>\d+(?:\.\d+)?)\s*(?:㎥|세제곱미터|m3|m³)\s*이상|(?<n>\d+(?:\.\d+)?)\s*(?:㎥|세제곱미터|m3|m³)\s*/\s*일\s*이상",
        RegexOptions.Compiled);
    private static readonly Regex PriceRx = new(@"단위단가[^.\n]{0,60}?(?<p>\d{1,3}(?:,\d{3})+|\d{4,})\s*원", RegexOptions.Compiled);

    /// <summary>
    /// 연계된 조례 조문(과 그 조문이 가리킨 별표 줄)에서 원인자부담금 기준을 읽는다. 건축물에 대한 조문 = "원인자부담금"이 들고
    /// 타공사·타행위 조문이 아닌 것. 그런 조문이 없으면 null, 있는데 숫자가 없으면 Threshold = null.
    /// </summary>
    public static SewerChargeRule? Parse(string ordinance, IEnumerable<Article> articles, IReadOnlyList<AnnexLines>? annexes = null)
    {
        Article? building = null;
        foreach (var a in articles)
        {
            if (!a.Body.Contains("원인자부담금") || a.Title.Contains("타공사") || a.Title.Contains("타행위")) continue;
            building ??= a;
            if (Read(Flat(a.Body)) is { } r)
                return new(ordinance, ParkingRatioResolver.JoLabel(a.Number), r.N, r.Whole, Price(a.Body), r.Quote);
        }
        if (building is null) return null;
        foreach (var x in annexes ?? Array.Empty<AnnexLines>())
            if (Read(Flat(string.Join(" ", x.Lines))) is { } r)
                return new(ordinance, $"{ParkingRatioResolver.JoLabel(building.Number)} · {x.Label}", r.N, r.Whole, Price(building.Body), r.Quote);
        return new(ordinance, ParkingRatioResolver.JoLabel(building.Number), null, false, Price(building.Body), "");
    }

    private static string Flat(string s) => Regex.Replace(s, @"\s+", " ");

    private static double? Price(string body) => PriceRx.Match(body) is { Success: true } pm
        ? double.Parse(pm.Groups["p"].Value.Replace(",", ""), CultureInfo.InvariantCulture) : null;

    /// <summary>기준 숫자 하나와 그 구절. "1일 10세제곱미터이상의 오수가 발생할 경우"(안양)도 읽는다.</summary>
    private static (double N, bool Whole, string Quote)? Read(string body)
    {
        var m = ThresholdRx.Match(body);
        if (!m.Success) m = Regex.Match(body, @"1일\s*(?<n>\d+(?:\.\d+)?)\s*(?:㎥|세제곱미터)\s*이상의\s*오수");
        if (!m.Success) return null;
        var n = double.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
        // 구절: 앞 문장 끝(마침표·목 머리) 다음부터, "전체 오수발생량"까지 또는 40자.
        var start = body.LastIndexOf('.', m.Index) + 1;
        if (m.Index - start > 80) start = m.Index - 80;
        var tailEnd = Math.Min(body.Length, m.Index + m.Length + 40);
        var tail = body[(m.Index + m.Length)..tailEnd];
        // "전체 오수발생량" · "전체오수발생량"(부산) · "그 증가된 오수 발생량 전체"(용인)
        var whole = Regex.Match(tail, @"전체\s*오수\s*(?:발생)?량|오수\s*발생량\s*전체");
        var end = whole.Success ? m.Index + m.Length + whole.Index + whole.Length : tailEnd;
        return (n, whole.Success, body[start..end].Trim());
    }

    /// <summary>
    /// 지자체 위계(기초 → 광역) 순서로 하수도법 제61조를 받은 조례를 찾아 기준을 읽는다. 조문에 숫자가 없으면 그 조문이 가리킨 별표까지 받는다.
    /// 못 찾으면 null.
    /// </summary>
    public static async Task<SewerChargeRule?> FindAsync(OrdinanceLocator locator, string province, string city, CancellationToken ct = default)
    {
        SewerChargeRule? noNumber = null;
        foreach (var authority in Municipality.OrdinanceHierarchy(province, city))
            foreach (var o in await locator.LocateAsync(Parent, authority, null, "하수도", ct))
            {
                var rule = Parse(o.Text.Name, o.Linked);
                if (rule is { Threshold: null } && o.ReferencedAnnexes.Count > 0)
                    rule = Parse(o.Text.Name, o.Linked, (await locator.WithReferencedAnnexesAsync(o, ct)).AnnexTexts);
                // 대전처럼 별표가 한 파일("별표")로 묶여 번호로 못 고르면 — 원인자부담금 별표 또는 이름 없는 묶음 별표를 읽고,
                // 그 안에서 조문이 가리킨 별표(예: 별표 4) 부분만 본다.
                if (rule is { Threshold: null })
                {
                    var bundle = new List<AnnexLines>();
                    foreach (var a in (o.Text.Annexes ?? Array.Empty<Annex>())
                                 .Where(a => a.Title.Contains("원인자부담금") || a.Title.Trim() is "별표" or "").Take(3))
                        if (await locator.AnnexLinesAsync(a, ct) is { Count: > 0 } lines)
                            bundle.Add(Section(lines, o.ReferencedAnnexes) is { } sec
                                ? new AnnexLines(sec.Label, a.Title, sec.Lines)
                                : new AnnexLines(ParkingRatioResolver.AnnexLabel(a), a.Title, lines));
                    rule = Parse(o.Text.Name, o.Linked, bundle);
                }
                if (rule is { Threshold: not null }) return rule;
                noNumber ??= rule;
            }
        return noNumber;
    }

    /// <summary>묶음 별표에서 조문이 가리킨 별표(예: "별표 4") 부분만 — 그 머리 줄부터 다음 "별표 n" 머리 줄 앞까지. 없으면 null.</summary>
    internal static (string Label, IReadOnlyList<string> Lines)? Section(IReadOnlyList<string> lines, IReadOnlyList<string> refs)
    {
        var list = lines.ToList();
        foreach (var no in refs)
        {
            if (!Regex.IsMatch(no, @"^\d+(?:의\d+)?$")) continue;
            var head = new Regex($@"^\s*[\[〔【]?\s*별표\s*{Regex.Escape(no)}(?!\d)");
            var at = list.FindIndex(l => head.IsMatch(l));
            if (at < 0) continue;
            var next = list.FindIndex(at + 1, l => Regex.IsMatch(l, @"^\s*[\[〔【]?\s*별표\s*\d+") && !head.IsMatch(l));
            return ($"별표 {no}", list.Skip(at).Take((next < 0 ? list.Count : next) - at).ToList());
        }
        return null;
    }

    /// <summary>
    /// 이 공사의 원인자부담금 한 줄. <paramref name="m3"/> = 이번 공사로 생기는 오수량(신축 = 전체, 증축 = 증축 부분, 용도변경 = 늘어나는 양).
    /// (대상 여부, 짧은 말, 산정 줄) — 기준을 못 읽었으면 대상 여부 null.
    /// </summary>
    public static (bool? Due, string Short, string Line) Judge(SewerChargeRule? r, double m3, string what)
    {
        const string law = "하수도법 제61조①·③";
        if (r is null)
            return (null, "원인자부담금 건축사 확인", $"원인자부담금({law}): 이 지자체에서 제61조를 받은 조례를 법제처 연계로 찾지 못함 — 건축사 확인");
        if (r.Threshold is not double t)
            return (null, "원인자부담금 건축사 확인", $"원인자부담금({law}): {r.Where}에서 부과 기준 오수량을 읽지 못함 — 건축사 확인");
        var src = $"{r.Where} 「{r.Quote}」";
        if (m3 < t)
            return (false, "원인자부담금 부과 대상 아님", $"원인자부담금({law}): {what} {m3:0.##}㎥/일 < {t:0.##}㎥/일 → 부과 대상 아님 — {src}");
        var amount = r.UnitPrice is double p ? $" × 단위단가 {p:#,0}원 = 약 {m3 * p:#,0}원" : " × 단위단가(조례에 금액 없음 — 해마다 지자체 공고)";
        return (true, $"원인자부담금 부과 대상 ({m3:0.##}㎥/일)",
            $"원인자부담금({law}): {what} {m3:0.##}㎥/일 ≥ {t:0.##}㎥/일 → 부과 대상 · 부과 오수량 {(r.Whole ? $"{m3:0.##}㎥/일(전체)" : "조례 원문대로")}{(r.Whole ? amount : "")} — {src}");
    }
}

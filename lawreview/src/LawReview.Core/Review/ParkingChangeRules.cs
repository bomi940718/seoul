using System.Globalization;
using System.Text.RegularExpressions;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>
/// **용도변경·증축 부설주차장(11-26)** — 주차장법 시행령 제6조④와 [별표 1] 비고 5·7 현행 원문에서 읽는다(숫자는 원문에서).
/// <list type="bullet">
/// <item>제6조④ 본문: 변경 후 용도의 주차대수와 변경 전 용도의 주차대수를 산정하여 그 차이를 추가로 확보.</item>
/// <item>제6조④1호: 사용승인 후 N년이 지난 연면적 N제곱미터 미만 건축물은 추가 확보 없이 변경(단서 용도로 바꾸는 것은 제외).</item>
/// <item>제6조④3호: 근린생활시설·지식산업센터 → 호실 30㎡ 미만 오피스텔(기한·요건부).</item>
/// <item>비고 5: 용도변경하는 부분·증축으로 면적이 늘어나는 부분에만 설치기준 적용(단서: 표 제N호 시설물 증축은 전체 면적으로).</item>
/// <item>비고 7: 용도변경되는 부분의 산정 대수가 1대 미만이면 0.</item>
/// </list>
/// </summary>
public sealed class ParkingChangeRules
{
    public bool Compare { get; init; }
    public int? OldYears { get; init; }
    public double? OldMaxArea { get; init; }
    /// <summary>④1호 단서 — "문화 및 집회시설 중 공연장ㆍ집회장ㆍ관람장, 위락시설 및 주택 중 다세대주택ㆍ다가구주택".</summary>
    public string OldExcluded { get; init; } = "";
    public bool Officetel { get; init; }
    public bool PartOnly { get; init; }
    /// <summary>비고 5 단서 "위 표 제N호에 따른 시설물을 증축하는 경우" — N(전체 면적으로 다시 산정하는 시설물 줄).</summary>
    public int? WholeAreaRow { get; init; }
    public bool UnderOneZero { get; init; }

    public const string CompareQuote = "변경 후 용도의 주차대수와 변경 전 용도의 주차대수를 산정하여 그 차이에 해당하는 부설주차장을 추가로 확보";
    public const string PartQuote = "증축으로 인하여 면적이 증가하는 부분";

    private static string Sq(string? s) => Regex.Replace(s ?? "", @"\s", "");

    public static ParkingChangeRules? Parse(LawText? decree) =>
        decree?.FindArticle("6")?.Body is { } art ? Parse(art, decree.Annexes?.FirstOrDefault(a => a.Number == "1")?.Content) : null;

    /// <summary>제6조 본문과 [별표 1] 글로 읽는다.</summary>
    public static ParkingChangeRules Parse(string article6, string? annex1)
    {
        var sq = Sq(article6);
        var p4 = Regex.Match(sq, @"④(?<t>.*?)(?=⑤|$)").Groups["t"].Value;
        var old = Regex.Match(p4, @"사용승인후(?<y>\d+)년이지난연면적(?<n>[0-9][0-9,.천백만]*)제곱미터미만의건축물의용도를변경하는경우\.?(다만,(?<x>.+?)의용도로변경하는경우는제외한다)?");
        var annex = Sq(annex1);
        var whole = Regex.Match(annex, @"다만,위표제(?<n>\d+)호에따른시설물을증축하는경우에는증축후시설물의전체면적");
        return new ParkingChangeRules
        {
            Compare = p4.Contains(Sq(CompareQuote)),
            OldYears = old.Success ? int.Parse(old.Groups["y"].Value, CultureInfo.InvariantCulture) : null,
            OldMaxArea = old.Success ? CriterionReader.ParseKoreanNumber(old.Groups["n"].Value) : null,
            OldExcluded = old.Groups["x"].Success ? old.Groups["x"].Value : "",
            Officetel = Regex.IsMatch(p4, @"제1종근린생활시설,제2종근린생활시설.*지식산업센터를호실별전용면적이\d+제곱미터미만인오피스텔"),
            PartOnly = annex.Contains("용도변경하는부분또는증축으로인하여면적이증가하는부분") && annex.Contains("에대해서만설치기준을적용하여산정한다"),
            WholeAreaRow = whole.Success ? int.Parse(whole.Groups["n"].Value, CultureInfo.InvariantCulture) : null,
            UnderOneZero = annex.Contains("용도변경되는부분에대하여설치기준을적용하여산정한주차대수가1대미만인경우에는주차대수를0으로본다"),
        };
    }

    /// <summary>
    /// ④1호 단서 용도(바꾸면 면제가 안 되는 용도)인가 — 단서 글에 호 이름이 "호 이름 중 …"으로 붙었으면 업종 낱말이 그 목록에 있어야 한다.
    /// </summary>
    public bool ExcludedTarget(string className, IEnumerable<string> words)
    {
        var x = Sq(OldExcluded);
        if (x.Length == 0) return false;
        var ws = words.Select(Sq).Where(w => w.Length >= 2).ToList();
        if (ws.Any(w => x.Contains(w))) return true;              // 다세대주택·공연장 …
        var c = Sq(className);
        var i = c.Length >= 2 ? x.IndexOf(c, StringComparison.Ordinal) : -1;
        return i >= 0 && !x[(i + c.Length)..].StartsWith("중");    // "위락시설"은 통째로, "문화및집회시설 중 …"은 낱말로만
    }
}

using System.Text.RegularExpressions;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>지역·지구등 이름 하나와 그 근거 법률(원문 표기).</summary>
/// <param name="Zone">지역·지구등의 명칭(원문)</param>
/// <param name="LawName">근거 법률 이름(낫표 안)</param>
/// <param name="Articles">근거 조문 번호들 “8”, “4”·“7”, “6” (제6조제1항제1호 → 6)</param>
/// <param name="Basis">근거 칸 원문 “「가축분뇨의 관리 및 이용에 관한 법률」 제8조”</param>
/// <param name="Source">어느 목록에서 읽었나 “토지이용규제 기본법 [별표] 연번 3”</param>
public sealed record ZoneLaw(string Zone, string LawName, IReadOnlyList<string> Articles, string Basis, string Source);

/// <summary>
/// 토지이용계획확인서의 지역·지구 이름 → 근거 법률. 모두 토지이용규제 기본법령 원문에서 읽는다:
///  · 법 [별표] 「토지이용규제를 하는 지역·지구등」(제5조제1호)
///  · 시행령 [별표 1] 「토지이용규제를 하는 지역ㆍ지구등」(제3조)
///  · 시행령 제9조제4항 — 확인서에 적는 그 밖의 사항(“「국토의 계획 및 이용에 관한 법률」 제117조에 따라 지정된 토지거래계약에 관한 허가구역”)
/// 이름이 목록에 없으면(“교통기타용도지역지구미분류” 같은 국토이용정보체계 분류) 근거 법률을 정하지 않는다.
/// </summary>
public sealed class ZoneLaws
{
    public const string ActId = "010071";     // 토지이용규제 기본법
    public const string DecreeId = "010216";  // 토지이용규제 기본법 시행령

    /// <summary>국토계획법 지역·지구(용도지역·용도지구·지구단위계획구역 …)는 검토서의 설계개요·용도지역·지구단위계획 줄이 다룬다.</summary>
    public const string PlanningAct = "국토의 계획 및 이용에 관한 법률";

    public required IReadOnlyList<ZoneLaw> Rows { get; init; }

    private static readonly Regex BasisRx = new(@"「(?<law>[^」]+)」\s*(?<arts>.*)$", RegexOptions.Compiled);
    // 칸 안 줄바꿈 자리에 띄어쓰기가 남는다("제50 조") — 숫자와 "조" 사이 공백을 허용한다.
    private static readonly Regex ArtRx = new(@"제\s*(?<a>\d+)\s*조(?:\s*의\s*(?<b>\d+))?", RegexOptions.Compiled);
    private static readonly Regex Art9Rx = new(@"「(?<law>[^」]+)」\s*(?<art>제\d+조(?:의\d+)?)(?:제\d+항)?(?:제\d+호)?에\s*따라\s*지정된\s*(?<zone>.+?)\s*$", RegexOptions.Compiled);

    public static ZoneLaws Parse(string? actAnnex, string? decreeAnnex1, string? decreeArticle9)
    {
        var rows = new List<ZoneLaw>();
        Read(actAnnex, "토지이용규제 기본법 [별표]");
        Read(decreeAnnex1, "토지이용규제 기본법 시행령 [별표 1]");
        foreach (var line in (decreeArticle9 ?? "").Replace("\r", "").Split('\n'))
            if (Art9Rx.Match(line.Trim()) is { Success: true } m)
                rows.Add(new ZoneLaw(m.Groups["zone"].Value, m.Groups["law"].Value.Trim(), Articles(m.Groups["art"].Value),
                    $"「{m.Groups["law"].Value.Trim()}」 {m.Groups["art"].Value}", "토지이용규제 기본법 시행령 제9조제4항"));
        return new ZoneLaws { Rows = rows };

        void Read(string? annex, string source)
        {
            if (string.IsNullOrWhiteSpace(annex)) return;
            foreach (var t in AnnexTable.Parse(annex))
            {
                var iNo = Col(t.Headers, "연번");
                var iLaw = Col(t.Headers, "근거");
                var iName = Col(t.Headers, "명칭");
                if (iLaw < 0 || iName < 0) continue;
                foreach (var r in t.Rows)
                {
                    if (r.Count <= Math.Max(iLaw, iName)) continue;
                    var basis = Regex.Replace(r[iLaw].Replace("\n", ""), @"\s+", " ").Trim();
                    var name = Regex.Replace(r[iName].Replace("\n", ""), @"\s+", " ").Trim();
                    if (name.Length == 0 || BasisRx.Match(basis) is not { Success: true } m) continue;
                    var no = iNo >= 0 && iNo < r.Count ? r[iNo].Trim() : "";
                    rows.Add(new ZoneLaw(name, m.Groups["law"].Value.Trim(), Articles(m.Groups["arts"].Value), basis,
                        no.Length > 0 ? $"{source} 연번 {no}" : source));
                }
            }
        }

        static int Col(IReadOnlyList<string> headers, string word)
        {
            for (var i = 0; i < headers.Count; i++)
                if (headers[i].Replace(" ", "").Contains(word, StringComparison.Ordinal)) return i;
            return -1;
        }
    }

    private static IReadOnlyList<string> Articles(string text) =>
        ArtRx.Matches(text).Select(m => m.Groups["a"].Value + (m.Groups["b"].Success ? "의" + m.Groups["b"].Value : ""))
            .Distinct().ToList();

    /// <summary>확인서(국토이용정보체계)의 이름으로 찾는다 — 띄어쓰기·가운뎃점은 보지 않는다. 같은 이름이 여럿이면 모두.</summary>
    public IReadOnlyList<ZoneLaw> Find(string zoneName)
    {
        var key = BuildingCode.Squeeze(zoneName);
        return key.Length == 0 ? Array.Empty<ZoneLaw>() : Rows.Where(r => BuildingCode.Squeeze(r.Zone) == key).ToList();
    }

    /// <summary>국토계획법·같은 법 시행령이 근거인지(검토서의 용도지역·지구단위계획 줄이 다루는 지역·지구).</summary>
    public static bool IsPlanningAct(ZoneLaw z) =>
        BuildingCode.Squeeze(z.LawName).StartsWith(BuildingCode.Squeeze(PlanningAct), StringComparison.Ordinal);

    /// <summary>
    /// 용도지역·용도지구(국토계획법 제36조·제37조, 같은 법 시행령 제30조·제31조) — 단계가 겹친다(도시지역 ⊃ 주거지역 ⊃ 준주거지역).
    /// 확인서가 맨 아래 단계만 적어 "없음"을 이름으로 가를 수 없고, 검토서의 설계개요·용도지역 줄이 다룬다.
    /// </summary>
    public static bool IsUseDistrict(ZoneLaw z)
    {
        if (!IsPlanningAct(z) || z.Articles.Count == 0) return false;
        var decree = BuildingCode.Squeeze(z.LawName).EndsWith("시행령", StringComparison.Ordinal);
        return decree ? z.Articles[0] is "30" or "31" : z.Articles[0] is "36" or "37";
    }

    private static readonly Regex ChainRx = new(@"제\s*\d+\s*조(?:\s*의\s*\d+)?|제\s*\d+\s*항|제\s*\d+\s*호(?:\s*의\s*\d+)?|[가-하]목", RegexOptions.Compiled);

    /// <summary>근거 칸의 첫 조문 위치를 조·항·호·목 토막으로(“「…」 제8조제1항제2호” → [제8조, 제1항, 제2호]). “및” 뒤 둘째 조문은 보지 않는다.</summary>
    public static IReadOnlyList<string> Chain(string basis)
    {
        var rest = basis[(basis.LastIndexOf('」') + 1)..];
        var cut = rest.IndexOfAny(new[] { '및', ',', '·' });
        if (cut > 0) rest = rest[..cut];
        return ChainRx.Matches(rest).Select(m => Regex.Replace(m.Value, @"\s+", "")).ToList();
    }

    /// <summary>두 법령 이름이 같은 법인지(띄어쓰기·가운뎃점 무시). “○○법 시행령”은 다른 법이다.</summary>
    public static bool SameLaw(string a, string b) => BuildingCode.Squeeze(a) == BuildingCode.Squeeze(b);
}

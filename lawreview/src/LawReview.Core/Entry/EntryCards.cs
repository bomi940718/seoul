using System.Text.RegularExpressions;
using LawReview.Core.LandUse;
using LawReview.Core.Models;
using LawReview.Core.Review;

namespace LawReview.Core.Entry;

/// <summary>공개 입구의 공사 종류. 중개사 입구는 용도변경만 쓴다.</summary>
public enum EntryWork { 신축, 증축, 용도변경 }

/// <summary>
/// 판정 카드 한 장 — 판정 + 계산 과정 + 근거 원문 위치. 세 입구(건축주·중개사·건축사)가 같은 모양을 쓴다.
/// <see cref="NeedsArchitect"/>가 참이면 화면이 "건축사 확인 필요"를 반드시 띄운다(대원칙 5).
/// </summary>
public sealed record JudgmentCard(
    string Id,
    string Title,
    string Status,
    string Verdict,
    string Calc = "",
    string Basis = "",
    string Excerpt = "",
    bool NeedsArchitect = true,
    string Stage = "");

/// <summary>카드 상태 표기. 원문으로 정해진 것만 가능·불가·산정이고, 나머지는 확인 필요다.</summary>
public static class CardStatus
{
    public const string 가능 = "가능";
    public const string 불가 = "불가";
    public const string 조건부 = "조건부";
    public const string 산정 = "산정";
    public const string 분류 = "분류";
    public const string 확인필요 = "확인 필요";
    public const string 준비중 = "준비 중";
}

/// <summary>
/// 카드를 만드는 데 필요한 사실 — 조회(VWorld·건축HUB·법제처)는 웹 쪽이 하고 여기에는 결과만 넘긴다.
/// <paramref name="Classification"/>은 건축법 시행령 [별표 1]로 정한 용도(3-B). 있으면 용도지역·주차가 그 호·목으로 본다.
/// </summary>
public sealed record EntryFacts(
    EntryWork Work,
    string Use,
    double? Area,
    double? SiteArea,
    IReadOnlyList<string> Zones,
    ZoneUseRules? ZoneRules,
    ZoningLimitLookup? Limits,
    BuildingRegister? Register,
    ParkingStandard? Parking,
    UseDecision? Classification = null)
{
    /// <summary>용도지역 판정에 넘기는 표기 — "제2종 근린생활시설(일반음식점)". 분류가 없으면 입력 그대로.</summary>
    public string ZoneUse => Classification?.Result?.ZoneUse(Use) ?? Use.Trim();
    /// <summary>주차 설치기준을 찾는 용도 — 분류한 호 이름(조례 별표 줄이 호 이름으로 되어 있다). 없으면 입력 그대로.</summary>
    public string ParkingUse => Classification?.Result?.ClassName ?? Use.Trim();
}

/// <summary>
/// 공개 입구(중개사·건축주)의 판정 카드를 만든다. 이번 단계(입구 구분 + 전체 틀)에서는 엔진이 이미 하는 것만 채우고
/// 아직 없는 것(용도변경 절차·정화조)은 "준비 중" 자리만 둔다. 판단이 들어갈 자리는 모두 "건축사 확인 필요"다.
/// </summary>
public static class EntryCards
{
    public static EntryWork? ParseWork(string? s) => (s ?? "").Trim() switch
    {
        "신축" => EntryWork.신축,
        "증축" => EntryWork.증축,
        "용도변경" => EntryWork.용도변경,
        _ => null,
    };

    public static IReadOnlyList<JudgmentCard> Build(EntryFacts f) => f.Work switch
    {
        EntryWork.용도변경 => new[]
        {
            UseClass(f),
            Zone(f),
            Pending("procedure", "용도변경 절차 (허가 / 신고 / 대장 기재변경)", "4단계",
                "건축법 제19조·시행령 제14조의 시설군으로 정합니다"),
            Parking(f),
            Violation(),
            Pending("septic", "정화조 용량", "4단계", "용도별 오수발생량 고시로 셉니다"),
        },
        EntryWork.증축 => new[] { UseClass(f), Zone(f), Limits(f), Existing(f), Parking(f) },
        _ => new[] { UseClass(f), Zone(f), Limits(f), Parking(f) },
    };

    // ── 용도 분류: 건축법 시행령 [별표 1] ─────────────────────────────
    /// <summary>
    /// 어떤 용도인가 — 원문 목과 면적 기준으로 정한 결과(3-B). 면적 기준을 넘어 바뀌었으면 그 사실을 판정 칸에 적는다.
    /// 원문에 낱말이 없거나 후보가 갈리면 정하지 않는다(건축사 확인 필요).
    /// </summary>
    internal static JudgmentCard UseClass(EntryFacts f)
    {
        const string id = "use";
        const string title = "어떤 용도인가 (건축법 시행령 별표 1)";
        var d = f.Classification;
        if (d is null)
            return new(id, title, CardStatus.확인필요,
                string.IsNullOrWhiteSpace(f.Use) ? "용도를 넣으면 별표 1의 호·목으로 분류합니다" : "용도 목록(건축법 시행령 별표 1)을 법제처에서 받지 못했습니다");
        if (d.Result is not { } r)
        {
            var list = d.Candidates.Select(c => $"· {c.Label}: {Short(c.Text)}");
            return new(id, title, CardStatus.확인필요, d.Message, string.Join("\n", list), "건축법 시행령 [별표 1]");
        }
        var verdict = r.Label + (d.Switched ? " — 면적 기준으로 바뀜" : "");
        var calc = string.Join("\n", new[] { d.Message }.Concat(d.Notes));
        var conditional = d.Status == UseDecision.Conditional;
        return new(id, title, conditional ? CardStatus.조건부 : CardStatus.분류, verdict, calc, r.Basis, r.Text,
            NeedsArchitect: conditional || r.Limit is { MoreConditions: true });
    }

    private static string Short(string s) => s.Length > 80 ? s[..80] + "…" : s;

    /// <summary>지구단위계획구역이면 조례·시행령보다 지구단위계획이 앞선다 — 공개 화면에서는 그 사실만 알리고 건축사에게 넘긴다.</summary>
    internal static bool InDistrictPlan(IReadOnlyList<string> zones) => zones.Any(z => z.Contains("지구단위계획"));

    private const string DistrictNote = "지구단위계획구역 안 — 지구단위계획 지침 확인 필요";

    // ── 용도지역: 이 용도가 들어올 수 있나 ───────────────────────────
    internal static JudgmentCard Zone(EntryFacts f)
    {
        const string id = "zone";
        var title = f.Work == EntryWork.용도변경 ? "이 자리에 들어올 수 있는 용도인가 (용도지역)" : "지을 수 있는 용도인가 (용도지역)";
        var district = InDistrictPlan(f.Zones);
        if (f.ZoneRules is null)
            return new(id, title, CardStatus.확인필요, "용도지역의 허용·불허 용도를 원문에서 읽지 못했습니다",
                Basis: string.Join(", ", f.Zones));
        if (string.IsNullOrWhiteSpace(f.Use))
            return new(id, title, CardStatus.확인필요, "용도를 넣으면 판정합니다", Basis: f.ZoneRules.Zone);

        // 별표 1로 분류했으면 그 호 번호로 판정한다(이름 짐작 대신).
        var j = ZoneUseResolver.Judge(f.ZoneRules, f.ZoneUse, f.Classification?.Result?.ClassNo.ToString());
        var status = j.Verdict switch
        {
            "허용" => CardStatus.가능,
            "불허" => CardStatus.불가,
            "조건부 허용" => CardStatus.조건부,
            _ => CardStatus.확인필요,
        };
        var calc = district ? $"{j.Reason}\n{DistrictNote}" : j.Reason;
        return new(id, title, status, $"{f.ZoneRules.Zone} — {f.ZoneUse}: {j.Verdict}", calc, j.Citation, j.Condition,
            NeedsArchitect: district || status is not (CardStatus.가능 or CardStatus.불가));
    }

    // ── 건폐율·용적률 한도 ──────────────────────────────────────────
    internal static JudgmentCard Limits(EntryFacts f)
    {
        const string id = "limits";
        const string title = "얼마나 지을 수 있나 (건폐율·용적률)";
        var cov = f.Limits?.CoverageRatio;
        var far = f.Limits?.FloorAreaRatio;
        if (cov is null && far is null)
            return new(id, title, CardStatus.확인필요, "건폐율·용적률 한도를 도시계획 조례에서 읽지 못했습니다");

        var verdict = new List<string>();
        var calc = new List<string>();
        if (cov is double c)
        {
            verdict.Add($"건폐율 {c:0.##}% 이하");
            if (f.SiteArea is double s) calc.Add($"최대 건축면적 = 대지 {s:#,0.##}㎡ × {c:0.##}% = {s * c / 100:#,0.##}㎡");
        }
        if (far is double r)
        {
            verdict.Add($"용적률 {r:0.##}% 이하");
            if (f.SiteArea is double s) calc.Add($"최대 연면적(용적률 산정용) = 대지 {s:#,0.##}㎡ × {r:0.##}% = {s * r / 100:#,0.##}㎡");
        }
        var district = InDistrictPlan(f.Zones);
        if (district) calc.Add(DistrictNote);
        var both = cov is not null && far is not null;
        var basis = string.Join("\n", new[] { f.Limits?.CoverageBasis, f.Limits?.FloorAreaBasis }
            .Where(b => !string.IsNullOrWhiteSpace(b)).Distinct());
        return new(id, title, both ? CardStatus.산정 : CardStatus.확인필요,
            string.Join(" · ", verdict) + (f.Limits?.MatchedZone is { Length: > 0 } z ? $" ({z})" : ""),
            string.Join("\n", calc), basis, NeedsArchitect: district || !both);
    }

    // ── 증축: 기존 건축물 ───────────────────────────────────────────
    internal static JudgmentCard Existing(EntryFacts f)
    {
        const string id = "existing";
        const string title = "지금 있는 건물 (건축물대장)";
        if (f.Register is not { HasBuildings: true } reg)
            return new(id, title, CardStatus.확인필요, "건축물대장에서 건물을 찾지 못했습니다");

        var area = reg.TotalBuildingArea;
        var gross = reg.TotalGrossFloorArea;
        var farParts = reg.Buildings.Where(b => b.FarFloorArea is > 0).Select(b => b.FarFloorArea!.Value).ToList();
        var farArea = reg.Recap?.FarFloorArea is > 0 ? reg.Recap.FarFloorArea
            : farParts.Count > 0 ? farParts.Sum() : (double?)null;
        var verdict = $"기존 건축면적 {Num(area)}㎡ · 연면적 {Num(gross)}㎡";
        var calc = new List<string>();
        if (f.SiteArea is double s && f.Limits?.CoverageRatio is double c && area is double a)
            calc.Add($"남는 건축면적 = {s * c / 100:#,0.##}㎡ − 기존 {a:#,0.##}㎡ = {s * c / 100 - a:#,0.##}㎡");
        if (f.SiteArea is double s2 && f.Limits?.FloorAreaRatio is double r && farArea is double fa)
            calc.Add($"남는 연면적(용적률 산정용) = {s2 * r / 100:#,0.##}㎡ − 기존 {fa:#,0.##}㎡ = {s2 * r / 100 - fa:#,0.##}㎡");
        var district = InDistrictPlan(f.Zones);
        if (district) calc.Add(DistrictNote);
        return new(id, title, calc.Count > 0 ? CardStatus.산정 : CardStatus.확인필요, verdict, string.Join("\n", calc),
            "건축물대장 표제부", NeedsArchitect: district || calc.Count == 0);
    }

    // ── 주차 ─────────────────────────────────────────────────────
    internal static JudgmentCard Parking(EntryFacts f)
    {
        const string id = "parking";
        var title = f.Work == EntryWork.용도변경 ? "주차 — 바뀐 용도의 설치기준" : "주차를 몇 대 만들어야 하나";
        if (string.IsNullOrWhiteSpace(f.Use))
            return new(id, title, CardStatus.확인필요, "용도를 넣으면 설치기준을 찾습니다");
        if (f.Parking?.AreaPerSpace is not double per)
            return new(id, title, CardStatus.확인필요, "부설주차장 설치기준을 조례·시행령 별표에서 찾지 못했습니다",
                f.Parking?.Note ?? "");

        var matched = f.Parking.MatchedUse is { Length: > 0 } m ? m : f.ParkingUse;
        var verdict = $"{matched}: 시설면적 {per:#,0.##}㎡당 1대";
        var calc = new List<string>();
        var spaces = (int?)null;
        if (f.Area is double area && area > 0)
        {
            var r = QuantitativeCalculator.CalculateParking(area, new ParkingRule { AreaPerSpace = per });
            spaces = r.TotalSpaces;
            calc.Add(r.TotalFormula);
            verdict += $" → {r.TotalSpaces}대";
        }
        else calc.Add("면적을 넣으면 대수를 셉니다");
        if (f.Parking.Note is { Length: > 0 } note) calc.Add(note);

        // 신축만 대수가 바로 정해진다. 증축·용도변경은 기존 기준과 비교하고 완화 규정을 봐야 한다 — 건축사가 본다.
        // 설치기준 줄의 용도 이름(예: "제1종 근린생활시설, 제2종 근린생활시설, 숙박시설")에 이 용도가 그대로 있어야 한다.
        var settled = f.Work == EntryWork.신축 && spaces is not null && f.Parking.Note is null
                      && (Squeeze(matched) == Squeeze(f.ParkingUse) || RowNames(matched).Contains(Squeeze(f.ParkingUse)));
        if (f.Work != EntryWork.신축) calc.Add("기존 용도의 기준과 비교해 더 만들어야 하는지는 건축사 확인 필요");
        if (InDistrictPlan(f.Zones)) calc.Add(DistrictNote);
        return new(id, title, settled ? CardStatus.산정 : CardStatus.확인필요, verdict, string.Join("\n", calc),
            f.Parking.Basis ?? "", NeedsArchitect: !settled || InDistrictPlan(f.Zones));
    }

    // ── 위반건축물 ─────────────────────────────────────────────────
    /// <summary>공개 조회(건축HUB)에는 위반건축물 표시가 없다 — 발급본 PDF에서만 보인다(IssuedDocumentReader).</summary>
    internal static JudgmentCard Violation() => new("violation", "위반건축물인가", CardStatus.확인필요,
        "공개 조회 자료에는 위반건축물 표시가 없습니다", "건축물대장 발급본 표제부의 '위반건축물' 표시로 확인합니다");

    public static JudgmentCard Pending(string id, string title, string stage, string what) =>
        new(id, title, CardStatus.준비중, $"{stage}에서 채웁니다", what, Stage: stage);

    /// <summary>
    /// 대장 층별 개요에서 동·층이 맞는 칸 — 중개사 입구의 "지금 대장상 용도". 층은 "2", "2층", "지하1", "B1"을 받는다.
    /// 동을 주지 않으면 모든 동에서 같은 층을 찾는다.
    /// </summary>
    public static IReadOnlyList<RegisterFloor> UnitFloors(BuildingRegister? reg, string? dong, string? floor)
    {
        if (reg is null || string.IsNullOrWhiteSpace(floor)) return Array.Empty<RegisterFloor>();
        var f = floor.Trim();
        var below = f.Contains("지하") || f.StartsWith("B", StringComparison.OrdinalIgnoreCase);
        var digits = Regex.Match(f, "[0-9]+");
        if (!digits.Success) return Array.Empty<RegisterFloor>();
        var no = int.Parse(digits.Value);
        var d = Squeeze(dong ?? "");
        return reg.Buildings
            .Where(b => d.Length == 0 || Squeeze(b.DongName).Contains(d) || Squeeze(b.DisplayName).Contains(d))
            .SelectMany(b => b.Floors)
            .Where(x => x.Below == below && x.Number == no && !x.Rooftop)
            .ToList();
    }

    /// <summary>설치기준 줄의 용도 이름들 — 괄호 단서를 빼고 쉼표·가운뎃점으로 나눈다.</summary>
    private static HashSet<string> RowNames(string label) =>
        Regex.Replace(label ?? "", @"\([^)]*\)", "").Split(new[] { ',', '·', 'ㆍ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(Squeeze).Where(s => s.Length > 0).ToHashSet();

    private static string Num(double? v) => v is double x ? x.ToString("#,0.##") : "-";
    private static string Squeeze(string s) => Regex.Replace(s ?? "", @"[\s·ㆍ()（）]", "");
}

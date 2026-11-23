using System.Globalization;
using LawReview.Core.Models;

namespace LawReview.Core.Review;

/// <summary>
/// 설계개요의 정량 항목(건폐율·용적률·주차대수 등)을 계산한다.
/// 원칙: 숫자 계산은 전부 여기서 결정적으로 수행하며 AI에 맡기지 않는다.
/// 산정식 문자열은 검토서의 표기(예: "6,030.10 x 0.70 = 4,221.07 m²")를 그대로 따른다.
/// </summary>
public static class QuantitativeCalculator
{
    public static DesignOverview Calculate(ProjectInput p)
    {
        var o = new DesignOverview();

        // 건폐율: 건축면적 / 대지면적
        o.CoverageRatio = p.SiteArea > 0 ? p.PlannedBuildingArea / p.SiteArea * 100.0 : 0;
        o.CoverageFormula =
            $"{N(p.PlannedBuildingArea)} m² / {N(p.SiteArea)} m² x 100 = {N(o.CoverageRatio)} %";

        // 계획 건축면적은 검토서에 "대지면적 x 실제 건폐율 = 건축면적"으로 적는다
        // (실무 표준: "6,030.10 x 0.241 = 1,453.22 m²").
        if (p.SiteArea > 0)
            o.BuildingAreaFormula =
                $"{N(p.SiteArea)} x {(o.CoverageRatio / 100.0).ToString("0.000", Ci)} = {N(p.PlannedBuildingArea)} m²";

        if (p.Zoning.MaxCoverageRatio is double maxCov)
        {
            o.MaxBuildingArea = p.SiteArea * maxCov / 100.0;
            o.MaxBuildingAreaFormula =
                $"{N(p.SiteArea)} x {(maxCov / 100.0).ToString("0.00", Ci)} = {N(o.MaxBuildingArea.Value)} m²";
            o.CoverageCompliant = p.PlannedBuildingArea <= o.MaxBuildingArea + Epsilon;
        }

        // 용적률: 연면적 / 대지면적
        o.GrossFloorArea = p.GrossFloorArea;
        o.FloorAreaRatio = p.SiteArea > 0 ? o.GrossFloorArea / p.SiteArea * 100.0 : 0;
        o.FloorAreaRatioFormula =
            $"{N(o.GrossFloorArea)} m² / {N(p.SiteArea)} m² x 100 = {N(o.FloorAreaRatio)} %";

        if (p.SiteArea > 0)
            o.GrossAreaFormula =
                $"{N(p.SiteArea)} x {(o.FloorAreaRatio / 100.0).ToString("0.000", Ci)} = {N(o.GrossFloorArea)} m²";

        if (p.Zoning.MaxFloorAreaRatio is double maxFar)
        {
            o.MaxGrossFloorArea = p.SiteArea * maxFar / 100.0;
            o.MaxGrossFloorAreaFormula =
                $"{N(p.SiteArea)} x {(maxFar / 100.0).ToString("0.00", Ci)} = {N(o.MaxGrossFloorArea.Value)} m²";
            o.FloorAreaCompliant = o.GrossFloorArea <= o.MaxGrossFloorArea + Epsilon;
        }

        if (p.Zoning.MaxFloors is int maxFloors)
            o.FloorsCompliant = p.PlannedFloorsAbove <= maxFloors;

        // 조경면적: 법정은 "대지면적 x 비율 이상"으로 표기한다 (실무 표준: "301.51 m² 이상").
        if (p.Zoning.LandscapeRatio is double landRatio && p.SiteArea > 0)
        {
            o.RequiredLandscapeArea = p.SiteArea * landRatio;
            o.LandscapeFormula = $"{N(o.RequiredLandscapeArea.Value)} m² 이상";
        }

        var eco = ContextOf(p);
        o.Parking = CalculateParking(p.GrossFloorArea, p.Parking, eco: eco);
        if (o.MaxGrossFloorArea is double legalGfa)
            o.ParkingAtLegalMax = CalculateParking(legalGfa, p.Parking, isLegalColumn: true, eco: eco);

        if (p.HasExisting) ApplyExisting(o, p);

        return o;
    }

    /// <summary>
    /// 신축이 아닐 때(리모델링·증축·용도변경) **변경전** 값과 증감을 채운다.
    ///
    /// 법정 한도 검토는 변경후(전체) 기준이다 — 기존 부분도 함께 적법해야 하기 때문이다.
    /// 다만 **주차는 변경전·변경후를 각각 산정해 그 차이를 함께 낸다.** 주차장법 시행령
    /// 제6조제4항이 용도변경에 대해 "변경 후 주차대수 − 변경 전 주차대수"를 추가 확보하도록
    /// 정하고 있고, 증축도 실무에서 같은 방식으로 본다.
    ///
    /// **추가 확보가 실제로 필요한지는 판정하지 않는다** — 같은 조 단서에 면제 사유가
    /// 여럿 있고(사용승인 5년 경과 1천㎡ 미만 등) 건축물마다 사정이 다르다(원칙 5).
    /// 코드는 숫자만 내고 판단은 AI·사람이 한다.
    /// </summary>
    private static void ApplyExisting(DesignOverview o, ProjectInput p)
    {
        o.ExistingGrossFloorArea = p.ExistingGrossFloorArea;
        o.GrossFloorAreaDelta = p.GrossFloorAreaDelta;
        o.ExistingGrossAreaFormula = $"{N(p.ExistingGrossFloorArea)} m²";
        o.GrossAreaChangeFormula =
            $"기존 {N(p.ExistingGrossFloorArea)} + {(p.GrossFloorAreaDelta >= 0 ? "증가" : "감소")} " +
            $"{N(Math.Abs(p.GrossFloorAreaDelta))} = {N(p.GrossFloorArea)} m²";

        if (p.ExistingBuildingArea > 0 && p.SiteArea > 0)
        {
            o.ExistingCoverageRatio = p.ExistingBuildingArea / p.SiteArea * 100.0;
            o.ExistingCoverageFormula =
                $"{N(p.ExistingBuildingArea)} m² / {N(p.SiteArea)} m² x 100 = {N(o.ExistingCoverageRatio.Value)} %";
        }
        if (p.SiteArea > 0)
        {
            o.ExistingFloorAreaRatio = p.ExistingGrossFloorArea / p.SiteArea * 100.0;
            o.ExistingFloorAreaRatioFormula =
                $"{N(p.ExistingGrossFloorArea)} m² / {N(p.SiteArea)} m² x 100 = {N(o.ExistingFloorAreaRatio.Value)} %";
        }

        o.ExistingParking = CalculateParking(p.ExistingGrossFloorArea, p.Parking, eco: ContextOf(p));
        var added = o.Parking.TotalSpaces - o.ExistingParking.TotalSpaces;
        o.AdditionalParkingSpaces = added;
        o.AdditionalParkingFormula =
            $"변경후 {o.Parking.TotalSpaces} 대 - 변경전 {o.ExistingParking.TotalSpaces} 대 = {added} 대" +
            (added > 0 ? " 추가 확보 대상" : " (증가분 없음)");
    }

    /// <summary>
    /// 부설주차장 대수 산정.
    /// 총 대수: 소수점 이하 0.5 이상이면 올림, 미만이면 버림 (주차장법 시행령 별표1 비고).
    /// 장애인전용·확장형·친환경: **현행 원문에서 읽은 규칙**(<see cref="ParkingRule.Disabled"/> 등)의 비율·대상 규모·끝수로만
    /// 산정한다 — 코드에 박힌 비율은 없다. 규칙을 읽지 못한 부분은 산정식에 그대로 적는다(빈칸·추정값으로 두지 않는다).
    /// </summary>
    /// <param name="eco">친환경 대상 판단에 쓰는 프로젝트 사정(용도·신축 여부·공공 여부·기존 건축허가일). 없으면 용도 미입력으로 본다.</param>
    public static ParkingResult CalculateParking(double grossFloorArea, ParkingRule rule, bool isLegalColumn = false,
        EcoContext? eco = null)
    {
        var r = new ParkingResult();
        r.RawSpaces = rule.AreaPerSpace > 0 ? grossFloorArea / rule.AreaPerSpace : 0;
        r.TotalSpaces = RoundHalfUpFloor(r.RawSpaces);
        r.TotalFormula =
            $"{N(grossFloorArea)} m² / {N(rule.AreaPerSpace)} m² = {N(r.RawSpaces)} 대 ({r.TotalSpaces} 대)";

        // 전체 행 표기: 장애인 의무 대상이면 "(장애인 포함)"을 붙이고, 법정 열은 "이상"을 덧붙인다.
        var includeNote = rule.Disabled?.MinTotal is int dmin && r.TotalSpaces >= dmin ? " (장애인 포함)" : "";
        r.TotalDisplay = isLegalColumn
            ? $"{r.TotalSpaces} 대 이상{includeNote}"
            : $"{r.TotalSpaces} 대{includeNote}";

        // 장애인전용: 주차장법 시행령 별표 1 비고(10대 미만 제외·2~4% 범위) + 조례 비율 + 편의증진법 시행령 별표 2(끝수 올림).
        (r.RawDisabled, r.DisabledSpaces, r.DisabledFormula) = Share(r.TotalSpaces, rule.Disabled, rule.Disabled?.Ratio,
            rule.Disabled?.FloorRatio, "주차대수", "대", "조례 비율 확인 필요");

        // 확장형: 주차장법 시행규칙 제11조(50대 이상 부설주차장) → 제6조(30퍼센트 이상). 끝수 규정 없음 → "이상"을 채우는 최소 대수.
        (r.RawExpanded, r.ExpandedSpaces, r.ExpandedFormula) = Share(r.TotalSpaces, rule.Expanded, rule.Expanded?.Ratio,
            rule.Expanded?.FloorRatio, "주차대수", "대", "비율 확인 필요");

        // 친환경: 같은 법 시행령 제18조의5(대상 용도·총주차대수)·제18조의6(비율·기축시설·반올림) + 시·도 조례.
        (r.RawEco, r.EcoSpaces, r.EcoFormula) = EcoShare(r.TotalSpaces, rule.Eco, eco);
        return r;
    }

    /// <summary>비율 산정 한 줄. (원값, 대수, 산정식) — 대상이 아니면 원값·대수는 null이고 산정식에 사유를 적는다.</summary>
    private static (double? Raw, int? Spaces, string Formula) Share(int total, ParkingRatio? rule, double? ratio,
        double? floorRatio, string totalLabel, string unit, string floorNote, string? extra = null)
    {
        if (rule is null) return (null, null, "기준 미조회 — 자동조회(또는 검토 실행) 뒤 현행 원문 비율로 산정");
        if (rule.MinTotal is not int min)
            return (null, null, $"대상 규모를 현행 원문에서 읽지 못함 — 확인 필요{Tail(rule.Note)}");
        if (total < min) return (null, null, $"해당 없음 ({totalLabel} {min}{unit} 이상 해당)");

        var useFloor = ratio is null;
        if ((ratio ?? floorRatio) is not double rt)
            return (null, null, $"비율을 현행 원문에서 읽지 못함 — 확인 필요{Tail(rule.Note)}");

        var raw = total * rt;
        int? spaces = rule.Rounding switch
        {
            "ceil" => (int)Math.Ceiling(Math.Round(raw, 6)),
            "round" => (int)Math.Round(raw, MidpointRounding.AwayFromZero),
            _ => null,
        };
        var formula = $"{total} 대 x {(rt * 100).ToString("0.00", Ci)} % = {N(raw)} 대 " +
                      (spaces is int s ? $"({s} 대)" : "(끝수 처리 문구 확인 필요)");
        if (extra is not null) formula += $" — {extra}";
        if (useFloor) formula += $" — 법령 하한 적용, {floorNote}";
        return (raw, spaces, formula);
    }

    private static (double? Raw, int? Spaces, string Formula) EcoShare(int total, EcoParkingRatio? rule, EcoContext? ctx)
    {
        if (rule is null) return Share(total, null, null, null, "", "", "");
        if (rule.MinTotal is int min && total < min) return (null, null, $"해당 없음 (총주차대수 {min}개 이상 해당)");

        var (target, detail) = ParkingRatioResolver.MatchTargetUse(rule, ctx?.Uses ?? Array.Empty<string>());
        if (target == false) return (null, null, $"해당 없음 ({detail})");

        // 기축시설: 기준일 전에 건축허가를 받은 시설 중 공공기축시설이 아닌 것(시행령 제18조의6제1항 단서).
        var notes = new List<string>();
        var existing = false;
        if (ctx is { IsNew: false } && rule.ExistingCutoff is { } cutoff && !ctx.IsPublic)
        {
            if (NormalizeDate(ctx.PermitDate) is { } permit) existing = string.CompareOrdinal(permit, cutoff) < 0;
            // 대장에 허가일이 없을 때: 허가(신고)는 사용승인보다 앞서므로 사용승인일이 기준일 전이면 허가도 기준일 전이다.
            // 사용승인일이 기준일 이후면 허가일은 알 수 없다 — 그때는 정하지 않는다.
            else if (NormalizeDate(ctx.ApprovalDate) is { } approval && string.CompareOrdinal(approval, cutoff) < 0)
            {
                existing = true;
                notes.Add($"대장 허가일 없음 — 사용승인일 {approval}이 {cutoff} 전이므로 허가도 그 전");
            }
            else notes.Add($"기존 건축허가일 미확인 — {cutoff} 전 허가 기축시설이면 기축시설 비율");
        }
        if (existing) notes.Insert(0, "기축시설");
        if (target is null) notes.Add($"대상 여부 확인 필요 ({detail})");

        var ratio = existing ? rule.ExistingRatio : rule.Ratio;
        var floor = existing ? rule.ExistingFloorRatio : rule.FloorRatio;
        return Share(total, rule, ratio, floor, "총주차대수", "개", "시ㆍ도 조례 확인 필요",
            notes.Count > 0 ? string.Join(", ", notes) : null);
    }

    /// <summary>"2021.3.5" / "20210305" / "2021-03-05" → "2021-03-05". 못 읽으면 null.</summary>
    internal static string? NormalizeDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var digits = new string(s.Where(char.IsDigit).ToArray());
        var m = System.Text.RegularExpressions.Regex.Match(s, @"(\d{4})\D+(\d{1,2})\D+(\d{1,2})");
        if (m.Success) return $"{m.Groups[1].Value}-{int.Parse(m.Groups[2].Value):00}-{int.Parse(m.Groups[3].Value):00}";
        return digits.Length == 8 ? $"{digits[..4]}-{digits[4..6]}-{digits[6..]}" : null;
    }

    private static string Tail(string? note) => string.IsNullOrEmpty(note) ? "" : $" ({note})";

    /// <summary>친환경 대상 판단에 쓰는 프로젝트 사정.</summary>
    public static EcoContext ContextOf(ProjectInput p) => new(
        new[] { p.PrimaryUse }.Concat(p.Buildings.SelectMany(b => b.Floors).Select(f => f.Use))
            .Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()).Distinct().ToList(),
        p.Mode == ProjectMode.신축, p.IsPublic, p.ExistingPermitDate, p.ExistingApprovalDate);

    /// <summary>단수가 0.5 이상이면 올림, 미만이면 버림.</summary>
    internal static int RoundHalfUpFloor(double value)
    {
        var floor = Math.Floor(value);
        return (int)(value - floor >= 0.5 ? floor + 1 : floor);
    }

    private const double Epsilon = 0.005;
    private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

    /// <summary>검토서 표기용 숫자 형식: 천단위 구분, 소수 둘째 자리.</summary>
    internal static string N(double v) => v.ToString("#,##0.00", Ci);
}

/// <summary>설계개요 표의 계산 결과. 계획값·법정값·산정식을 모두 담는다.</summary>
public sealed class DesignOverview
{
    public double CoverageRatio { get; set; }
    public string CoverageFormula { get; set; } = "";
    /// <summary>계획 건축면적 표기 ("대지면적 x 건폐율 = 건축면적").</summary>
    public string BuildingAreaFormula { get; set; } = "";
    public double? MaxBuildingArea { get; set; }
    public string? MaxBuildingAreaFormula { get; set; }
    public bool? CoverageCompliant { get; set; }

    public double GrossFloorArea { get; set; }
    public double FloorAreaRatio { get; set; }
    public string FloorAreaRatioFormula { get; set; } = "";
    /// <summary>계획 연면적 표기 ("대지면적 x 용적률 = 연면적").</summary>
    public string GrossAreaFormula { get; set; } = "";
    public double? MaxGrossFloorArea { get; set; }
    public string? MaxGrossFloorAreaFormula { get; set; }
    public bool? FloorAreaCompliant { get; set; }

    public bool? FloorsCompliant { get; set; }

    /// <summary>법정 조경면적 (대지면적 x 비율).</summary>
    public double? RequiredLandscapeArea { get; set; }
    public string? LandscapeFormula { get; set; }

    public ParkingResult Parking { get; set; } = new();
    public ParkingResult? ParkingAtLegalMax { get; set; }

    // ── 신축이 아닐 때만 채워지는 변경전·증감 값 ────────────────────────────
    public double? ExistingGrossFloorArea { get; set; }
    public string? ExistingGrossAreaFormula { get; set; }
    /// <summary>증감 연면적 (변경후 − 변경전). 증축이면 증축 면적.</summary>
    public double? GrossFloorAreaDelta { get; set; }
    /// <summary>"기존 1,200.00 + 증가 300.00 = 1,500.00 m²" 표기.</summary>
    public string? GrossAreaChangeFormula { get; set; }

    public double? ExistingCoverageRatio { get; set; }
    public string? ExistingCoverageFormula { get; set; }
    public double? ExistingFloorAreaRatio { get; set; }
    public string? ExistingFloorAreaRatioFormula { get; set; }

    /// <summary>변경전 연면적 기준 법정 주차대수.</summary>
    public ParkingResult? ExistingParking { get; set; }
    /// <summary>추가로 확보해야 할 수 있는 주차대수 (변경후 − 변경전). 면제 여부는 판정하지 않는다.</summary>
    public int? AdditionalParkingSpaces { get; set; }
    public string? AdditionalParkingFormula { get; set; }
}

/// <summary>친환경 전용주차구역 대상 판단에 쓰는 프로젝트 사정(용도 목록·신축 여부·공공 건축주 여부·기존 건축허가일).</summary>
public sealed record EcoContext(IReadOnlyList<string> Uses, bool IsNew, bool IsPublic, string? PermitDate,
    string? ApprovalDate = null);

public sealed class ParkingResult
{
    public double RawSpaces { get; set; }
    public int TotalSpaces { get; set; }
    public string TotalFormula { get; set; } = "";
    /// <summary>"전체" 행 표기 (예: "12 대 (장애인 포함)", 법정 열은 "106 대 이상 (장애인 포함)").</summary>
    public string TotalDisplay { get; set; } = "";

    public double? RawDisabled { get; set; }
    public int? DisabledSpaces { get; set; }
    public string? DisabledFormula { get; set; }

    public double? RawExpanded { get; set; }
    public int? ExpandedSpaces { get; set; }
    public string? ExpandedFormula { get; set; }

    public double? RawEco { get; set; }
    public int? EcoSpaces { get; set; }
    public string? EcoFormula { get; set; }
}

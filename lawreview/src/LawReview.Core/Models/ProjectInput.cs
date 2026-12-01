using System.Text.Json.Serialization;

namespace LawReview.Core.Models;

/// <summary>
/// 공사의 종류. 화면 상단 모드와 같고, 계산·표기가 여기에 따라 달라진다.
///
/// 신축이 아니면 설계개요·면적표가 **변경전 / 변경후** 두 벌이 된다.
/// 법정 검토는 변경후를 기준으로 하되, 주차처럼 증감분이 의미를 갖는 항목은 둘 다 산정한다.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProjectMode
{
    신축,
    리모델링,
    증축,
    용도변경,
    // 6단계(11-27) 업무 유형 9종 — 건축법 제2조제1항제8호(개축·재축·이전), 제9호(대수선), 제52조의2(실내건축)
    개축,
    재축,
    이전,
    대수선,
    실내건축,
}

/// <summary>
/// 법규검토 대상 프로젝트의 입력 정보. 검토서의 "설계개요" 블록에 대응한다.
/// </summary>
public sealed class ProjectInput
{
    /// <summary>공사 종류. 신축이 아니면 기존 건축물 값이 함께 들어온다.</summary>
    public ProjectMode Mode { get; set; } = ProjectMode.신축;

    public string ProjectName { get; set; } = "";      // 사업명
    public string Client { get; set; } = "";           // 건축주
    /// <summary>건축주가 국가·지방자치단체·공공기관인지. 녹색건축·BEMS·신재생·BF 등 공공 의무 판정에 쓴다.</summary>
    public bool IsPublic { get; set; }
    public string SiteAddress { get; set; } = "";      // 대지위치 (지번 주소)
    public string Province { get; set; } = "";         // 광역 지자체 (예: 대전광역시)
    public string City { get; set; } = "";             // 기초 지자체 (예: 유성구)
    public List<string> UseZones { get; set; } = new(); // 지역/지구 (예: 도시지역, 일반공업지역, 지구단위계획구역)
    public double SiteArea { get; set; }               // 대지면적 (㎡)
    public string PrimaryUse { get; set; } = "";       // 용도 (예: 공장)
    public string? AllowedUse { get; set; }            // 허용 용도 (지구단위계획 등)
    public string? DisallowedUse { get; set; }         // 불허 용도
    public string? UseBasis { get; set; }              // 허용/불허 용도의 근거 (예: 둔곡지구단위계획)

    public double PlannedBuildingArea { get; set; }    // 계획 건축면적 (㎡)
    public int PlannedFloorsAbove { get; set; }        // 지상 층수
    public int PlannedFloorsBelow { get; set; }        // 지하 층수
    public string? PlannedHeight { get; set; }         // 최고 높이 (예: "10 ~ 15 m") — 신축이 아니면 변경후
    public string? ExistingHeight { get; set; }        // 기존(변경전) 최고 높이 — 건축물대장 값
    public string? ExistingScale { get; set; }         // 기존(변경전) 건축규모 (예: "지하 1층, 지상 4층")
    public string? PlannedScale { get; set; }          // 건축규모 — 신축이 아니면 변경후

    public List<BuildingArea> Buildings { get; set; } = new();

    public ZoningLimits Zoning { get; set; } = new();
    public ParkingRule Parking { get; set; } = new();

    /// <summary>
    /// 사용자가 직접 등록한 지구단위계획 결정도서(고시문·조서·지침 파일).
    /// 포털 자동조회가 되지 않는 지자체를 사용자가 파일로 보완하는 경로이며,
    /// **등록되어 있으면 포털 자동조회보다 우선한다** (해당 필지의 문서를 직접 지정한 것이므로).
    /// </summary>
    public List<DistrictPlanFile> DistrictPlanFiles { get; set; } = new();

    /// <summary>기존 건축면적 (㎡). 신축이 아닐 때만 쓴다.</summary>
    public double ExistingBuildingArea { get; set; }

    /// <summary>기존 건축물의 건축허가일(yyyy-MM-dd, 건축물대장 값). 신축이 아닐 때 친환경 전용주차구역의 기축시설 여부에 쓴다.</summary>
    public string? ExistingPermitDate { get; set; }

    /// <summary>
    /// 기존 건축물의 사용승인일(yyyy-MM-dd, 건축물대장 값). 대장에 허가일이 비어 있을 때만 쓴다:
    /// 사용승인일이 기준일 전이면 허가(신고)도 그 전이므로 기축시설이 확정된다. 기준일 이후면 아무것도 정하지 않는다.
    /// </summary>
    public string? ExistingApprovalDate { get; set; }

    /// <summary>연면적 산입 대상 층 면적 합계 (연면적 제외 층 제외). 신축이 아니면 **변경후** 값이다.</summary>
    public double GrossFloorArea =>
        Buildings.Sum(b => b.Floors.Where(f => !f.ExcludeFromGrossArea).Sum(f => f.TotalArea));

    /// <summary>전체 바닥면적 합계 (연면적 제외 층 포함)</summary>
    public double TotalFloorArea =>
        Buildings.Sum(b => b.Floors.Sum(f => f.TotalArea));

    /// <summary>기존(변경전) 연면적. 신축이면 0이다.</summary>
    public double ExistingGrossFloorArea =>
        Buildings.Sum(b => b.Floors.Where(f => !f.ExcludeFromGrossArea).Sum(f => f.ExistingTotalArea));

    /// <summary>증감 연면적 (변경후 − 변경전). 증축이면 증축 면적이다.</summary>
    public double GrossFloorAreaDelta => GrossFloorArea - ExistingGrossFloorArea;

    /// <summary>신축이 아니고 기존 면적이 실제로 입력되어 있는지.</summary>
    public bool HasExisting => Mode != ProjectMode.신축 && ExistingGrossFloorArea > 0;
}

/// <summary>
/// 사용자가 직접 등록한 지구단위계획 문서 한 건.
/// 구역명·고시번호는 검토서 인용 표기에 쓰이며, 비워두면 파일명으로 대체한다.
/// </summary>
public sealed class DistrictPlanFile
{
    public string FilePath { get; set; } = "";
    public string? ZoneName { get; set; }      // 구역명 (예: 둔곡지구 지구단위계획구역)
    public string? NoticeNo { get; set; }      // 고시번호 (예: 대전광역시 고시 제2023-15호)
    public string? NoticeDate { get; set; }    // 고시일자 (예: 2023-01-20)

    public string DisplayName =>
        ZoneName is { Length: > 0 } z ? z
        : FilePath.Length > 0 ? Path.GetFileNameWithoutExtension(FilePath)
        : "(이름 없음)";
}

/// <summary>동(棟) 단위 면적표. 검토서의 "각 층별 면적표"에 대응.</summary>
public sealed class BuildingArea
{
    public string Name { get; set; } = "";             // 동 이름 (예: A(공장동))
    public List<FloorArea> Floors { get; set; } = new();

    public double GrossFloorArea => Floors.Where(f => !f.ExcludeFromGrossArea).Sum(f => f.TotalArea);
    public double TotalFloorArea => Floors.Sum(f => f.TotalArea);
}

public sealed class FloorArea
{
    public string FloorLabel { get; set; } = "";       // 층 (예: PIT, 1층, 지붕층)
    public string Use { get; set; } = "";              // 용도
    public double ExclusiveArea { get; set; }          // 전용 (㎡) — 신축이 아니면 변경후 값
    public double CommonArea { get; set; }             // 공용 (㎡) — 신축이 아니면 변경후 값
    public bool ExcludeFromGrossArea { get; set; }     // 연면적 제외 여부 (PIT 등)
    public string? Note { get; set; }                  // 비고

    /// <summary>기존(변경전) 전용면적. 신축이면 0.</summary>
    public double ExistingExclusiveArea { get; set; }
    /// <summary>기존(변경전) 공용면적. 신축이면 0.</summary>
    public double ExistingCommonArea { get; set; }

    public double TotalArea => ExclusiveArea + CommonArea;
    public double ExistingTotalArea => ExistingExclusiveArea + ExistingCommonArea;
    /// <summary>증감 면적 (변경후 − 변경전).</summary>
    public double DeltaArea => TotalArea - ExistingTotalArea;
}

/// <summary>
/// 해당 필지에 적용되는 법정 한도. 값의 출처(지구단위계획/조례/시행령)를 반드시 함께 기록한다.
/// 적용 우선순위: 지구단위계획 > 조례 > 시행령.
/// </summary>
public sealed class ZoningLimits
{
    public double? MaxCoverageRatio { get; set; }      // 법정 건폐율 상한 (%)
    public double? MaxFloorAreaRatio { get; set; }     // 법정 용적률 상한 (%)
    public int? MaxFloors { get; set; }                // 층수 제한
    public double? MaxHeight { get; set; }             // 높이 제한 (m)
    public double? LandscapeRatio { get; set; }        // 법정 조경면적 비율 (예: 0.05 = 대지면적의 5%)
    public string Source { get; set; } = "";           // 근거 (예: 국제과학비즈니스벨트 거점지구단위계획)
}

/// <summary>
/// 부설주차장 산정 기준. 설치기준(N㎡당 1대)은 지자체 주차장 조례 별표에서,
/// 장애인전용·확장형·친환경 비율은 **현행 원문(시행령·시행규칙·조례)에서 읽는다**(<c>ParkingRatioResolver</c>).
/// 코드에 박힌 비율은 없다 — 읽지 못했으면 null로 두고 산정식에 "확인 필요"를 적는다(대원칙 3·4).
/// (2026-11-23 이전에는 3%·30%·5%·2%와 기준일 2022-01-28이 코드에 박혀 있었다)
/// </summary>
public sealed class ParkingRule
{
    public double AreaPerSpace { get; set; } = 200.0;  // 시설면적 N ㎡당 1대
    /// <summary>장애인전용 주차구획 — 주차장법 시행령 별표 1 비고(범위·대상 규모) + 지자체 조례(비율) + 편의증진법 시행령 별표 2(끝수).</summary>
    public ParkingRatio? Disabled { get; set; }
    /// <summary>확장형 주차단위구획 — 주차장법 시행규칙 제11조(대상 규모) → 제6조(비율). 조례가 달리 정하면 조례.</summary>
    public ParkingRatio? Expanded { get; set; }
    /// <summary>환경친화적 자동차 전용주차구역 — 같은 법 시행령 제18조의5(대상)·제18조의6(비율) + 시·도 조례.</summary>
    public EcoParkingRatio? Eco { get; set; }
    /// <summary>비율을 읽은 법령·조례와 시행일 — 검토법규 목록에 올린다.</summary>
    public List<LawRef> ReadLaws { get; set; } = new();
    public string ParkingType { get; set; } = "";      // 주차형식 (예: 자주식) — 설계개요 표 첫 행
    public string Source { get; set; } = "";           // 근거 (예: 대전광역시 주차장 조례 제16조)
}

/// <summary>원문에서 읽은 주차 비율 하나. 값이 null이면 원문에서 읽지 못한 것이다.</summary>
public class ParkingRatio
{
    /// <summary>적용 비율(0.03 = 3%). 조례가 정하도록 맡긴 비율이면 조례에서 읽은 값, 못 찾았으면 null.</summary>
    public double? Ratio { get; set; }
    /// <summary>법령이 정한 하한 — 조례가 비율을 정하도록 맡긴 경우(예: "2퍼센트부터 4퍼센트까지의 범위에서 … 조례로").
    /// <see cref="Ratio"/>가 없으면 이 값으로 참고 산정하고 "조례 확인 필요"를 붙인다.</summary>
    public double? FloorRatio { get; set; }
    /// <summary>대상 규모 — 총 주차대수가 이 값 이상이어야 대상이다. null이면 원문에서 못 읽음.</summary>
    public int? MinTotal { get; set; }
    /// <summary>끝수 처리: "ceil"(올림) | "round"(반올림) | ""(원문에서 못 읽음 — 정수로 내지 않는다).</summary>
    public string Rounding { get; set; } = "";
    /// <summary>끝수 처리의 근거(원문 문구 또는 "규정 없음" 사실).</summary>
    public string RoundingBasis { get; set; } = "";
    /// <summary>검토서 근거 칸에 쓰는 조문 표기(현행 법령명).</summary>
    public string Basis { get; set; } = "";
    /// <summary>원문 발췌 전부(범위·대상 규모·끝수 포함) — 검토서 상세 검토의 인용으로 싣는다.</summary>
    public string Excerpt { get; set; } = "";
    /// <summary>적용 비율을 정한 문구 하나(조례가 정했으면 조례, 아니면 법령) — 요약 검토표 "법적 기준" 칸에 싣는다.</summary>
    public string RatioExcerpt { get; set; } = "";
    /// <summary>원문으로 정하지 못한 부분(예: "조례에서 비율을 찾지 못했습니다").</summary>
    public string? Note { get; set; }
}

/// <summary>친환경 전용주차구역 — 대상 용도와 기축시설 비율이 더 있다.</summary>
public sealed class EcoParkingRatio : ParkingRatio
{
    /// <summary>기축시설(기준일 전 건축허가, 공공기축시설 제외) 비율 — 조례 값, 못 찾았으면 null.</summary>
    public double? ExistingRatio { get; set; }
    /// <summary>기축시설 비율의 법령 하한.</summary>
    public double? ExistingFloorRatio { get; set; }
    /// <summary>기축시설 기준일(yyyy-MM-dd) — 이 날 **전에** 건축허가를 받은 시설이 기축시설이다.</summary>
    public string? ExistingCutoff { get; set; }
    /// <summary>대상 용도(원문의 목 항목 그대로). 비어 있으면 원문에서 못 읽음.</summary>
    public List<string> TargetUses { get; set; } = new();
    /// <summary>대상 용도를 읽은 조문 표기.</summary>
    public string TargetBasis { get; set; } = "";
}

/// <summary>읽은 법령 하나(이름·시행일).</summary>
public sealed class LawRef
{
    public string Name { get; set; } = "";
    public string EffectiveDate { get; set; } = "";
}

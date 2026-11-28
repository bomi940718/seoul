using System.Text.Json;
using System.Text.Json.Serialization;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>판정 방식.</summary>
public enum JudgmentType
{
    Quantitative,  // 정량: 코드가 계산해서 판정 (건폐율·용적률·주차 등)
    Ai,            // 정성: 조문 원문 + 프로젝트 개요를 근거로 AI가 적용 여부 판정
    Manual,        // 수동: 자동 판정 불가 → "확인 필요"로 출력 (도면 규제 등)
}

/// <summary>판정 결과.</summary>
public enum Applicability
{
    적용,
    해당없음,
    확인필요,
}

/// <summary>검토 항목 하나의 정의. checklists/*.json에서 로드된다.</summary>
public sealed class ChecklistItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";            // 항목명 (예: 대지 안의 조경)
    public string Section { get; set; } = "";          // 검토서의 소속 섹션 (예: 제4장 건축물의 대지와 도로)
    public bool InSummary { get; set; }                // 요약 검토표 포함 여부
    /// <summary>
    /// 요약 검토표·인증 표에서의 표기 순서. 실무 표준 서식(HWP)의 순서를 그대로 따르며
    /// 협력사와 공유하는 서식이므로 임의로 바꾸지 않는다. 값이 없으면 파일 순서를 쓴다.
    /// </summary>
    public int? Order { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public JudgmentType Judgment { get; set; }
    public List<LawBasis> Basis { get; set; } = new(); // 근거 법령·조문 (우선순위 순서대로)
    /// <summary>
    /// 옛 "법적 기준 요약" 문장. **2026-11-22부터 쓰지 않는다** — 사람이 쓴 요약은 판단이 들어가고
    /// 법이 바뀌어도 따라가지 못한다(대원칙 2·3). 검토서 "법적 기준" 칸은 <see cref="Criteria"/>와
    /// <see cref="ItemScreen"/>의 원문 발췌로 채운다. 남아 있으면 테스트가 막는다.
    /// </summary>
    public string? LegalCriterion { get; set; }
    /// <summary>"법적 기준" 칸에 원문 그대로 싣는 문구들. 검토할 때마다 현행 원문에서 찾는다.</summary>
    public List<CriterionSource> Criteria { get; set; } = new();
    public string? Note { get; set; }
    /// <summary>
    /// AI에 넘기기 전에 코드로 거르는 대상 요건(행위·규모·주체). 하나라도 명백히 못 미치면 "해당없음"으로 확정한다.
    /// 숫자 비교로 끝나는 판단을 AI에게 맡겨 "확인필요"가 나오던 문제(연면적 331㎡인데 에너지효율 확인필요 등) 때문.
    /// </summary>
    public ItemScreen? Screen { get; set; }
}

/// <summary>
/// 항목의 대상 요건. 모두 "이 조건을 만족해야 대상"이라는 뜻이다.
/// **숫자는 여기 쓰지 않는다**(대원칙 3): 면적·층수·높이 하한은 원문에서 읽을 자리(<see cref="CriterionSource"/>)만 적고,
/// 공공·신축 같은 조건은 그 조건을 정한 원문 문구(<see cref="Anchors"/>)가 지금도 있는지 검토할 때마다 확인한다.
/// </summary>
public sealed class ItemScreen
{
    /// <summary>신축·증축·개축·재축만 대상 (면적이 늘지 않는 리모델링·대수선·용도변경은 대상 아님).</summary>
    public bool NewWorkOnly { get; set; }
    /// <summary>국가·지방자치단체·공공기관이 건축하는 경우만 대상.</summary>
    public bool PublicOnly { get; set; }
    /// <summary>대상 면적 하한 — 원문에서 읽는다.</summary>
    public CriterionSource? MinArea { get; set; }
    /// <summary>
    /// 면적을 무엇으로 보나 — 원문 표현을 따른다.
    /// "work"(기본): 신축은 연면적, 그 밖에는 늘어나는 면적("신축ㆍ증축 또는 개축하는 부분의 연면적").
    /// "total": 공사 뒤 건축물 연면적 전체("연면적이 2천제곱미터 이상인 건축물", "모든 건축물의 연면적을 합산").
    /// </summary>
    public string AreaBasis { get; set; } = "work";
    /// <summary>대상 층수 하한(지상층) — 원문에서 읽는다.</summary>
    public CriterionSource? MinFloors { get; set; }
    /// <summary>대상 높이 하한(m) — 원문에서 읽는다. 원문이 "초과"면 경계값은 대상이 아니다.</summary>
    public CriterionSource? MinHeight { get; set; }
    /// <summary>
    /// 숫자 요건을 어떻게 묶나 — 원문 표현을 따른다. "all"(기본): 모두 갖춰야 대상("6층 이상으로서 연면적 …").
    /// "any": 하나라도 갖추면 대상("층수가 30층 이상이거나 높이가 120미터 이상").
    /// </summary>
    public string Combine { get; set; } = "all";
    /// <summary>위 조건(공공·신축 등)을 정한 원문 문구. 하나라도 원문에서 사라지면 거르지 않고 판정을 보류한다.</summary>
    public List<CriterionSource> Anchors { get; set; } = new();
}

/// <summary>
/// 원문에서 찾을 문구. 숫자를 읽을 때는 패턴에 <c>(?&lt;n&gt;…)</c> 그룹을 둔다.
/// 패턴은 공백·줄바꿈·표 선을 무시하고 맞춘다(<see cref="CriterionReader"/>).
/// </summary>
public sealed class CriterionSource
{
    public string LawName { get; set; } = "";
    /// <summary>법제처 법령ID(법령만). 이름이 바뀌어도 같은 법령을 따라간다.</summary>
    public string? LawId { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public LawTarget Target { get; set; } = LawTarget.Law;
    /// <summary>조문 번호 ("10의2" 형식). 별표면 비운다.</summary>
    public string? Article { get; set; }
    /// <summary>별표 번호 (예: "별표 1"). 조문이면 비운다.</summary>
    public string? Annex { get; set; }
    /// <summary>찾을 문구(정규식). 숫자는 (?&lt;n&gt;[0-9,.천백만]+) 그룹으로.</summary>
    public string Pattern { get; set; } = "";
    /// <summary>찾지 못했을 때 알릴 이름 (예: "연면적 기준", "공공 주체 요건").</summary>
    public string Label { get; set; } = "";

    /// <summary>"건축법 시행령 제27조의2", "녹색건축물 조성 지원법 시행령 별표 1".</summary>
    public string Where(string? currentLawName = null)
    {
        var name = currentLawName is { Length: > 0 } ? currentLawName : LawName;
        if (Annex is { Length: > 0 }) return $"{name} {Annex}";
        if (Article is not { Length: > 0 } a) return name;
        var parts = a.Split('의');
        return parts.Length > 1 ? $"{name} 제{parts[0]}조의{parts[1]}" : $"{name} 제{a}조";
    }
}

/// <summary>근거 법령 참조. LawName의 "{시}"/"{구}"는 프로젝트의 지자체명으로 치환된다.</summary>
public sealed class LawBasis
{
    public string LawName { get; set; } = "";
    /// <summary>
    /// 법제처 법령ID(6자리). 법령(Target=Law)은 이 ID로 조회한다 — 제명이 바뀌어도 같은 법령을 따라가고,
    /// "이름이 비슷한 다른 법령"을 집는 일이 없다. 조례·행정규칙은 쓰지 않는다(이름으로 찾는다).
    /// </summary>
    public string? LawId { get; set; }
    public string? Article { get; set; }               // 조문 번호 ("48의2" 형식 지원)
    /// <summary>
    /// 조문 중 실을 호("17,18") — 정의 조문(시행령 제2조)처럼 긴 조문에서 판정에 쓰는 호만 인용한다. 비우면 조문 전체.
    /// </summary>
    public string? Items { get; set; }
    /// <summary>
    /// 조문 제목 키워드. 조례처럼 지자체마다 조문번호가 다른 경우 번호 대신 사용.
    /// "|"로 여러 개를 줄 수 있다(예: "심의|건축위원회").
    /// </summary>
    public string? ArticleTitleKeyword { get; set; }
    /// <summary>
    /// 제목으로 못 찾으면 본문에서 찾을 키워드. 서울시 건축 조례의 심의 사항은 제목이 "기능 및 절차 등"이라
    /// 제목에 "심의"가 없다 — 본문의 "심의사항"으로 찾는다.
    /// </summary>
    public string? ArticleBodyKeyword { get; set; }
    /// <summary>별표 참조 (예: "별표 12"). 내용은 파일이므로 검토서에 원문 링크로 안내된다.</summary>
    public string? Annex { get; set; }
    /// <summary>
    /// 조례가 받은 모법 조문 "법령ID:조문"(예: "009419:84" = 국토계획법 시행령 제84조). 있으면 **법제처 연계**로
    /// 그 지자체 조례와 조문을 먼저 찾는다 — 이름·제목이 지자체마다 달라도 된다(3-A). 연계가 없으면 이름·제목으로 찾는다.
    /// </summary>
    public string? Parent { get; set; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public LawTarget Target { get; set; } = LawTarget.Law;
}

public static class ChecklistLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    public static List<ChecklistItem> Load(string jsonPath) =>
        JsonSerializer.Deserialize<List<ChecklistItem>>(File.ReadAllText(jsonPath), Options)
        ?? throw new InvalidOperationException($"체크리스트를 읽을 수 없습니다: {jsonPath}");

    public static List<ChecklistItem> LoadFromJson(string json) =>
        JsonSerializer.Deserialize<List<ChecklistItem>>(json, Options)
        ?? throw new InvalidOperationException("체크리스트 JSON 파싱 실패");

    /// <summary>
    /// 표준 체크리스트를 로드한다. 배포된 단일 exe에서도 동작하도록 어셈블리에 내장된 사본을 쓰되,
    /// 실행 폴더에 checklists/standard.json이 있으면(현장 커스터마이즈) 그 파일을 우선한다.
    /// </summary>
    public static List<ChecklistItem> LoadDefault()
    {
        var external = Path.Combine(AppContext.BaseDirectory, "checklists", "standard.json");
        if (File.Exists(external)) return Load(external);

        var asm = typeof(ChecklistLoader).Assembly;
        var resourceName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("standard.json", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("내장 체크리스트 리소스를 찾을 수 없습니다.");
        using var stream = asm.GetManifestResourceStream(resourceName)!;
        using var reader = new StreamReader(stream);
        return LoadFromJson(reader.ReadToEnd());
    }
}

/// <summary>검토 항목 하나의 최종 결과 행. 검토서 표의 한 줄에 대응한다.</summary>
public sealed class ReviewRow
{
    public required ChecklistItem Item { get; init; }
    public Applicability Applicability { get; set; } = Applicability.확인필요;
    public string? Reason { get; set; }                // 판정 사유
    public string? CriterionText { get; set; }         // 법적 기준 (요약표)
    public string? CalculationText { get; set; }       // 설계 기준/산정식 (요약표)
    public List<CitedArticle> Citations { get; set; } = new(); // 인용 조문 원문 (상세표)
}

/// <summary>검토서에 인용된 조문. 법제처 API에서 가져온 원문만 담는다.</summary>
public sealed record CitedArticle(string LawName, string ArticleNo, string Title, string Body, string EffectiveDate)
{
    /// <summary>화면·검토서용 본문 — 항·호·목마다 줄을 바꾼 것. 판정(AI)에는 원문 Body를 그대로 넘긴다.</summary>
    public string DisplayBody => System.Text.RegularExpressions.Regex.Replace(
        ArticleText.ForDisplay(Body), @"^\s*제\d+조(의\d+)?\s*(\([^)\n]*\))?\s*\n?", "");   // 조 제목은 '항목' 칸에 있다
}

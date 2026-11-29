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
    string Stage = "",
    string Group = "",
    string Law = "",
    string Result = "",
    // 건축주·중개사 체크리스트(11-28 사용자 지시): 결과 기호 O(원문으로 정해짐)·X(안 됨)·△(건축사 확인 필요). 빈 값 = 기호 없음.
    string Mark = "",
    // 검토하지 않고 항목·근거 법규만 나열하는 줄(엔진 판정을 못 받은 소방·피난, 에너지·인증·심의 항목).
    bool Listed = false,
    // 체크리스트의 칸 — "" = 위 칸(기본사항·규모·추가 필요사항), "건축사 세부 확인 필요 사항" = 아래 칸(11-28 둘째 지시).
    string Section = "");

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
    public const string 해당없음 = "해당 없음";
    public const string 적용 = "적용";
    public const string 허가 = "허가";
    public const string 신고 = "신고";
    public const string 기재변경 = "기재변경";
    public const string 신청없음 = "신청 없음";
    public const string 대상 = "대상";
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
    UseDecision? Classification = null,
    UseChangeRules? ChangeRules = null,
    IReadOnlyList<BeforeUse>? Before = null,
    string? SunlightText = null,
    AccessibilityRules? Accessibility = null,
    int? Floors = null,
    double? BuildingArea = null,
    ProcedureTexts? Texts = null,
    FireSystemRules? Fire = null,
    string? UnitDong = null,
    int? FloorsBelow = null,
    SewageRules? Sewage = null,
    string? SewerText = null,
    ParkingStandard? ParkingBefore = null,
    ParkingChangeRules? ParkingChange = null,
    string? Violation = null,
    SewerChargeRule? SewerCharge = null,
    // 11-29 여섯 줄(지목 · 도로 접면 · 교육환경 · 군사 · 승강기 · 다중이용업) — 원문 조문과 땅의 사실(토지대장 지목 · 토지특성 도로접면).
    SiteTexts? Site = null,
    string? SiteCategory = null,
    string? RoadSide = null,
    string? SiteYear = null,
    string? SiteUseSituation = null,
    // 용도변경에서 고른 층(입력 그대로 — "2", "지하1") — 다중이용업 음식점 · 게임제공업의 지하층 기준 · 1층 예외에 쓴다.
    string? UnitFloorLabel = null)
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

    // 체크리스트 묶음(4-A) — 건축주·중개사 화면은 이 순서로 줄을 세운다.
    public const string G입지 = "들어올 수 있나";
    public const string G절차 = "절차";
    public const string G규모 = "규모";
    public const string G설비 = "더 갖춰야 하는 것";
    public const string G건물 = "건물 상태";

    /// <summary>
    /// 체크리스트 줄. 요약 검토서 항목을 다 싣되(11-23 사용자 지시) 높이·건축선은 지구단위계획구역일 때만,
    /// 일조는 전용·일반주거지역일 때만(건축법 제61조① 대상 지역), 용도변경이면 건폐율·용적률은 "해당 없음"으로 보이기만 한다.
    /// </summary>
    public static IReadOnlyList<JudgmentCard> Build(EntryFacts f)
    {
        var district = InDistrictPlan(f.Zones);
        var zone = Zone(f);
        var rows = new List<JudgmentCard>
        {
            UseClass(f) with { Group = G입지, Law = "건축법 시행령 별표 1" },
            zone with { Group = G입지, Law = "국토계획법 시행령 별표 · 도시계획 조례" },
        };
        if (district) rows.Add(District());
        if (f.Work == EntryWork.용도변경)
        {
            // 절차 묶음(11-25 사용자 목록 2·3·4·5): 어떤 용도에서 어떤 용도로 → 허가/신고 → 낼 서류 → 건축사 설계(직접 가능한가)
            rows.Add(ProcedureCards.ChangeFromTo(f));
            var proc = Procedure(f, zone.Status == CardStatus.가능 ? true : zone.Status == CardStatus.불가 ? false : null);
            rows.Add(proc);
            rows.Add(ProcedureCards.Documents(f.Texts, proc.Status));
            rows.Add(ProcedureCards.Designer(f, f.Texts, proc.Status));
            rows.Add(new JudgmentCard("limits", "건폐율 · 용적률", CardStatus.해당없음, "용도만 바꿈 — 면적 변동 없음",
                Group: G규모, Law: "국토계획법 제77조·제78조", NeedsArchitect: false));
        }
        else
        {
            // 신축·증축 절차(목록 5·6): 건축사 설계가 필요한가, 신축이면 기존 건물 해체(허가·신고·감리)
            rows.Add(ProcedureCards.Designer(f, f.Texts, null));
            if (ProcedureCards.Demolition(f, f.Texts) is { } demolish) rows.Add(demolish);
            rows.Add(Limits(f) with { Group = G규모, Law = "도시계획 조례" });
            if (f.Work == EntryWork.증축) rows.Add(Existing(f) with { Group = G규모, Law = "건축물대장" });
            if (district) rows.Add(HeightAndLine());
            if (SunlightZone(f) is { } sz) rows.Add(Sunlight(f, sz));
        }
        rows.Add(Parking(f) with { Group = G설비, Law = "주차장 조례 · 주차장법 시행령 별표 1" });
        rows.Add(Accessible(f));
        rows.Add(FireCards.Row(f));   // 소방시설법 별표 4 — 소방·피난 묶음으로 간다(EngineCards.Merge가 묶음 순서로 세운다)
        rows.Add(SewageCards.Row(f));   // 하수도법 시행령 제24조 · 오수발생량 고시 별표(4-D)
        if (f.Work == EntryWork.용도변경)
            rows.Add(Violation(f) with { Group = G건물, Law = "건축물대장 표제부 · 건축법 제79조" });
        // 묶음 순서(입지 → 절차 → 규모 → 설비 → 소방 → 인증 → 건물)로 세운다 — 엔진 줄을 합칠 때도 같은 순서다.
        return EngineCards.Merge(rows.Select(c => c with { Result = ResultText(c, f) }).ToList(), Array.Empty<JudgmentCard>());
    }

    /// <summary>
    /// 결과 칸 글 — 범례 없이 읽히게 뜻까지 쓴다(11-25 사용자: "분류가 어떤 분류인지 확인이 불가능 — 건축사 확인처럼 전문을 써 줘야").
    /// 숫자가 정해진 줄은 그 숫자를 쓴다(최대 면적·대수).
    /// </summary>
    internal static string ResultText(JudgmentCard c, EntryFacts f)
    {
        if (c.Result.Length > 0) return c.Result;
        if (c.Status == CardStatus.확인필요) return "건축사 확인 필요";
        if (c.Status == CardStatus.준비중) return "준비 중";
        string? Area(double? ratio) => f.SiteArea is double s && ratio is double r ? $"{s * r / 100:#,0.##}㎡" : null;
        return (c.Id, c.Status) switch
        {
            ("use", _) when f.Classification?.Result is { } u => u.ClassName,   // 바뀐 사실은 이 건물 칸("— 면적 기준으로 바뀜")에 있다
            ("zone", CardStatus.가능) => "허용 용도",
            ("zone", CardStatus.불가) => "불허 용도",
            ("zone", CardStatus.조건부) => "조건부 허용",
            ("procedure", CardStatus.허가) => "용도변경 허가",
            ("procedure", CardStatus.신고) => "용도변경 신고",
            ("procedure", CardStatus.기재변경) => "대장 기재변경 신청",
            ("procedure", CardStatus.신청없음) => "신청 필요 없음",
            ("limits", CardStatus.산정) when Area(f.Limits?.CoverageRatio) is { } a && Area(f.Limits?.FloorAreaRatio) is { } b
                => $"건축면적 {a} · 연면적 {b}까지",
            ("existing", CardStatus.산정) => "남은 면적 산정(펼쳐 보기)",
            ("parking", CardStatus.산정) when System.Text.RegularExpressions.Regex.Match(c.Verdict, @"→ (\d+)대") is { Success: true } m
                => $"{m.Groups[1].Value}대 이상 설치",
            ("sunlight", CardStatus.적용) => "정북 방향 이격 적용",
            ("accessible", CardStatus.대상) => "편의시설 설치 대상",
            ("accessible", CardStatus.해당없음) => "설치 대상 아님",
            (_, CardStatus.해당없음) => "해당 없음",
            _ => c.Status,
        };
    }

    /// <summary>
    /// 지구단위계획구역 — 허용용도·건폐율·용적률·높이·건축선·주차를 그 지침이 달리 정할 수 있다. 구역 안이라는 것은 토지이용계획확인원의 사실이고,
    /// 지침 내용(결정도서의 도면·조서)은 법제처 원문이 아니라 건축사가 본다. 확인할 것은 지침 한 가지라 이 줄에만 "건축사 확인"을 붙이고
    /// 용도지역·건폐율·주차 줄에는 "지침이 정하면 지침 기준" 안내만 둔다(11-26 — 같은 확인을 줄마다 세지 않게).
    /// </summary>
    internal static JudgmentCard District() => new("district", "지구단위계획", CardStatus.적용,
        "구역 안 — 허용용도·건폐율·용적률·높이·건축선·주차는 지침이 정하면 지침 기준",
        "토지이용계획확인원에 지구단위계획구역이 있음\n이 표의 조례 기준(용도지역·건폐율·용적률·주차 등)보다 지구단위계획 지침이 앞섬 — 지침 내용(결정도서의 도면·조서)은 건축사가 확인",
        NeedsArchitect: true, Group: G입지, Law: "토지이용계획확인원", Result: "지침 우선 적용");

    internal static JudgmentCard HeightAndLine() => new("heightline", "높이 · 건축선", CardStatus.확인필요,
        "지구단위계획 지침으로 정함", DistrictNote, Group: G규모, Law: "지구단위계획 결정도서");

    /// <summary>
    /// 건축법 제61조제1항(현행 원문, <see cref="EntryFacts.SunlightText"/>)의 "○○지역과 ○○지역 안에서 건축하는 건축물"에 든 용도지역이면 그 이름.
    /// 원문을 못 받았으면 null(줄을 만들지 않는다 — 지역 이름을 코드에 두지 않는다).
    /// </summary>
    internal static string? SunlightZone(EntryFacts f)
    {
        if (f.SunlightText is not { Length: > 0 } t
            || Regex.Match(t, @"^\W*(\S+지역)과\s*(\S+지역)\s*안에서 건축하는 건축물") is not { Success: true } m) return null;
        var words = new[] { m.Groups[1].Value, m.Groups[2].Value };
        return f.Zones.FirstOrDefault(z => words.Any(w => z.Contains(w)));
    }

    /// <summary>
    /// 일조(정북 방향) — 건축법 제61조① 각 호(높이 구간별 띄울 거리의 범위)를 원문 그대로 보인다. 구간 숫자는 원문에서 읽는다(2026.8.11 개정으로
    /// 시행령 제86조①의 거리가 법 제61조① 각 호로 옮겨졌다 — 판이 바뀌면 그대로 따라간다). 건물 각 부분의 높이는 설계 때 정해지므로 구간별 기준을
    /// 결론으로 둔다. 정북 인접 대지가 주거지역이 아닌 경우 등(시행령 제86조② 단서)은 인접 대지 사실이라 안내로 둔다.
    /// </summary>
    internal static JudgmentCard Sunlight(EntryFacts f, string zone)
    {
        var text = (f.SunlightText ?? "").Replace("\r", "");
        var items = text.Split('\n').Select(l => Regex.Match(l.Trim(), @"^\d+\.\s*(?<t>.+)$")).Where(m => m.Success)
            .Select(m => Regex.Replace(m.Groups["t"].Value, @"\s*<[^>]*>\s*$", "").Replace("인접 대지경계선으로부터 ", "")).ToList();
        if (items.Count == 0)
            return new("sunlight", "일조 (정북 방향)", CardStatus.적용, $"{zone} — 일조 등의 확보 대상 (정북 방향 인접 대지경계선 기준)",
                "띄울 거리 구간을 원문(건축법 제61조① 각 호)에서 읽지 못함 — 건축사 확인", "건축법 제61조제1항", text,
                NeedsArchitect: true, Group: G규모, Law: "건축법 제61조");
        var calc = new List<string>
        {
            $"{zone} — 전용·일반주거지역 안 건축물 (건축법 제61조①)",
            "정북방향 인접 대지경계선으로부터 다음 구간별 범위에서 조례로 정하는 거리 이상을 띄움:",
        };
        calc.AddRange(items.Select(i => "· " + i));
        calc.Add("건물 각 부분의 높이는 설계 때 정해짐 — 부분마다 해당 구간의 거리");
        calc.Add("정북방향 인접 대지가 전용·일반주거지역이 아닌 경우 등은 띄우지 않음 (법 제61조① 단서 · 시행령 제86조②)");
        return new("sunlight", "일조 (정북 방향)", CardStatus.적용, "정북 인접 대지경계선에서 " + string.Join(" · ", items),
            string.Join("\n", calc), "건축법 제61조제1항", text, NeedsArchitect: false, Group: G규모, Law: "건축법 제61조");
    }

    // ── 용도변경 절차: 건축법 제19조 · 시행령 제14조 (4-B) ───────────────────
    /// <summary>
    /// 장애인 편의시설(4-C) — 편의증진법 시행령 [별표 1] 대상 여부(면적은 입력값, 같은 건축물의 같은 용도 합계), 증축·용도변경은 제5조제3호와 단서,
    /// 설치할 시설은 [별표 2]의 의무·권장 칸. 대상이면 무엇을 갖춰야 하는지까지가 원문으로 정해지는 것 — 구조·치수는 건축사가 본다.
    /// </summary>
    internal static JudgmentCard Accessible(EntryFacts f)
    {
        const string id = "accessible";
        const string title = "장애인 편의시설";
        const string law = "편의증진법 시행령 제3조·제5조 · 별표 1·2";
        if (f.Accessibility is not { } rules)
            return new(id, title, CardStatus.확인필요, "편의증진법 시행령 원문을 법제처에서 받지 못함", Group: G설비, Law: law);
        if (f.Classification?.Result is not { } use)
            return new(id, title, CardStatus.확인필요, "용도를 별표 1의 목으로 분류해야 정함", Group: G설비, Law: law);

        var work = f.Work switch
        {
            EntryWork.증축 => AccessibilityRules.Work.증축,
            EntryWork.용도변경 => AccessibilityRules.Work.용도변경,
            _ => AccessibilityRules.Work.신축,
        };
        var area = f.Classification.AreaUsed ?? f.Area;
        var r = rules.Decide(use.ClassName, use.Text, f.Use, area, work);
        var status = r.Kind switch
        {
            BfKind.대상 => CardStatus.대상,
            BfKind.대상아님 => CardStatus.해당없음,
            _ => CardStatus.확인필요,
        };
        var calc = new List<string>(r.Lines);
        if (r.Required.Count > 0) calc.Add("의무: " + string.Join(" · ", r.Required.Select(x => x.Name)));
        if (r.Recommended.Count > 0) calc.Add("권장: " + string.Join(" · ", r.Recommended.Select(x => x.Name)));
        if (r.Kind == BfKind.대상) calc.Add("구조·치수 등 세부기준(시행규칙 [별표 1])은 건축사가 도면·현장으로 확인");
        return new(id, title, status, r.Verdict, string.Join("\n", calc), r.Basis, r.Excerpt,
            NeedsArchitect: r.Kind == BfKind.확인필요, Group: G설비, Law: law);
    }

    internal static JudgmentCard Procedure(EntryFacts f, bool? zoneAllowed)
    {
        const string id = "procedure";
        const string title = "허가 / 신고 / 대장 기재변경";
        const string law = "건축법 제19조 · 시행령 제14조";
        if (f.ChangeRules is not { } rules)
            return new(id, title, CardStatus.확인필요, "시설군 원문(건축법 시행령 제14조)을 법제처에서 받지 못함", Group: G절차, Law: law);
        if (f.Classification?.Result is not { } after)
            return new(id, title, CardStatus.확인필요, "바꿀 용도를 별표 1의 목으로 분류해야 정함", Group: G절차, Law: law);
        if (f.Register is { HasBuildings: false })
            return new(id, title, CardStatus.확인필요, "건축물대장에 건물이 없음 — 사용승인 받은 건축물의 용도변경만 해당 (법 제19조②)",
                Group: G절차, Law: law);

        var r = rules.Decide(f.Before ?? Array.Empty<BeforeUse>(), after, f.Use, f.Area, zoneAllowed);
        var status = r.Kind switch
        {
            UseChangeKind.허가 => CardStatus.허가,
            UseChangeKind.신고 => CardStatus.신고,
            UseChangeKind.기재변경 => CardStatus.기재변경,
            UseChangeKind.기재변경없음 => CardStatus.신청없음,
            _ => CardStatus.확인필요,
        };
        return new(id, title, status, r.Verdict, string.Join("\n", r.Lines), r.Basis, r.Excerpt,
            NeedsArchitect: r.Kind == UseChangeKind.확인필요, Group: G절차, Law: law);
    }

    // ── 용도 분류: 건축법 시행령 [별표 1] ─────────────────────────────
    /// <summary>
    /// 어떤 용도인가 — 원문 목과 면적 기준으로 정한 결과(3-B). 면적 기준을 넘어 바뀌었으면 그 사실을 판정 칸에 적는다.
    /// 원문에 낱말이 없거나 후보가 갈리면 정하지 않는다(건축사 확인 필요).
    /// </summary>
    internal static JudgmentCard UseClass(EntryFacts f)
    {
        const string id = "use";
        const string title = "어떤 용도로 분류되나";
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

    private const string DistrictNote = "지구단위계획구역 안 — 지침이 정하면 지침 기준(‘지구단위계획’ 줄)";

    // ── 용도지역: 이 용도가 들어올 수 있나 ───────────────────────────
    internal static JudgmentCard Zone(EntryFacts f)
    {
        const string id = "zone";
        const string title = "용도지역에서 허용되나";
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
        var verdict = j.Verdict;
        // 조건이 괄호 안에서 다른 업종만 말하면("단란주점 및 안마시술소를 제외하고 다중생활시설은 … 한정한다") 이 업종에는 걸리지 않는다.
        if (status == CardStatus.조건부 && OthersOnly(j.Condition, f) is { Count: > 0 } named)
        {
            status = CardStatus.가능;
            verdict = "허용";
            calc += $"\n조건(괄호)은 {string.Join("·", named)}에 대한 것 — {f.Use.Trim()}에는 해당 없음";
        }
        return new(id, title, status, $"{f.ZoneRules.Zone} — {f.ZoneUse}: {verdict}", calc, j.Citation, j.Condition,
            NeedsArchitect: status is not (CardStatus.가능 or CardStatus.불가));
    }

    /// <summary>
    /// 허용 조건 글의 괄호 안 조각마다 주어가 업종 이름("단란주점 및 안마시술소를 제외하고", "다중생활시설은 … 한정한다")이고 그 이름이 모두
    /// 이 업종이 아니면 그 이름들 — 아니면 빈 목록. 괄호 밖에 조건(한정·미만·접한 대지 등)이 있으면 빈 목록.
    /// </summary>
    internal static IReadOnlyList<string> OthersOnly(string? condition, EntryFacts f)
    {
        var cond = condition ?? "";
        var outside = Regex.Replace(cond, @"\([^()]*\)", "");
        if (Regex.IsMatch(outside, "한정|한한다|미만|이하인|접한 대지| 중 ") || !cond.Contains('(')) return Array.Empty<string>();
        var named = new List<string>();
        foreach (Match p in Regex.Matches(cond, @"\((?<p>[^()]*)\)"))
            foreach (var piece in Regex.Split(p.Groups["p"].Value, @"하고\s*|,\s*(?=[가-힣]+(?:은|는|을|를)\s)|이고\s*"))
            {
                if (piece.Trim().Length == 0) continue;
                var m = Regex.Match(piece.Trim(), @"^(?<w>[가-힣]{2,}?)(?:\s*(?:및|ㆍ|·|,)\s*(?<w>[가-힣]{2,}?))*\s?(?:을|를|은|는)(?:\s|$)");
                if (!m.Success) return Array.Empty<string>();
                var words = m.Groups["w"].Captures.Select(c => c.Value).ToList();
                if (words.Any(w => w is "건축물" or "시설" or "용도" or "부분" || Squeeze(f.ParkingUse).Contains(Squeeze(w)))) return Array.Empty<string>();
                named.AddRange(words);
            }
        var use = Squeeze(f.Use);
        return named.Count > 0 && !named.Any(w => use.Contains(Squeeze(w)) || Squeeze(w).Contains(use)) ? named.Distinct().ToList() : Array.Empty<string>();
    }

    // ── 건폐율·용적률 한도 ──────────────────────────────────────────
    internal static JudgmentCard Limits(EntryFacts f)
    {
        const string id = "limits";
        const string title = "건폐율 · 용적률";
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
        // 신축: 넣은 건축면적·연면적을 한도와 견준다(11-25 사용자: "해당 면적으로, 해당 층으로 가능한가").
        var over = new List<string>();
        var within = new List<string>();
        if (f.Work == EntryWork.신축 && f.SiteArea is double site)
        {
            if (cov is double c2 && f.BuildingArea is double ba)
                Compare("건축면적", ba, site * c2 / 100);
            if (far is double r2 && f.Area is double ga)
                Compare("연면적", ga, site * r2 / 100);
            if (over.Count + within.Count > 0)
                calc.Add("용적률 연면적에서 빠지는 면적(지하층 등)이 있으면 그만큼 여유가 생깁니다 — 건축사 확인");
        }
        void Compare(string what, double plan, double max)
        {
            var ok = plan <= max;
            calc.Add($"계획 {what} {plan:#,0.##}㎡ {(ok ? "≤" : ">")} 최대 {max:#,0.##}㎡ → {(ok ? "한도 안" : "한도 초과")}");
            (ok ? within : over).Add(what);
        }

        var district = InDistrictPlan(f.Zones);
        if (district) calc.Add(DistrictNote);
        var both = cov is not null && far is not null;
        var basis = string.Join("\n", new[] { f.Limits?.CoverageBasis, f.Limits?.FloorAreaBasis }
            .Where(b => !string.IsNullOrWhiteSpace(b)).Distinct());
        var status = !both ? CardStatus.확인필요 : over.Count > 0 ? CardStatus.불가 : CardStatus.산정;
        return new(id, title, status,
            string.Join(" · ", verdict) + (f.Limits?.MatchedZone is { Length: > 0 } z ? $" ({z})" : ""),
            string.Join("\n", calc), basis, NeedsArchitect: !both,
            Result: over.Count > 0 ? $"{string.Join("·", over)} 한도 초과" : within.Count > 0 ? "계획 면적 한도 안" : "");
    }

    // ── 증축: 기존 건축물 ───────────────────────────────────────────
    internal static JudgmentCard Existing(EntryFacts f)
    {
        const string id = "existing";
        const string title = "지금 있는 건물";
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
        string result = "";
        var status = calc.Count > 0 ? CardStatus.산정 : CardStatus.확인필요;
        if (f.SiteArea is double s2 && f.Limits?.FloorAreaRatio is double r && farArea is double fa)
        {
            var left = s2 * r / 100 - fa;
            calc.Add($"남는 연면적(용적률 산정용) = {s2 * r / 100:#,0.##}㎡ − 기존 {fa:#,0.##}㎡ = {left:#,0.##}㎡");
            // 증축: 넣은 증축 면적을 남는 연면적과 견준다(11-25 사용자: "해당 면적을 해당 층에 추가 시 가능한가").
            if (f.Area is double add && add > 0)
            {
                var ok = add <= left;
                calc.Add($"증축 {add:#,0.##}㎡ {(ok ? "≤" : ">")} 남는 연면적 {left:#,0.##}㎡ → {(ok ? "한도 안" : "한도 초과")}");
                result = ok ? $"증축 {add:#,0.##}㎡ 한도 안" : "증축 면적 한도 초과";
                if (!ok) status = CardStatus.불가;
            }
        }
        if (f.SiteArea is double s3 && f.Limits?.CoverageRatio is double c3 && area is double a3 && f.BuildingArea is double addBa && addBa > 0)
        {
            var leftBa = s3 * c3 / 100 - a3;
            var ok = addBa <= leftBa;
            calc.Add($"늘어나는 건축면적 {addBa:#,0.##}㎡ {(ok ? "≤" : ">")} 남는 건축면적 {leftBa:#,0.##}㎡ → {(ok ? "한도 안" : "한도 초과")}");
            if (!ok) { status = CardStatus.불가; result = "건축면적 한도 초과"; }
        }
        var district = InDistrictPlan(f.Zones);
        if (district) calc.Add(DistrictNote);
        return new(id, title, status, verdict, string.Join("\n", calc),
            "건축물대장 표제부", NeedsArchitect: calc.Count == 0, Result: result);
    }

    // ── 주차 ─────────────────────────────────────────────────────
    internal static JudgmentCard Parking(EntryFacts f)
    {
        const string id = "parking";
        const string title = "주차";
        if (string.IsNullOrWhiteSpace(f.Use))
            return new(id, title, CardStatus.확인필요, "용도를 넣으면 설치기준을 찾습니다");
        if (f.Parking?.AreaPerSpace is not double per)
            return new(id, title, CardStatus.확인필요, "부설주차장 설치기준을 조례·시행령 별표에서 찾지 못했습니다",
                f.Parking?.Note ?? "");

        var matched = f.Parking.MatchedUse is { Length: > 0 } m ? m : f.ParkingUse;
        var verdict = $"시설면적 {per:#,0.##}㎡당 1대";
        var calc = new List<string> { $"설치기준 줄: {matched}" };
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

        // 설치기준 줄의 용도 이름(예: "제1종 근린생활시설, 제2종 근린생활시설, 숙박시설")에 이 용도가 그대로 있어야 한다.
        // 설치기준 줄의 단서가 다른 업종만 말하면("다만, 고시원은 100㎡당 1대로 …") 이 용도에는 걸리지 않는다.
        var noteOk = f.Parking.Note is null || NoteOther(f.Parking.Note, f);
        var rowOk = RowFits(matched, f.ParkingUse);
        if (f.Parking.Note is not null && noteOk) calc.Add("단서는 다른 업종의 기준 — 이 용도에는 해당 없음");
        if (InDistrictPlan(f.Zones)) calc.Add(DistrictNote);

        // 용도변경 — 주차장법 시행령 제6조④: 변경 후 용도 대수 − 변경 전 용도 대수(④1호 면제 · 별표 1 비고 7).
        if (f.Work == EntryWork.용도변경 && spaces is not null && noteOk && rowOk && f.ParkingChange is { Compare: true } rules)
            return ChangeParking(f, rules, per, matched, calc);

        // 증축 — 별표 1 비고 5: 증축으로 면적이 늘어나는 부분에만 설치기준을 적용한다. 단서의 표 제N호 시설물(주택·오피스텔)은 전체 면적으로 다시 센다 — 정하지 않는다.
        var extension = f.Work == EntryWork.증축 && f.ParkingChange is { PartOnly: true } pr
                        && !(pr.WholeAreaRow is not null && Regex.IsMatch(Squeeze(matched), "주택|오피스텔"));
        if (extension && spaces is not null)
            calc.Add($"증축하는 부분({f.Area:#,0.##}㎡)에만 설치기준 적용 — 기존 부분은 다시 세지 않음 (주차장법 시행령 별표 1 비고 5 \"{ParkingChangeRules.PartQuote}\")");
        var settled = (f.Work == EntryWork.신축 || extension) && spaces is not null && noteOk && rowOk;
        if (!settled && f.Work != EntryWork.신축) calc.Add("기존 용도의 기준과 비교해 더 만들어야 하는지는 건축사 확인 필요");
        return new(id, title, settled ? CardStatus.산정 : CardStatus.확인필요, verdict, string.Join("\n", calc),
            f.Parking.Basis ?? "", NeedsArchitect: !settled,
            Result: settled && f.Work == EntryWork.증축 ? $"증축 부분 {spaces}대 이상 설치" : "");
    }

    /// <summary>설치기준 줄 단서가 다른 업종만 말하는가("다만, 고시원은 100㎡당 1대로 …").</summary>
    private static bool NoteOther(string note, EntryFacts f) =>
        Regex.Match(note, @"다만,?\s*(?<w>[가-힣]{2,10}?)(?:은|는)\s") is { Success: true } pw
        && !Squeeze(f.Use).Contains(Squeeze(pw.Groups["w"].Value))
        && !Squeeze(f.ParkingUse).Contains(Squeeze(pw.Groups["w"].Value));

    /// <summary>설치기준 줄의 용도 이름에 이 용도(호 이름)가 그대로 있는가.</summary>
    private static bool RowFits(string row, string use) =>
        Squeeze(row) == Squeeze(use) || RowNames(row).Contains(Squeeze(use));

    /// <summary>
    /// 용도변경 부설주차장 — 주차장법 시행령 제6조④(변경 후 용도의 주차대수 − 변경 전 용도의 주차대수), ④1호(사용승인 후 N년 · 연면적 N㎡ 미만 → 추가 확보 없음,
    /// 단서 용도로 바꾸면 제외), 별표 1 비고 7(용도변경 부분 산정 대수 1대 미만 → 0). 변경 전 용도는 대장 층별 개요의 그 칸을 별표 1로 읽은 호.
    /// 변경 전 설치기준을 못 찾거나 호가 여럿이면 건축사 확인.
    /// </summary>
    private static JudgmentCard ChangeParking(EntryFacts f, ParkingChangeRules rules, double perAfter, string matched, List<string> calc)
    {
        const string id = "parking";
        const string title = "주차";
        var area = f.Area!.Value;
        var lines = new List<string>(calc);
        JudgmentCard Unsettled(string why)
        {
            lines.Add(why);
            return new(id, title, CardStatus.확인필요, $"시설면적 {perAfter:#,0.##}㎡당 1대 — 변경 전 용도와 비교 필요", string.Join("\n", lines),
                f.Parking!.Basis ?? "");
        }

        // ④1호 — 사용승인 후 N년, 연면적 N㎡ 미만(대장 그 동).
        var dong = UnitBuilding(f);
        bool? exempt = null;
        if (rules.OldYears is int yrs && rules.OldMaxArea is double maxA)
        {
            if (dong is not null && DateTime.TryParse(dong.ApprovalDate, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var appr) && dong.GrossFloorArea is double gfa && gfa > 0)
            {
                var old = appr.AddYears(yrs) <= DateTime.Today;
                var small = gfa < maxA;
                var excluded = rules.ExcludedTarget(f.ParkingUse, new[] { f.Use }.Concat(f.Classification?.Result is { } r ? new[] { r.ClassName } : Array.Empty<string>()));
                exempt = old && small && !excluded;
                lines.Add($"제6조④1호(사용승인 후 {yrs}년 · 연면적 {maxA:#,0.##}㎡ 미만): 사용승인 {appr:yyyy-MM-dd}{(old ? $" — {yrs}년 지남" : $" — {yrs}년 안 됨")} · " +
                          $"연면적 {gfa:#,0.##}㎡ {(small ? "<" : "≥")} {maxA:#,0.##}㎡{(excluded ? " · 바꿀 용도가 단서 용도(면제 제외)" : "")}" +
                          $" → {(exempt == true ? "추가 확보 없이 용도변경" : "면제 아님")}");
            }
            else lines.Add($"제6조④1호(사용승인 후 {yrs}년 · 연면적 {maxA:#,0.##}㎡ 미만) — 대장에서 사용승인일·연면적을 못 읽음");
        }
        if (exempt == true)
            return new(id, title, CardStatus.산정, "추가 확보 없이 용도변경 (시행령 제6조④1호)", string.Join("\n", lines),
                f.Parking!.Basis ?? "", NeedsArchitect: false, Result: "추가 설치 없음");

        // 변경 전 용도 — 대장 칸이 별표 1의 호 하나로 읽혀야 한다.
        var before = f.Before?.SelectMany(b => b.Classes).Select(c => c.Name).Distinct().ToList() ?? new List<string>();
        if (before.Count != 1) return Unsettled("변경 전 용도(대장 칸)를 별표 1의 호 하나로 읽지 못함 — 변경 전 대수는 건축사 확인 필요");
        if (f.ParkingBefore?.AreaPerSpace is not double perBefore)
            return Unsettled($"변경 전 용도({before[0]})의 설치기준을 조례·시행령 별표에서 찾지 못함");
        var beforeRow = f.ParkingBefore.MatchedUse is { Length: > 0 } bm ? bm : before[0];
        if (!RowFits(beforeRow, before[0]) || (f.ParkingBefore.Note is { } bn && !NoteOther(bn, f with { Use = before[0] })))
            return Unsettled($"변경 전 용도({before[0]})의 설치기준 줄·단서를 하나로 정하지 못함: {beforeRow}");

        var a = QuantitativeCalculator.CalculateParking(area, new ParkingRule { AreaPerSpace = perAfter });
        var b = QuantitativeCalculator.CalculateParking(area, new ParkingRule { AreaPerSpace = perBefore });
        var afterSpaces = rules.UnderOneZero && a.RawSpaces < 1 ? 0 : a.TotalSpaces;
        var add = Math.Max(0, afterSpaces - b.TotalSpaces);
        lines.Add($"변경 전 {before[0]} 설치기준 줄: {beforeRow} (시설면적 {perBefore:#,0.##}㎡당 1대)");
        lines.Add($"변경 후 대수: {a.TotalFormula}{(afterSpaces != a.TotalSpaces ? " → 1대 미만이라 0대 (별표 1 비고 7)" : "")}");
        lines.Add($"변경 전 대수: {b.TotalFormula}");
        lines.Add($"추가 확보 = 변경 후 {afterSpaces}대 − 변경 전 {b.TotalSpaces}대 = {afterSpaces - b.TotalSpaces}대 → {(add > 0 ? $"{add}대" : "추가 없음")} (시행령 제6조④ \"{ParkingChangeRules.CompareQuote}\")");
        if (exempt is null && add > 0)
            return Unsettled("사용승인일·연면적을 못 읽어 제6조④1호 면제 여부를 정하지 못함");
        if (rules.Officetel && Squeeze(f.Use).Contains("오피스텔"))
            lines.Add("제6조④3호 — 근린생활시설·지식산업센터를 호실별 전용면적 30㎡ 미만 오피스텔로 바꾸는 경우(신청 기한·가·나목 요건) 추가 확보 면제 — 해당하면 이 줄은 0대");
        return new(id, title, CardStatus.산정, add > 0 ? $"변경 후 {afterSpaces}대 − 변경 전 {b.TotalSpaces}대 → 추가 {add}대" : $"변경 후 {afterSpaces}대 ≤ 변경 전 {b.TotalSpaces}대 → 추가 없음",
            string.Join("\n", lines), f.Parking!.Basis ?? "", NeedsArchitect: false, Result: add > 0 ? $"{add}대 추가 설치" : "추가 설치 없음");
    }

    /// <summary>중개사 입구가 고른 동(없으면 주된 동) — 대장의 표제부 한 동.</summary>
    internal static RegisterBuilding? UnitBuilding(EntryFacts f)
    {
        var reg = f.Register;
        if (reg is null) return null;
        var d = Squeeze(f.UnitDong ?? "").Replace("동", "");
        return (d.Length > 0 ? reg.Buildings.FirstOrDefault(b => !b.IsAnnex && Squeeze(b.DongName).Contains(d)) : null)
               ?? reg.Buildings.FirstOrDefault(b => !b.IsAnnex);
    }

    // ── 위반건축물 ─────────────────────────────────────────────────
    /// <summary>
    /// 공개 조회(건축HUB)에는 위반건축물 표시가 없다(발급본에만 찍힌다) — 중개사가 대장 발급본을 보고 고른 값(<see cref="EntryFacts.Violation"/>)으로 정한다.
    /// 표시는 허가권자가 시정명령을 하면서 대장에 적는 것이다(건축법 제79조④). 시정명령을 이행하지 않은 건축물은 다른 법령의 영업 허가 등을
    /// 하지 않도록 요청할 수 있다(제79조②). 원문은 <see cref="ProcedureTexts.Violation79"/>.
    /// </summary>
    internal static JudgmentCard Violation(EntryFacts f)
    {
        const string id = "violation";
        const string title = "위반건축물";
        var art = f.Texts?.Violation79 ?? "";
        string Sentence(char mark) => Regex.Match(art, $@"{mark}\s*(?<t>[^①-⑳]+)").Groups["t"].Value.Trim() is { Length: > 0 } t
            ? Regex.Replace(t, @"\s*<[^>]*>\s*$", "") : "";
        var record = Sentence('④');    // 시정명령 → 대장에 위반내용 기재
        var sanction = Sentence('②');  // 영업 허가 등을 하지 않도록 요청
        var basis = "건축법 제79조②④";
        switch ((f.Violation ?? "").Trim())
        {
            case "없음":
                return new(id, title, CardStatus.해당없음, "대장 '위반건축물' 표시 없음 (발급본 확인 — 입력)",
                    string.Join("\n", new[] { "건축물대장 발급본 표제부에 '위반건축물' 표시가 없다고 입력함", record.Length > 0 ? $"원문(제79조④): {record}" : "" }.Where(s => s.Length > 0)),
                    basis, NeedsArchitect: false, Result: "위반 표시 없음");
            case "있음":
                return new(id, title, CardStatus.적용, "대장 '위반건축물' 표시 있음 — 시정 전에는 영업 허가·신고 등이 거부될 수 있음",
                    string.Join("\n", new[] { "건축물대장 발급본 표제부에 '위반건축물' 표시가 있다고 입력함", sanction.Length > 0 ? $"원문(제79조②): {sanction}" : "",
                        record.Length > 0 ? $"원문(제79조④): {record}" : "", "위반 내용(무엇을 시정해야 하는지)은 허가권자 시정명령서·대장 기재 사항으로 건축사가 확인" }.Where(s => s.Length > 0)),
                    basis, NeedsArchitect: true, Result: "시정 필요");
            default:
                return new(id, title, CardStatus.확인필요, "건축물대장 발급본 표제부의 '위반건축물' 표시를 보고 입력하세요",
                    "공개 조회 자료(건축HUB)에는 위반건축물 표시가 없습니다 — 정부24 발급본 표제부 위쪽에 찍힙니다" + (record.Length > 0 ? $"\n원문(제79조④): {record}" : ""),
                    basis, NeedsArchitect: false, Result: "대장 표시 입력 필요");
        }
    }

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

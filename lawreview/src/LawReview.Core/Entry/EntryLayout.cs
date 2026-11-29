using LawReview.Core.Review;

namespace LawReview.Core.Entry;

/// <summary>
/// 건축주·중개사 체크리스트의 줄 구성(11-28 사용자 지시) — 결과는 O(원문으로 정해짐) · X(안 됨) · △(건축사 확인 필요) 셋으로만.
///  · 기본사항: (업종) 가능 여부 [용도 분류 + 용도지역 + 지금 → 바꿀 용도 + 지구단위계획] · 교육환경보호구역 · (신축 · 증축) 지목 · 도로 접면 ·
///    허가 · 신고 [펼치면 낼 서류] · (신축) 해체 · 위반건축물
///  · 규모: 건폐율 · 용적률 · 주차 · 군사 관련 구역(높이 협의)
///  · 추가 필요사항: 장애인 편의시설 · 정화조 · 오수 · (신축 · 증축) 승강기 · 다중이용업소 안전시설
///    (11-29 여섯 줄은 <see cref="SiteCards"/>가 원문으로 정한다)
///  · 아래 칸 「건축사 세부 확인 필요 사항」(11-28 둘째 지시 — 위 세 묶음과 따로): 소방 · 피난 / 에너지 · 인증 · 심의.
///    내용(원문 기준·이 건물·결과)은 예전처럼 보인다 — 엔진 규칙 판정(<see cref="EngineCards"/>) 줄. 엔진 줄이 없으면 항목·근거 법규만.
/// 뺀 줄: 건축사 설계(문의로 이어지게 하려는 화면이라 늘 필요), 가로구역 높이·건축선·대지 안의 공지·일조·조경·공개공지.
/// 판정은 <see cref="EntryCards"/>·<see cref="EngineCards"/>가 만든 카드 그대로 쓰고, 이 클래스는 묶고 기호만 정한다(새 판단을 넣지 않는다).
/// </summary>
public static class EntryLayout
{
    public const string G기본 = "기본사항";
    public const string G규모 = "규모";
    public const string G추가 = "추가 필요사항";
    public const string G소방 = "소방 · 피난";
    public const string G인증 = "에너지 · 인증 · 심의";

    /// <summary>아래 칸 이름 — 소방·피난과 에너지·인증·심의를 위 묶음과 떼어 놓는다.</summary>
    public const string SectionDetail = "건축사 세부 확인 필요 사항";

    /// <summary>아래 칸에 드는 묶음.</summary>
    public static readonly string[] ListedGroups = { G소방, G인증 };

    public const string O = "O", X = "X", T = "△";

    /// <summary>카드 상태 → 기호. 불가 = X, 확인 필요·조건부 = △, 건축사가 봐야 하는 카드 = △, 나머지(가능·산정·대상·해당 없음·허가·신고 …) = O.</summary>
    public static string MarkOf(JudgmentCard c) =>
        c.Status == CardStatus.불가 ? X
        : c.Status is CardStatus.확인필요 or CardStatus.조건부 or CardStatus.준비중 || c.NeedsArchitect ? T
        : O;

    /// <param name="cards"><see cref="EntryCards.Build"/>의 카드</param>
    /// <param name="work">신축·증축의 허가·신고(<see cref="WorkTypeRules"/>) — 용도변경이면 null</param>
    /// <param name="checklist">나열 줄의 근거 법규를 읽을 체크리스트(standard.json)</param>
    /// <param name="engine">엔진 규칙 판정 줄(<see cref="EngineCards.FromRow"/>, id "eng-…") — 아래 칸의 내용. 없으면 항목·근거 법규만 나열</param>
    public static IReadOnlyList<JudgmentCard> Arrange(IReadOnlyList<JudgmentCard> cards, EntryFacts f, WorkLine? work,
        IReadOnlyList<ChecklistItem> checklist, IReadOnlyList<JudgmentCard>? engine = null)
    {
        JudgmentCard? By(string id) => cards.FirstOrDefault(c => c.Id == id);
        var site = SiteCards.Build(f);
        JudgmentCard? Site(string id) => site.FirstOrDefault(c => c.Id == id);
        void AddSite(List<JudgmentCard> list, string id) { if (Site(id) is { } c) list.Add(c); }
        var rows = new List<JudgmentCard>();
        var change = f.Work == EntryWork.용도변경;

        // ── 기본사항 ──
        rows.Add(UseRow(f, By("use"), By("zone"), By("change"), By("district")));
        AddSite(rows, SiteCards.IdSchool);
        AddSite(rows, SiteCards.IdJimok);
        AddSite(rows, SiteCards.IdRoad);
        if (change && By("procedure") is { } proc)
        {
            var docs = By("documents");
            var detail = string.Join("\n", new[] { proc.Calc, docs is { Calc.Length: > 0 } ? "낼 서류\n" + docs.Calc : docs?.Verdict ?? "" }
                .Where(x => x.Length > 0));
            rows.Add(proc with
            {
                Title = "허가 · 신고", Group = G기본, Calc = detail, Excerpt = string.Join("\n\n", new[] { proc.Excerpt, docs?.Excerpt ?? "" }.Where(x => x.Length > 0)),
                Mark = proc.Status is CardStatus.허가 or CardStatus.신고 or CardStatus.기재변경 or CardStatus.신청없음 ? O : T,
            });
        }
        else if (!change)
        {
            rows.Add(work is null
                ? new JudgmentCard("procedure", "건축허가 · 신고", CardStatus.확인필요, "건축법 원문을 받지 못함", Group: G기본, Mark: T)
                : new JudgmentCard("procedure", "건축허가 · 신고", work.Result switch
                    {
                        "허가" => CardStatus.허가, "신고" => CardStatus.신고, "조건부" => CardStatus.조건부, _ => CardStatus.확인필요,
                    }, work.Why, Basis: work.Where, Excerpt: work.Quote, Group: G기본, Law: work.Where,
                    NeedsArchitect: work.Result is not ("허가" or "신고"),
                    Result: work.Result is "허가" or "신고" ? $"건축{work.Result}" : "건축사 확인",
                    Mark: work.Result is "허가" or "신고" ? O : T));
            if (By("demolition") is { } dem) rows.Add(dem with { Group = G기본, Mark = MarkOf(dem) });
        }
        // 위반건축물 — 공개 자료에는 표시가 없다(건축HUB). 발급본을 보고 표시가 있으면 위반 내용 전체를 확인해야 한다.
        if (change || f.Work == EntryWork.증축)
            rows.Add(new JudgmentCard("violation", "위반건축물", CardStatus.확인필요,
                "발급받은 건축물대장에 「위반건축물」 표시가 있으면 위반 내용 전체 확인 필요",
                "공개 조회(건축HUB)에는 위반건축물 표시가 없습니다 — 정부24 등에서 발급한 건축물대장(갑) 오른쪽 위를 보세요.\n" +
                "표시가 있으면 위반 부분을 하나하나 현장에서 확인하고 시정해야 합니다.",
                "건축법 제79조", f.Texts?.Violation79 ?? "", Group: G기본, Law: "건축법 제79조",
                Result: "대장 발급본 확인", Mark: T));

        // ── 규모 ──
        if (By("limits") is { } lim)
        {
            var existing = By("existing");
            rows.Add(lim with
            {
                Group = G규모, Calc = string.Join("\n", new[] { lim.Calc, existing is null ? "" : $"기존 건물: {existing.Verdict}\n{existing.Calc}" }.Where(x => x.Length > 0)),
                Mark = change ? O : MarkOf(lim),
            });
        }
        if (By("parking") is { } pk)
        {
            // 쓰는 면적이 비었으면 대수를 셀 수 없다 — 확인하기 뒤에 그 사실로 알린다(11-28 사용자 지시).
            var noArea = f.Area is not > 0;
            rows.Add(noArea
                ? pk with { Group = G규모, Status = CardStatus.확인필요, Verdict = "면적 누락으로 주차대수 산정 불가", Result = "면적 누락", Mark = T }
                : pk with { Group = G규모, Mark = MarkOf(pk) });
        }
        AddSite(rows, SiteCards.IdMilitary);

        // ── 추가 필요사항 ──
        // 면적이 없어 못 정한 줄은 주차와 같은 말로 알린다("면적 누락으로 … 불가"). 면적과 상관없이 정해진 줄은 그대로.
        var missing = f.Area is not > 0;
        if (By("accessible") is { } acc)
            rows.Add(missing && acc.Status == CardStatus.확인필요
                ? acc with { Group = G추가, Verdict = "면적 누락으로 편의시설 설치 대상 판단 불가", Result = "면적 누락", Mark = T }
                : acc with { Group = G추가, Mark = MarkOf(acc) });
        if (By(SewageCards.Id) is { } sep)
            rows.Add(missing && sep.Status == CardStatus.확인필요
                ? sep with { Title = "정화조 · 오수 · 원인자부담금", Group = G추가, Verdict = "면적 누락으로 오수량 · 원인자부담금 산정 불가", Result = "면적 누락", Mark = T }
                : sep with { Title = "정화조 · 오수 · 원인자부담금", Group = G추가, Mark = sep.Status == CardStatus.확인필요 || sep.NeedsArchitect ? T : O });
        AddSite(rows, SiteCards.IdElevator);
        AddSite(rows, SiteCards.IdMultiUse);

        // ── 아래 칸 「건축사 세부 확인 필요 사항」: 소방 · 피난 / 에너지 · 인증 · 심의 — 엔진 판정 내용 그대로(없으면 나열만) ──
        if (By("fire") is { } fire) rows.Add(fire with { Group = G소방, Mark = MarkOf(fire), Section = SectionDetail });
        foreach (var (id, group) in EngineCards.Items)
        {
            var g = group == EngineCards.G소방 ? G소방 : group == EngineCards.G인증 ? G인증 : null;
            if (g is null) continue;
            if (engine?.FirstOrDefault(e => e.Id == "eng-" + id) is { } e)
                rows.Add(e with { Group = g, Mark = MarkOf(e), Section = SectionDetail });
            else if (checklist.FirstOrDefault(i => i.Id == id) is { } item)
                rows.Add(Listed("eng-" + id, item.Title, LawNames(item), g));
        }
        return rows;
    }

    /// <summary>아래 칸에 싣는 엔진 항목(소방·피난, 에너지·인증·심의)만 — 엔진은 이것만 돌린다.</summary>
    public static IReadOnlyList<(string Id, string Group)> DetailItems { get; } =
        EngineCards.Items.Where(x => x.Group is EngineCards.G소방 or EngineCards.G인증).ToList();

    /// <summary>(업종) 가능 여부 — 용도 분류 · 용도지역 · 지금 → 바꿀 용도 · 지구단위계획을 한 줄로.</summary>
    internal static JudgmentCard UseRow(EntryFacts f, JudgmentCard? cls, JudgmentCard? zone, JudgmentCard? change, JudgmentCard? district)
    {
        var name = f.Use.Trim().Length > 0 ? f.Use.Trim() : "용도";
        var label = f.Classification?.Result?.Label is { Length: > 0 } l ? l : cls?.Verdict ?? "";
        var here = change is { Status: not CardStatus.확인필요 } ? change.Verdict : label;
        var decided = cls is { Status: CardStatus.분류 } || f.Classification?.Result is not null;
        string mark, result, why;
        if (zone is null) (mark, result, why) = (T, "건축사 확인", "용도지역 규칙을 찾지 못함");
        else if (zone.Status == CardStatus.불가) (mark, result, why) = (X, "불가", zone.Verdict);
        else if (zone.Status == CardStatus.가능 && decided && district is null && !zone.NeedsArchitect && cls is not { NeedsArchitect: true })
            (mark, result, why) = (O, "가능", zone.Verdict);
        else
            (mark, result, why) = (T, district is not null ? "지구단위계획 지침 확인" : zone.Status == CardStatus.조건부 ? "조건부 — 건축사 확인" : "건축사 확인",
                zone.Verdict);
        var calc = string.Join("\n", new[]
        {
            cls is null ? "" : $"용도 분류: {cls.Verdict}" + (cls.Calc.Length > 0 ? $"\n{cls.Calc}" : ""),
            $"용도지역: {why}" + (zone?.Calc is { Length: > 0 } zc ? $"\n{zc}" : ""),
            change is null ? "" : $"지금 용도 → 바꿀 용도: {change.Verdict}" + (change.Calc.Length > 0 ? $"\n{change.Calc}" : ""),
            district is null ? "" : $"지구단위계획: {district.Verdict}",
        }.Where(x => x.Length > 0));
        return new JudgmentCard("use", $"{name} 가능 여부", mark == O ? CardStatus.가능 : mark == X ? CardStatus.불가 : CardStatus.확인필요,
            here, calc, zone?.Basis ?? "", zone?.Excerpt ?? "", NeedsArchitect: mark == T, Group: G기본,
            Law: "건축법 시행령 별표 1 · 국토계획법 시행령 별표 · 도시계획 조례", Result: result, Mark: mark);
    }

    private static JudgmentCard Listed(string id, string title, string law, string group) =>
        new(id, title, "목록", law, Group: group, Law: law, NeedsArchitect: true, Listed: true, Section: SectionDetail);

    /// <summary>체크리스트 항목의 근거 법령 이름(중복 없이, 조례는 "건축 조례"처럼 지자체 자리를 뗀다).</summary>
    internal static string LawNames(ChecklistItem item) =>
        string.Join(" · ", item.Basis.Select(b => b.LawName.Replace("{시} ", "").Replace("{도} ", "").Replace("{시}", "").Trim())
            .Where(n => n.Length > 0).Distinct());
}

using System.Text.RegularExpressions;
using LawReview.Core.LandUse;
using LawReview.Core.Models;
using LawReview.Core.Review;

namespace LawReview.Core.Entry;

/// <summary>
/// 건축주·중개사 체크리스트에 건축사 검토 엔진(<see cref="ReviewEngine"/>)의 항목을 싣는다(11-25 사용자: "요약 법규에 들어가는 건 다 있어야").
///
/// AI 없이(<c>OfflineJudgmentProvider</c>) 돌린다 — 원문에서 정해지는 것만 결론이 난다:
/// 대상 요건(연면적·층수 하한)에 못 미치면 해당 없음, 정량 항목은 산정, 나머지는 원문 기준을 보여 주고 건축사 확인.
/// 건축사 요약 검토서와 같은 항목·같은 원문 기준이라 두 화면이 어긋나지 않는다.
/// </summary>
public static class EngineCards
{
    public const string G소방 = "소방 · 피난 (건축법)";
    public const string G인증 = "에너지 · 인증 · 심의";

    /// <summary>싣는 항목(체크리스트 id)과 묶음. 건폐율·용적률·주차·장애인 편의시설은 <see cref="EntryCards"/>가 따로 만든다.</summary>
    public static readonly IReadOnlyList<(string Id, string Group)> Items = new[]
    {
        ("sunlight_height", EntryCards.G규모),
        ("street_height_limit", EntryCards.G규모),
        ("building_line", EntryCards.G규모),
        ("setback", EntryCards.G규모),
        ("landscaping", EntryCards.G설비),
        ("open_space", EntryCards.G설비),
        ("firefighter_window", G소방),
        ("direct_stairs", G소방),
        ("escape_stairs", G소방),
        ("fire_compartment", G소방),
        ("fire_resistance", G소방),
        ("finishing_materials", G소방),
        ("smoke_vent", G소방),
        ("emergency_elevator", G소방),
        ("energy_plan", G인증),
        ("renewable_energy", G인증),
        ("zero_energy_cert", G인증),
        ("bems", G인증),
        ("green_building_cert", G인증),
        ("bf_cert", G인증),
        ("deliberation", G인증),
        ("traffic_impact", G인증),
        ("art_installation", G인증),
    };

    /// <summary>묶음 순서 — 체크리스트는 이 순서로 줄을 세운다.</summary>
    public static readonly IReadOnlyList<string> GroupOrder = new[]
        { EntryCards.G입지, EntryCards.G절차, EntryCards.G규모, EntryCards.G설비, G소방, G인증, EntryCards.G건물 };

    /// <summary>입구 입력과 조회 결과로 엔진에 넘길 사업 개요를 만든다. 모르는 값은 비워 둔다(엔진이 거르지 않는다).</summary>
    public static ProjectInput ToProject(EntryFacts f, string address, string province, string city, int? floorsAbove, double? buildingArea)
    {
        var p = new ProjectInput
        {
            Mode = f.Work switch { EntryWork.신축 => ProjectMode.신축, EntryWork.증축 => ProjectMode.증축, _ => ProjectMode.용도변경 },
            SiteAddress = address,
            Province = province,
            City = city,
            UseZones = f.Zones.ToList(),
            SiteArea = f.SiteArea ?? 0,
            PrimaryUse = f.ZoneUse,
            PlannedFloorsAbove = floorsAbove ?? 0,
            PlannedBuildingArea = buildingArea ?? 0,
            ExistingBuildingArea = f.Register?.TotalBuildingArea ?? 0,
            ExistingApprovalDate = f.Register?.Buildings.FirstOrDefault(b => !b.IsAnnex)?.ApprovalDate,
        };
        if (f.Limits is { } l)
        {
            p.Zoning.MaxCoverageRatio = l.CoverageRatio;
            p.Zoning.MaxFloorAreaRatio = l.FloorAreaRatio;
        }
        var existing = f.Work == EntryWork.신축 ? 0 : f.Register?.TotalGrossFloorArea ?? 0;
        var b = new BuildingArea { Name = "동" };
        if (existing > 0)
            b.Floors.Add(new FloorArea { FloorLabel = "기존", Use = f.ZoneUse, ExistingExclusiveArea = existing, ExclusiveArea = existing });
        if (f.Work != EntryWork.용도변경 && f.Area is double a && a > 0)
            b.Floors.Add(new FloorArea { FloorLabel = f.Work == EntryWork.증축 ? "증축" : "전체", Use = f.ZoneUse, ExclusiveArea = a });
        p.Buildings.Add(b);
        return p;
    }

    /// <summary>
    /// 규칙 판정(<see cref="RuleJudge"/>)에 넘기는 이 건물 사실. 신축은 입력(지상 층수·건축면적·연면적), 증축·용도변경은 대장의 그 동
    /// (층수·지하층·높이·주구조·층별 면적)에서 온다. 신축의 지하층·높이는 입력이 없으니 모른다(null).
    /// </summary>
    public static RuleFacts RuleFactsOf(EntryFacts f, int? floorsAbove, double? buildingArea, IEnumerable<string> classNames)
    {
        var cls = f.Classification?.Result;
        var word = (f.Use ?? "").Trim();
        var words = cls is not null && word.Length > 0 && UseCatalog.Squash(word) != UseCatalog.Squash(cls.ClassName)
            ? new[] { Regex.Replace(word, @"^.*\((.+)\)\s*$", "$1") } : Array.Empty<string>();
        var facts = new RuleFacts
        {
            ClassName = cls?.ClassName ?? word, ClassNo = cls?.ClassNo ?? 0, Words = words, ClassNames = classNames.ToList(), UseArea = f.Area ?? 0,
            HasExisting = f.Register?.HasBuildings,
        };
        var reg = f.Register;
        // 동 이름은 대장 표기와 입력이 조금씩 다르다("신관" / "신관동") — 소방시설 줄(FireCards)과 같은 방식으로 찾는다.
        var dong = (f.UnitDong is { Length: > 0 } d
                       ? reg?.Buildings.FirstOrDefault(b => !b.IsAnnex && b.DongName.Replace(" ", "").Contains(d.Replace(" ", "").Replace("동", "")))
                       : null)
                   ?? reg?.Buildings.FirstOrDefault(b => !b.IsAnnex);
        switch (f.Work)
        {
            case EntryWork.신축:
                return facts with { FloorsAbove = floorsAbove, FloorsBelow = f.FloorsBelow, TotalArea = f.Area ?? 0, MaxFloorArea = buildingArea };
            case EntryWork.증축:
                return facts with
                {
                    FloorsAbove = floorsAbove ?? dong?.FloorsAbove,
                    FloorsBelow = f.FloorsBelow ?? dong?.FloorsBelow,
                    TotalArea = (reg?.TotalGrossFloorArea ?? 0) + (f.Area ?? 0),
                    MaxFloorArea = buildingArea,
                    Structure = dong?.Structure ?? "",
                };
            default:
                if (dong is null) return facts;
                return facts with
                {
                    FloorsAbove = dong.FloorsAbove > 0 ? dong.FloorsAbove : null,
                    FloorsBelow = dong.FloorsAbove > 0 ? dong.FloorsBelow : null,
                    Height = dong.Height is > 0 ? dong.Height : null,
                    TotalArea = dong.GrossFloorArea ?? 0,
                    MaxFloorArea = dong.BuildingArea is > 0 ? dong.BuildingArea : null,
                    Floors = dong.Floors.Where(x => !x.Rooftop && x.Number > 0 && x.Area > 0)
                        .GroupBy(x => (x.Number, x.Below)).Select(g => (g.Key.Number, g.Key.Below, g.Sum(x => x.Area))).ToList(),
                    Structure = dong.Structure,
                };
        }
    }

    /// <summary>
    /// 엔진 검토 한 줄 → 체크리스트 한 줄. 결론은 엔진 판정(적용·해당없음·확인필요) 그대로다.
    /// 규칙 판정(<see cref="RuleJudge"/>)의 사유 첫 줄 "결론: …"은 결과 칸에, 둘째 줄(가른 사실)은 이 건물 칸에 싣는다.
    /// "결론: 조건부 · …"는 설계 때 정해지는 사실만 남은 것 — 결과 칸에 원문 요건을 그대로 보이고 조건부로 둔다.
    /// </summary>
    public static JudgmentCard FromRow(ReviewRow row, string group)
    {
        var cites0 = row.Citations.Where(c => c.Title is not "(조회 실패)" and not "(조문 없음)").ToList();
        // 기준 문구를 따로 정하지 않은 항목(소방관 진입창 등)은 근거 조문의 첫 문장을 기준으로 보인다 — 원문 그대로 자른 것.
        var criterion = Clean(row.CriterionText) is { Length: > 0 } cr ? cr : LeadSentence(cites0, row.Item.Title);
        var design = Clean(row.CalculationText);
        var reason = Clean(row.Reason);
        var offline = reason.Contains("AI 판정 미실행");
        var (conclusion, rest) = SplitConclusion(reason);
        design = string.Join("\n", design.Split('\n').Where(l => !l.StartsWith(RuleJudge.ConclusionMark)));
        var conditional = conclusion?.StartsWith(RuleJudge.ConditionalMark) == true;
        var status = row.Applicability switch
        {
            Applicability.적용 => CardStatus.적용,
            Applicability.해당없음 => CardStatus.해당없음,
            _ when conditional => CardStatus.조건부,
            _ => CardStatus.확인필요,
        };

        // 이 건물 칸 — 한 줄: 규칙 판정이면 가른 사실, 해당 없음이면 가른 사실, 아니면 이 사업의 값(사실) 또는 원문 기준.
        // 조건부는 남은 원문 요건이 이 건물 칸에 온다(결과 칸은 "조건부 대상"으로 짧게 — 칸을 넘지 않게).
        var condition = conditional ? conclusion![RuleJudge.ConditionalMark.Length..] : null;
        var verdict = condition is not null ? condition
            : conclusion is not null && FirstLine(rest) is { Length: > 0 } fact ? fact
            : status == CardStatus.해당없음
                ? FirstLine(reason.Length > 0 ? reason : design)
                : FirstLine(design.Length > 0 && !design.Contains("AI 판정 미실행") ? design : criterion.Length > 0 ? "기준: " + criterion : "원문 기준을 펼쳐 보세요");
        var calc = new List<string>();
        if (criterion.Length > 0) calc.Add("법적 기준: " + criterion);
        if (design.Length > 0 && !design.Contains("AI 판정 미실행")) calc.Add("이 건물: " + design);
        if (conclusion is not null) { if (rest.Length > 0 && rest != design) calc.Add(rest); }
        else if (reason.Length > 0 && !offline && reason != design) calc.Add(reason);
        if (status == CardStatus.확인필요)
            calc.Add("원문의 나머지 요건(용도·구조·위치 등)은 도면과 함께 건축사가 확인합니다");
        if (status == CardStatus.조건부)
        {
            calc.Insert(0, "조건: " + condition);
            calc.Add("조건부 — 원문 요건 중 설계 때 정해지는 것(높이·지하층·용도별 면적 등)만 남았습니다");
        }

        var cites = row.Citations.Where(c => c.Title is not "(조회 실패)" and not "(조문 없음)").ToList();
        var basis = string.Join(" · ", cites.Select(Ref).Distinct());
        var excerpt = string.Join("\n\n", cites.Take(2).Select(c => $"{Ref(c)}{(c.Title.Length > 0 ? $"({c.Title})" : "")}\n{Trim(c.DisplayBody, 700)}"));
        var law = string.Join(" · ", cites.Select(c => ShortLaw(c.LawName)).Distinct().Take(3));
        var result = conclusion is not null
            ? (conditional ? "조건부 대상" : conclusion)
            : status switch { CardStatus.적용 => "적용 대상", CardStatus.해당없음 => "해당 없음", _ => "건축사 확인 필요" };
        return new JudgmentCard("eng-" + row.Item.Id, row.Item.Title, status, Trim(verdict, 64), string.Join("\n", calc), basis, excerpt,
            NeedsArchitect: status == CardStatus.확인필요, Group: group, Law: law.Length > 0 ? law : row.Item.Section, Result: result);
    }

    /// <summary>규칙 판정 사유 "결론: X\n사실…\n근거 원문: 「…」" → (X, 사실…). 규칙 판정이 아니면 (null, 사유).</summary>
    internal static (string? Conclusion, string Facts) SplitConclusion(string reason)
    {
        var (head, _) = ReviewEngine.SplitReason(reason);
        if (!head.StartsWith(RuleJudge.ConclusionMark)) return (null, reason);
        var lines = head.Split('\n');
        return (lines[0][RuleJudge.ConclusionMark.Length..].Trim(), string.Join("\n", lines.Skip(1)).Trim());
    }

    /// <summary>
    /// 입구 카드와 엔진 카드를 묶음 순서로 합친다. 같은 내용을 두 번 싣지 않는다 —
    /// 일조는 입구 카드(제61조① 대상 지역 판정)에 엔진의 조례 거리를 얹고, 높이·건축선 안내 줄은 엔진의 두 줄로 바꾼다.
    /// </summary>
    public static IReadOnlyList<JudgmentCard> Merge(IReadOnlyList<JudgmentCard> cards, IReadOnlyList<JudgmentCard> engine)
    {
        var list = cards.ToList();
        var eng = engine.ToList();
        if (eng.FirstOrDefault(e => e.Id == "eng-sunlight_height") is { } es && list.FindIndex(c => c.Id == "sunlight") is var si and >= 0)
        {
            var crit = es.Calc.Split('\n').FirstOrDefault(l => l.StartsWith("법적 기준:")) ?? "";
            list[si] = list[si] with
            {
                Calc = string.Join("\n", new[] { list[si].Calc, crit.Length > 0 ? "조례 " + crit : "" }.Where(x => x.Length > 0)),
                Basis = string.Join(" · ", new[] { list[si].Basis, es.Basis }.Where(x => x.Length > 0)),
            };
            eng.Remove(es);
        }
        if (eng.Any(e => e.Id is "eng-street_height_limit" or "eng-building_line")) list.RemoveAll(c => c.Id == "heightline");
        list.AddRange(eng);
        return list.Select((c, i) => (c, i))
            .OrderBy(x => GroupOrder.ToList().IndexOf(x.c.Group) is var g and >= 0 ? g : GroupOrder.Count)
            .ThenBy(x => x.i).Select(x => x.c).ToList();
    }

    /// <summary>
    /// 근거 조문의 첫 문장(법 조문 → 시행령 순, 조례 빼고) — "건축물의 11층 이하의 층에는 소방관이 진입할 수 있는 창을 설치하고".
    /// 조문 머리("제49조(…)")·항 번호를 떼고, 단서("다만") 앞까지, 너무 길면 자른다. 원문 글자만 옮긴다.
    /// </summary>
    internal static string LeadSentence(IReadOnlyList<CitedArticle> cites, string? title = null)
    {
        var lines = cites.Where(c => !c.LawName.Contains("조례"))
            .SelectMany(c => c.Body.Replace("\r", "").Split('\n'))
            .Select(raw =>
            {
                var s = Regex.Replace(raw.Trim(), @"^제\d+조(의\d+)?\([^)]*\)\s*", "");
                s = Regex.Replace(s, @"^[①-⑳]\s*|^\d+\.\s*|^[가-하]\.\s*", "");
                return Regex.Replace(s, @"<[^>]*>", "").Trim();
            })
            .Where(s => s.Length >= 15 && !s.StartsWith("삭제")).ToList();
        // 항목 이름의 핵심 낱말(소방관 진입창 → "소방관", 직통계단의 설치 → "직통계단")이 든 줄 — 숫자 기준이 있는 줄을 먼저.
        var key = KeyWord(title);
        var pick = key.Length == 0 ? null
            : lines.FirstOrDefault(s => s.Contains(key) && Regex.IsMatch(s, @"\d")) ?? lines.FirstOrDefault(s => s.Contains(key));
        var line = pick ?? lines.FirstOrDefault() ?? "";
        // 인용 머리("법 제49조제3항에 따라 ", "제1항에도 불구하고 ")는 떼고 내용부터 — 한 줄 칸에 내용이 들어가게.
        line = Regex.Replace(line, @"^(법|영)?\s*제\d+조(의\d+)?(제\d+항)?(제\d+호)?\s*(본문|단서)?에\s*(따라|따른)\s*|^제\d+항에도\s*불구하고\s*", "");
        var cut = line.IndexOf(" 다만", StringComparison.Ordinal);
        if (cut > 15) line = line[..cut];
        return Trim(line.TrimEnd('.', ' '), 110);
    }

    /// <summary>"직통계단의 설치" → "직통계단", "방화구획 등의 설치" → "방화구획", "건축물의 내화구조" → "내화구조", "소방관 진입창" → "소방관".</summary>
    internal static string KeyWord(string? title)
    {
        var t = Regex.Replace(title ?? "", @"^건축물의\s*|\s*등?의\s*(설치|확보)$|\s*대상\s*여부$|\s*\(.*\)$", "").Trim();
        return t.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(w => w.Length >= 3) ?? t;
    }

    private static string Ref(CitedArticle c) =>
        c.ArticleNo is { Length: > 0 } a && a != "-"
            ? $"{ShortLaw(c.LawName)} {(a.Contains('의') ? $"제{a.Split('의')[0]}조의{a.Split('의')[1]}" : $"제{a}조")}"
            : ShortLaw(c.LawName);

    private static string ShortLaw(string name) => name
        .Replace("국토의 계획 및 이용에 관한 법률", "국토계획법")
        .Replace("장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률", "편의증진법")
        .Replace("녹색건축물 조성 지원법", "녹색건축법")
        .Replace("건축물의 피난ㆍ방화구조 등의 기준에 관한 규칙", "피난·방화규칙")
        .Replace("신에너지 및 재생에너지 개발ㆍ이용ㆍ보급 촉진법", "신재생에너지법");

    private static string Clean(string? s) => Regex.Replace((s ?? "").Replace("\r", ""), @"\n{2,}", "\n").Trim();
    private static string FirstLine(string s) => s.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
    private static string Trim(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}

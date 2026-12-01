using System.Text.RegularExpressions;
using LawReview.Core.Ai;
using LawReview.Core.Entry;
using LawReview.Core.Models;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 건축주·중개사 체크리스트의 원문 규칙 판정(11-26) — 건축법·시행령·피난방화규칙 현행 원문(2026-11-12 시행판)을 픽스처로 둔다.
/// 결론마다 붙인 근거 문구가 실제 원문에 있는지(엔진의 원문 대조를 통과하는지)도 함께 본다.
/// </summary>
public class RuleJudgeTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", name)));

    /// <summary>"## 법령 이름" 아래 "### 제N조(제목)" 단락들 → 인용 조문.</summary>
    private static IEnumerable<CitedArticle> Articles(string file)
    {
        var text = Fixture(file).Replace("\r", "");
        var law = Regex.Match(text, @"^## (.+?) \(시행").Groups[1].Value;
        foreach (var part in text.Split("\n### ").Skip(1))
        {
            var m = Regex.Match(part, @"^제(?<no>\d+(?:의\d+)?)조\((?<t>[^)]*)\)");
            yield return new CitedArticle(law, m.Groups["no"].Value, m.Groups["t"].Value, part[(part.IndexOf('\n') + 1)..].Trim(), "20261112");
        }
    }

    private static readonly Lazy<List<CitedArticle>> All = new(() =>
        Articles("rule_act_articles.txt").Concat(Articles("rule_decree_articles.txt")).Concat(Articles("rule_fire_rule_articles.txt"))
            .Append(new CitedArticle("서울특별시 건축 조례", "26", "공개 공지 등의 확보", Fixture("seoul_ordinance_art26.txt"), "20260105"))
            .ToList());

    private static readonly string[] ClassNames =
    {
        "단독주택", "공동주택", "제1종 근린생활시설", "제2종 근린생활시설", "문화 및 집회시설", "종교시설", "판매시설", "운수시설", "의료시설",
        "교육연구시설", "노유자시설", "수련시설", "운동시설", "업무시설", "숙박시설", "위락시설", "공장", "창고시설",
    };

    /// <summary>준주거지역 대지 87.9㎡에 휴게음식점 지상 5층 300㎡(건축면적 50㎡) 신축 — 11-26 동교동 예.</summary>
    private static (RuleFacts F, ProjectInput P) Cafe(int floors = 5, double area = 300, double building = 50, params string[] zones)
    {
        var f = new RuleFacts
        {
            ClassName = "제2종 근린생활시설", Words = new[] { "휴게음식점" }, ClassNames = ClassNames,
            FloorsAbove = floors, TotalArea = area, MaxFloorArea = building,
        };
        var p = new ProjectInput
        {
            Mode = ProjectMode.신축, SiteArea = 87.9, PrimaryUse = "제2종 근린생활시설(휴게음식점)",
            UseZones = (zones.Length > 0 ? zones : new[] { "준주거지역", "지구단위계획구역" }).ToList(),
        };
        return (f, p);
    }

    private static Judgment Judge(string id, RuleFacts f, ProjectInput p)
    {
        var item = new ChecklistItem { Id = id, Title = id };
        var j = new RuleJudge(f).JudgeAsync(item, All.Value, p).Result;
        // 적용·해당없음이면 근거 문구가 원문에 있어야 한다 — 없으면 엔진이 판정을 버린다.
        if (j.Applicability != Applicability.확인필요)
            Assert.Equal(j.Applicability, ReviewEngine.CheckEvidence(j, All.Value).Applicability);
        return j;
    }

    private static string Conclusion(Judgment j) => j.Reason.Split('\n')[0];

    [Fact]
    public void 준주거지역_작은_근린생활시설은_원문_숫자로_해당_없음이_난다()
    {
        var (f, p) = Cafe();
        Assert.Equal(Applicability.해당없음, Judge("sunlight_height", f, p).Applicability);        // 전용·일반주거지역 아님
        Assert.Equal(Applicability.해당없음, Judge("landscaping", f, p).Applicability);            // 대지 87.9㎡ < 200㎡
        Assert.Equal(Applicability.해당없음, Judge("open_space", f, p).Applicability);             // 연면적 300㎡ < 5천㎡(시행령·조례)
        Assert.Equal(Applicability.해당없음, Judge("fire_compartment", f, p).Applicability);       // 연면적 ≤ 1천㎡
        Assert.Equal(Applicability.해당없음, Judge("smoke_vent", f, p).Applicability);             // 5층 < 6층
        Assert.Equal(Applicability.해당없음, Judge("street_height_limit", f, p).Applicability);    // 가로구역 지정 없음
        // 5층 이상 층 바닥면적 합계 ≤ 건축면적 50㎡ ≤ 200㎡ — 제35조① 단서
        Assert.Equal(Applicability.해당없음, Judge("escape_stairs", f, p).Applicability);
    }

    [Fact]
    public void 층수로_정해지는_항목은_적용과_설치_층을_낸다()
    {
        var (f, p) = Cafe();
        var window = Judge("firefighter_window", f, p);
        Assert.Equal(Applicability.적용, window.Applicability);
        Assert.Equal("결론: 2~5층 각 1개소 이상", Conclusion(window));
        Assert.Equal(Applicability.적용, Judge("fire_resistance", f, p).Applicability);            // 3층 이상 — 제56조①5호
        var finish = Judge("finishing_materials", f, p);
        Assert.Equal(Applicability.적용, finish.Applicability);                                     // 외벽 — 제61조②3호
        Assert.Contains("다중이용업", finish.Reason);                                               // 내부 마감은 조건부로 남긴다
        Assert.Equal(Applicability.적용, Judge("building_line", f, p).Applicability);
    }

    [Fact]
    public void 설계_때_정해지는_사실만_남으면_조건부로_원문_요건을_보인다()
    {
        var (f, p) = Cafe();
        var elev = Judge("emergency_elevator", f, p);
        Assert.Equal(Applicability.확인필요, elev.Applicability);
        Assert.StartsWith("결론: " + RuleJudge.ConditionalMark + "높이 31m를 넘으면", elev.Reason);
        var stairs = Judge("direct_stairs", f, p);                                                  // 지하층을 모른다
        Assert.StartsWith("결론: " + RuleJudge.ConditionalMark + "1개소 이상", stairs.Reason);
        Assert.Contains("지하층 거실 200㎡ 이상이면 2개소", stairs.Reason);
    }

    [Fact]
    public void 일반주거지역이면_일조_적용_6층_업무시설이면_배연설비_적용()
    {
        var (f, p) = Cafe(zones: new[] { "제2종일반주거지역" });
        Assert.Equal(Applicability.적용, Judge("sunlight_height", f, p).Applicability);

        var office = f with { ClassName = "업무시설", Words = new[] { "사무소" }, FloorsAbove = 6, TotalArea = 3600, MaxFloorArea = 600 };
        Assert.Equal(Applicability.적용, Judge("smoke_vent", office, p).Applicability);           // 6층 이상 + 제51조②1호카목
        Assert.Equal(Applicability.적용, Judge("escape_stairs", office, p).Applicability);        // 5·6층 합계 > 200㎡
        Assert.Equal(Applicability.적용, Judge("fire_compartment", office, p).Applicability);     // 연면적 > 1천㎡
    }

    [Fact]
    public void 세부_용도가_붙은_목록은_업종_낱말로_가린다()
    {
        var judge = new RuleJudge(new RuleFacts { ClassName = "제2종 근린생활시설", Words = new[] { "휴게음식점" }, ClassNames = ClassNames });
        Assert.False(judge.Listed("제2종 근린생활시설 중 공연장ㆍ종교집회장, 문화 및 집회시설(전시장 및 동ㆍ식물원은 제외한다), 종교시설"));
        var gym = new RuleJudge(new RuleFacts { ClassName = "제2종 근린생활시설", Words = new[] { "공연장" }, ClassNames = ClassNames });
        Assert.True(gym.Listed("제2종 근린생활시설 중 공연장ㆍ종교집회장, 문화 및 집회시설(전시장 및 동ㆍ식물원은 제외한다), 종교시설"));
        var show = new RuleJudge(new RuleFacts { ClassName = "문화 및 집회시설", Words = new[] { "전시장" }, ClassNames = ClassNames });
        Assert.False(show.Listed("문화 및 집회시설(전시장 및 동ㆍ식물원은 제외한다), 종교시설"));      // 괄호 제외에 든 업종
    }

    [Fact]
    public void 체크리스트_줄은_결론을_결과_칸에_조건부를_조건부로_싣는다()
    {
        var row = new ReviewRow { Item = new ChecklistItem { Id = "emergency_elevator", Title = "비상용승강기의 설치" } };
        row.Applicability = Applicability.확인필요;
        row.Reason = "결론: " + RuleJudge.ConditionalMark + "높이 31m를 넘으면 비상용승강기\n지상 5층 · 높이 모름\n근거 원문: 「높이 31미터를 초과하는 건축물」";
        var card = EngineCards.FromRow(row, EngineCards.G소방);
        Assert.Equal(CardStatus.조건부, card.Status);
        Assert.Equal("조건부 대상", card.Result);
        Assert.Equal("높이 31m를 넘으면 비상용승강기", card.Verdict);
        Assert.Contains("지상 5층 · 높이 모름", card.Calc);
        Assert.False(card.NeedsArchitect);
    }
}

using System.Text.RegularExpressions;
using LawReview.Core.Ai;
using LawReview.Core.LawApi;
using LawReview.Core.Models;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 건축위원회 심의 대상(조례 심의사항 원문 — 서울 제7조·안양 제5조·대전 제9조)과 대지 안의 공지 "그 밖의 건축물" 칸 고르기(안양 [별표 3]) — 11-26.
/// 픽스처는 법제처 현행 원문(2026-11-26 받음).
/// </summary>
public class DeliberationRuleTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", name)));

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

    private static readonly string[] ClassNames =
    {
        "단독주택", "공동주택", "제1종 근린생활시설", "제2종 근린생활시설", "문화 및 집회시설", "종교시설", "판매시설", "운수시설", "의료시설",
        "교육연구시설", "노유자시설", "수련시설", "운동시설", "업무시설", "숙박시설", "위락시설", "공장", "창고시설", "장례시설",
    };

    private static RuleFacts Cafe(int floors = 5, double area = 300, int? below = 0, bool existing = false) => new()
    {
        ClassName = "제2종 근린생활시설", Words = new[] { "휴게음식점" }, ClassNames = ClassNames,
        FloorsAbove = floors, FloorsBelow = below, TotalArea = area, UseArea = area, MaxFloorArea = area / floors, HasExisting = existing,
    };

    private static ProjectInput Project(ProjectMode mode = ProjectMode.신축, params string[] zones) => new()
    {
        Mode = mode, PrimaryUse = "제2종 근린생활시설(휴게음식점)",
        UseZones = (zones.Length > 0 ? zones : new[] { "준주거지역", "지구단위계획구역" }).ToList(),
    };

    private static List<CitedArticle> Laws() =>
        Articles("rule_act_articles.txt").Concat(Articles("rule_decree_articles.txt")).ToList();

    private static Judgment Deliberate(string ordinanceName, string no, string file, RuleFacts f, ProjectInput p)
    {
        var cites = Laws().Append(new CitedArticle(ordinanceName, no, "", Fixture(file), "20260105")).ToList();
        var j = new RuleJudge(f).JudgeAsync(new ChecklistItem { Id = "deliberation", Title = "건축위원회 심의 대상 여부" }, cites, p).Result;
        // 적용·해당없음이면 근거 문구가 원문에 있어야 한다(엔진이 대조한다).
        if (j.Applicability != Applicability.확인필요)
            Assert.Equal(j.Applicability, ReviewEngine.CheckEvidence(j, cites).Applicability);
        else Assert.StartsWith("결론: ", j.Reason);    // 규칙이 결론을 냈다(건축사 확인으로 떨어지지 않았다)
        return j;
    }

    private static string Conclusion(Judgment j) => j.Reason.Split('\n')[0];

    [Fact]
    public void 서울_작은_근린생활시설_신축은_굴토와_특수구조만_조건으로_남는다()
    {
        var j = Deliberate("서울특별시 건축 조례", "7", "seoul_ordinance_art7.txt", Cafe(), Project());
        Assert.Equal("결론: 조건부 · 굴착·옹벽 공사 · 특수구조 건축물에 해당하면 건축위원회 심의", Conclusion(j));
        Assert.Contains("조건 — 굴착·옹벽 공사 (구 위원회): 깊이 10미터 이상 또는 지하 2층 이상 굴착공사", j.Reason);
        Assert.Contains("기둥 간격 20m 이상", j.Reason);                                   // 시행령 제2조제18호나목 원문 숫자
        Assert.Contains("다중이용 건축물(시행령 제2조제17호) 아님", j.Reason);
        Assert.Contains("시가지경관지구·특화경관지구 아님", j.Reason);
        Assert.Contains("연면적 300㎡ < 3,000㎡", j.Reason);                              // 구 위원회 다목 — 분양 건축물 기준
        Assert.Contains("대지에 기존 건축물 없음", j.Reason);                                 // 해체 심의 아님
        Assert.Contains("신청·지정이 있을 때만 심의: ", j.Reason);
        Assert.DoesNotContain("기존 건축물 해체", Conclusion(j));
    }

    [Fact]
    public void 서울_지하_2층을_파면_구_위원회_굴토_심의_대상이다()
    {
        var j = Deliberate("서울특별시 건축 조례", "7", "seoul_ordinance_art7.txt", Cafe(below: 2), Project());
        Assert.Equal(Applicability.적용, j.Applicability);
        Assert.Equal("결론: 구 위원회 심의 대상", Conclusion(j));
        Assert.Contains("지하 2층", j.Reason);
    }

    [Fact]
    public void 서울_기존_건물이_있고_경관지구면_조건이_더해진다()
    {
        var j = Deliberate("서울특별시 건축 조례", "7", "seoul_ordinance_art7.txt", Cafe(existing: true),
            Project(ProjectMode.신축, "일반상업지역", "시가지경관지구"));
        Assert.Contains("기존 건축물 해체", Conclusion(j));
        Assert.Contains("시가지경관지구 단서", Conclusion(j));
        Assert.Contains("이면도로에 접하고 허가권자가 미관에 영향이 없다고 판단하면 제외", j.Reason);
    }

    [Fact]
    public void 안양_조례는_연면적_5천제곱미터_이상이면_심의_대상이다()
    {
        var small = Deliberate("안양시 건축 조례", "5", "anyang_ordinance_art5.txt", Cafe(4, 1200), Project(ProjectMode.신축, "제3종일반주거지역"));
        Assert.Equal("결론: 조건부 · 굴착·옹벽 공사 · 특수구조 건축물에 해당하면 건축위원회 심의", Conclusion(small));
        Assert.Contains("연면적 1,200㎡ < 5,000㎡", small.Reason);
        Assert.Contains("지상 4층 < 10층", small.Reason);
        Assert.Contains("공동주택·오피스텔 아님", small.Reason);                           // 제1호 50세대(호)
        Assert.Contains("생활숙박시설 아님", small.Reason);                                // 제4호
        Assert.Contains("지식산업센터 아님", small.Reason);                                // 제5호(법률 이름 속 "공장"은 용도가 아니다)

        var big = Deliberate("안양시 건축 조례", "5", "anyang_ordinance_art5.txt", Cafe(6, 6000), Project(ProjectMode.신축, "제3종일반주거지역"));
        Assert.Equal(Applicability.적용, big.Applicability);
        Assert.Contains("연면적 6,000㎡ ≥ 5,000㎡", big.Reason);
    }

    [Fact]
    public void 대전_조례는_특수구조와_분양_목적이_조건으로_남는다()
    {
        var j = Deliberate("대전광역시 건축 조례", "9", "daejeon_ordinance_art9.txt", Cafe(), Project(ProjectMode.신축, "제2종일반주거지역"));
        Assert.Equal("결론: 조건부 · 특수구조 건축물 · 분양 목적에 해당하면 구위원회 심의", Conclusion(j));
        Assert.Contains("민간 건축주", j.Reason);                                         // 제1항제6호 국가·시·LH 시행
        Assert.Contains("지상 5층 < 21층", j.Reason);
    }

    [Fact]
    public void 용도변경은_법_제19조_준용_조문에_건축위원회가_없어_해당_없음이다()
    {
        var j = Deliberate("서울특별시 건축 조례", "7", "seoul_ordinance_art7.txt", Cafe(), Project(ProjectMode.용도변경, "일반상업지역"));
        Assert.Equal(Applicability.해당없음, j.Applicability);
        Assert.Contains("제4조(건축위원회) 없음", j.Reason);
        Assert.Contains("적용 완화 신청(법 제5조)", j.Reason);
    }

    [Fact]
    public void 정의_조문은_고른_호만_인용한다()
    {
        var body = "제2조(정의) 이 영에서 사용하는 용어의 뜻은 다음과 같다.\n1. \"신축\"이란 …\n17. \"다중이용 건축물\"이란 …\n가. 다음의 …\n      1) 문화 및 집회시설\n나. 16층 이상인 건축물\n17의2. \"준다중이용 건축물\"이란 …\n18. \"특수구조 건축물\"이란 …";
        var kept = ArticleText.KeepItems(body, new[] { "17", "18" });
        Assert.Contains("17. \"다중이용", kept);
        Assert.Contains("나. 16층 이상인 건축물", kept);
        Assert.Contains("18. \"특수구조", kept);
        Assert.DoesNotContain("신축", kept);
        Assert.DoesNotContain("준다중이용", kept);
        Assert.StartsWith("제2조(정의)", kept);
    }

    // ── 대지 안의 공지 — 안양 [별표 3] "그 밖의 건축물" 칸 ─────────────────────

    private static CitedArticle AnyangSetback(string use)
    {
        var lines = HwpTextExtractor.ExtractLines(File.ReadAllBytes(ChecklistTests.FindRepoFile(
            Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", "anyang_setback_annex.hwp"))));
        var std = new SetbackStandard { Rules = SetbackStandardResolver.ParseOrdinanceAnnex(lines), SourceName = "안양시 건축 조례", AnnexLabel = "별표 3" };
        var body = string.Join("\n", std.MatchedFor(use).Select(r => r.CitationLine));
        return new CitedArticle("안양시 건축 조례", "-", "[별표 3] 대지 안의 공지 기준", body, "20230717");
    }

    private static Judgment Setback(RuleFacts f, string use, params string[] zones)
    {
        var cites = Laws().Append(AnyangSetback(use)).ToList();
        var p = Project(ProjectMode.신축, zones.Length > 0 ? zones : new[] { "제3종일반주거지역" });
        var j = new RuleJudge(f).JudgeAsync(new ChecklistItem { Id = "setback", Title = "대지 안의 공지" }, cites, p).Result;
        if (j.Applicability != Applicability.확인필요)
            Assert.Equal(j.Applicability, ReviewEngine.CheckEvidence(j, cites).Applicability);
        return j;
    }

    [Fact]
    public void 띄어쓰기가_두_칸인_그_밖의_건축물_행도_포괄_행이다() =>
        Assert.True(SetbackRule.CatchAllTarget("그  밖의 건축물"));

    [Fact]
    public void 안양_그_밖의_건축물은_연면적_구간으로_띄울_거리를_고른다()
    {
        var small = Setback(Cafe(4, 1200), "제2종 근린생활시설");
        Assert.Equal(Applicability.적용, small.Applicability);
        Assert.Equal("결론: 건축선 1m·인접 0.5m 이상", Conclusion(small));
        Assert.Contains("인접 대지경계선: 안양시 건축 조례 [별표 3] 바. 그 밖의 건축물 — 바닥면적 합계(연면적) 1,200㎡ < 2,000㎡ · 모든 지역 → 0.5미터 이상", small.Reason);
        Assert.Contains("바닥면적 합계(연면적) 1,200㎡ < 2,000㎡", small.Reason);
        Assert.Contains("다중이용 건축물(시행령 제2조제17호) 아님", small.Reason);

        var mid = Setback(Cafe(5, 2500), "제2종 근린생활시설");
        Assert.Equal("결론: 건축선 1.5m·인접 1m 이상", Conclusion(mid));
    }

    [Fact]
    public void 용도_행이_걸리거나_다중이용_건축물이_될_수_있으면_정하지_않는다()
    {
        // 판매시설 — "해당 용도로 사용되는 바닥면적의 합계가 1,000제곱미터 이상인 판매시설" 행(단서)이 걸린다.
        var shop = Cafe(3, 800) with { ClassName = "판매시설", Words = Array.Empty<string>() };
        Assert.Equal(Applicability.확인필요, Setback(shop, "판매시설").Applicability);
        // 16층 — 다중이용 건축물(시행령 제2조제17호나목)이면 별표의 "다중이 이용하는 건축물" 행일 수 있다.
        Assert.Equal(Applicability.확인필요, Setback(Cafe(16, 1500), "제2종 근린생활시설").Applicability);
    }
}

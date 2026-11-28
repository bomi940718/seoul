using System.Text.RegularExpressions;
using LawReview.Core.Ai;
using LawReview.Core.LawApi;
using LawReview.Core.Models;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 1단계(2026-11-22) — 검토서 내용은 법제처 **현행 원문**만 기준으로 한다.
/// 숫자 기준을 코드·체크리스트에 박지 않고, 사람이 쓴 요약을 싣지 않고, AI 판정은 원문 문구로 확인한다.
/// 점검으로 실제 찾은 문제: 재생에너지법 제명 변경(신에너지 및 …), 에너지효율등급 인증 폐지(녹색건축법 제17조),
/// BEMS 기준 10,000㎡(코드엔 1,000㎡), 매장유산 지표조사 → 국가유산영향진단법, 시행령 제86조제1항 삭제.
/// </summary>
public class CurrentLawCriteriaTests
{
    private static List<ChecklistItem> Standard() => ChecklistLoader.Load(
        ChecklistTests.FindRepoFile(Path.Combine("src", "LawReview.Core", "checklists", "standard.json")));

    // ── 원문에서 숫자 읽기 ──────────────────────────────────────

    [Theory]
    [InlineData("1천", 1000)]
    [InlineData("5백", 500)]
    [InlineData("3천", 3000)]
    [InlineData("1만", 10000)]
    [InlineData("3만", 30000)]
    [InlineData("10,000", 10000)]
    [InlineData("2천5백", 2500)]
    [InlineData("1만5천", 15000)]
    [InlineData("31", 31)]
    [InlineData("1.5", 1.5)]
    public void 법령의_한글_숫자를_읽는다(string s, double expected)
        => Assert.Equal(expected, CriterionReader.ParseKoreanNumber(s));

    [Fact]
    public void 별표_표_칸에서_줄을_넘긴_문구도_찾는다()
    {
        // 녹색건축물 조성 지원법 시행령 별표 1 실물 모양 — 표 칸 안에서 "5백제곱미"와 "터 이상"이 줄을 넘긴다.
        const string annex = "│4. 공동주택의 세대수 │가. 공동주택의 경우: 전체 세대수 30세대 이상 │\n" +
                             "│또는 건축물의 연면적 │나. 공동주택 외의 건축물의 경우: 연면적 5백제곱미 │\n" +
                             "│ │터 이상 │\n├───────────┼─────────────┤";
        var hit = CriterionReader.Find(annex, "공동주택 외의 건축물의 경우: 연면적 (?<n>[0-9][0-9,.천백만]*)제곱미터 이상");

        Assert.NotNull(hit);
        Assert.Equal(500, hit!.Number);
        Assert.Equal("공동주택 외의 건축물의 경우: 연면적 5백제곱미터 이상", hit.Excerpt);   // 원문 그대로, 표 선만 정리
    }

    [Fact]
    public void 초과_기준은_경계값을_포함하지_않는다()
    {
        var hit = CriterionReader.Find("② 높이 31미터를 초과하는 건축물에는 대통령령으로 정하는 바에 따라",
            "높이 (?<n>[0-9][0-9,.천백만]*)미터를 초과하는 건축물");
        Assert.Equal(31, hit!.Number);
        Assert.True(hit.Exclusive);
    }

    [Fact]
    public void 문구가_원문에_없으면_null()
        => Assert.Null(CriterionReader.Find("연면적이 2천제곱미터 이상인 건축물", "연면적이 (?<n>[0-9]+)㎡ 미만"));

    [Fact]
    public void 표의_행이_바뀌면_띄우고_그림_태그는_지운다()
    {
        const string table = "평행주차형식 외의 경우<img src=\"x\" >\n┌──┬──┐\n│구분 │너비 │\n├──┼──┤\n│경형 │2.0미터 이상│";
        Assert.Equal("평행주차형식 외의 경우 구분 너비 경형 2.0미터 이상", CriterionReader.CleanExcerpt(table));
    }

    // ── 숫자 기준으로 거르기 (값은 원문에서 읽은 것을 받는다) ───────

    [Fact]
    public void 층수와_연면적을_모두_갖춰야_하는_요건()
    {
        // 건축법 제64조: "6층 이상으로서 연면적이 2천제곱미터 이상인 건축물"
        var s = new ItemScreen { AreaBasis = "total", Combine = "all" };
        var v = new ScreenValues(MinArea: 2000, MinFloors: 6);
        var low = new ProjectInput { Mode = ProjectMode.신축, PlannedFloorsAbove = 5,
            Buildings = { new BuildingArea { Floors = { new FloorArea { ExclusiveArea = 3000 } } } } };
        var hit = new ProjectInput { Mode = ProjectMode.신축, PlannedFloorsAbove = 7,
            Buildings = { new BuildingArea { Floors = { new FloorArea { ExclusiveArea = 3000 } } } } };

        Assert.Equal("지상 5층 < 6층", ReviewEngine.ScreenOut(s, low, v)!.Value.Reason);   // 검토서 말투: 사실만 짧게
        Assert.Null(ReviewEngine.ScreenOut(s, hit, v));   // 대상 — AI가 원문으로 판정
    }

    [Fact]
    public void 하나라도_갖추면_대상인_요건은_모두_못_미쳐야_해당없음()
    {
        // 건축법 제2조제1항제19호: "층수가 30층 이상이거나 높이가 120미터 이상인 건축물"
        var s = new ItemScreen { Combine = "any" };
        var v = new ScreenValues(MinFloors: 30, MinHeight: 120);
        var lowBoth = new ProjectInput { PlannedFloorsAbove = 10, PlannedHeight = "40" };
        var heightUnknown = new ProjectInput { PlannedFloorsAbove = 10, PlannedHeight = "" };

        Assert.NotNull(ReviewEngine.ScreenOut(s, lowBoth, v));
        Assert.Null(ReviewEngine.ScreenOut(s, heightUnknown, v));   // 높이를 모르면 "모두 못 미침"이라고 할 수 없다
    }

    [Fact]
    public void 초과_기준은_같은_값이면_대상이_아니다()
    {
        var s = new ItemScreen();
        var v = new ScreenValues(MinHeight: 31, HeightExclusive: true);
        Assert.NotNull(ReviewEngine.ScreenOut(s, new ProjectInput { PlannedHeight = "31" }, v));
        Assert.Null(ReviewEngine.ScreenOut(s, new ProjectInput { PlannedHeight = "31.5" }, v));
    }

    [Fact]
    public void 전체_연면적_기준은_증축이라도_공사_뒤_연면적으로_본다()
    {
        // 녹색건축 인증: "모든 건축물의 연면적을 합산한 면적" → 증가분이 아니라 전체
        var remodel = new ProjectInput
        {
            Mode = ProjectMode.증축, IsPublic = true,
            Buildings = { new BuildingArea { Floors = { new FloorArea { ExistingExclusiveArea = 2800, ExclusiveArea = 3100 } } } },
        };
        var v = new ScreenValues(MinArea: 3000);
        Assert.Null(ReviewEngine.ScreenOut(new ItemScreen { AreaBasis = "total", NewWorkOnly = true, PublicOnly = true }, remodel, v));
        Assert.NotNull(ReviewEngine.ScreenOut(new ItemScreen { AreaBasis = "work", NewWorkOnly = true, PublicOnly = true }, remodel, v));
    }

    // ── AI 판정의 근거 문구 확인 ────────────────────────────────

    private static readonly CitedArticle Art64 = new("건축법", "64", "승강기",
        "① 건축주는 6층 이상으로서 연면적이 2천제곱미터 이상인 건축물(대통령령으로 정하는 건축물은 제외한다)을 건축하려면 승강기를 설치하여야 한다.",
        "20260918");

    [Fact]
    public void 근거_문구가_원문에_있으면_판정을_살리고_문구를_붙인다()
    {
        var (a, reason) = ReviewEngine.CheckEvidence(
            new Judgment(Applicability.적용, "7층·3,000㎡로 대상.", "6층 이상으로서 연면적이 2천제곱미터 이상인 건축물"), [Art64]);
        Assert.Equal(Applicability.적용, a);
        Assert.Contains("근거 원문: 「6층 이상으로서 연면적이 2천제곱미터 이상인 건축물」", reason);
    }

    [Fact]
    public void 근거_문구가_원문에_없거나_없으면_판정을_버린다()
    {
        // 원문에 없는 기준("1,500제곱미터")으로 판정했다 — 버린다.
        var made = ReviewEngine.CheckEvidence(
            new Judgment(Applicability.해당없음, "기준 미달.", "연면적이 1,500제곱미터 이상인 건축물"), [Art64]);
        Assert.Equal(Applicability.확인필요, made.Applicability);
        Assert.Contains("근거 문구가 현행 원문에 없음", made.Reason);

        var none = ReviewEngine.CheckEvidence(new Judgment(Applicability.적용, "대상."), [Art64]);
        Assert.Equal(Applicability.확인필요, none.Applicability);
    }

    [Fact]
    public void 띄어쓰기와_따옴표_차이는_같은_문구로_본다()
        => Assert.True(CriterionReader.ContainsLoosely("19. \"고층건축물\"이란 층수가 30층 이상이거나", "“고층건축물”이란 층수가 30층이상"));

    [Fact]
    public void 근거문구는_응답이_잘려도_끝까지_온_것만_읽는다()
    {
        var j = ClaudeJudgmentProvider.ParseJudgment("{\"판정\":\"적용\",\"근거문구\":\"높이 31미터를 초과하는 건축물\",\"사유\":\"높이 45m로 31m를 초과하여 비상");
        Assert.Equal("높이 31미터를 초과하는 건축물", j.Quote);
        Assert.Equal(Applicability.적용, j.Applicability);
    }

    [Fact]
    public void AI에게_사람이_쓴_요약을_넘기지_않는다()
    {
        var item = new ChecklistItem { Id = "x", Title = "에너지", LegalCriterion = "옛 요약 1등급 이상" };
        var prompt = ClaudeJudgmentProvider.BuildPrompt(item, [Art64], new ProjectInput());
        Assert.DoesNotContain("옛 요약", prompt);
    }

    // ── 법령 고르기 — "첫 검색 결과"로 넘어가지 않는다 ─────────────

    private static LawSummary L(string name) => new(name, "1", "20260101", "", "법률", "");

    [Fact]
    public void 이름이_맞지_않으면_법령을_고르지_않는다()
    {
        // 예전엔 첫 결과를 썼다 — 법령 이름이 바뀌면 다른 법령을 인용할 수 있었다.
        Assert.Null(ReviewEngine.PickBestMatch([L("산업기술혁신 촉진법"), L("재생에너지 개발ㆍ이용ㆍ보급 촉진법")],
            "신에너지 및 재생에너지 개발ㆍ이용ㆍ보급 촉진법"));
        Assert.Equal("건축법 시행령", ReviewEngine.PickBestMatch([L("건축법"), L("건축법 시행령")], "건축법 시행령")!.Name);
        Assert.NotNull(ReviewEngine.PickBestMatch([L("장애인·노인·임산부 등의 편의증진 보장에 관한 법률")],
            "장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률"));   // 가운뎃점 모양 차이는 같은 이름
    }

    [Fact]
    public void 조례는_같은_지자체의_낱말이_모두_든_조례만_고른다()
    {
        var hits = new[] { L("서울특별시 주차장 특별회계 설치 및 운용 조례"), L("서울특별시 주차장 설치 및 관리 조례"),
                           L("부산광역시 주차장 설치 및 관리 조례"), L("대전광역시 건축기본조례") };
        Assert.Equal("서울특별시 주차장 설치 및 관리 조례", ReviewEngine.PickBestMatch(hits, "서울특별시 주차장 조례")!.Name);
        Assert.Null(ReviewEngine.PickBestMatch(hits, "대전광역시 건축 조례"));   // "건축기본조례"는 "건축 조례"가 아니다
        Assert.Null(ReviewEngine.PickBestMatch(hits, "인천광역시 주차장 조례"));  // 다른 지자체 조례는 고르지 않는다
    }

    // ── 체크리스트 자체 ─────────────────────────────────────────

    [Fact]
    public void 체크리스트에_사람이_쓴_법적_기준_요약이_없다()
        => Assert.All(Standard(), i => Assert.Null(i.LegalCriterion));

    [Fact]
    public void 법령_근거는_모두_법령ID로_고정되어_있다()
    {
        var laws = Standard().SelectMany(i => i.Basis).Where(b => b.Target == LawTarget.Law && !b.LawName.Contains('{')).ToList();
        Assert.NotEmpty(laws);
        Assert.All(laws, b => Assert.Matches(@"^\d{6}$", b.LawId ?? ""));
    }

    [Fact]
    public void 거르기_기준은_원문_문구로만_적고_숫자_그룹을_둔다()
    {
        foreach (var s in Standard().Select(i => i.Screen).Where(s => s is not null))
            foreach (var src in new[] { s!.MinArea, s.MinFloors, s.MinHeight }.Where(x => x is not null))
            {
                Assert.Contains("(?<n>", src!.Pattern);
                _ = new Regex(src.Pattern);                             // 패턴이 정규식으로 읽힌다
                Assert.True(src.Article is not null || src.Annex is not null, $"{src.LawName}: 조문이나 별표를 지정해야 한다");
            }
    }

    [Fact]
    public void 폐지된_에너지효율등급_항목이_없고_바뀐_법령은_현행_이름이다()
    {
        var list = Standard();
        Assert.DoesNotContain(list, i => i.Id == "energy_efficiency_cert");
        Assert.DoesNotContain(list.SelectMany(i => i.Basis), b => b.LawName.StartsWith("신에너지 및 재생에너지"));
        Assert.DoesNotContain(list.SelectMany(i => i.Basis), b => b.LawName == "매장유산 보호 및 조사에 관한 법률" && b.Article == "11");
    }
}

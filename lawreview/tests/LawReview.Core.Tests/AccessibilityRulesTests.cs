using LawReview.Core.LawApi;
using LawReview.Core.Review;
using Xunit;
using W = LawReview.Core.Review.AccessibilityRules.Work;

namespace LawReview.Core.Tests;

/// <summary>
/// 장애인 편의시설(4-C) — 편의증진법 시행령 현행 원문(2026-11-10 시행판, 법제처 eflaw)을 픽스처로 둔다.
/// 대상 여부는 [별표 1], 증축·용도변경은 제5조제3호와 단서(별표 1 비고), 설치할 시설은 [별표 2] 표의 의무·권장 칸.
/// </summary>
public class AccessibilityRulesTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", name)));

    private static readonly Lazy<AccessibilityRules> Rules = new(() =>
        AccessibilityRules.Parse(Fixture("bf_decree_annex1.txt"), Fixture("bf_decree_annex2.txt"), Fixture("bf_decree_art5.txt"))!);

    private static readonly Lazy<UseCatalog> Catalog = new(() => UseCatalog.Parse(Fixture("bldg_decree_annex1.txt")));

    private static BfResult Decide(string itemId, string keyword, double? area, W work)
    {
        var item = Catalog.Value.Find(itemId)!;
        return Rules.Value.Decide(item.ClassName, item.Text, keyword, area, work);
    }

    [Fact]
    public void 별표_1의_대상시설과_면적_기준을_원문에서_읽는다()
    {
        var t = Rules.Value.Targets;
        var cafe2 = t.Single(x => x.Mark == "제2호나목(2)");
        Assert.Equal("제2종 근린생활시설", cafe2.Category);
        Assert.Equal("휴게음식점", cafe2.Lead);
        Assert.Equal(300, cafe2.MinArea);
        Assert.Null(cafe2.MaxArea);
        var shop = t.Single(x => x.Mark == "제2호가목(1)");
        Assert.Equal((50.0, 1000.0), (shop.MinArea!.Value, shop.MaxArea!.Value));          // "1천제곱미터 미만"
        Assert.Equal(500, t.Single(x => x.Mark == "제2호차목(1)").MinArea);                  // 목 머리 괄호(운동시설 … 500제곱미터 이상인 시설에 한한다)
        Assert.Equal("종교시설", t.Single(x => x.Mark == "제2호라목").Category);             // 번호 없이 글이 붙은 목
        Assert.Equal("장례식장", t.Single(x => x.Mark == "제2호머목").Category);
        Assert.Contains("객실", t.Single(x => x.Mark == "제2호타목(1)").Other);
        Assert.Contains(t, x => x is { Ho: 3, Lead: "아파트" });
        Assert.Contains(Rules.Value.Proviso, p => p == (2, "가", 8, 100));                    // 비고 제3호 — 의원 100㎡ 미만
        Assert.Contains(Rules.Value.Proviso, p => p == (2, "나", 1, 50));
        Assert.Equal(2, Rules.Value.Matrices.Count);                                         // 공공건물·공중이용시설, 공동주택
        Assert.Contains("용도변경", Rules.Value.Art5Item3);
    }

    [Fact]
    public void 휴게음식점_350제곱미터로_용도변경하면_제2종_근린생활시설_줄로_대상이고_의무_시설이_나온다()
    {
        var r = Decide("4-아", "휴게음식점", 350, W.용도변경);
        Assert.Equal(BfKind.대상, r.Kind);
        Assert.Equal("제2호나목(2)", r.Target!.Mark);
        Assert.Equal(new[] { "주출입구접근로", "장애인전용주차구역", "주출입구높이차이제거", "출입구(문)" }, r.Required.Select(f => f.Name));
        Assert.Contains(r.Recommended, f => f.Name == "복도");
        Assert.Contains("제5조제3호", r.Basis);
        Assert.StartsWith("대상 — 의무 4가지", r.Verdict);
    }

    [Fact]
    public void 제1종_휴게음식점은_50제곱미터_미만이면_대상이_아니다()
    {
        var r = Decide("3-나", "휴게음식점", 40, W.신축);
        Assert.Equal(BfKind.대상아님, r.Kind);
        Assert.Contains("50㎡ 이상 300㎡ 미만", r.Verdict);
        var ok = Decide("3-나", "휴게음식점", 120, W.신축);
        Assert.Equal(BfKind.대상, ok.Kind);
        Assert.DoesNotContain(ok.Required, f => f.Name == "장애인전용주차구역");             // 제1종 휴게음식점 줄은 권장
    }

    [Fact]
    public void 의원은_100제곱미터_미만이면_용도변경으로는_설치_의무가_없다_비고와_제5조제3호_단서()
    {
        var change = Decide("3-라", "의원", 80, W.용도변경);
        Assert.Equal(BfKind.대상아님, change.Kind);
        Assert.Contains("단서", change.Verdict);
        var build = Decide("3-라", "의원", 80, W.신축);
        Assert.Equal(BfKind.대상, build.Kind);
        Assert.Contains("미만만", build.RowLabel);                                           // 별표 2 "500제곱미터 미만만 해당한다" 행
        Assert.Equal(BfKind.확인필요, Decide("3-라", "의원", 80, W.증축).Kind);              // 별개 건축물 증축인지 모름
    }

    [Fact]
    public void 일반음식점은_면적으로_별표_2의_행이_갈린다()
    {
        var big = Decide("4-자", "일반음식점", 350, W.신축);
        var small = Decide("4-자", "일반음식점", 120, W.신축);
        Assert.Contains("300제곱미터 이상만", big.RowLabel);
        Assert.Contains("미만만", small.RowLabel);
        Assert.Contains(big.Required, f => f.Name == "장애인전용주차구역");
    }

    [Fact]
    public void 별표_1에_없는_용도는_대상이_아니고_원문_밖_조건은_건축사에게_넘긴다()
    {
        Assert.Equal(BfKind.대상아님, Decide("18-가", "창고", 800, W.신축).Kind);            // 창고시설 — 별표 1에 없음
        var hotel = Decide("15-가", "일반숙박시설", 900, W.신축);
        Assert.Equal(BfKind.확인필요, hotel.Kind);                                            // 객실 수 30실 이상 — 입력에 없다
        Assert.Contains("객실", hotel.Verdict);
        Assert.Equal(BfKind.확인필요, Decide("4-아", "휴게음식점", null, W.신축).Kind);       // 면적 없음
    }

    [Fact]
    public void 업무시설_사무소_유치원도_원문_줄로_찾는다()
    {
        var office = Decide("14-나", "사무소", 600, W.용도변경);
        Assert.Equal(BfKind.대상, office.Kind);
        Assert.Equal("제2호카목(2)", office.Target!.Mark);
        Assert.Equal(BfKind.대상아님, Decide("14-나", "사무소", 300, W.용도변경).Kind);       // 500㎡ 이상만
        var kinder = Decide("10-가", "유치원", 300, W.신축);
        Assert.Equal(BfKind.대상, kinder.Kind);
        Assert.Equal("유치원", kinder.RowLabel.Split(' ').Last());                           // "학교(…유치원은 제외한다)" 행이 아니라
    }

    [Fact]
    public void 표_해석기는_구분선_줄에_걸친_묶음_이름_글자를_행에_나눠_싣지_않는다()
    {
        var m = Rules.Value.Matrices[0];
        var labels = m.Rows.Select(r => AccessibilityRules.Squash(string.Concat(r.Take(2)))).ToList();
        Assert.Contains(labels, l => l == "문화및집회시설집회장");                            // 예전: "공연장및관람장집회장" 한 행
        Assert.Contains(labels, l => l == "문화및집회시설공연장및관람장");
        Assert.Contains(labels, l => l == "자동차관련시설운전학원");
    }
}

/// <summary>체크리스트 「장애인 편의시설」 줄 — 원문이 정한 대상 여부와 의무 시설이 그대로 실린다.</summary>
public class AccessibleCardTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", name)));

    [Fact]
    public void 용도변경_휴게음식점_350제곱미터는_대상이고_의무_시설이_계산_칸에_있다()
    {
        var rules = AccessibilityRules.Parse(Fixture("bf_decree_annex1.txt"), Fixture("bf_decree_annex2.txt"), Fixture("bf_decree_art5.txt"));
        var catalog = UseCatalog.Parse(Fixture("bldg_decree_annex1.txt"));
        var f = new LawReview.Core.Entry.EntryFacts(LawReview.Core.Entry.EntryWork.용도변경, "휴게음식점", 350, 1000, new[] { "일반상업지역" },
            null, null, null, null, catalog.Resolve("휴게음식점", 350), Accessibility: rules);
        var c = LawReview.Core.Entry.EntryCards.Build(f).Single(x => x.Id == "accessible");
        Assert.Equal(LawReview.Core.Entry.CardStatus.대상, c.Status);
        Assert.Contains("의무: 주출입구접근로 · 장애인전용주차구역 · 주출입구높이차이제거 · 출입구(문)", c.Calc);
        Assert.False(c.NeedsArchitect);
        Assert.Equal(LawReview.Core.Entry.EntryCards.G설비, c.Group);
    }
}

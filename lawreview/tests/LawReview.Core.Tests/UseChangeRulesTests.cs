using LawReview.Core.Entry;
using LawReview.Core.LawApi;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 용도변경 절차(4-B) — 건축법 제19조·시행령 제14조 현행 원문(2026-11-12 시행판, 법제처 eflaw)을 픽스처로 둔다.
/// 시설군·면제·제외 목·면적 기준을 모두 원문에서 읽는지, 허가/신고/기재변경을 원문 규칙대로 가르는지 본다.
/// </summary>
public class UseChangeRulesTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", name)));

    private static readonly Lazy<UseChangeRules> Rules = new(() =>
        UseChangeRules.Parse(Fixture("bldg_decree_art14.txt"), Fixture("bldg_act_art19.txt"))!);

    private static readonly Lazy<UseCatalog> Catalog = new(() => UseCatalog.Parse(Fixture("bldg_decree_annex1.txt")));

    private static UseItem Item(string id) => Catalog.Value.Find(id)!;
    private static BeforeUse Before(string registerUse) => UseChangeRules.ReadRegisterUse(Catalog.Value, registerUse);

    [Fact]
    public void 시설군_아홉_개와_각_군의_용도를_원문에서_읽는다()
    {
        var g = Rules.Value.Groups;
        Assert.Equal(Enumerable.Range(1, 9), g.Select(x => x.No));
        Assert.Equal("자동차 관련 시설군", g[0].Name);
        Assert.Equal(new[] { "자동차 관련 시설" }, g[0].Uses);              // 목 없이 호 글에 붙어 온 용도
        Assert.Contains("제2종 근린생활시설 중 다중생활시설", g[4].Uses);
        Assert.Contains("제2종 근린생활시설(다중생활시설은 제외한다)", g[6].Uses);
        Assert.DoesNotContain(g[8].Uses, u => u.StartsWith("삭제"));
    }

    [Fact]
    public void 기재변경_면제의_단서_목록과_법_제19조_면적을_원문에서_읽는다()
    {
        var r = Rules.Value;
        Assert.True(r.SameClassExempt);
        Assert.Equal(("제1종 근린생활시설", "제2종 근린생활시설"), r.NeighborPair);
        Assert.True(r.NeighborPairNeedsZone);
        Assert.Contains(r.Exclusions, e => e is { ClassNo: 3, Mark: "다", Only: "목욕장" });
        Assert.Contains(r.Exclusions, e => e is { ClassNo: 4, Mark: "파", Only: "골프연습장, 놀이형시설" });
        Assert.Contains(r.Exclusions, e => e is { ClassNo: 7, Mark: "다", Sub: "2)" });
        Assert.Contains(r.Exclusions, e => e is { ClassNo: 16, Mark: "나", Only: null });
        Assert.Equal(13, r.Exclusions.Count);
        Assert.True(r.HasAct);
        Assert.Equal(100, r.ApprovalMinArea);
        Assert.Equal(500, r.ApprovalExemptBelow);
        Assert.Equal(500, r.DesignMinArea);
    }

    [Theory]
    [InlineData("제2종 근린생활시설", "다중생활시설(「다중이용업소의 안전관리에 관한 특별법」…)", 5)]
    [InlineData("제2종 근린생활시설", "휴게음식점", 7)]
    [InlineData("노유자시설", "", 6)]
    [InlineData("자동차 관련 시설", "", 1)]
    [InlineData("위험물 저장 및 처리 시설", "", 2)]
    [InlineData("관광 휴게시설", "", 4)]
    public void 별표_1의_호가_속하는_시설군(string cls, string hint, int group) =>
        Assert.Equal(group, Rules.Value.GroupOf(cls, hint)?.No);

    [Fact]
    public void 업무시설을_휴게음식점으로_바꾸면_상위군이라_허가다()
    {
        var r = Rules.Value.Decide(new[] { Before("업무시설") }, Item("4-아"), "휴게음식점", 350, true);
        Assert.Equal(UseChangeKind.허가, r.Kind);
        Assert.Equal("허가 — 주거업무시설군 → 근린생활시설군", r.Verdict);
        Assert.Contains(r.Lines, l => l.Contains("작은 번호(상위군) → 허가 (법 제19조②1호)"));
        Assert.Contains(r.Lines, l => l.Contains("350㎡ ≥ 100㎡ → 사용승인") && l.Contains("500㎡ 미만이고 대수선"));
        Assert.Contains("상위군", r.Excerpt);
    }

    [Fact]
    public void 근린생활시설을_업무시설로_바꾸면_하위군이라_신고고_설계_준용은_허가만이다()
    {
        var r = Rules.Value.Decide(new[] { Before("제2종근린생활시설(사무소)") }, Item("14-나"), "사무소", 600, true);
        Assert.Equal(UseChangeKind.신고, r.Kind);
        Assert.Contains(r.Lines, l => l.Contains("600㎡ ≥ 100㎡ → 사용승인"));
        Assert.DoesNotContain(r.Lines, l => l.Contains("제23조"));
    }

    [Fact]
    public void 같은_호_안의_변경은_기재변경_신청도_없다()
    {
        var r = Rules.Value.Decide(new[] { Before("제2종근린생활시설(사무소)") }, Item("4-아"), "휴게음식점", 350, true);
        Assert.Equal(UseChangeKind.기재변경없음, r.Kind);
        Assert.Equal("기재변경 신청 없음 — 같은 호(제4호)", r.Verdict);
    }

    [Fact]
    public void 제1종과_제2종_근린생활시설_사이는_용도지역이_허용일_때만_신청이_없다()
    {
        var ok = Rules.Value.Decide(new[] { Before("제1종근린생활시설") }, Item("4-아"), "휴게음식점", 350, true);
        Assert.Equal(UseChangeKind.기재변경없음, ok.Kind);
        var unknown = Rules.Value.Decide(new[] { Before("제1종근린생활시설") }, Item("4-아"), "휴게음식점", 350, null);
        Assert.Equal(UseChangeKind.확인필요, unknown.Kind);
    }

    [Fact]
    public void 대장에_근린생활시설로만_적혀도_결론이_같으면_정한다()
    {
        var r = Rules.Value.Decide(new[] { Before("근린생활시설") }, Item("4-아"), "휴게음식점", 350, true);
        Assert.Equal(UseChangeKind.기재변경없음, r.Kind);
        Assert.Contains("어느 쪽이든", r.Verdict);
    }

    [Fact]
    public void 단서의_목으로_바꾸면_같은_군이라도_기재변경을_신청한다()
    {
        // 제4호가목(공연장 등)은 시행령 제14조④ 단서의 제외 목 — 제1종↔제2종이어도 면제하지 않는다.
        var r = Rules.Value.Decide(new[] { Before("제1종근린생활시설") }, Item("4-가"), "공연장", 200, true);
        Assert.Equal(UseChangeKind.기재변경, r.Kind);
        Assert.Contains(r.Lines, l => l.Contains("시행령 제14조④ 단서"));
    }

    [Fact]
    public void 같은_군의_다른_호는_기재변경_신청이다()
    {
        var r = Rules.Value.Decide(new[] { Before("판매시설") }, Item("13-가"), "체육관", 800, true);
        Assert.Equal(UseChangeKind.기재변경, r.Kind);
        Assert.Equal("대장 기재변경 신청 — 같은 영업시설군", r.Verdict);
    }

    [Fact]
    public void 지금_용도를_못_찾으면_정하지_않는다()
    {
        Assert.Equal(UseChangeKind.확인필요, Rules.Value.Decide(Array.Empty<BeforeUse>(), Item("4-아"), "휴게음식점", 350, true).Kind);
        Assert.Equal(UseChangeKind.확인필요, Rules.Value.Decide(new[] { Before("교육연구및복지시설") }, Item("4-아"), "휴게음식점", 350, true).Kind);
    }

    [Fact]
    public void 법_조문이_없으면_시설군_비교까지만_한다()
    {
        var rules = UseChangeRules.Parse(Fixture("bldg_decree_art14.txt"), null)!;
        Assert.False(rules.HasAct);
        Assert.Equal(UseChangeKind.확인필요, rules.Decide(new[] { Before("업무시설") }, Item("4-아"), "휴게음식점", 350, true).Kind);
    }

    [Fact]
    public void 시행일이_오늘보다_뒤인_본문은_시행_중인_판이_아니다()
    {
        var today = new DateTime(2026, 11, 25);
        Assert.True(MolegClient.IsNotYetEffective("20270212", today));
        Assert.False(MolegClient.IsNotYetEffective("20261112", today));
        Assert.False(MolegClient.IsNotYetEffective("", today));
        Assert.Contains("target=eflaw", new MolegClient(new HttpClient(), "test").BuildLawIdServiceUri("001823").ToString());
    }

    [Fact]
    public void 용도변경_체크리스트에_절차_줄이_원문_판정으로_들어간다()
    {
        var d = Catalog.Value.Resolve("휴게음식점", 350);
        var f = new EntryFacts(EntryWork.용도변경, "휴게음식점", 350, 1000, new[] { "일반상업지역" }, null, null,
            null, null, d, Rules.Value, new[] { Before("업무시설") });
        var c = EntryCards.Build(f).Single(x => x.Id == "procedure");
        Assert.Equal(CardStatus.허가, c.Status);
        Assert.Equal(EntryCards.G절차, c.Group);
        Assert.False(c.NeedsArchitect);
    }
}

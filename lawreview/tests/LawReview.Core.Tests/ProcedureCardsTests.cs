using LawReview.Core.Entry;
using LawReview.Core.LandUse;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 절차 줄(11-25 사용자 목록 2·4·5·6) — 건축법 제23조, 건축법 시행규칙 제12조의2, 건축물관리법 제30조·제31조 현행 원문을 픽스처로 둔다.
/// 서식·첨부 서류·면적 기준·해체 신고 요건을 모두 원문에서 읽는지 본다.
/// </summary>
public class ProcedureCardsTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", name)));

    private static readonly Lazy<ProcedureTexts> Texts = new(() => new ProcedureTexts(
        Fixture("bldg_act_art23.txt"), Fixture("bldg_rule_art12_2.txt"), Fixture("manage_act_art30.txt"), Fixture("manage_act_art31.txt")));

    private static readonly Lazy<UseChangeRules> Rules = new(() =>
        UseChangeRules.Parse(Fixture("bldg_decree_art14.txt"), Fixture("bldg_act_art19.txt"))!);

    private static readonly Lazy<UseCatalog> Catalog = new(() => UseCatalog.Parse(Fixture("bldg_decree_annex1.txt")));

    private static EntryFacts Facts(EntryWork work, double? area, BuildingRegister? reg = null) =>
        new(work, "휴게음식점", area, 1000, new[] { "일반상업지역" }, null, null, reg, null,
            Catalog.Value.Resolve("휴게음식점", area ?? 350), Rules.Value,
            new[] { UseChangeRules.ReadRegisterUse(Catalog.Value, "업무시설") }, Texts: Texts.Value);

    [Fact]
    public void 허가와_신고는_원문의_서식과_첨부_서류를_보인다()
    {
        var permit = ProcedureCards.Documents(Texts.Value, CardStatus.허가);
        Assert.Equal("허가 신청서 + 도서 2가지", permit.Result);
        Assert.Contains("별지 제1호의4서식", permit.Calc);
        Assert.Contains("첨부 1. 용도를 변경하려는 층의 변경 후의 평면도", permit.Calc);
        Assert.Contains("건축물대장", permit.Calc);                                   // 제2항 — 변경 전 평면도는 허가권자가 확인
        var report = ProcedureCards.Documents(Texts.Value, CardStatus.신고);
        Assert.Contains("별지 제6호서식", report.Calc);
        Assert.Equal(CardStatus.해당없음, ProcedureCards.Documents(Texts.Value, CardStatus.기재변경).Status);
    }

    [Fact]
    public void 용도변경_허가는_제19조_6항_면적_이상일_때만_건축사_설계다()
    {
        Assert.Equal("건축사 설계 의무 없음", ProcedureCards.Designer(Facts(EntryWork.용도변경, 350), Texts.Value, CardStatus.허가).Result);
        Assert.Equal("건축사 설계 필요", ProcedureCards.Designer(Facts(EntryWork.용도변경, 600), Texts.Value, CardStatus.허가).Result);
        Assert.Equal("건축사 설계 의무 없음", ProcedureCards.Designer(Facts(EntryWork.용도변경, 600), Texts.Value, CardStatus.신고).Result);
    }

    [Fact]
    public void 신축은_건축사_설계이고_작은_증축은_제23조_단서다()
    {
        Assert.Equal("건축사 설계 필요", ProcedureCards.Designer(Facts(EntryWork.신축, 500), Texts.Value, null).Result);
        var small = ProcedureCards.Designer(Facts(EntryWork.증축, 60), Texts.Value, null);
        Assert.Equal("건축사 설계 의무 없음", small.Result);
        Assert.Contains("60㎡ < 85㎡", small.Verdict);
    }

    private static BuildingRegister Reg(double gross, double height, int above, int below)
    {
        var b = new RegisterBuilding { DongName = "주동", GrossFloorArea = gross, Height = height, FloorsAbove = above, FloorsBelow = below };
        return new BuildingRegister("1", null, new List<RegisterBuilding> { b });
    }

    [Fact]
    public void 기존_건물_해체는_제30조_신고_요건을_모두_갖추면_신고_아니면_허가와_감리다()
    {
        var small = ProcedureCards.Demolition(Facts(EntryWork.신축, 500, Reg(300, 9, 2, 0)), Texts.Value)!;
        Assert.Equal(CardStatus.신고, small.Status);
        Assert.Contains("제30조⑤", small.Calc);
        Assert.Contains("조례", small.Calc);                                          // 제30조② — 주변 시설이 있으면 허가
        var big = ProcedureCards.Demolition(Facts(EntryWork.신축, 500, Reg(800, 9, 3, 1)), Texts.Value)!;
        Assert.Equal(CardStatus.허가, big.Status);
        Assert.Equal("해체 허가 + 해체공사감리", big.Result);
        Assert.Contains("800㎡ ≥ 500㎡", big.Calc);
        Assert.Null(ProcedureCards.Demolition(Facts(EntryWork.증축, 100, Reg(300, 9, 2, 0)), Texts.Value));   // 신축만
    }

    [Fact]
    public void 지금_용도와_바꿀_용도를_시설군과_함께_보인다()
    {
        var c = ProcedureCards.ChangeFromTo(Facts(EntryWork.용도변경, 350));
        Assert.Equal("업무시설 → 제2종 근린생활시설", c.Result);
        Assert.Contains("주거업무시설군(8) → 근린생활시설군(7)", c.Calc);
    }

    [Fact]
    public void 원문_첫_문장을_기준으로_보인다()
    {
        var s = EngineCards.LeadSentence(new[] { new CitedArticle("건축법", "49", "건축물의 피난시설 및 용도제한 등",
            "제49조(건축물의 피난시설 및 용도제한 등)\n③ 건축물의 11층 이하의 층에는 소방관이 진입할 수 있는 창을 설치하고, 외부에서 주야간에 식별할 수 있는 표시를 하여야 한다. 다만, 대통령령으로 정하는 아파트는 제외한다.", "") });
        Assert.StartsWith("건축물의 11층 이하의 층에는 소방관이 진입할 수 있는 창을 설치", s);
        Assert.DoesNotContain("다만", s);

        // 일반 조항(제49조①)보다 항목 낱말이 든 줄을 고른다.
        var cites = new[] { new CitedArticle("건축법", "49", "건축물의 피난시설 및 용도제한 등",
            "① 대통령령으로 정하는 용도 및 규모의 건축물과 그 대지에는 국토교통부령으로 정하는 바에 따라 복도, 계단, 출입구를 설치하여야 한다.\n" +
            "③ 건축물의 11층 이하의 층에는 소방관이 진입할 수 있는 창을 설치하고, 외부에서 주야간에 식별할 수 있는 표시를 하여야 한다.", "") };
        Assert.StartsWith("건축물의 11층 이하", EngineCards.LeadSentence(cites, "소방관 진입창"));
        var head = new[] { new CitedArticle("건축법 시행령", "35", "피난계단의 설치", "① 법 제49조제1항에 따라 5층 이상 또는 지하 2층 이하인 층에 설치하는 직통계단은 피난계단으로 설치하여야 한다.", "") };
        Assert.StartsWith("5층 이상 또는 지하 2층 이하", EngineCards.LeadSentence(head, "피난계단의 설치"));   // 인용 머리는 뗀다
    }

    [Theory]
    [InlineData("직통계단의 설치", "직통계단")]
    [InlineData("방화구획 등의 설치", "방화구획")]
    [InlineData("건축물의 내화구조", "내화구조")]
    [InlineData("소방관 진입창", "소방관")]
    [InlineData("비상용승강기의 설치", "비상용승강기")]
    public void 항목_이름의_핵심_낱말(string title, string key) => Assert.Equal(key, EngineCards.KeyWord(title));
}

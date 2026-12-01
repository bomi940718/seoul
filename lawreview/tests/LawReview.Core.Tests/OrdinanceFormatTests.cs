using LawReview.Core.LawApi;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 지자체마다 다른 조례 표기 — 3-A 점검표(전국 25곳, 2026-11-23)에서 값을 못 읽던 형식들. 본문은 법제처 현행 원문 그대로다.
/// </summary>
public class OrdinanceFormatTests
{
    private static LocatedOrdinance Linked(string name, params Article[] articles) =>
        new(new LawText(name, "", articles.ToList()), "", "1", articles.ToList(), ParentArticles.Coverage, OrdinanceLocator.RouteLink);

    [Fact]
    public void 전주_전각_쌍점과_100분의_표기에_다음_호_번호가_붙어도_읽는다()
    {
        // "100분의 402. 제2종…" = 40 과 "2." — 줄바꿈 없이 붙어 온다.
        var body = "제45조(용도지역안에서의 건폐율)① 영 제84조제1항에 따라 지역 안에서의 건폐율은 다음 각 호의 비율 이하로 한다." +
                   "1. 제1종전용주거지역：100분의 402. 제2종전용주거지역：100분의 403. 제1종일반주거지역：100분의 604. 제2종일반주거지역：100분의 60" +
                   "5. 제3종일반주거지역：100분의 506. 준주거지역：100분의 607. 중심상업지역：100분의 808. 일반상업지역：100분의 709. 근린상업지역：100분의 60" +
                   "10. 유통상업지역：100분의 6011. 전용공업지역：100분의 6012. 일반공업지역：100분의 60";
        var text = new LawText("전주시 도시계획 조례", "", new List<Article> { new("45", "용도지역안에서의 건폐율", body) });
        Assert.Equal(40, ZoningLimitResolver.Resolve(text, new[] { "제1종전용주거지역" }).CoverageRatio);
        Assert.Equal(60, ZoningLimitResolver.Resolve(text, new[] { "제2종일반주거지역" }).CoverageRatio);
        Assert.Equal(60, ZoningLimitResolver.Resolve(text, new[] { "근린상업지역" }).CoverageRatio);
        Assert.Equal(60, ZoningLimitResolver.Resolve(text, new[] { "일반공업지역" }).CoverageRatio);
    }

    [Fact]
    public void 수원_쌍점_뒤에_낱말이_있어도_읽고_단서를_붙인다()
    {
        var body = "제70조(용도지역안에서의 용적률)① 영 제85조제1항에 따라 각 용도지역의 용적률은 다음 각 호와 같다." +
                   "1. 제1종전용주거지역 : 100퍼센트 이하2. 제2종전용주거지역 : 150퍼센트 이하3. 제1종일반주거지역 : 200퍼센트 이하" +
                   "4.  제2종일반주거지역 : 일반건축은 250퍼센트 이하(다만, 공동주택 또는 공동주택 용도가 복합된 건축물은 230퍼센트 이하) (개정 2015.10.08)" +
                   "5. 제3종일반주거지역 : 일반건축은 300퍼센트 이하";
        var text = new LawText("수원시 도시계획 조례", "", new List<Article> { new("70", "용도지역안에서의 용적률", body) });
        var r = ZoningLimitResolver.Resolve(text, new[] { "제2종일반주거지역" });
        Assert.Equal(250, r.FloorAreaRatio);
        Assert.Contains("230퍼센트", r.FloorAreaBasis);       // 공동주택 단서는 판단하지 않고 그대로 보여 준다
        Assert.StartsWith("수원시 도시계획 조례 제70조", r.FloorAreaBasis);
    }

    [Fact]
    public void 울산_별표_표는_머리글_순서대로_칸을_읽는다()
    {
        var located = Linked("울산광역시 도시계획 조례",
            new Article("46", "용도지역 안에서의 건폐율‧용적률", "제46조(…) … 지역에 따른 건축물의 건폐율 및 용적률은 별표 24에 따른다.")) with
        {
            AnnexTexts = new[] { new AnnexLines("별표 24", "건폐율 및 용적률(제46조 관련)", new[]
            {
                "건폐율 및 용적률(제46조 관련)", "1. 용도지역․용도지구 및 용도구역의 일반기준", "연번", "용 도 별", "건폐율(%)", "용적률(%)",
                "1", "도시지역", "주거", "지역", "제1종 전용주거지역", "50", "100",
                "4", "제2종 일반주거지역", "60", "200",
                "8", "일반상업지역", "70", "1,200", "9",
            }) },
        };
        var r = ZoningLimitResolver.Resolve(located, located, new[] { "제2종일반주거지역" });
        Assert.Equal(60, r.CoverageRatio);
        Assert.Equal(200, r.FloorAreaRatio);
        Assert.Equal("울산광역시 도시계획 조례 제46조 [별표 24]", r.CoverageBasis);
        Assert.Equal(1200, ZoningLimitResolver.Resolve(located, located, new[] { "일반상업지역" }).FloorAreaRatio);
    }

    [Fact]
    public void 창원_별표_목록은_머리의_날짜에_속지_않고_읽는다()
    {
        var located = Linked("창원시 도시계획 조례",
            new Article("58", "용도지역에서의 건폐율", "제58조(용도지역에서의 건폐율) 영 제84조제1항에 따라 각 용도지역별 건축물의 건폐율은 별표 27과 같다.")) with
        {
            AnnexTexts = new[] { new AnnexLines("별표 27", "용도지역에서의 건폐율", new[]
            {
                "【별표 27】<개정 2012. 2.15, 2014.8.1.>", "용도지역에서의 건폐율", "(제58조 관련)",
                "영 제84조제1항에 따라 각 용도지역별 건축물의 건폐율은 다음 각 호의 어느 하나에서 정하는 비율 이하로 하여야 한다.",
                "1. 제1종 전용주거지역 : 50퍼센트", "2. 제2종 전용주거지역 : 50퍼센트", "3. 제1종 일반주거지역 : 60퍼센트", "4. 제2종 일반주거지역 : 60퍼센트",
                "6. 준주거지역 : 70퍼센트(다만, 창원신도시구역은 60퍼센트)",
            }) },
        };
        Assert.Equal(50, ZoningLimitResolver.Resolve(located, null, new[] { "제1종전용주거지역" }).CoverageRatio);
        var r = ZoningLimitResolver.Resolve(located, null, new[] { "준주거지역" });
        Assert.Equal(70, r.CoverageRatio);
        Assert.Contains("창원신도시구역은 60퍼센트", r.CoverageBasis);
        Assert.StartsWith("창원시 도시계획 조례 제58조 [별표 27]", r.CoverageBasis);
    }

    [Fact]
    public void 조경_조문에_줄바꿈이_있어도_구간을_읽는다()
    {
        // 대전 제32조 — 예전 정규식은 줄을 넘지 못해 구간을 하나도 못 읽었다.
        var body = "제32조(대지의 조경)\n① 법 제42조제1항에 따른 조경에 필요한 면적(이하 “조경면적”이라 한다)은 다음 각 호의 기준에 따라야 한다.\n" +
                   "1. 연면적의 합계가 2천제곱미터 이상인 건축물: 대지면적의 100분의 15 이상\n" +
                   "2. 연면적의 합계가 1천제곱미터 이상 2천제곱미터 미만인 건축물: 대지면적의 100분의 10 이상\n" +
                   "3. 연면적의 합계가 1천제곱미터 미만인 건축물: 대지면적의 100분의 5 이상\n" +
                   "② 제1항의 조경면적의 계산은 다음 각 호와 같이 한다.\n1. 공지 또는 지표면으로부터 높이 2미터 미만인 옥외부분의 조경면적은 모두 산입한다.";
        var text = new LawText("대전광역시 건축 조례", "", new List<Article> { new("32", "대지의 조경", body) });
        var std = LandscapeRatioResolver.Resolve(text);
        Assert.Equal(3, std.Rules.Count);
        Assert.Equal(0.15, std.For(2500)!.Ratio, 3);
        Assert.Equal(0.10, std.For(1500)!.Ratio, 3);
        Assert.Equal(0.05, std.For(500)!.Ratio, 3);
        Assert.Equal("대전광역시 건축 조례 제32조", std.Basis);
    }

    [Fact]
    public void 별표_묶음에서_겹낫표_머리글로_별표_하나만_자른다()
    {
        // 가평군 군계획 조례 — 별표 1~25가 한 파일, 머리글이 "【별표 N】".
        var lines = new[]
        {
            "【별표 3】 <개정 2016. 4. 26><개정 2021. 2. 15.>", "제1종일반주거지역안에서 건축할 수 있는 건축물(제29조제3호 관련)", "1. …",
            "【별표 4】 <개정 2016. 4. 26><개정 2021. 2. 15><개정 2021. 9. 29.>",
            "제2종일반주거지역안에서 건축할 수 있는 건축물(제29조제4호 관련)",
            "1.「건축법 시행령」 별표 1 제4호의 제2종 근린생활시설(단란주점 및 안마시술소를 제외한다)",
            "【별표 5】 <개정 2016. 4. 26>", "제3종일반주거지역안에서 건축할 수 있는 건축물(제29조제5호 관련)",
        };
        var part = AnnexText.Section(lines, "제2종일반주거지역안에서건축할");
        Assert.Equal(3, part.Count);
        Assert.StartsWith("【별표 4】", part[0]);
        Assert.DoesNotContain(part, l => l.Contains("별표 5"));
    }

    [Fact]
    public void 서울_주차장_조례_별표는_테두리_표라도_읽는다()
    {
        // 서울특별시 주차장 설치 및 관리 조례 [별표 2] — 예전에는 목록 형식만 읽어 모법 200㎡로 떨어졌다.
        var lines = new[]
        {
            "┠────────────────────────────┼────────────────────────┨",
            "┃3.제1종근린생활시설                                     │시설면적 134㎡당 1대                            ┃",
            "┃ (`제3호 바목 및 사목을 제외한다), 제2                  │                                                ┃",
            "┃종 근린생활시설, 숙박시설                               │                                                ┃",
            "┠────────────────────────────┼────────────────────────┨",
            "┃4. 단독주택(다가구주택을 제외한다)                      │시설면적 50㎡초과 150㎡ 이하 : 1대              ┃",
        };
        var std = ParkingStandardResolver.ResolveFromOrdinanceAnnex(lines, "제2종 근린생활시설", "서울특별시 주차장 설치 및 관리 조례", "");
        Assert.Equal(134, std.AreaPerSpace);
        Assert.Equal("제1종근린생활시설, 제2종 근린생활시설, 숙박시설", std.MatchedUse);
    }

    [Fact]
    public void 공개공지_항_머리의_비율을_나열된_용도에_적용한다()
    {
        var body = "제33조(공개공지확보)① 영 제27조의2 제1항 및 제2항에 따라 바닥면적의 합계가 5천 제곱미터이상으로서 공개공지 10퍼센트를 확보하여야 하는 " +
                   "건축물의 용도는 다음 각호와 같다. <개정 2009. 1. 9., 2013. 12. 31.>1. 문화 및 집회시설2. 종교시설" +
                   "3. 판매시설(농수산물 유통 및 가격안정에 관한 법률 제2조의 규정에 의한 농수산물 유통시설을 제외 한다)4. 운수시설5. 업무시설" +
                   "② 영 제27조의2 제3항에 따라 공개공지에는 다음 각호에서 정하는 시설을 하여야 한다.1. 공개공지면적의 40퍼센트 이상을 식재를 할 것.";
        var text = new LawText("순천시 건축 조례", "", new List<Article> { new("33", "공개공지확보", body) });
        var std = OpenSpaceRatioResolver.Resolve(text);
        var rule = Assert.Single(std.Rules);
        Assert.Equal(0.10, rule.Ratio, 3);
        Assert.True(rule.Matches("업무시설"));
        Assert.True(rule.Matches("종교시설"));
        Assert.False(rule.Matches("공장"));
        Assert.Equal("순천시 건축 조례 제33조", std.Basis);
    }
}

using System.Text.Json;
using LawReview.Core.LawApi;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 참고 해석(해석례·국토부 질의회신·판례·행정심판례)과 바뀐 조문 조회 검증 — 계획 1단계 1-1.
///
/// 참고 해석은 **조문이 아니다**(검토 품질 원칙 1). 판정 근거가 아니라 "같은 질문에 정부·법원이
/// 어떻게 답했나"를 보여 주는 자료다. 픽스처는 2026-11-18 실응답이고 OC 키는 test로 바꿔 저장했다.
/// </summary>
public class ReferenceCaseTests
{
    private static JsonDocument Fixture(string name) => JsonDocument.Parse(File.ReadAllText(
        ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", name))));

    [Fact]
    public void 국토부_질의회신_검색을_읽는다()
    {
        using var doc = Fixture("search_molit_cgmexpc.json");
        var r = MolegClient.ParseReferenceSearch(ReferenceKind.MinistryReply, doc.RootElement);

        Assert.Equal(3, r.Items.Count);
        Assert.True(r.TotalCount > 3);   // 전체 건수 — 이번 쪽 건수가 아니다
        Assert.All(r.Items, c => Assert.Equal("국토교통부", c.Organ));
        Assert.All(r.Items, c => Assert.Matches(@"^\d{4}\.\d{2}\.\d{2}$", c.Date));
        Assert.All(r.Items, c => Assert.NotEmpty(c.Id));
        // 국토부 질의회신은 공개 열람 주소가 없다 — 키가 박힌 상세링크를 대신 쓰면 안 된다.
        Assert.All(r.Items, c => Assert.Equal("", c.Link));
    }

    [Fact]
    public void 판례_검색은_출처와_공개_주소를_준다()
    {
        using var doc = Fixture("search_prec.json");
        var r = MolegClient.ParseReferenceSearch(ReferenceKind.Precedent, doc.RootElement);

        Assert.NotEmpty(r.Items);
        Assert.All(r.Items, c => Assert.NotEmpty(c.Source));
        Assert.All(r.Items, c => Assert.StartsWith("https://www.law.go.kr/precInfoP.do?precSeq=", c.Link));
        Assert.All(r.Items, c => Assert.DoesNotContain("OC=", c.Link));
    }

    [Fact]
    public void 행정심판례_검색을_읽는다()
    {
        using var doc = Fixture("search_decc.json");
        var r = MolegClient.ParseReferenceSearch(ReferenceKind.AdminAppeal, doc.RootElement);

        Assert.Equal(3, r.Items.Count);
        Assert.All(r.Items, c => Assert.NotEmpty(c.Organ));   // 재결청
        Assert.All(r.Items, c => Assert.StartsWith("https://www.law.go.kr/LSW/deccInfoP.do?deccSeq=", c.Link));
    }

    [Fact]
    public void 한_건이면_객체로_와도_읽는다()
    {
        // 법제처 검색은 결과가 한 건이면 배열이 아니라 객체로 준다(건축HUB와 같은 버릇).
        using var doc = JsonDocument.Parse("""
            {"CgmExpc":{"totalCnt":"1","cgmExpc":{"법령해석일련번호":"77","안건명":"<strong>용도변경</strong> 시 주차장 설치",
             "안건번호":"건축정책과-1","해석기관명":"국토교통부","해석일자":"2020.01.02"}}}
            """);
        var r = MolegClient.ParseReferenceSearch(ReferenceKind.MinistryReply, doc.RootElement);

        var c = Assert.Single(r.Items);
        Assert.Equal("용도변경 시 주차장 설치", c.Title);   // 검색어 강조 태그는 지운다
        Assert.Equal(1, r.TotalCount);
    }

    [Fact]
    public void 해석례_본문은_질의요지_회답_이유로_나눈다()
    {
        using var doc = Fixture("svc_expc.json");
        var b = MolegClient.ParseReferenceBody(ReferenceKind.Interpretation, "340571", doc.RootElement);

        Assert.NotNull(b);
        Assert.Contains("건축법", b!.Question);
        Assert.StartsWith("이 사안의 경우", b.Answer);
        Assert.NotEmpty(b.Reason);
        Assert.Equal("2024.12.26", b.Case.Date);          // 본문은 20241226으로 온다 → 점 표기로 맞춘다
        Assert.Equal("법제처", b.Case.Organ);
        Assert.Equal("https://www.law.go.kr/expcInfoP.do?expcSeq=340571", b.Case.Link);
    }

    [Fact]
    public void 판례_본문은_판시사항_판결요지_참조조문을_준다()
    {
        using var doc = Fixture("svc_prec.json");
        var b = MolegClient.ParseReferenceBody(ReferenceKind.Precedent, "228505", doc.RootElement);

        Assert.NotNull(b);
        Assert.Equal("2021두48427", b!.Case.CaseNo);
        Assert.Equal("대법원", b.Case.Organ);
        Assert.NotEmpty(b.Question);
        Assert.Contains("건축법 제19조", b.RelatedLaws);
        Assert.DoesNotContain("<br", b.Reason);            // 판례 전문의 <br/>은 줄바꿈으로 바꾼다
        Assert.Contains("\n", b.Reason);
    }

    [Fact]
    public void 본문이_없는_판례는_null()
    {
        // 국세법령정보시스템 출처 판례는 검색에는 나오지만 본문 조회는 "일치하는 판례가 없습니다"뿐이다.
        using var doc = Fixture("svc_prec_missing.json");
        Assert.Null(MolegClient.ParseReferenceBody(ReferenceKind.Precedent, "619661", doc.RootElement));
    }

    [Fact]
    public void 행정심판례_본문은_PrecService로_와도_읽는다()
    {
        using var doc = Fixture("svc_decc.json");
        var b = MolegClient.ParseReferenceBody(ReferenceKind.AdminAppeal, "261473", doc.RootElement);

        Assert.NotNull(b);
        Assert.Contains("각하", b!.Answer);                 // 주문
        Assert.NotEmpty(b.Question);                        // 청구취지
        Assert.Equal("서울특별시행정심판위원회", b.Case.Organ);
        Assert.Equal("2017.05.29", b.Case.Date);
    }

    [Fact]
    public void 국토부_질의회신_본문을_읽는다()
    {
        using var doc = Fixture("svc_molit_cgmexpc.json");
        var b = MolegClient.ParseReferenceBody(ReferenceKind.MinistryReply, "8164", doc.RootElement);

        Assert.NotNull(b);
        Assert.NotEmpty(b!.Answer);
        Assert.Equal("국토교통부", b.Case.Organ);
        Assert.Equal("8164", b.Case.Id);
    }

    [Fact]
    public void 바뀐_조문을_법령별로_펼친다()
    {
        using var doc = Fixture("changes_jo.json");
        var (totalLaws, lawsOnPage, items) = MolegClient.ParseArticleChanges(doc.RootElement);

        Assert.Equal(19, totalLaws);                        // totalCnt는 법령 수다
        Assert.Equal(4, lawsOnPage);
        Assert.Equal(1 + 15 + 8 + 4, items.Count);          // 한 건이면 객체, 여럿이면 배열 — 둘 다 펼친다

        var first = items[0];
        Assert.Equal("교육공무원임용령", first.LawName);
        Assert.Equal("7의6", first.ArticleNo);              // "000706" = 제7조의6
        Assert.Equal("본조신설", first.ChangeReason);
        Assert.Equal("20261120", first.ArticleEffectiveDate);
        Assert.Contains(items, c => c.ArticleNo == "6" && c.LawName == "영유아보육법 시행령");
    }

    [Fact]
    public void 검색_주소는_종류별_target과_본문검색을_붙인다()
    {
        var client = new MolegClient(new HttpClient(), "k");

        var body = client.BuildReferenceSearchUri(ReferenceKind.MinistryReply, "용도변경", searchBody: true, display: 500, page: 0).ToString();
        Assert.Contains("target=molitCgmExpc", body);
        Assert.Contains("&search=2", body);
        Assert.Contains("display=100", body);               // 법제처 한 쪽 최대 100건
        Assert.Contains("page=1", body);

        // 검색어를 비우면 전체 목록(내려받아 둘 때) — query를 아예 붙이지 않는다.
        var all = client.BuildReferenceSearchUri(ReferenceKind.Precedent, "", searchBody: false, display: 100, page: 3).ToString();
        Assert.DoesNotContain("query=", all);
        Assert.DoesNotContain("search=2", all);
        Assert.Contains("target=prec", all);

        Assert.Contains("target=decc", client.BuildReferenceServiceUri(ReferenceKind.AdminAppeal, "1").ToString());
        Assert.Contains("regDt=20261117", client.BuildArticleChangeUri(new DateOnly(2026, 11, 17), 1, 100).ToString());
    }

    [Theory]
    [InlineData("20241226", "2024.12.26")]
    [InlineData("2024.12.26", "2024.12.26")]
    [InlineData("", "")]
    public void 날짜는_점_표기로_맞춘다(string raw, string expected)
        => Assert.Equal(expected, MolegClient.NormalizeCaseDate(raw));

    [Fact]
    public void 본문_정리는_줄바꿈_태그와_엔티티를_푼다()
        => Assert.Equal("【원고】 갑\n【피고】 을 &", MolegClient.CleanCaseText("  【원고】 갑<br/>【피고】 을 &amp; <b></b> "));
}

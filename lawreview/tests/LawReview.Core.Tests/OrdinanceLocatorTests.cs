using System.Net;
using System.Text;
using System.Text.Json;
using LawReview.Core.LawApi;
using LawReview.Core.Models;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 3-A 조례 위치 찾기 — 법제처 연계(모법 조문 → 지자체 조례 조문) → 별표 → 이름 검색.
/// 연계 픽스처는 2026-11-23 실응답(주차장법 제19조, 대전·수원 조례 27건)이다 — 자치구 조례·가지 조문·"전체" 연계가 섞여 있다.
/// </summary>
public class OrdinanceLocatorTests
{
    private static string LinkFixture() => File.ReadAllText(ChecklistTests.FindRepoFile(
        Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", "lnk_ordin_jo.json")));

    private static readonly ParentArticle ParkingLaw19 = new("001814", "19", "주차장법");

    private static IReadOnlyList<OrdinanceLink> Links()
    {
        using var doc = JsonDocument.Parse(LinkFixture());
        return MolegClient.ParseOrdinanceLinks(doc.RootElement).Items;
    }

    private static string OrdinanceJson(string name, string date, params (string No, string Title, string Body)[] articles) =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["LawService"] = new Dictionary<string, object>
            {
                ["자치법규기본정보"] = new Dictionary<string, string> { ["자치법규명"] = name, ["시행일자"] = date },
                ["조문"] = new Dictionary<string, object>
                {
                    ["조"] = articles.Select(a => new Dictionary<string, string>
                        { ["조문번호"] = a.No, ["조제목"] = a.Title, ["조내용"] = a.Body, ["조문여부"] = "Y" }).ToList(),
                },
            },
        });

    /// <summary>법제처 대신 답하는 처리기 — 주소를 보고 정해 둔 응답을 준다. 없으면 404.</summary>
    private sealed class FakeLaw : HttpMessageHandler
    {
        private readonly Func<string, (HttpStatusCode, string)?> _answer;
        public List<string> Requests { get; } = new();
        public FakeLaw(Func<string, (HttpStatusCode, string)?> answer) => _answer = answer;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = Uri.UnescapeDataString(request.RequestUri!.ToString());
            lock (Requests) Requests.Add(uri);
            var (status, body) = _answer(uri) ?? (HttpStatusCode.NotFound, "");
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static (OrdinanceLocator Locator, FakeLaw Fake) Locator(Func<string, (HttpStatusCode, string)?> answer)
    {
        var fake = new FakeLaw(answer);
        return (new OrdinanceLocator(new MolegClient(new HttpClient(fake), "test"), new OrdinanceLinkCache()), fake);
    }

    private static string IdOf(string ordinanceName) => Links().First(l => l.OrdinanceName == ordinanceName).OrdinanceId;

    [Fact]
    public void 연계_응답을_읽는다()
    {
        using var doc = JsonDocument.Parse(LinkFixture());
        var (items, total) = MolegClient.ParseOrdinanceLinks(doc.RootElement);
        Assert.Equal(27, total);
        Assert.Equal(27, items.Count);
        var dj = Assert.Single(items, l => l.OrdinanceName == "대전광역시 주차장 조례");
        Assert.Equal("제19조", dj.LawArticle);
        Assert.Equal("17", dj.ArticleNumber);
        Assert.Equal("조례", dj.Kind);
        Assert.Contains(items, l => l.OrdinanceArticle == "전체" && l.ArticleNumber is null);
        Assert.Contains(items, l => l.OrdinanceArticle == "제13조의6" && l.ArticleNumber == "13의6");
    }

    [Theory]
    [InlineData("84", "0084", null, "제84조")]
    [InlineData("27의2", "0027", "02", "제27조의2")]
    [InlineData("제5조의5", "0005", "05", "제5조의5")]
    public void 모법_조문_표기를_연계_인자로_바꾼다(string article, string jo, string? branch, string label)
    {
        Assert.Equal((jo, branch), MolegClient.LinkArticleCode(article));
        Assert.Equal(label, MolegClient.ArticleLabel(article));
    }

    [Theory]
    [InlineData("대전광역시 주차장 조례", "대전광역시", true)]
    [InlineData("대전광역시 대덕구 주차장 조례", "대전광역시", false)]      // 자치구 조례
    [InlineData("대전광역시 중구 주차장설치 및 관리 조례", "대전광역시", false)]
    [InlineData("서울특별시 주차장 설치 및 관리 조례", "서울특별시", true)]
    [InlineData("서울특별시 동대문구 주차장 설치 및 관리 조례", "서울특별시", false)]
    [InlineData("부산광역시 기장군 건축 조례", "부산광역시", false)]          // 광역시의 군
    [InlineData("수원시 주차장 조례", "수원시", true)]
    [InlineData("수원시청사 주차장 조례", "수원시", false)]
    [InlineData("가평군 군계획 조례", "가평군", true)]
    public void 그_지자체_자신의_조례만_받는다(string name, string authority, bool expected) =>
        Assert.Equal(expected, OrdinanceLocator.BelongsTo(name, authority));

    [Fact]
    public void 광역시는_자치구_조례를_빼고_본청_조례만_고른다()
    {
        var picked = OrdinanceLocator.Pick(Links(), "대전광역시").Select(l => l.OrdinanceName).Distinct().ToList();
        Assert.Equal(new[] { "대전광역시 주차장 조례" }, picked);
    }

    [Fact]
    public async Task 연계로_조례를_ID로_받고_연계_조문을_현행_본문에서_찾는다()
    {
        var djId = IdOf("대전광역시 주차장 조례");
        var (locator, fake) = Locator(uri =>
            uri.Contains("target=lnkLsOrdJo") ? (HttpStatusCode.OK, LinkFixture())
            : uri.Contains($"target=ordin&type=JSON&ID={djId}") ? (HttpStatusCode.OK, OrdinanceJson("대전광역시 주차장 조례", "20251226",
                ("001600", "부설주차장의 설치기준", "부설주차장의 설치기준은 별표 2와 같다."),
                ("001700", "부설주차장의 설치제한", "…"),
                ("001800", "장애인전용주차구역", "100분의 3 이상")))
            : null);

        var found = await locator.LocateAsync(ParkingLaw19, "대전광역시", _ => throw new InvalidOperationException("이름 검색까지 가면 안 된다"));

        var o = Assert.Single(found);
        Assert.True(o.ByLink);
        Assert.Equal("대전광역시 주차장 조례", o.Text.Name);
        Assert.Equal(new[] { "17" }, o.Linked.Select(a => a.Number));
        Assert.Equal("법제처 연계: 주차장법 제19조 → 대전광역시 주차장 조례 제17조", o.Trail);
        Assert.Single(fake.Requests, r => r.Contains("target=lnkLsOrdJo"));   // 27건 — 한 쪽
        Assert.Contains(fake.Requests, r => r.Contains("knd=001814") && r.Contains("JO=0019") && !r.Contains("JOBR"));
    }

    [Fact]
    public async Task 가지_조문의_연계와_현행_본문에_없는_조문은_뺀다()
    {
        // 수원: 제19조 연계 = 제15·17·18조의2·19조의3, 제19조의5·제19조의13 연계 = 제14조(가지 조문이라 제19조가 아니다).
        // 본문에 제18조의2·제19조의3이 없다고 하면(개정으로 없어진 것) 그 둘은 버린다.
        var swId = IdOf("수원시 주차장 조례");
        var (locator, _) = Locator(uri =>
            uri.Contains("target=lnkLsOrdJo") ? (HttpStatusCode.OK, LinkFixture())
            : uri.Contains($"ID={swId}") ? (HttpStatusCode.OK, OrdinanceJson("수원시 주차장 조례", "20991231",
                ("001400", "부설주차장의 설치기준", "별표 2"), ("001500", "설치기준의 특례", "…"), ("001700", "설치의 제한", "…")))
            : null);

        var o = Assert.Single(await locator.LocateAsync(ParkingLaw19, "수원시"));
        Assert.Equal(new[] { "15", "17" }, o.Linked.Select(a => a.Number));
        Assert.Contains("현행(20991231) 본문에서 다시 찾음", o.Trail);   // 연계 목록 시행일과 본문 시행일이 다르다
    }

    [Fact]
    public async Task 연계가_없으면_이름_검색으로_내려간다()
    {
        var (locator, _) = Locator(uri => uri.Contains("target=lnkLsOrdJo") ? (HttpStatusCode.OK, LinkFixture()) : null);
        var named = new LawText("세종특별자치시 주차장 조례", "20260101", new List<Article> { new("10", "설치기준", "…") });

        var o = Assert.Single(await locator.LocateAsync(ParkingLaw19, "세종특별자치시", _ => Task.FromResult<LawText?>(named)));
        Assert.False(o.ByLink);
        Assert.Empty(o.Linked);
        Assert.Equal("조례 이름 검색: 세종특별자치시 주차장 조례 (주차장법 제19조 연계 없음)", o.Trail);
    }

    [Fact]
    public async Task 연계_조회가_실패해도_이름_검색으로_검토를_잇는다()
    {
        var (locator, _) = Locator(_ => (HttpStatusCode.InternalServerError, ""));
        var named = new LawText("대전광역시 주차장 조례", "", new List<Article>());
        var o = Assert.Single(await locator.LocateAsync(ParkingLaw19, "대전광역시", _ => Task.FromResult<LawText?>(named)));
        Assert.Equal(OrdinanceLocator.RouteName, o.Route);
    }

    [Fact]
    public async Task 연계가_여러_쪽이면_모두_받는다()
    {
        static string Page(string name, string article, int total) => JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["lnkOrdJoSearch"] = new Dictionary<string, object>
            {
                ["law"] = new[] { new Dictionary<string, string>
                {
                    ["자치법규ID"] = "1", ["자치법규명"] = name, ["자치법규조번호"] = article, ["법령조번호"] = "제84조", ["자치법규종류"] = "조례",
                } },
                ["totalCnt"] = total.ToString(),
            },
        });
        var fake = new FakeLaw(uri =>
            uri.Contains("page=1&") ? (HttpStatusCode.OK, Page("가평군 군계획 조례", "제40조", 250))
            : uri.Contains("page=2&") ? (HttpStatusCode.OK, Page("대전광역시 도시계획 조례", "제45조", 250))
            : uri.Contains("page=3&") ? (HttpStatusCode.OK, Page("수원시 도시계획 조례", "제66조", 250))
            : null);
        var links = await new MolegClient(new HttpClient(fake), "test").GetOrdinanceLinksAsync("009419", "84");
        Assert.Equal(new[] { "가평군 군계획 조례", "대전광역시 도시계획 조례", "수원시 도시계획 조례" }, links.Select(l => l.OrdinanceName));
        Assert.Equal(3, fake.Requests.Count);
    }

    [Fact]
    public void 연계_조문이_가리킨_별표를_먼저_읽는다()
    {
        var located = new LocatedOrdinance(new LawText("가상시 주차장 조례", "", new List<Article>()), "가상시", "1",
            new List<Article> { new("14", "부설주차장의 설치기준", "부설주차장의 설치기준은 [별표 2]와 같다. 다만, 별표 3의 경우는 …") },
            ParentArticles.ParkingStandard, OrdinanceLocator.RouteLink);
        Assert.Equal(new[] { "2", "3" }, located.ReferencedAnnexes);

        var annexes = new[]
        {
            new Annex("1", "별표 1 주차요금", "서식", "a"),
            new Annex("4", "별표 5 교통약자", "서식", "b"),        // 수원처럼 번호와 제목 머리가 다르다 → 제목 머리(5)
            new Annex("2", "별표 2 부설주차장 설치기준", "서식", "c"),
            new Annex("3", "", "서식", "d"),
        };
        Assert.Equal(new[] { "c", "d", "a", "b" }, OrdinanceLocator.ReferencedFirst(annexes, located.ReferencedAnnexes).Select(a => a.Link));
    }

    [Fact]
    public void 건폐율은_연계_조문이면_제목이_달라도_읽고_용도지구_조문은_쓰지_않는다()
    {
        // 제목에 "용도지역"이 없는 조례 — 예전 방식(제목에 용도지역 + 건폐율)으로는 못 찾는다.
        var text = new LawText("가상군 군계획 조례", "", new List<Article>
        {
            new("45", "건폐율", "① 영 제84조제1항에 따른 건폐율은 다음 각 호와 같다.\n11. 준공업지역: 70퍼센트 이하\n12. 일반공업지역: 60퍼센트 이하"),
            new("46", "자연취락지구 안에서의 건폐율", "1. 자연취락지구: 60퍼센트 이하"),
        });
        Assert.Null(ZoningLimitResolver.Resolve(text, new[] { "일반공업지역" }).CoverageRatio);

        var located = new LocatedOrdinance(text, "가상군", "1", text.Articles, ParentArticles.Coverage, OrdinanceLocator.RouteLink);
        var lookup = ZoningLimitResolver.Resolve(located, null, new[] { "일반공업지역", "자연취락지구" });
        Assert.Equal(60, lookup.CoverageRatio);
        Assert.Equal("가상군 군계획 조례 제45조", lookup.CoverageBasis);
        Assert.Contains("법제처 연계", lookup.Trail);

        // 용도지구만 맞는 경우: 지구 조문은 연계여도 용도지역 값으로 쓰지 않는다.
        Assert.Null(ZoningLimitResolver.Resolve(located, null, new[] { "자연취락지구" }).CoverageRatio);
    }

    [Fact]
    public void 조례_조문은_연계와_제목이_함께_맞는_것을_먼저_고른다()
    {
        var text = new LawText("가상시 건축 조례", "", new List<Article>
        {
            new("5", "건축위원회의 설치", "…"),
            new("7", "기능 및 절차 등", "심의사항은 다음과 같다. … 심의사항 …"),
            new("9", "회의", "심의사항을 …"),
            new("30", "건축위원회 수당", "…"),
        });
        var linked = new List<Article> { text.Articles[0], text.Articles[1], text.Articles[2] };

        // 제목이 맞는 조문(5·30) 중 연계된 5만
        Assert.Equal(new[] { "5" }, ReviewEngine.PickOrdinanceArticles(text, linked, "심의|건축위원회", "심의사항").Select(a => a.Number));
        // 제목이 아무것도 안 맞으면 연계 조문 안에서 본문 낱말이 가장 많은 조문
        Assert.Equal(new[] { "7" }, ReviewEngine.PickOrdinanceArticles(text, linked, "없는낱말", "심의사항").Select(a => a.Number));
        // 본문 낱말도 없으면 연계 조문(3개까지)
        Assert.Equal(new[] { "5", "7", "9" }, ReviewEngine.PickOrdinanceArticles(text, linked, "없는낱말", null).Select(a => a.Number));
        // 연계가 없으면 지금까지처럼 제목
        Assert.Equal(new[] { "5", "30" }, ReviewEngine.PickOrdinanceArticles(text, null, "심의|건축위원회", "심의사항").Select(a => a.Number));
    }

    [Fact]
    public void 모법_조문_표기를_읽는다()
    {
        Assert.Same(ParentArticles.Coverage, ParentArticles.Parse("009419:84"));
        Assert.Equal("건축법 시행령 제5조의5", ParentArticles.Parse("002118:5의5")!.Label);
        Assert.Null(ParentArticles.Parse("009419"));
        Assert.Null(ParentArticles.Parse(null));
    }

    [Fact]
    public void 체크리스트의_지자체_조례_근거는_모두_받은_모법_조문이_있다()
    {
        var list = ChecklistLoader.Load(ChecklistTests.FindRepoFile(Path.Combine("src", "LawReview.Core", "checklists", "standard.json")));
        var ordinances = list.SelectMany(i => i.Basis).Where(b => b.Target == LawTarget.Ordinance && b.LawName.Contains("{시}")).ToList();
        Assert.NotEmpty(ordinances);
        Assert.All(ordinances, b => Assert.Contains(ParentArticles.Parse(b.Parent), ParentArticles.All));
    }

    [Fact]
    public void 조례_이름의_지자체를_정한다()
    {
        var p = new ProjectInput { Province = "경기도", City = "성남시 분당구" };
        Assert.Equal("성남시", ReviewEngine.AuthorityOf("{시} 건축 조례", "성남시 건축 조례", p));
        Assert.Equal("성남시 분당구", ReviewEngine.AuthorityOf("{구} 조례", "성남시 분당구 조례", p));
        Assert.Equal("경기도", ReviewEngine.AuthorityOf("경기도 건축 조례", "경기도 건축 조례", p));
    }
}

using System.Text.RegularExpressions;
using LawReview.Core.Entry;
using LawReview.Core.LandUse;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 체크리스트 여섯 줄(11-29 사용자 지시) — 지목 · 도로 접면 · 교육환경보호구역 · 군사 관련 구역 · 승강기 · 다중이용업소.
/// Fixtures/site_laws/*.txt는 법제처 현행 원문(2026-11-29 조회)의 해당 조문 그대로다 — 숫자 · 호 번호를 이 원문에서 읽는지 본다.
/// </summary>
public class SiteCardsTests
{
    private static readonly Dictionary<string, Dictionary<string, string>> Dumps = new();

    /// <summary>점검용 덤프(--dump-article)의 "### 제N조(…)" 아래 본문.</summary>
    private static string Body(string lawId, string no)
    {
        if (!Dumps.TryGetValue(lawId, out var map))
        {
            var text = File.ReadAllText(ChecklistTests.FindRepoFile(
                Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", "site_laws", lawId + ".txt"))).Replace("\r\n", "\n");
            map = new();
            foreach (var part in text.Split("\n### ").Skip(1))
            {
                var m = Regex.Match(part, @"^제(\d+(?:의\d+)?)조");
                if (m.Success) map[m.Groups[1].Value] = part[(part.IndexOf('\n') + 1)..].Trim();
            }
            Dumps[lawId] = map;
        }
        return map[no];
    }

    private static SiteTexts Texts() => new(
        Body(SiteTexts.JimokDecreeId, "58"), Body(SiteTexts.FarmActId, "34"), Body(SiteTexts.ForestActId, "14"), Body(SiteTexts.PlanActId, "56"),
        Body(SiteTexts.SchoolActId, "8"), Body(SiteTexts.SchoolActId, "9"), Body(SiteTexts.MultiUseDecreeId, "2"), Body(SiteTexts.MultiUseRuleId, "2"),
        Body(SiteTexts.MilitaryActId, "13"), Body(SiteTexts.MilitaryDecreeId, "13"),
        Body(SiteTexts.BuildingActId, "44"), Body(SiteTexts.BuildingDecreeId, "28"), Body(SiteTexts.BuildingActId, "64"), Body(SiteTexts.BuildingDecreeId, "89"));

    private static EntryFacts F(EntryWork work = EntryWork.신축, string use = "단독주택", double? area = 300, string[]? zones = null,
        string? category = "대", string? road = "중로각지", int? floors = 4, string? floor = null) =>
        new(work, use, area, 330, zones ?? new[] { "제2종일반주거지역" }, null, null, null, null, Floors: floors,
            Site: Texts(), SiteCategory: category, RoadSide: road, SiteYear: "2026", UnitFloorLabel: floor);

    // ── 지목 ──

    [Fact]
    public void 지목이_대이면_가능()
    {
        var c = SiteCards.Jimok(F())!;
        Assert.Equal(EntryLayout.O, c.Mark);
        Assert.Equal("가능 (대)", c.Result);
        Assert.Equal(EntryLayout.G기본, c.Group);
        Assert.Contains("영구적 건축물", c.Excerpt);   // 제58조 제8호 가목 원문
    }

    [Theory]
    [InlineData("답", "농지전용 필요")]
    [InlineData("전", "농지전용 필요")]
    [InlineData("임야", "산지전용허가 필요")]
    [InlineData("잡종지", "형질 변경 필요")]
    public void 건축물_부지가_아닌_지목은_해야_할_절차를_결론으로(string cat, string result)
    {
        var c = SiteCards.Jimok(F(category: cat))!;
        Assert.Equal(result, c.Result);
        Assert.Equal(EntryLayout.O, c.Mark);   // 원문으로 정해진 해야 할 것
    }

    [Fact]
    public void 공장용지는_시설_부지_지목이라_가능()
    {
        var c = SiteCards.Jimok(F(category: "공장용지"))!;
        Assert.Equal("가능 (공장용지)", c.Result);
    }

    [Fact]
    public void 지목은_용도변경에서_보지_않는다()
    {
        Assert.Null(SiteCards.Jimok(F(work: EntryWork.용도변경)));
        Assert.Equal("지목 확인", SiteCards.Jimok(F(category: ""))!.Result);
    }

    // ── 도로 접면 ──

    [Fact]
    public void 맹지는_안_됨_예외는_원문_단서로()
    {
        var c = SiteCards.Road(F(road: "맹지"))!;
        Assert.Equal(EntryLayout.X, c.Mark);
        Assert.Contains("2m 이상", c.Calc);          // 제44조① "2미터 이상"
        Assert.Contains("농막", c.Calc);             // 단서 3호
    }

    [Fact]
    public void 중로에_접하면_가능()
    {
        var c = SiteCards.Road(F(road: "중로각지"))!;
        Assert.Equal("가능 (중로각지)", c.Result);
        Assert.Equal(EntryLayout.G기본, c.Group);
    }

    [Fact]
    public void 세로가에_큰_건물이면_도로_너비를_확인한다()
    {
        var small = SiteCards.Road(F(road: "세로(가)", area: 500))!;
        Assert.Equal(EntryLayout.O, small.Mark);
        var big = SiteCards.Road(F(road: "세로(가)", area: 2500))!;   // 영 제28조② "2천 제곱미터" 이상
        Assert.Equal(EntryLayout.T, big.Mark);
        Assert.Contains("6m 이상", big.Verdict);
        Assert.Contains("4m 이상", big.Verdict);
        Assert.Equal(EntryLayout.T, SiteCards.Road(F(road: "세로(불)"))!.Mark);
    }

    // ── 교육환경보호구역 ──

    [Fact]
    public void 보호구역이_없으면_해당_없음()
    {
        var c = SiteCards.School(F(use: "노래연습장"));
        Assert.Equal("해당 없음", c.Result);
    }

    [Fact]
    public void 상대보호구역의_노래연습장은_단서의_호라_심의()
    {
        var c = SiteCards.School(F(use: "노래연습장", zones: new[] { "제2종일반주거지역", "상대보호구역" }));
        Assert.Equal("교육환경 심의 필요", c.Result);
        Assert.Contains("제24호", c.Verdict);   // 제9조 제24호 노래연습장업 — 단서 "제14호부터 제27호까지" 안
        Assert.Equal(EntryLayout.T, c.Mark);
    }

    [Fact]
    public void 절대보호구역의_단란주점은_금지()
    {
        var c = SiteCards.School(F(use: "단란주점", zones: new[] { "절대보호구역" }));
        Assert.Equal(EntryLayout.X, c.Mark);
        Assert.Contains("제26호", c.Verdict);
    }

    [Fact]
    public void 상대보호구역이라도_단서_밖의_호는_금지()
    {
        // 제12호 제한상영관 — 단서(제14호~제27호 · 제29호~제32호) 밖
        var c = SiteCards.School(F(use: "제한상영관", zones: new[] { "상대보호구역" }));
        Assert.Equal(EntryLayout.X, c.Mark);
        Assert.Contains("제12호", c.Verdict);
    }

    [Fact]
    public void 금지_목록에_없는_업종은_가능()
    {
        var c = SiteCards.School(F(use: "사무소", zones: new[] { "상대보호구역" }));
        Assert.Equal("금지 시설 아님", c.Result);
        Assert.Equal(EntryLayout.O, c.Mark);
    }

    // ── 군사 관련 구역 ──

    [Fact]
    public void 대공방어협조구역_신축은_높이_협의()
    {
        var c = SiteCards.Military(F(zones: new[] { "제2종일반주거지역", "대공방어협조구역" }));
        Assert.Equal(EntryLayout.T, c.Mark);
        Assert.Equal(EntryLayout.G규모, c.Group);
        Assert.Contains("수평조준선", c.Calc);   // 영 제13조④
    }

    [Fact]
    public void 대공방어협조구역의_용도변경은_협의_대상_아님_보호구역은_협의()
    {
        Assert.Equal("협의 대상 아님", SiteCards.Military(F(work: EntryWork.용도변경, zones: new[] { "대공방어협조구역" })).Result);
        // 법 제13조①1호 "건축물의 신축ㆍ증축 또는 공작물의 설치와 건축물의 용도변경"
        Assert.Equal(EntryLayout.T, SiteCards.Military(F(work: EntryWork.용도변경, zones: new[] { "제한보호구역" })).Mark);
        Assert.Equal("해당 없음", SiteCards.Military(F()).Result);
    }

    // ── 승강기 ──

    [Theory]
    [InlineData(5, 3000.0, "설치 의무 없음")]
    [InlineData(7, 1500.0, "설치 의무 없음")]
    [InlineData(7, 2500.0, "승강기 설치")]
    [InlineData(6, 2500.0, "승강기 설치 (직통계단 예외 있음)")]
    public void 승강기는_제64조의_층수와_연면적으로(int floors, double area, string result)
    {
        var c = SiteCards.Elevator(F(floors: floors, area: area))!;
        Assert.Equal(result, c.Result);
        Assert.Equal(EntryLayout.G추가, c.Group);
    }

    [Fact]
    public void 층수가_없으면_층수_누락()
    {
        Assert.Equal("층수 누락", SiteCards.Elevator(F(floors: null))!.Result);
        Assert.Null(SiteCards.Elevator(F(work: EntryWork.용도변경)));
    }

    // ── 다중이용업소 ──

    [Fact]
    public void 일반음식점은_영업장_100제곱미터부터()
    {
        Assert.Equal("다중이용업 아님", SiteCards.MultiUse(F(work: EntryWork.용도변경, use: "일반음식점", area: 90, floor: "2")).Result);
        var c = SiteCards.MultiUse(F(work: EntryWork.용도변경, use: "일반음식점", area: 120, floor: "2"));
        Assert.Equal("안전시설 설치 대상", c.Result);
        Assert.Contains("제1호 가.", c.Calc);          // 같은 말이 든 제1의2호(공유주방)가 아니라 제1호 가목
        Assert.DoesNotContain("공유주방", c.Calc);
    }

    [Fact]
    public void 지하층_음식점은_66제곱미터부터_1층은_출입구_예외()
    {
        Assert.Equal("안전시설 설치 대상", SiteCards.MultiUse(F(work: EntryWork.용도변경, use: "휴게음식점", area: 70, floor: "지하1")).Result);
        var ground = SiteCards.MultiUse(F(work: EntryWork.용도변경, use: "휴게음식점", area: 150, floor: "1"));
        Assert.Equal(CardStatus.조건부, ground.Status);
        Assert.Contains("출입구", ground.Result);
    }

    [Fact]
    public void 노래연습장과_키즈카페는_대상_만화카페_작은_곳은_제외()
    {
        Assert.Equal("안전시설 설치 대상", SiteCards.MultiUse(F(use: "노래연습장")).Result);
        Assert.Equal("안전시설 설치 대상", SiteCards.MultiUse(F(use: "키즈카페")).Result);   // 시행규칙 제2조 제5호
        Assert.Equal("다중이용업 아님", SiteCards.MultiUse(F(use: "만화카페", area: 40)).Result);   // 50㎡ 미만 제외
        Assert.Equal("다중이용업 아님", SiteCards.MultiUse(F(use: "사무소")).Result);
        Assert.Equal("수용인원으로 정함", SiteCards.MultiUse(F(use: "보습학원")).Result);
    }

    // ── 배치 ──

    [Fact]
    public void 여섯_줄이_각_묶음에_들어간다()
    {
        var rows = EntryLayout.Arrange(Array.Empty<JudgmentCard>(), F(zones: new[] { "대공방어협조구역" }), null, Array.Empty<ChecklistItem>());
        string GroupOf(string id) => rows.Single(r => r.Id == id).Group;
        Assert.Equal(EntryLayout.G기본, GroupOf(SiteCards.IdJimok));
        Assert.Equal(EntryLayout.G기본, GroupOf(SiteCards.IdRoad));
        Assert.Equal(EntryLayout.G기본, GroupOf(SiteCards.IdSchool));
        Assert.Equal(EntryLayout.G규모, GroupOf(SiteCards.IdMilitary));
        Assert.Equal(EntryLayout.G추가, GroupOf(SiteCards.IdElevator));
        Assert.Equal(EntryLayout.G추가, GroupOf(SiteCards.IdMultiUse));
    }

    [Fact]
    public void 토지특성은_가장_최근_연도_줄을_쓴다()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""
            {"landCharacteristicss":{"field":[
              {"stdrYear":"2024","lndcgrCodeNm":"대","roadSideCodeNm":"소로각지","ladUseSittnNm":"상업용"},
              {"stdrYear":"2026","lndcgrCodeNm":"대","roadSideCodeNm":"중로각지","ladUseSittnNm":"주상용"},
              {"stdrYear":"2025","lndcgrCodeNm":"대","roadSideCodeNm":"중로한면","ladUseSittnNm":"상업용"}]}}
            """);
        var c = VworldClient.ParseLandCharacteristics(doc.RootElement)!;
        Assert.Equal("2026", c.Year);
        Assert.Equal("중로각지", c.RoadSide);
        Assert.Equal("주상용", c.UseSituation);
        using var empty = System.Text.Json.JsonDocument.Parse("{}");
        Assert.Null(VworldClient.ParseLandCharacteristics(empty.RootElement));
    }
}

using LawReview.Core.Entry;
using LawReview.Core.LandUse;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>공개 입구(건축주·중개사) 판정 카드 — 원문으로 정해지는 것만 판정하고 나머지는 건축사 확인 필요.</summary>
public class EntryCardsTests
{
    private static EntryFacts Facts(EntryWork work, string use = "제2종 근린생활시설", double? area = 330,
        string[]? zones = null, ZoningLimitLookup? limits = null, ParkingStandard? parking = null, BuildingRegister? reg = null) =>
        new(work, use, area, 1000, zones ?? new[] { "제2종일반주거지역" }, null, limits, reg, parking);

    private static ZoningLimitLookup Limits() => new()
    {
        CoverageRatio = 60, CoverageBasis = "가상시 도시계획 조례 제50조",
        FloorAreaRatio = 200, FloorAreaBasis = "가상시 도시계획 조례 제55조", MatchedZone = "제2종일반주거지역",
    };

    private static ParkingStandard Std(string matched = "제2종 근린생활시설") =>
        new() { AreaPerSpace = 134, MatchedUse = matched, Basis = "가상시 주차장 조례 [별표 2]" };

    private static readonly Lazy<UseCatalog> Catalog = new(() => UseCatalog.Parse(File.ReadAllText(ChecklistTests.FindRepoFile(
        Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", "bldg_decree_annex1.txt")))));

    [Fact]
    public void 용도_분류_카드는_원문의_목과_바뀐_까닭을_보인다()
    {
        var d = Catalog.Value.Resolve("휴게음식점", 350);
        var f = Facts(EntryWork.신축, use: "휴게음식점", area: 350) with { Classification = d };
        var c = EntryCards.Build(f).Single(x => x.Id == "use");
        Assert.Equal(CardStatus.분류, c.Status);
        Assert.Equal("제4호 제2종 근린생활시설 아목", c.Verdict);
        Assert.Equal("건축법 시행령 [별표 1] 제4호아목", c.Basis);
        Assert.Contains("300㎡ 미만", c.Calc);
        Assert.False(c.NeedsArchitect);
        Assert.Equal("제2종 근린생활시설(휴게음식점)", f.ZoneUse);
        Assert.Equal("제2종 근린생활시설", f.ParkingUse);
    }

    [Fact]
    public void 원문에_없는_업종은_분류하지_않고_건축사에게_넘긴다()
    {
        var f = Facts(EntryWork.용도변경, use: "카페") with { Classification = Catalog.Value.Resolve("카페", 50) };
        var c = EntryCards.Build(f).Single(x => x.Id == "use");
        Assert.Equal(CardStatus.확인필요, c.Status);
        Assert.True(c.NeedsArchitect);
        Assert.Equal("카페", f.ZoneUse);   // 분류가 없으면 입력 그대로
    }

    [Fact]
    public void 주차_설치기준_줄에_호_이름이_있으면_대수를_확정한다()
    {
        var d = Catalog.Value.Resolve("일반음식점", 330);
        var f = Facts(EntryWork.신축, use: "일반음식점", parking: Std("제1종 근린생활시설, 제2종 근린생활시설, 숙박시설")) with { Classification = d };
        var c = EntryCards.Build(f).Single(x => x.Id == "parking");
        Assert.Equal(CardStatus.산정, c.Status);
        Assert.False(c.NeedsArchitect);
    }

    [Theory]
    [InlineData("신축", EntryWork.신축)]
    [InlineData(" 용도변경 ", EntryWork.용도변경)]
    [InlineData("리모델링", null)]
    public void 공사_종류는_세_가지만_받는다(string s, EntryWork? expected) => Assert.Equal(expected, EntryCards.ParseWork(s));

    [Fact]
    public void 용도변경은_다섯_장이고_아직_없는_칸은_준비_중이다()
    {
        var cards = EntryCards.Build(Facts(EntryWork.용도변경, parking: Std()));
        Assert.Equal(new[] { "use", "zone", "procedure", "parking", "violation", "septic" }, cards.Select(c => c.Id));
        Assert.All(cards.Where(c => c.Id is "procedure" or "septic"), c => Assert.Equal(CardStatus.준비중, c.Status));
        Assert.All(cards, c => Assert.True(c.NeedsArchitect));   // 용도변경 주차는 기존 기준과 비교해야 한다
    }

    [Fact]
    public void 위반건축물은_공개_조회에_없어_확인_필요다()
    {
        var v = EntryCards.Build(Facts(EntryWork.용도변경)).Single(c => c.Id == "violation");
        Assert.Equal(CardStatus.확인필요, v.Status);
        Assert.True(v.NeedsArchitect);
    }

    [Fact]
    public void 용도지역_규칙을_못_읽으면_판정하지_않는다()
    {
        var z = EntryCards.Build(Facts(EntryWork.신축)).Single(c => c.Id == "zone");
        Assert.Equal(CardStatus.확인필요, z.Status);
        Assert.True(z.NeedsArchitect);
    }

    [Fact]
    public void 건폐율_용적률은_원문_한도로_최대_면적을_셈한다()
    {
        var c = EntryCards.Build(Facts(EntryWork.신축, limits: Limits())).Single(x => x.Id == "limits");
        Assert.Equal(CardStatus.산정, c.Status);
        Assert.Contains("1,000㎡ × 60% = 600㎡", c.Calc);
        Assert.Contains("1,000㎡ × 200% = 2,000㎡", c.Calc);
        Assert.Contains("제50조", c.Basis);
        Assert.False(c.NeedsArchitect);
    }

    [Fact]
    public void 지구단위계획구역이면_건축사_확인_필요를_붙인다()
    {
        var c = EntryCards.Build(Facts(EntryWork.신축, zones: new[] { "제2종일반주거지역", "지구단위계획구역" }, limits: Limits()))
            .Single(x => x.Id == "limits");
        Assert.True(c.NeedsArchitect);
        Assert.Contains("지구단위계획 지침 확인 필요", c.Calc);
    }

    [Fact]
    public void 신축_주차는_설치기준과_면적으로_대수를_센다()
    {
        var c = EntryCards.Build(Facts(EntryWork.신축, parking: Std())).Single(x => x.Id == "parking");
        Assert.Equal(CardStatus.산정, c.Status);
        Assert.Contains("134㎡당 1대 → 2대", c.Verdict);      // 330 / 134 = 2.46 → 2대
        Assert.False(c.NeedsArchitect);
    }

    [Fact]
    public void 설치기준의_용도가_입력과_다르면_대수를_확정하지_않는다()
    {
        var c = EntryCards.Build(Facts(EntryWork.신축, use: "사무소", parking: Std("업무시설"))).Single(x => x.Id == "parking");
        Assert.Equal(CardStatus.확인필요, c.Status);
        Assert.True(c.NeedsArchitect);
    }

    [Fact]
    public void 증축은_기존_건물을_빼고_남는_면적을_셈한다()
    {
        var reg = new BuildingRegister("1", new RegisterRecap { BuildingArea = 400, GrossFloorArea = 900, FarFloorArea = 800 },
            new List<RegisterBuilding> { new() { MainUse = "공장" } });
        var c = EntryCards.Build(Facts(EntryWork.증축, limits: Limits(), reg: reg)).Single(x => x.Id == "existing");
        Assert.Equal(CardStatus.산정, c.Status);
        Assert.Contains("600㎡ − 기존 400㎡ = 200㎡", c.Calc);
        Assert.Contains("2,000㎡ − 기존 800㎡ = 1,200㎡", c.Calc);
    }

    [Fact]
    public void 동과_층으로_대장의_해당_칸을_찾는다()
    {
        var b1 = new RegisterBuilding { DongName = "101동" };
        b1.Floors.Add(new RegisterFloor { DongName = "101동", Label = "지상2층", Number = 2, Use = "사무소", Area = 85 });
        b1.Floors.Add(new RegisterFloor { DongName = "101동", Label = "지하1층", Number = 1, Below = true, Use = "주차장", Area = 300 });
        var b2 = new RegisterBuilding { DongName = "102동" };
        b2.Floors.Add(new RegisterFloor { DongName = "102동", Label = "지상2층", Number = 2, Use = "학원", Area = 120 });
        var reg = new BuildingRegister("1", null, new List<RegisterBuilding> { b1, b2 });

        Assert.Equal(new[] { "사무소" }, EntryCards.UnitFloors(reg, "101", "2층").Select(f => f.Use));
        Assert.Equal(new[] { "주차장" }, EntryCards.UnitFloors(reg, "101", "지하1").Select(f => f.Use));
        Assert.Equal(new[] { "주차장" }, EntryCards.UnitFloors(reg, "", "B1").Select(f => f.Use));
        Assert.Equal(2, EntryCards.UnitFloors(reg, null, "2").Count);
        Assert.Empty(EntryCards.UnitFloors(reg, "101", ""));
    }
}

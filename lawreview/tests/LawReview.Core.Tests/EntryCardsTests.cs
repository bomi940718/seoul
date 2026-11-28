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
    public void 용도변경_체크리스트는_묶음_순서대로_줄을_세운다()
    {
        var cards = EntryCards.Build(Facts(EntryWork.용도변경, parking: Std()));
        Assert.Equal(new[] { "use", "zone", "change", "procedure", "documents", "designer", "limits", "parking", "accessible", "septic", "fire", "violation" }, cards.Select(c => c.Id));
        Assert.Equal(new[] { EntryCards.G입지, EntryCards.G입지, EntryCards.G절차, EntryCards.G절차, EntryCards.G절차, EntryCards.G절차, EntryCards.G규모, EntryCards.G설비, EntryCards.G설비, EntryCards.G설비, EngineCards.G소방, EntryCards.G건물 },
            cards.Select(c => c.Group));
        Assert.Equal(CardStatus.확인필요, cards.Single(c => c.Id == "septic").Status);       // 오수발생량 고시 원문 없이는 셈하지 않는다
        Assert.Equal(CardStatus.확인필요, cards.Single(c => c.Id == "accessible").Status);   // 편의증진법 원문 없이는 정하지 않는다
        Assert.Equal(CardStatus.해당없음, cards.Single(c => c.Id == "limits").Status);   // 용도변경은 보이기만
        Assert.True(cards.Single(c => c.Id == "parking").NeedsArchitect);              // 기존 기준과 비교해야 한다
        Assert.All(cards, c => Assert.False(string.IsNullOrEmpty(c.Law)));
    }

    [Fact]
    public void 높이_건축선은_지구단위계획구역일_때만_일조는_원문의_대상_지역일_때만_나온다()
    {
        const string art61 = "① 전용주거지역과 일반주거지역 안에서 건축하는 건축물의 높이는 …";
        var plain = EntryCards.Build(Facts(EntryWork.신축, zones: new[] { "일반상업지역" }) with { SunlightText = art61 });
        Assert.DoesNotContain(plain, c => c.Id is "heightline" or "sunlight" or "district");

        var res = EntryCards.Build(Facts(EntryWork.신축, zones: new[] { "제2종일반주거지역", "지구단위계획구역" }) with { SunlightText = art61 });
        Assert.Contains(res, c => c.Id == "district");
        Assert.Contains(res, c => c.Id == "heightline");
        Assert.Equal(CardStatus.적용, res.Single(c => c.Id == "sunlight").Status);

        // 원문을 못 받았으면 지역 이름을 짐작하지 않는다.
        Assert.DoesNotContain(EntryCards.Build(Facts(EntryWork.신축)), c => c.Id == "sunlight");
    }

    [Fact]
    public void 일조는_법_제61조_각_호의_높이_구간별_거리를_원문대로_싣는다()
    {
        // 2026-11-12 시행판 법 제61조① — 시행령 제86조①의 거리가 법 각 호로 옮겨졌다.
        const string art61 = "① 전용주거지역과 일반주거지역 안에서 건축하는 건축물은 일조 등의 확보를 위하여 정북방향(正北方向)의 인접 대지경계선으로부터 다음 각 호의 구분에 따른 범위에서 해당 지방자치단체의 조례로 정하는 거리 이상을 띄어 건축하여야 한다. <개정 2026.8.11>\n" +
                             "1. 높이 10미터 이하인 부분: 인접 대지경계선으로부터 1.5미터 이상\n2. 높이 10미터 초과 17미터 이하인 부분: 인접 대지경계선으로부터 5미터 이상\n" +
                             "3. 높이 17미터를 초과하는 부분: 인접 대지경계선으로부터 해당 건축물 각 부분 높이의 2분의 1 이상";
        var s = EntryCards.Build(Facts(EntryWork.신축, zones: new[] { "제2종일반주거지역" }) with { SunlightText = art61 }).Single(c => c.Id == "sunlight");
        Assert.Equal(CardStatus.적용, s.Status);
        Assert.False(s.NeedsArchitect);
        Assert.StartsWith("정북 인접 대지경계선에서 높이 10미터 이하인 부분: 1.5미터 이상", s.Verdict);
        Assert.Contains("· 높이 17미터를 초과하는 부분: 해당 건축물 각 부분 높이의 2분의 1 이상", s.Calc);
    }

    [Fact]
    public void 허용_조건이_다른_업종만_말하면_이_업종은_허용이다()
    {
        const string cond = "「건축법 시행령」별표 1 제4호의 제2종 근린생활시설(단란주점 및 안마시술소를 제외하고 다중생활시설은 너비 15미터 이상의 도로에 접한 대지에 건축하는 것에 한정한다)";
        var cafe = Facts(EntryWork.신축, use: "휴게음식점");
        Assert.Equal(new[] { "단란주점", "안마시술소", "다중생활시설" }, EntryCards.OthersOnly(cond, cafe));
        Assert.Empty(EntryCards.OthersOnly(cond, Facts(EntryWork.신축, use: "다중생활시설")));      // 그 업종이면 조건이 걸린다
        Assert.Empty(EntryCards.OthersOnly("제2종 근린생활시설(바닥면적의 합계가 1천제곱미터 미만인 것에 한정한다)", cafe));
        Assert.Empty(EntryCards.OthersOnly("제2종 근린생활시설 중 너비 12미터 이상인 도로에 접한 대지에 건축하는 것", cafe));
    }

    [Fact]
    public void 위반건축물은_중개사가_고른_대장_표시로_정한다()
    {
        // 공개 조회 자료에는 위반 표시가 없다 — 고르지 않으면 입력을 받는다(건축사 확인으로 넘기지 않는다).
        var unknown = EntryCards.Build(Facts(EntryWork.용도변경)).Single(c => c.Id == "violation");
        Assert.Equal(CardStatus.확인필요, unknown.Status);
        Assert.Equal("대장 표시 입력 필요", unknown.Result);
        Assert.False(unknown.NeedsArchitect);

        var art79 = "제79조(위반 건축물 등에 대한 조치 등)\n① 허가권자는 …\n② 허가권자는 제1항에 따라 허가나 승인이 취소된 건축물 또는 제1항에 따른 시정명령을 받고 이행하지 아니한 건축물에 대하여는 다른 법령에 따른 영업이나 그 밖의 행위를 허가ㆍ면허ㆍ인가ㆍ등록ㆍ지정 등을 하지 아니하도록 요청할 수 있다.\n③ …\n④ 허가권자는 제1항에 따른 시정명령을 하는 경우 국토교통부령으로 정하는 바에 따라 건축물대장에 위반내용을 적어야 한다. <개정 2013.3.23>";
        var texts = new ProcedureTexts(Violation79: art79);
        var none = EntryCards.Build(Facts(EntryWork.용도변경) with { Violation = "없음", Texts = texts }).Single(c => c.Id == "violation");
        Assert.Equal(CardStatus.해당없음, none.Status);
        Assert.Contains("건축물대장에 위반내용을 적어야 한다", none.Calc);
        Assert.DoesNotContain("<개정", none.Calc);

        var yes = EntryCards.Build(Facts(EntryWork.용도변경) with { Violation = "있음", Texts = texts }).Single(c => c.Id == "violation");
        Assert.Equal("시정 필요", yes.Result);
        Assert.Contains("영업이나 그 밖의 행위를 허가", yes.Calc);
        Assert.True(yes.NeedsArchitect);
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
    public void 지구단위계획구역이면_지구단위계획_줄에만_건축사_확인을_붙인다()
    {
        // 확인할 것은 지침 한 가지 — 건폐율·주차 줄은 "지침이 정하면 지침 기준" 안내만 두고, 건축사 확인은 지구단위계획 줄 하나(11-26).
        var cards = EntryCards.Build(Facts(EntryWork.신축, zones: new[] { "제2종일반주거지역", "지구단위계획구역" }, limits: Limits(), parking: Std()));
        var limits = cards.Single(x => x.Id == "limits");
        Assert.False(limits.NeedsArchitect);
        Assert.Contains("지침이 정하면 지침 기준", limits.Calc);
        Assert.False(cards.Single(x => x.Id == "parking").NeedsArchitect);
        var district = cards.Single(x => x.Id == "district");
        Assert.True(district.NeedsArchitect);
        Assert.Equal("지침 우선 적용", district.Result);
    }

    // ── 용도변경·증축 주차(주차장법 시행령 제6조④ · 별표 1 비고 5·7 현행 원문) ─────────────

    private static readonly Lazy<ParkingChangeRules> ParkingRules = new(() => ParkingChangeRules.Parse(
        File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", "parking_decree_art6.txt"))),
        File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", "parking_decree_annex1.txt")))));

    [Fact]
    public void 주차장법_시행령_제6조와_별표_비고를_원문에서_읽는다()
    {
        var r = ParkingRules.Value;
        Assert.True(r.Compare);
        Assert.Equal(5, r.OldYears);
        Assert.Equal(1000, r.OldMaxArea);
        Assert.Contains("위락시설", r.OldExcluded);
        Assert.True(r.PartOnly);
        Assert.Equal(5, r.WholeAreaRow);
        Assert.True(r.UnderOneZero);
        Assert.True(r.Officetel);
        Assert.True(r.ExcludedTarget("위락시설", new[] { "유흥주점" }));
        Assert.True(r.ExcludedTarget("문화 및 집회시설", new[] { "공연장" }));
        Assert.False(r.ExcludedTarget("문화 및 집회시설", new[] { "전시장" }));     // "문화 및 집회시설 중 공연장ㆍ집회장ㆍ관람장"만
        Assert.False(r.ExcludedTarget("제2종 근린생활시설", new[] { "휴게음식점" }));
    }

    private static EntryFacts Change(double area, string approval, double gross, double perBefore = 100) =>
        Facts(EntryWork.용도변경, use: "휴게음식점", area: area, parking: Std("제1종 근린생활시설, 제2종 근린생활시설, 숙박시설"),
            reg: new BuildingRegister("1", null, new List<RegisterBuilding> { new() { DongName = "", MainUse = "업무시설", ApprovalDate = approval, GrossFloorArea = gross } }))
        with
        {
            Classification = Catalog.Value.Resolve("휴게음식점", area),
            Before = new[] { new BeforeUse("공공업무시설", Catalog.Value.Classes.Where(c => c.Name == "업무시설").ToList()) },
            ParkingBefore = new ParkingStandard { AreaPerSpace = perBefore, MatchedUse = "업무시설", Basis = "가상시 주차장 조례 [별표 2]" },
            ParkingChange = ParkingRules.Value,
        };

    [Fact]
    public void 용도변경_주차는_변경_후_대수에서_변경_전_대수를_뺀다()
    {
        // 350㎡: 휴게음식점 134㎡당 1대 → 2.61 → 3대, 업무시설 100㎡당 1대 → 3.5 → 4대 → 추가 없음(대장 연면적 2만㎡ — ④1호 면제 아님)
        var none = EntryCards.Build(Change(350, "1990-05-01", 20000)).Single(c => c.Id == "parking");
        Assert.Equal(CardStatus.산정, none.Status);
        Assert.Equal("추가 설치 없음", none.Result);
        Assert.Contains("추가 확보 = 변경 후 3대 − 변경 전 4대", none.Calc);
        Assert.Contains("연면적 20,000㎡ ≥ 1,000㎡", none.Calc);
        Assert.False(none.NeedsArchitect);

        // 변경 전 기준이 더 느슨하면(300㎡당 1대 → 1.17 → 1대) 그 차이만큼 — 3 − 1 = 2대
        var more = EntryCards.Build(Change(350, "1990-05-01", 20000, perBefore: 300)).Single(c => c.Id == "parking");
        Assert.Equal("2대 추가 설치", more.Result);
    }

    [Fact]
    public void 사용승인_5년이_지난_연면적_1천제곱미터_미만_건물은_추가_확보_없이_바꾼다()
    {
        var c = EntryCards.Build(Change(350, "2001-03-02", 800, perBefore: 300)).Single(x => x.Id == "parking");
        Assert.Equal("추가 설치 없음", c.Result);
        Assert.Contains("제6조④1호", c.Verdict);
        Assert.Contains("연면적 800㎡ < 1,000㎡", c.Calc);
    }

    [Fact]
    public void 증축_주차는_증축하는_부분에만_설치기준을_적용한다()
    {
        var f = Facts(EntryWork.증축, area: 400, parking: Std()) with { ParkingChange = ParkingRules.Value };
        var c = EntryCards.Build(f).Single(x => x.Id == "parking");
        Assert.Equal(CardStatus.산정, c.Status);
        Assert.Equal("증축 부분 3대 이상 설치", c.Result);                 // 400 / 134 = 2.99 → 3대
        Assert.Contains("별표 1 비고 5", c.Calc);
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

using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 3-B 용도 분류 — 건축법 시행령 [별표 1] 현행 원문(2026-11-10 개정, 2026-11-12 시행, 법제처 본문 응답의 별표내용)을 읽는다.
/// 용도 목록·면적 기준·바뀌는 목은 모두 원문에서 나온다(코드에 목록 없음).
/// </summary>
public class UseCatalogTests
{
    private static readonly Lazy<UseCatalog> Shared = new(() => UseCatalog.Parse(File.ReadAllText(ChecklistTests.FindRepoFile(
        Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", "bldg_decree_annex1.txt"))), "20261112"));

    private static UseCatalog Catalog => Shared.Value;

    [Fact]
    public void 호와_목과_면적_기준을_원문에서_읽는다()
    {
        Assert.Contains("[별표 1]", Catalog.Source);
        Assert.Equal(29, Catalog.Classes.Count);
        Assert.Equal("제2종 근린생활시설", Catalog.Classes[3].Name);
        Assert.Equal("교육연구시설", Catalog.Classes[9].Name);              // 괄호(제외)는 이름에서 뺀다
        Assert.Contains("제2종 근린생활시설에 해당하는 것은 제외한다", Catalog.Classes[9].Head);

        var factory = Assert.Single(Catalog.Classes[16].Items);              // 제17호 공장 — 목이 없다
        Assert.Equal("", factory.Mark);
        Assert.StartsWith("물품의 제조", factory.Text);
        Assert.StartsWith("주유소", Catalog.Classes[18].Items[0].Text);     // 제19호는 머리말 아래 가목부터

        var limited = Catalog.Items.Where(i => i.ClassNo is 3 or 4 && i.Limit is not null).ToList();
        Assert.Equal(21, limited.Count);                                     // 제1종 8개(가·나·마·바·아·자·차·카) + 제2종 13개
        Assert.Equal(300, Catalog.Find("3-나")!.Limit!.Value);
        Assert.Equal("미만", Catalog.Find("3-나")!.Limit!.Relation);
        Assert.Equal("이상", Catalog.Find("4-아")!.Limit!.Relation);
        Assert.Equal(30, Catalog.Find("3-자")!.Limit!.Value);
        Assert.Equal(1000, Catalog.Find("3-가")!.Limit!.Value);             // "1천 제곱미터", 줄바꿈으로 "바 닥면적"
        Assert.Equal("통신용시설", Catalog.Find("3-아")!.Limit!.AppliesTo);  // 괄호 안 기준은 그 낱말에만
        Assert.True(Catalog.Find("4-너")!.Limit!.MoreConditions);
    }

    [Fact]
    public void 비고_제2호가목의_모두_합산을_읽는다()
    {
        Assert.Equal(new[] { "4-더" }, Catalog.AlwaysSummed);
        Assert.Contains("구분된 면적 단위", Catalog.AreaNote);
    }

    [Fact]
    public void 업종은_원문에_낱말_그대로_나오는_목만_찾는다()
    {
        Assert.Equal(new[] { "3-나", "4-아" }, Catalog.Search("휴게음식점").Exact.Select(i => i.Id));
        Assert.Equal(new[] { "3-자", "4-하", "14-나" }, Catalog.Search("사무소").Exact.Select(i => i.Id));   // 건강보험공단 사무소(3-바)는 아니다
        Assert.Equal(new[] { "16-마" }, Catalog.Search("무도학원").Exact.Select(i => i.Id));               // 학원 목의 제외 괄호 안은 찾지 않는다
        Assert.Equal(new[] { "3-가" }, Catalog.Search("소매점").Exact.Select(i => i.Id));                   // "일용품을 판매하는 소매점"
        var gosi = Catalog.Search("고시원");
        Assert.Empty(gosi.Exact);                                                                            // 원문은 "고시원업"
        Assert.Equal(new[] { "4-거" }, gosi.Partial.Select(i => i.Id));
        Assert.Equal(20, Catalog.Search("제2종 근린생활시설").Exact.Count);                                // 호 이름이면 그 호 전부(가목~버목)
    }

    [Theory]
    [InlineData("휴게음식점", 120, "3-나")]
    [InlineData("휴게음식점", 350, "4-아")]
    [InlineData("일반음식점", 120, "4-자")]
    [InlineData("사무소", 20, "3-자")]
    [InlineData("사무소", 100, "4-하")]
    [InlineData("사무소", 700, "14-나")]
    [InlineData("학원", 300, "4-카")]
    [InlineData("학원", 600, "10-라")]
    [InlineData("소매점", 1200, "7-다")]         // 판매시설 다목 "제3호가목에 해당하는 용도 … 제1종 근린생활시설에 해당하지 아니하는 것"
    [InlineData("공연장", 600, "5-가")]
    [InlineData("체력단련장", 600, "13-가")]
    [InlineData("단란주점", 200, "16-가")]
    [InlineData("동물병원", 400, "4-차")]
    [InlineData("제조업소", 600, "17")]          // 공장 "… 제2종 근린생활시설 … 등으로 따로 분류되지 아니한 것"
    public void 업종과_면적으로_원문의_목을_정한다(string use, double area, string expected)
    {
        var d = Catalog.Resolve(use, area);
        Assert.Equal(expected, d.Result?.Id);
    }

    [Fact]
    public void 원문에_없는_낱말은_정하지_않는다()
    {
        var cafe = Catalog.Resolve("카페", 50);
        Assert.Null(cafe.Result);
        Assert.Equal(UseDecision.NotFound, cafe.Status);
        var gosi = Catalog.Resolve("고시원", 100);
        Assert.Null(gosi.Result);
        Assert.Equal(UseDecision.Choose, gosi.Status);
        Assert.Single(gosi.Candidates);
    }

    [Fact]
    public void 고른_목이_기준을_넘으면_바꾸고_까닭을_적는다()
    {
        var d = Catalog.Decide(Catalog.Find("3-나")!, 350, "휴게음식점");
        Assert.Equal("4-아", d.Result!.Id);
        Assert.True(d.Switched);
        Assert.Equal(UseDecision.Changed, d.Status);
        Assert.Contains("300제곱미터 미만", d.Message);

        // 업무시설 나목은 근린생활시설에 해당하는 것을 뺀다 → 100㎡ 사무소는 제2종 하목
        var office = Catalog.Decide(Catalog.Find("14-나")!, 100, "사무소");
        Assert.Equal("4-하", office.Result!.Id);
    }

    [Fact]
    public void 단란주점은_나눠_써도_모두_합산한다()
    {
        var d = Catalog.Decide(Catalog.Find("4-더")!, 100, "단란주점",
            new[] { new UseFloor("2층", "단란주점", 60) });
        Assert.Equal(160, d.AreaUsed);
        Assert.Equal("16-가", d.Result!.Id);
        Assert.Contains(d.Notes, n => n.Contains("비고 제2호가목"));
    }

    [Fact]
    public void 같은_업종의_다른_칸은_합산하면_바뀔_때만_조건부로_알린다()
    {
        var d = Catalog.Decide(Catalog.Find("3-나")!, 120, "휴게음식점",
            new[] { new UseFloor("2층", "휴게음식점", 200) });
        Assert.Equal("3-나", d.Result!.Id);                // 나눠 쓰면 칸 단위(비고 제2호 본문)
        Assert.Equal(UseDecision.Conditional, d.Status);
        Assert.Contains(d.Notes, n => n.Contains("합산 320") && n.Contains("제4호"));

        var small = Catalog.Decide(Catalog.Find("3-나")!, 50, "휴게음식점", new[] { new UseFloor("2층", "휴게음식점", 100) });
        Assert.Equal(UseDecision.Decided, small.Status);   // 합산해도 150㎡ — 바뀌지 않으니 알릴 것이 없다
    }

    [Fact]
    public void 호_이름에_업종을_붙인_표기는_그_호_안에서_찾는다()
    {
        Assert.Equal("4-하", Catalog.Resolve("제2종근린생활시설(사무소)", 100).Result?.Id);
        Assert.Equal("4-하", Catalog.Resolve("제2종 근린생활시설(사무소)", null).Result?.Id);
        Assert.Equal("14-나", Catalog.Resolve("제2종근린생활시설(사무소)", 700).Result?.Id);   // 면적 기준을 넘으면 그래도 바뀐다
        Assert.Equal("제2종 근린생활시설(사무소)", Catalog.Find("4-하")!.ZoneUse("제2종근린생활시설(사무소)"));
    }

    [Fact]
    public void 용도지역_판정에_넘기는_표기()
    {
        Assert.Equal("제2종 근린생활시설(일반음식점)", Catalog.Find("4-자")!.ZoneUse("일반음식점"));
        Assert.Equal("공장", Catalog.Find("17")!.ZoneUse("공장"));
        Assert.Equal("건축법 시행령 [별표 1] 제4호아목", Catalog.Find("4-아")!.Basis);
    }
}

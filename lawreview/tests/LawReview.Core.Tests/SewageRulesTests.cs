using LawReview.Core.Entry;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 정화조·오수(4-D) — 「건축물의 용도별 오수발생량 및 정화조 처리대상인원 산정방법」(기후에너지환경부 고시, 2025-10-01 시행) 별표와
/// 하수도법 시행령 제24조 현행 원문을 픽스처로 둔다.
/// </summary>
public class SewageRulesTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", name)));

    private static readonly Lazy<SewageRules> Rules = new(() => SewageRules.Parse(Fixture("sewage_notice_annex.txt"), "20251001")!);

    [Fact]
    public void 고시_별표의_용도_줄과_값을_읽는다()
    {
        var r = Rules.Value;
        var cafe = r.Find("휴게음식점")!;                                    // "휴게음식점 등"
        Assert.Equal("35 L/㎡", cafe.Values[0].Rate);
        Assert.Equal(35, cafe.Values[0].PerSqm);
        Assert.Equal(0.175, cafe.Values[0].PersonCoef);
        Assert.Equal(15, r.Find("사무소")!.Values[0].PerSqm);
        Assert.Equal(60, r.Find("일반음식점")!.Values[0].PerSqm);
        // 한 묶음에 값이 둘 — 급식시설 있음 30 L/㎡ / 없음 25 L/㎡
        var hospital = r.Find("요양병원")!;
        Assert.Equal(new double?[] { 30, 25 }, hospital.Values.Select(v => v.PerSqm).ToArray());
        Assert.Contains("마약진료소", hospital.Names);
        // 비고 칸의 "5L/㎡·일"은 값이 아니다.
        Assert.DoesNotContain(r.Rows, x => x.Names.StartsWith("330") || x.Group.Contains("도매시장"));
        // 대장 용도가 분류 이름이면 그 분류의 첫 줄
        Assert.Contains("공공청사", r.Find("공공업무시설")!.Names);
    }

    [Fact]
    public void 시행령_제24조의_하수처리구역_밖_기준을_원문에서_읽는다() =>
        Assert.Equal(2, SewageRules.OutsideThreshold(Fixture("sewer_decree_art24.txt")));

    [Fact]
    public void 휴게음식점_300제곱미터는_오수_10_5세제곱미터와_처리대상인원_52_5인이다()
    {
        var catalog = UseCatalog.Parse(Fixture("bldg_decree_annex1.txt"));
        var f = new EntryFacts(EntryWork.신축, "휴게음식점", 300, 500, new[] { "준주거지역" }, null, null, null, null,
            catalog.Resolve("휴게음식점", 300), Sewage: Rules.Value, SewerText: Fixture("sewer_decree_art24.txt"));
        var c = SewageCards.Row(f);
        Assert.Equal(CardStatus.산정, c.Status);
        Assert.Equal("오수 10.5㎥/일 · 부담금 확인", c.Result);               // 35 L/㎡ × 300㎡ — 조례를 안 넘겼으니 부담금은 확인
        Assert.Contains("처리대상인원 52.5인", c.Verdict);                     // N = 0.175 × 300
        Assert.True(c.NeedsArchitect);
        Assert.Contains("하수처리구역 밖 — 오수처리시설 (1일 10.5㎥ > 2㎥)", c.Calc);
        Assert.Contains("분류식하수관로로 연결 — 설치하지 않음", c.Calc);
    }

    private static readonly SewerChargeRule Seoul29 = new("서울특별시 하수도 사용 조례", "제29조", 10, true, null,
        "신축ㆍ증축ㆍ용도변경 등 각각의 행정행위로 인한 오수발생량이 10㎥/일 이상인 경우 전체 오수발생량");

    [Fact]
    public void 신축_10_5세제곱미터는_원인자부담금_부과_대상이고_단가는_공고()
    {
        var catalog = UseCatalog.Parse(Fixture("bldg_decree_annex1.txt"));
        var f = new EntryFacts(EntryWork.신축, "휴게음식점", 300, 500, new[] { "준주거지역" }, null, null, null, null,
            catalog.Resolve("휴게음식점", 300), Sewage: Rules.Value, SewerText: Fixture("sewer_decree_art24.txt"), SewerCharge: Seoul29);
        var c = SewageCards.Row(f);
        Assert.Equal("오수 10.5㎥/일 · 부담금 대상", c.Result);
        Assert.False(c.NeedsArchitect);
        Assert.Contains("원인자부담금 부과 대상 (10.5㎥/일)", c.Verdict);
        Assert.Contains("신축 오수량 10.5㎥/일 ≥ 10㎥/일 → 부과 대상 · 부과 오수량 10.5㎥/일(전체)", c.Calc);
        Assert.Contains("서울특별시 하수도 사용 조례 제29조", c.Basis);
    }

    [Fact]
    public void 신축_9세제곱미터는_원인자부담금_부과_대상_아님()
    {
        var catalog = UseCatalog.Parse(Fixture("bldg_decree_annex1.txt"));
        var f = new EntryFacts(EntryWork.신축, "사무소", 600, 900, new[] { "준주거지역" }, null, null, null, null,
            catalog.Resolve("사무소", 600), Sewage: Rules.Value, SewerText: Fixture("sewer_decree_art24.txt"), SewerCharge: Seoul29);
        var c = SewageCards.Row(f);                                           // 15 L/㎡ × 600㎡ = 9㎥/일
        Assert.Equal("오수 9㎥/일 · 부담금 없음", c.Result);
        Assert.Contains("신축 오수량 9㎥/일 < 10㎥/일 → 부과 대상 아님", c.Calc);
    }
}

using LawReview.Core.LawApi;
using LawReview.Core.Models;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 주차 비율 원문 자료 — 2026-11-23 법제처에서 받은 현행 원문을 그대로 옮겼다(조례 조문은 API 응답의 조내용 그대로).
/// 테스트는 이 원문에서 비율·대상 규모·끝수를 **읽어 내는지**를 본다. 숫자를 코드에 두지 않는다는 원칙의 검증이다.
/// </summary>
internal static class ParkingRatioFixtures
{
    public static LawText ParkingDecree() => new("주차장법 시행령", "20260828", Array.Empty<Article>(), new[]
    {
        new Annex("1", "부설주차장의 설치대상 시설물 종류 및 설치기준(제6조제1항 관련)", "별표", "", """
            비고
              8. 단독주택 및 공동주택 중 「주택건설기준 등에 관한 규정」이 적용되는 주택
              에 대해서는 같은 규정에 따른 기준을 적용한다.
              9. 승용차와 승용차 외의 자동차를 함께 주차하는 부설주차장의 경우에는 승용
              차 외의 자동차의 주차가 가능하도록 하여야 한다.
              10. 「장애인·노인·임산부 등의 편의증진 보장에 관한 법률 시행령」 제4조
              또는 「교통약자의 이동편의 증진법 시행령」 제12조에 따라 장애인전용 주
              차구역을 설치해야 하는 시설물에는 부설주차장 설치기준에 따른 부설주차장
              주차대수의 2퍼센트부터 4퍼센트까지의 범위에서 장애인의 주차수요를 고려
              하여 지방자치단체의 조례로 정하는 비율 이상을 장애인전용 주차구획으로 구
              분·설치해야 한다. 다만, 부설주차장의 설치기준에 따른 부설주차장의 주차대
              수가 10대 미만인 경우에는 그러하지 아니하다.
              11. 제6조제2항에 따라 지방자치단체의 조례로 부설주차장 설치기준을 강화 또
              는 완화하는 때에는 시설물의 시설면적·홀·타석·정원을 기준으로 한다.
            """),
    });

    public static LawText BfDecree() => new("장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률 시행령", "20261110",
        Array.Empty<Article>(), new[]
        {
            new Annex("2", "대상시설별 편의시설의 종류 및 설치기준(제4조관련)", "별표", "", """
                ┃(2) 장애인전용 주차구         │(가) 부설주차장에는 장애인전용 주차구역을 주차장법령이 정하                             ┃
                ┃역                            │는 설치비율에 따라 장애인의 이용이 편리한 위치에 구분·                                 ┃
                ┃                              │설치하여야 한다. 다만, 부설주차장의 주차대수가 10대 미만                                ┃
                ┃                              │인 경우를 제외하며, 산정된 장애인전용주차구역의 주차대수                                ┃
                ┃                              │중 소수점이하의 끝수는 이를 1대로 본다.                                                 ┃
                """),
        });

    public static LawText ParkingRules() => new("주차장법 시행규칙", "20260727", new[]
    {
        new Article("6", "노외주차장의 구조ㆍ설비기준", """
            ① 법 제6조제1항에 따른 노외주차장의 구조ㆍ설비기준은 다음 각 호와 같다. <개정 2026.7.27>
            13. 노외주차장의 주차단위구획은 평평한 장소에 설치하여야 한다. 다만, 경사도가 7퍼센트 이하인 경우로서 시장ㆍ군수 또는 구청장이 안전에 지장이 없다고 인정하는 경우에는 그러하지 아니하다.
            14. 노외주차장에는 제3조제1항제2호에 따른 확장형 주차단위구획을 주차단위구획 총수(평행주차형식의 주차단위구획 수는 제외한다)의 30퍼센트 이상 설치해야 하며, 환경친화적 자동차의 전용주차구획을 총주차대수의 100분의 5 이상 설치해야 한다.
            15. 주차대수 400대를 초과하는 규모의 노외주차장의 경우에는 …
            """),
        new Article("11", "부설주차장의 구조ㆍ설비기준", """
            ① 법 제6조제1항에 따른 부설주차장의 구조ㆍ설비기준에 대해서는 제5조제6호 및 제7호와 제6조제1항제1호부터 제8호까지ㆍ제10호ㆍ제12호ㆍ제13호ㆍ제15호 및 같은 조 제7항을 준용한다.
            ③ 제2항에 따른 건축물 외의 건축물(단독주택 및 다세대주택은 제외한다)의 부설주차장으로서 지하식 또는 건축물식 형태의 자주식주차장에는 …
            ④ 주차대수 50대 이상의 부설주차장에 설치되는 확장형 주차단위구역에 관하여는 제6조제1항제14호를 준용한다. <신설 2012.7.2>
            ⑤ 부설주차장의 총주차대수 규모가 8대 이하인 자주식주차장의 구조 및 설비기준은 …
            """),
    });

    public static LawText EcoDecree() => new("환경친화적 자동차의 개발 및 보급 촉진에 관한 법률 시행령", "20251001", new[]
    {
        new Article("18의5", "전용주차구역 및 충전시설의 설치 대상시설", """
            법 제11조의2제1항 각 호 외의 부분에서 "대통령령으로 정하는 시설"이란 다음 각 호에 해당하는 시설로서 「주차장법」에 따른 주차단위구획의 총 수(같은 법에 따른 기계식주차장의 주차단위구획의 수는 제외하며, 이하 "총주차대수"라 한다)가 50개 이상인 시설 중 환경친화적 자동차 보급현황ㆍ보급계획ㆍ운행현황 및 도로여건 등을 고려하여 특별시ㆍ광역시ㆍ특별자치시ㆍ도ㆍ특별자치도(이하 "시ㆍ도"라 한다)의 조례로 정하는 시설을 말한다. <개정 2022.1.25>
            1. 공공건물 및 공중이용시설로서 「건축법 시행령」 제3조의5 및 별표 1에 따른 용도별 건축물 중 다음 각 목의 시설
            가. 제1종 근린생활시설
            나. 제2종 근린생활시설
            다. 문화 및 집회시설
            라. 판매시설
            마. 운수시설
            바. 의료시설
            사. 교육연구시설
            아. 운동시설
            자. 업무시설
            차. 숙박시설
            카. 위락시설
            타. 자동차 관련 시설
            파. 방송통신시설
            하. 발전시설
            거. 관광 휴게시설
            2. 「건축법 시행령」 제3조의5 및 별표 1 제2호에 따른 공동주택 중 다음 각 목의 시설
            가. 100세대 이상의 아파트
            나. 기숙사
            3. 시ㆍ도지사, 시장ㆍ군수 또는 구청장이 설치한 「주차장법」 제2조제1호에 따른 주차장
            """),
        new Article("18의6", "전용주차구역의 설치기준", """
            ① 법 제11조의2제1항에 따라 설치해야 하는 환경친화적 자동차 전용주차구역(이하 "전용주차구역"이라 한다)의 수는 해당 시설의 총주차대수의 100분의 5 이상의 범위에서 시ㆍ도의 조례로 정한다. 다만, 2022년 1월 28일 전에 건축허가를 받은 시설(이하 "기축시설"이라 한다) 중 다음 각 호의 자가 소유하고 관리하는 기축시설(이하 "공공기축시설"이라 한다)이 아닌 기축시설의 경우에는 해당 시설의 총주차대수의 100분의 2 이상의 범위에서 시ㆍ도의 조례로 정한다.
            1. 국가, 지방자치단체, 공공기관 및 지방공기업
            2. 제18조의9제1항 각 호의 자
            ② 제1항에도 불구하고 다음 각 호의 어느 하나에 해당하는 경우에는 전용주차구역을 설치하지 않을 수 있다.
            ③ 제1항에 따라 전용주차구역의 설치 수를 산정할 때 소수점 이하는 반올림하여 계산한다.
            """),
    });

    public static OrdinanceSource DaejeonParking() => new("대전광역시 주차장 조례", new LawText("대전광역시 주차장 조례", "20251226", new[]
    {
        new Article("14", "장애인 전용주차구획의 설치 등",
            "제14조(장애인 전용주차구획의 설치 등)① 시행규칙 제4조제1항제8호에 따른 노상주차장에는 다음 각 호의 구분에 따라 장애인 전용주차구획을 설치하여야 한다.<개정 2023.10.6.>1. 주차대수 규모가 20대 이상 50대 미만인 경우: 1대 이상2. 주차대수 규모가 50대 이상인 경우: 주차대수의 100분의 3 이상② 시행규칙 제5조제8호에 따른 노외주차장의 주차대수 규모가 50대 이상인 경우에는 주차대수의 100분의 3 이상의 장애인 전용주차구획을 설치하여야 한다."),
        new Article("18", "장애인 전용주차구획의 설치기준 등",
            "제18조(장애인 전용주차구획의 설치기준 등)①「주차장법 시행령」 별표 1 비고 제10호에 따라 장애인 전용주차장을 설치하여야 하는 시설물에는 부설주차장 주차대수의 100분의 3 이상을 장애인 전용주차구획으로 구분하여 설치하여야 한다. 다만, 부설주차장의 주차대수가 10대 미만인 경우에는 그러하지 아니하다.② 장애인 전용주차구획의 세부기준은 「장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률 시행규칙」 별표 1에 따른다.<개정 2023.10.6.>"),
    }), Array.Empty<string>());

    public static OrdinanceSource SeoulParking() => new("서울특별시 주차장 설치 및 관리 조례", new LawText("서울특별시 주차장 설치 및 관리 조례", "20261001", new[]
    {
        new Article("14의3", "장애인 전용주차구획의 설치기준",
            "제14조의3(장애인 전용주차구획의 설치기준) 법 시행규칙 제4조제1항제8호에 따른 노상주차장에는 다음 각 호의 구분에 따라 장애인 전용주차구획을 설치하여야 한다. 이 경우 산정한 장애인 전용주차구획의 주차대수 중 소수점 이하의 끝수는 이를 한 대로 본다.1. 주차대수 규모가 20대 이상 50대 미만인 경우 : 한 면 이상2. 주차대수 규모가 50대 이상인 경우 : 주차대수의 3퍼센트 이상[본조신설 2016.1.7]"),
        new Article("25", "장애인전용주차구획의 설치기준 등",
            "제25조(장애인전용주차구획의 설치기준 등) ① 「장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률」 제17조에 따라 장애인전용주차구획을 설치하여야 하는 시설물에는 부설주차장의 설치기준에 따른 주차대수의 3퍼센트 이상을 장애인전용주차구획으로 구분ㆍ설치하여야 한다. 다만, 부설주차장의 설치기준에 따른 주차대수가 10대 미만인  경우에는 그러하지 아니한다. <개정 2020.7.16, 2025.3.27>"),
        new Article("25의2", "가족배려주차장 주차구획의 설치기준 등",
            "제25조의2(가족배려주차장 주차구획의 설치기준 등) ① 법 제6조제2항에 따라 주차대수 규모(기계식주차구획을 제외한다)가 30대 이상인 노상ㆍ노외ㆍ부설 주차장에는 총주차대수의 10% 이상을 가족배려주차장 주차구획으로 설치 한다.③ 확장형 주차구획을 설치하는 주차장에는 제1항에 따라 설치하는 가족배려주차장 주차구획의 50%이상을 확장형 주차구획으로 한다."),
    }), Array.Empty<string>());

    public static OrdinanceSource DaejeonEco() => new("대전광역시 환경친화적 자동차 보급 촉진 조례", new LawText("대전광역시 환경친화적 자동차 보급 촉진 조례", "20260410", new[]
    {
        new Article("4의2", "충전시설 및 전용주차구역의 설치대상 시설",
            "제4조의2(충전시설 및 전용주차구역의 설치대상 시설)① 「환경친화적 자동차의 개발 및 보급 촉진에 관한 법률 시행령」(이하 “영”이라 한다) 제18조의5에 따라 다음 각 호에 해당하는 시설로서 「주차장법」에 따른 주차단위구획의 총 수(같은 법에 따른 기계식주차장의 주차단위구획의 수는 제외한다)가 50개 이상인 시설은 환경친화적 자동차 충전시설 및 전용주차구역을 설치하여야 한다. <개정 2022.8.12.>1. 공공건물 및 공중이용시설로서 「건축법 시행령」제3조의5 및 별표 1에 따른 용도별 건축물 중 다음 각 목의 시설가. 제1종 근린생활시설나. 제2종 근린생활시설다. 문화 및 집회시설라. 판매시설마. 운수시설바. 의료시설사. 교육연구시설아. 운동시설자. 업무시설차. 숙박시설카. 위락시설타. 자동차 관련 시설파. 방송통신시설하. 발전시설거. 관광 휴계시설2. 「건축법 시행령」제3조의5 및 별표 1 제2호에 따른 공동주택 중 다음 각 목의 시설가. 100세대 이상의 아파트나. 기숙사3. 시장 또는 자치구청장이 설치한 「주차장법」제2조제1호에 따른 주차장"),
        new Article("4의3", "전용주차구역의 설치기준",
            "제4조의3(전용주차구역의 설치기준)① 영 제18조의6제1항 본문에서 “조례로 정하는 범위”란 100분의 5 이상을 말하며, 같은 항 단서에서 “조례로 정하는 범위”는 100분의 2 이상을 말한다. <개정 2026.4.10.>② 제1항에도 불구하고 관할 구청장이 전용주차구역을 설치하는 것이 불가능하거나 현저히 곤란하다고 인정하는 경우에는 전용주차구역을 설치하지 않을 수 있다."),
        new Article("4의4", "충전시설의 수량 및 설치 세부사항",
            "제4조의4(충전시설의 수량 및 설치 세부사항)① 영 제18조의7제2항 본문에서 “조례로 정하는 범위”란 100분의 5 이상을 말하며, 같은 항 단서에서 “조례로 정하는 범위”는 100분의 2 이상을 말한다."),
    }), Array.Empty<string>());

    public static OrdinanceSource GyeonggiEco() => new("경기도 환경친화적 자동차의 보급 및 이용 활성화를 위한 조례", new LawText("경기도 환경친화적 자동차의 보급 및 이용 활성화를 위한 조례", "20261012", new[]
    {
        new Article("9", "전용주차구역 및 충전시설 설치 대상시설",
            "제9조(전용주차구역 및 충전시설 설치 대상시설)① 법 제11조의2제1항에 따라 다음 각 호의 어느 하나에 해당하는 시설로서 「주차장법」에 따른 주차단위구획의 총 수(같은 법에 따른 기계식주차장의 주차단위구획의 수는 제외하며, 이하 “총주차대수”라 한다)가 50개 이상인 시설은 환경친화적 자동차 전용주차구역(이하 “전용주차구역”이라 한다) 및 충전시설을 설치하여야 한다.1. 영 제18조의5제1호 및 제2호에 따른 시설 <개정 2022.7.19.>2. 도지사 또는 시장ㆍ군수가 설치한 「주차장법」 제2조제1호에 따른 주차장"),
        new Article("10", "전용주차구역 설치기준",
            "제10조(전용주차구역 설치기준)① 제9조에 따라 설치해야 하는 전용주차구역의 수는 해당 시설의 총주차대수의 100분의 5 이상으로 한다. 다만, 2022년 1월 28일 전에 건축허가를 받은 시설(이하 “기축시설”이라 한다) 중 다음 각 호의 자가 소유하고 관리하는 기축시설이 아닌 기축시설의 경우에는 해당 시설의 총주차대수의 100분의 2 이상으로 한다.1. 국가, 지방자치단체, 공공기관 및 지방공기업"),
    }), Array.Empty<string>());

    public static OrdinanceSource SeoulEco() => new("서울특별시 환경친화적 자동차의 개발 및 보급 촉진에 관한 조례", new LawText("서울특별시 환경친화적 자동차의 개발 및 보급 촉진에 관한 조례", "20250519", new[]
    {
        new Article("7", "전용주차구역 및 충전시설 등에 대한 지원",
            "제7조(전용주차구역 및 충전시설 등에 대한 지원) ③ 제2항의 공유재산 제공에 따른 연간 사용료 및 대부료의 요율은 해당 재산평정가격의 1,000분의 10 이상으로 하고, 사용료 및 대부료는 100분의 80의 범위에서 경감할 수 있다."),
        new Article("7의3", "전용주차구역 및 충전시설 설치대상",
            "제7조의3(전용주차구역 및 충전시설 설치대상) ① 다음 각 호의 어느 하나에 해당하는 시설로서 「주차장법」에 따른 주차단위구획 총 수(같은 법에 따른 기계식주차장의 주차단위구획의 수는 제외하며, 이하 \"총주차대수\"라 한다)가 50개 이상을 갖춘 시설은 전용주차구역 및 충전시설을 설치하여야 한다. <개정 2019.3.28, 2022.4.28>1. 영 제18조의5제1호 및 제2호에 따른 시설2. 「주차장법」 제2조제1호에 따라 시장 또는 구청장이 설치한 주차장"),
        new Article("7의4", "전용주차구역 설치",
            "제7조의4(전용주차구역 설치) ① 제7조의2제1항에 따라 설치하는 전용주차구역은 총주차대수의 100분의 5 이상으로 한다. 다만, 2022년 1월 28일 전에 건축허가를 받은 시설(이하 \"기축시설\"이라 한다)은 다음 각 호에 따른다. <개정 2022.4.28>1. 국가, 자치구, 공공기관, 서울시 산하 공기업 및 영 제18조의9제1항 각 호의 기관이 소유 및 관리하는 시설 : 대상시설 총주차대수의 100분의 5 이상2. 제1호 이외의 시설 : 대상시설 총주차대수의 100분의 2 이상③ 제1항에 따라 설치하여야 하는 전용주차구역의 설치 수를 산정하는 경우에는 소수점 이하는 반올림하여 계산한다."),
    }), Array.Empty<string>());

    /// <summary>대전 원문에서 읽은 세 비율을 주차 규칙에 얹는다(계산기 테스트용).</summary>
    public static ParkingRule DaejeonRule(double areaPerSpace = 200.0)
    {
        var rule = new ParkingRule { AreaPerSpace = areaPerSpace, Source = "대전광역시 주차장 조례 제16조" };
        rule.Disabled = ParkingRatioResolver.ReadDisabled(ParkingDecree(), BfDecree(), new[] { DaejeonParking() });
        rule.Expanded = ParkingRatioResolver.ReadExpanded(ParkingRules(), new[] { DaejeonParking() });
        rule.Eco = ParkingRatioResolver.ReadEco(EcoDecree(), DaejeonEco());
        return rule;
    }
}

public class ParkingRatioTests
{
    // ── 장애인전용 ────────────────────────────────────────────────

    [Fact]
    public void 장애인_비율은_조례에서_범위와_대상규모는_시행령에서_끝수는_편의증진법에서_읽는다()
    {
        var r = ParkingRatioResolver.ReadDisabled(ParkingRatioFixtures.ParkingDecree(), ParkingRatioFixtures.BfDecree(),
            new[] { ParkingRatioFixtures.DaejeonParking() });
        Assert.Equal(0.03, r.Ratio!.Value, 6);          // 대전 조례 제18조 "100분의 3 이상"
        Assert.Equal(0.02, r.FloorRatio!.Value, 6);     // 시행령 "2퍼센트부터 4퍼센트까지의 범위에서"
        Assert.Equal(10, r.MinTotal);                   // "10대 미만인 경우에는 그러하지 아니하다"
        Assert.Equal("ceil", r.Rounding);               // "끝수는 이를 1대로 본다"
        Assert.Null(r.Note);
        Assert.Contains("주차장법 시행령 [별표 1] 비고 제10호", r.Basis);
        Assert.Contains("대전광역시 주차장 조례 제18조", r.Basis);
        Assert.Contains("부설주차장 주차대수의 100분의 3 이상", r.Excerpt);
    }

    [Fact]
    public void 노상_노외주차장_조문의_비율은_부설주차장_비율로_읽지_않는다()
    {
        // 대전 제14조(노상·노외 "주차대수의 100분의 3 이상")만 있으면 부설주차장 비율은 없는 것이다.
        var onlyStreet = new OrdinanceSource("대전광역시 주차장 조례", new LawText("대전광역시 주차장 조례", "20251226",
            new[] { ParkingRatioFixtures.DaejeonParking().Text!.Articles[0] }), Array.Empty<string>());
        var r = ParkingRatioResolver.ReadDisabled(ParkingRatioFixtures.ParkingDecree(), ParkingRatioFixtures.BfDecree(), new[] { onlyStreet });
        Assert.Null(r.Ratio);
        Assert.Equal(0.02, r.FloorRatio!.Value, 6);
        Assert.Contains("부설주차장 장애인전용 비율을 찾지 못했습니다", r.Note);
    }

    [Fact]
    public void 서울_조례의_설치기준에_따른_주차대수_문구도_읽는다()
    {
        var r = ParkingRatioResolver.ReadDisabled(ParkingRatioFixtures.ParkingDecree(), ParkingRatioFixtures.BfDecree(),
            new[] { ParkingRatioFixtures.SeoulParking() });
        Assert.Equal(0.03, r.Ratio!.Value, 6);
        Assert.Contains("서울특별시 주차장 설치 및 관리 조례 제25조", r.Basis);   // 제14조의3(노상)이 아니라 제25조
        Assert.Contains("제17조에 따라", r.Excerpt);
    }

    /// <summary>수원은 비율이 조문이 아니라 [별표 2] 비고 제10호에 있다(2026-11-23 법제처 원문). 위치가 지자체마다 다르다.</summary>
    [Fact]
    public void 수원처럼_조례_별표_비고에_있는_비율은_별표_번호와_비고_호까지_적는다()
    {
        var lines = new[]
        {
            "공영주차장 주차요금표",
            "1. 노상주차장 : 30분 이내 기본요금",
            "부설주차장 설치대상 시설물 및 부설주차장 설치기준(제14조 관련)",
            "비고",
            "9. 승용차와 승용차 외의 자동차가 함께 사용하는 부설주차장의 경우에는 승용차 외의 자동차의 주차가 가능하도록 하여야 한다.",
            "10. 「장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률 시행령」 제4조 또는 「교통약자의 이동편의 증진법 시행령」 제12조에 따라 " +
            "장애인전용주차구획을 설치하여야 하는 시설물에는 부설주차장 주차대수의 3퍼센트 이상 범위 안에서 장애인전용주차구획으로 구분ㆍ설치하여야 한다. " +
            "다만, 부설주차장의 주차대수가 10대 미만인 경우에는 그러하지 아니한다.(소수점 이하의 끝수는 1로 본다)",
            "11. 제6조제2항에 따라 조례로 부설주차장의 설치 기준을 완화 또는 강화하는 때에는 바닥면적을 기준으로 하여 이를 조정한다.",
        };
        var suwon = new OrdinanceSource("수원시 주차장 조례", new LawText("수원시 주차장 조례", "20260930", Array.Empty<Article>()),
            lines, "", new[] { new AnnexSpan("별표 1", 0), new AnnexSpan("별표 2", 2) });
        var r = ParkingRatioResolver.ReadDisabled(ParkingRatioFixtures.ParkingDecree(), ParkingRatioFixtures.BfDecree(), new[] { suwon });
        Assert.Equal(0.03, r.Ratio!.Value, 6);
        Assert.Contains("수원시 주차장 조례 [별표 2] 비고 제10호", r.Basis);
        Assert.Contains("제4조 또는", r.Excerpt);   // 「…」 또는 「…」에 따라 — 앞 법령부터 발췌
    }

    [Theory]
    [InlineData("4", "별표 5 교통약자 우선 주차구역 표시 규격 및 색상(제18조의2 관련)", "별표 5")]   // 수원: 번호와 제목이 다름
    [InlineData("2", "부설주차장 설치대상 시설물 및 부설주차장 설치기준", "별표 2")]
    [InlineData("1", "[별표 2의3] 장애물 없는 생활환경 인증 대상", "별표 2의3")]
    public void 조례_별표_표기는_제목_머리를_따른다(string no, string title, string expected) =>
        Assert.Equal(expected, ParkingRatioResolver.AnnexLabel(new Annex(no, title, "서식", "")));

    [Fact]
    public void 조례_비율이_시행령_범위_밖이면_쓰지_않는다()
    {
        var odd = new OrdinanceSource("가상시 주차장 조례", new LawText("가상시 주차장 조례", "20260101", new[]
        {
            new Article("9", "장애인 전용주차구획", "장애인 전용주차장을 설치하여야 하는 시설물에는 부설주차장 주차대수의 100분의 5 이상을 장애인 전용주차구획으로 설치하여야 한다."),
        }), Array.Empty<string>());
        var r = ParkingRatioResolver.ReadDisabled(ParkingRatioFixtures.ParkingDecree(), ParkingRatioFixtures.BfDecree(), new[] { odd });
        Assert.Null(r.Ratio);
        Assert.Contains("시행령 범위(2~4%) 밖", r.Note);
    }

    [Fact]
    public void 시행령_문구가_사라지면_대상규모와_하한을_비우고_알린다()
    {
        var changed = new LawText("주차장법 시행령", "20990101", Array.Empty<Article>(),
            new[] { new Annex("1", "부설주차장의 설치대상", "별표", "", "비고\n 10. 장애인전용 주차구획은 별도 고시로 정한다.") });
        var r = ParkingRatioResolver.ReadDisabled(changed, ParkingRatioFixtures.BfDecree(), new[] { ParkingRatioFixtures.DaejeonParking() });
        Assert.Null(r.MinTotal);
        Assert.Null(r.FloorRatio);
        Assert.Contains("법령이 바뀌었을 수 있습니다", r.Note);
    }

    // ── 확장형 ────────────────────────────────────────────────────

    [Fact]
    public void 확장형은_제11조_준용조문을_따라가_비율을_읽는다()
    {
        var r = ParkingRatioResolver.ReadExpanded(ParkingRatioFixtures.ParkingRules(), new[] { ParkingRatioFixtures.DaejeonParking() });
        Assert.Equal(50, r.MinTotal);
        Assert.Equal(0.30, r.Ratio!.Value, 6);
        Assert.Equal("ceil", r.Rounding);
        Assert.Contains("끝수 처리 규정 없음", r.RoundingBasis);
        Assert.Equal("주차장법 시행규칙 제11조제4항·제6조제1항제14호", r.Basis);
        Assert.Contains("평행주차형식의 주차단위구획 수는 제외한다", r.Excerpt);
    }

    [Fact]
    public void 가족배려주차장의_확장형_비율은_확장형_주차단위구획_비율로_읽지_않는다()
    {
        // 서울 제25조의2 "가족배려주차장 주차구획의 50%이상을 확장형 주차구획으로" — 부설주차장 확장형 비율이 아니다.
        var r = ParkingRatioResolver.ReadExpanded(ParkingRatioFixtures.ParkingRules(), new[] { ParkingRatioFixtures.SeoulParking() });
        Assert.Equal(0.30, r.Ratio!.Value, 6);
        Assert.DoesNotContain("서울특별시", r.Basis);
    }

    // ── 친환경 ────────────────────────────────────────────────────

    [Fact]
    public void 친환경은_시행령의_대상_하한_기축_끝수와_대전_조례의_비율을_읽는다()
    {
        var r = ParkingRatioResolver.ReadEco(ParkingRatioFixtures.EcoDecree(), ParkingRatioFixtures.DaejeonEco());
        Assert.Equal(50, r.MinTotal);
        Assert.Equal(0.05, r.FloorRatio!.Value, 6);
        Assert.Equal(0.02, r.ExistingFloorRatio!.Value, 6);
        Assert.Equal("2022-01-28", r.ExistingCutoff);
        Assert.Equal("round", r.Rounding);
        Assert.Equal(0.05, r.Ratio!.Value, 6);           // 대전 제4조의3 "본문 … 100분의 5 이상"
        Assert.Equal(0.02, r.ExistingRatio!.Value, 6);   // "단서 … 100분의 2 이상" (제4조의4 충전시설 비율이 아니다)
        Assert.Contains("대전광역시 환경친화적 자동차 보급 촉진 조례 제4조의2·제4조의3", r.Basis);
        Assert.Equal(17, r.TargetUses.Count);
        Assert.Contains("관광 휴계시설", r.TargetUses);   // 조례 원문 표기 그대로
        Assert.Null(r.Note);
    }

    [Fact]
    public void 경기_서울_조례의_다른_문장꼴도_읽는다()
    {
        var gg = ParkingRatioResolver.ReadEco(ParkingRatioFixtures.EcoDecree(), ParkingRatioFixtures.GyeonggiEco());
        Assert.Equal(0.05, gg.Ratio!.Value, 6);
        Assert.Equal(0.02, gg.ExistingRatio!.Value, 6);
        Assert.Equal("환경친화적 자동차의 개발 및 보급 촉진에 관한 법률 시행령 제18조의5", gg.TargetBasis);   // 조례가 영을 가리킨다

        var seoul = ParkingRatioResolver.ReadEco(ParkingRatioFixtures.EcoDecree(), ParkingRatioFixtures.SeoulEco());
        Assert.Equal(0.05, seoul.Ratio!.Value, 6);       // 제7조(사용료 1,000분의 10)가 아니라 제7조의4
        Assert.Equal(0.02, seoul.ExistingRatio!.Value, 6);
        Assert.Equal(50, seoul.MinTotal);                // "50개 이상을 갖춘 시설"
        Assert.Contains("제7조의4", seoul.Basis);
    }

    [Fact]
    public void 시도_조례가_없으면_비율은_비우고_시행령_하한만_둔다()
    {
        var r = ParkingRatioResolver.ReadEco(ParkingRatioFixtures.EcoDecree(), null);
        Assert.Null(r.Ratio);
        Assert.Equal(0.05, r.FloorRatio!.Value, 6);
        Assert.Contains("시ㆍ도 환경친화적 자동차 조례를 찾지 못했습니다", r.Note);
    }

    [Theory]
    [InlineData("공장", false)]
    [InlineData("제2종 근린생활시설(사무소)", true)]
    [InlineData("관광 휴게시설", true)]          // 조례의 "휴계" 오기는 "휴게"로 본다
    [InlineData("공동주택(아파트)", null)]        // "100세대 이상" 조건은 입력으로 알 수 없다
    public void 친환경_대상_용도는_원문_목_항목과_맞춰본다(string use, bool? expected)
    {
        var rule = ParkingRatioResolver.ReadEco(ParkingRatioFixtures.EcoDecree(), ParkingRatioFixtures.DaejeonEco());
        Assert.Equal(expected, ParkingRatioResolver.MatchTargetUse(rule, new[] { use }).Target);
    }

    [Fact]
    public void 대상_용도와_아닌_용도가_섞이면_판단하지_않는다()
    {
        var rule = ParkingRatioResolver.ReadEco(ParkingRatioFixtures.EcoDecree(), ParkingRatioFixtures.DaejeonEco());
        var (target, detail) = ParkingRatioResolver.MatchTargetUse(rule, new[] { "공장", "제2종 근린생활시설" });
        Assert.Null(target);
        Assert.Contains("섞임", detail);
    }

    // ── 도우미 ────────────────────────────────────────────────────

    [Theory]
    [InlineData("18", "제18조")]
    [InlineData("4의2", "제4조의2")]
    public void 조문_번호_표기(string no, string expected) => Assert.Equal(expected, ParkingRatioResolver.JoLabel(no));

    [Theory]
    [InlineData("대전광역시 환경친화적 자동차 보급 촉진 조례", "대전광역시", true)]
    [InlineData("대전광역시 대덕구 환경친화적 자동차의 이용 활성화에 관한 조례", "대전광역시", false)]
    [InlineData("경기도 환경친화적 자동차 전용주차구역의 화재예방 및 안전시설 지원에 관한 조례", "경기도", false)]
    [InlineData("경기도 환경친화적 자동차의 보급 및 이용 활성화를 위한 조례", "경기도", true)]
    public void 시도_환경친화적_자동차_조례만_고른다(string name, string province, bool expected) =>
        Assert.Equal(expected, ParkingRatioResolver.IsProvinceEcoOrdinance(name, province));

    [Fact]
    public void 주차_규칙에_박힌_비율이_없다()
    {
        // 비율을 담는 double 속성은 설치기준(N㎡당 1대) 하나뿐이어야 한다 — 나머지는 원문에서 읽은 ParkingRatio다.
        var doubles = typeof(ParkingRule).GetProperties().Where(p => p.PropertyType == typeof(double)).Select(p => p.Name).ToList();
        Assert.Equal(new[] { nameof(ParkingRule.AreaPerSpace) }, doubles);
        var rule = new ParkingRule();
        Assert.Null(rule.Disabled);
        Assert.Null(rule.Expanded);
        Assert.Null(rule.Eco);
    }

    [Fact]
    public void 화면_코드에_친환경_비율과_기준일이_박혀_있지_않다()
    {
        var js = File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("src", "LawReview.Web", "wwwroot", "app.js")));
        Assert.DoesNotContain("function ecoRatio", js);
        Assert.DoesNotContain("\"2022-01-28\"", js);
        var docx = File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("src", "LawReview.Core", "Report", "DocxReportBuilder.cs")));
        Assert.DoesNotContain("\"주차대수의 3퍼센트 이상\"", docx);
    }
}

/// <summary>원문에서 읽은 규칙으로 하는 주차 계산 — 비율·대상 규모·끝수가 모두 원문 값이어야 한다.</summary>
public class ParkingCalculationTests
{
    [Fact]
    public void 규칙을_읽기_전이면_비율_산정을_하지_않고_그렇게_적는다()
    {
        var r = QuantitativeCalculator.CalculateParking(8000, new ParkingRule());
        Assert.Equal(40, r.TotalSpaces);
        Assert.Null(r.DisabledSpaces);
        Assert.StartsWith("기준 미조회", r.DisabledFormula);
        Assert.StartsWith("기준 미조회", r.ExpandedFormula);
        Assert.StartsWith("기준 미조회", r.EcoFormula);
        Assert.Equal("40 대", r.TotalDisplay);   // 장애인 대상 규모를 모르면 "(장애인 포함)"을 붙이지 않는다
    }

    [Fact]
    public void 확장형은_끝수를_올려_이상을_채운다()
    {
        // 51대 x 30% = 15.3 → "30퍼센트 이상"을 채우려면 16대(반올림이면 15대로 미달)
        var r = QuantitativeCalculator.CalculateParking(10200, ParkingRatioFixtures.DaejeonRule());
        Assert.Equal(51, r.TotalSpaces);
        Assert.Equal(16, r.ExpandedSpaces);
    }

    [Fact]
    public void 친환경은_반올림하고_대상_용도일_때만_산정한다()
    {
        var rule = ParkingRatioFixtures.DaejeonRule();
        // 업무시설 61대 x 5% = 3.05 → 반올림 3대
        var office = QuantitativeCalculator.CalculateParking(12200, rule,
            eco: new EcoContext(new[] { "업무시설" }, IsNew: true, IsPublic: false, PermitDate: null));
        Assert.Equal(3, office.EcoSpaces);
        // 공장은 대상 용도가 아니다
        var factory = QuantitativeCalculator.CalculateParking(12200, rule,
            eco: new EcoContext(new[] { "공장" }, IsNew: true, IsPublic: false, PermitDate: null));
        Assert.Null(factory.EcoSpaces);
        Assert.Equal("해당 없음 (공장 — 대상 용도 아님)", factory.EcoFormula);
    }

    [Theory]
    [InlineData("2020-05-01", false, 2.0)]   // 기축시설(민간) → 100분의 2
    [InlineData("2020-05-01", true, 5.0)]    // 공공기축시설 → 본문 100분의 5
    [InlineData("2023-03-01", false, 5.0)]   // 기준일 뒤 허가 → 100분의 5
    public void 친환경_기축시설_비율은_허가일과_공공여부로_고른다(string permit, bool isPublic, double pct)
    {
        var r = QuantitativeCalculator.CalculateParking(20000, ParkingRatioFixtures.DaejeonRule(),
            eco: new EcoContext(new[] { "판매시설" }, IsNew: false, IsPublic: isPublic, PermitDate: permit));
        Assert.Contains($"x {pct:0.00} %", r.EcoFormula);
    }

    [Fact]
    public void 기존_건축물인데_허가일을_모르면_그렇게_적는다()
    {
        var r = QuantitativeCalculator.CalculateParking(20000, ParkingRatioFixtures.DaejeonRule(),
            eco: new EcoContext(new[] { "판매시설" }, IsNew: false, IsPublic: false, PermitDate: null));
        Assert.Contains("기존 건축허가일 미확인", r.EcoFormula);
    }

    [Theory]
    [InlineData("2015-03-02", true)]    // 사용승인이 기준일 전 → 허가도 그 전 → 기축시설
    [InlineData("2023-06-01", false)]   // 사용승인이 기준일 뒤 → 허가일은 알 수 없음 → 정하지 않음
    public void 대장_허가일이_없으면_사용승인일이_기준일_전일_때만_기축시설로_본다(string approval, bool existing)
    {
        var r = QuantitativeCalculator.CalculateParking(20000, ParkingRatioFixtures.DaejeonRule(),
            eco: new EcoContext(new[] { "판매시설" }, IsNew: false, IsPublic: false, PermitDate: null, ApprovalDate: approval));
        if (existing)
        {
            Assert.Contains("기축시설", r.EcoFormula);
            Assert.Contains("사용승인일 2015-03-02", r.EcoFormula);
            Assert.Contains("x 2.00 %", r.EcoFormula);
        }
        else
            Assert.Contains("기존 건축허가일 미확인", r.EcoFormula);
    }

    [Fact]
    public void 조례_비율을_못_찾으면_법령_하한으로_참고_산정하고_알린다()
    {
        var rule = ParkingRatioFixtures.DaejeonRule();
        rule.Disabled = ParkingRatioResolver.ReadDisabled(ParkingRatioFixtures.ParkingDecree(), ParkingRatioFixtures.BfDecree(),
            Array.Empty<OrdinanceSource>());
        var r = QuantitativeCalculator.CalculateParking(8000, rule);   // 40대 x 2% = 0.8 → 1대
        Assert.Equal(1, r.DisabledSpaces);
        Assert.Contains("법령 하한 적용, 조례 비율 확인 필요", r.DisabledFormula);
    }

    [Fact]
    public void 날짜_표기를_맞춘다()
    {
        Assert.Equal("2021-03-05", QuantitativeCalculator.NormalizeDate("2021.3.5"));
        Assert.Equal("2021-03-05", QuantitativeCalculator.NormalizeDate("20210305"));
        Assert.Equal("2021-03-05", QuantitativeCalculator.NormalizeDate("2021-03-05"));
        Assert.Null(QuantitativeCalculator.NormalizeDate(""));
    }
}

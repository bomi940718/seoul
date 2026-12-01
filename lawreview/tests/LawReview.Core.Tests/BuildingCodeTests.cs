using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 한국건축규정(국토교통부 고시, 2026-07-08 시행) 별표 1·2와 토지이용규제 기본법 [별표]·시행령 [별표 1] — 5단계.
/// 픽스처는 법제처 현행 원문(2026-11-26 받음).
/// </summary>
public class BuildingCodeTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", name)));

    private static BuildingCode Code() =>
        BuildingCode.Parse(Fixture("kbc_annex1.txt"), Fixture("kbc_annex2.txt"), "20260708")!;

    private const string Article9 =
        "④ 법 제10조제1항제3호에서 \"대통령령으로 정하는 사항\"이란 다음 각 호의 사항을 말한다. <개정 2013.3.23>\n" +
        "1. 「국토의 계획 및 이용에 관한 법률」 제117조에 따라 지정된 토지거래계약에 관한 허가구역\n" +
        "2. 그 밖에 일반 국민에게 그 지정내용을 알릴 필요가 있는 사항으로서 국토교통부령으로 정하는 사항";

    private static ZoneLaws Zones() =>
        ZoneLaws.Parse(Fixture("luris_act_annex.txt"), Fixture("luris_decree_annex1.txt"), Article9);

    [Fact]
    public void 별표1_조항_408개를_원문_개수대로_묶음에_나눈다()
    {
        var code = Code();
        Assert.Equal(408, code.Provisions.Count);
        Assert.Equal(new[] { 140, 30, 238 }, code.Parts.Select(p => p.Read));
        Assert.All(code.Parts, p => Assert.Equal(p.Stated, p.Read));

        // Ⅰ의 묶음 머리글은 첫 묶음 뒤에 나오지만 개수(68·72)로 나눈다.
        Assert.Equal(68, code.Provisions.Count(p => p.Group == "입지관련 법령"));
        Assert.Equal(72, code.Provisions.Count(p => p.Group == "건축물 관련 법령"));
        Assert.Equal(146, code.Provisions.Count(p => p.Group == "개별용도 시설기준"));

        var gb = code.Provisions[0];
        Assert.Equal(("1-1", "개발제한구역의 지정 및 관리에 관한 특별조치법", "12", "개발제한구역에서의 행위제한"),
            (gb.No, gb.LawName, gb.Article, gb.ArticleTitle));
        // 앞자리 0("제03조")·가지 번호("제06조의2")
        Assert.Contains(code.Provisions, p => p.LawName == "건축법" && p.Article == "3" && p.ArticleTitle == "적용 제외");
        Assert.Contains(code.Provisions, p => p.LawName == "건축법" && p.Article == "6의2");
        // 접힌 제목은 이어 붙인다
        Assert.Contains(code.Provisions, p => p.Article == "84" && p.ArticleTitle!.EndsWith("적용 기준"));
        Assert.Equal("건축법 제6조의2(특수구조 건축물의 특례)",
            code.Provisions.First(p => p.LawName == "건축법" && p.Article == "6의2").Label);
    }

    [Fact]
    public void 개별용도_시설기준은_용도마다_법령_이름만()
    {
        var code = Code();
        var uses = code.Provisions.Where(p => p.Use is not null).Select(p => p.Use).Distinct().ToList();
        Assert.Equal(26, uses.Count);
        Assert.Contains("근린생활시설", uses);
        Assert.Contains(code.Provisions, p => p.Use == "공장" && p.LawName == "산업집적활성화 및 공장설립에 관한 법률" && p.Article is null);
        Assert.Contains(code.Provisions, p => p.Use == "근린생활시설" && p.LawName == "식품위생법");
    }

    [Fact]
    public void 별표2_체크항목을_같은_차례_번호의_조항에_잇는다()
    {
        var code = Code();
        Assert.Equal(170, code.CheckedCount);   // Ⅰ 140 + Ⅱ 30 (별표 2는 Ⅲ을 다루지 않는다)
        var gb = code.Provisions[0];
        Assert.Equal(4, gb.Checks.Count);        // 행위제한 · 허가 또는 신고 기준 · 관리계획 수립 · 관계기관 협의
        Assert.Equal("개발제한구역의 행위제한", gb.CheckHeads[0]);
        Assert.Contains("□ 신고대상", gb.Checks[0]);
        var mil = code.Provisions.First(p => p.LawName == "군사기지 및 군사시설 보호법" && p.Article == "13");
        Assert.StartsWith("보호구역에서 허가나 처분 시 관계기관 협의대상", mil.CheckHeads[0]);
        Assert.All(code.Provisions.Where(p => p.Part.StartsWith("Ⅲ")), p => Assert.Empty(p.Checks));
    }

    [Fact]
    public void 지역지구_이름으로_근거_법률을_찾는다()
    {
        var z = Zones();
        Assert.True(z.Rows.Count > 290);
        var cattle = Assert.Single(z.Find("가축사육제한구역"));
        Assert.Equal(("가축분뇨의 관리 및 이용에 관한 법률", "8"), (cattle.LawName, cattle.Articles[0]));
        Assert.StartsWith("토지이용규제 기본법 [별표] 연번 3", cattle.Source);
        var air = Assert.Single(z.Find("대공방어협조구역"));
        Assert.Equal(new[] { "4", "7" }, air.Articles);          // "제4조 및제7조"
        Assert.Equal("6", Assert.Single(z.Find("과밀억제권역")).Articles[0]);
        // 시행령 [별표 1] · 시행령 제9조제4항
        Assert.Contains(z.Find("제3종일반주거지역"), r => r.Source.StartsWith("토지이용규제 기본법 시행령 [별표 1]"));
        var trade = Assert.Single(z.Find("토지거래계약에관한허가구역"));   // 확인서 표기(띄어쓰기 없음)
        Assert.Equal(("국토의 계획 및 이용에 관한 법률", "117"), (trade.LawName, trade.Articles[0]));
        Assert.True(ZoneLaws.IsPlanningAct(trade));
        Assert.Empty(z.Find("교통기타용도지역지구미분류"));
    }

    [Fact]
    public void 조항마다_지번과_건물로_상태를_정한다()
    {
        var code = Code();
        var zones = Zones();
        var site = new[] { "대공방어협조구역", "과밀억제권역", "토지거래계약에관한허가구역", "준주거지역", "가축사육제한구역", "지구단위계획구역" };
        var uses = new[] { "제2종 근린생활시설" };
        var allUses = new[] { "단독주택", "공동주택", "제1종 근린생활시설", "제2종 근린생활시설", "업무시설", "공장", "창고시설", "장례시설" };
        var checklist = ChecklistLoader.LoadDefault();
        var m = BuildingCodeMatch.Match(code, zones, site, uses, allUses, checklist);
        CodeMatch Of(string law, string article) => m.First(x => x.Provision.LawName == law && x.Provision.Article == article);

        // 개발제한구역 — 이 지번에 없다 → 해당 없음
        var gb = Of("개발제한구역의 지정 및 관리에 관한 특별조치법", "12");
        Assert.Equal(CodeStatus.ZoneAbsent, gb.Status);
        Assert.Contains("개발제한구역", gb.Reason);
        // 과밀억제권역 — 있다
        var dense = Of("수도권정비계획법", "7");
        Assert.Equal(CodeStatus.ZonePresent, dense.Status);
        Assert.Equal(CodeStatus.ZoneAbsent, Of("수도권정비계획법", "8").Status);   // 성장관리권역
        // 지구단위계획구역 — 국토계획법 제54조
        Assert.Equal(CodeStatus.ZonePresent, Of("국토의 계획 및 이용에 관한 법률", "54").Status);
        // 시가화조정구역(제81조) · 개발제한구역(제80조, 다른 법의 이름이 제목에) — 없다
        Assert.Equal(CodeStatus.ZoneAbsent, Of("국토의 계획 및 이용에 관한 법률", "81").Status);
        Assert.Equal(CodeStatus.ZoneAbsent, Of("국토의 계획 및 이용에 관한 법률", "80").Status);
        // 군사기지법 제13조 — 제목·체크항목 첫 줄에 지역 이름은 없고, 같은 법률이 근거인 대공방어협조구역이 있다
        var mil = Of("군사기지 및 군사시설 보호법", "13");
        Assert.Equal(CodeStatus.SameLawZone, mil.Status);
        Assert.Contains("대공방어협조구역", mil.Reason);
        // 국토계획법 제77조(용도지역에서의 건폐율) — 검토서 「건폐율」 줄이 같은 조문을 인용
        var bcr = Of("국토의 계획 및 이용에 관한 법률", "77");
        Assert.Equal(CodeStatus.Reviewed, bcr.Status);
        Assert.Contains(bcr.ReviewedBy, r => r.Id == "coverage_ratio");
        Assert.Equal(CodeStatus.Reviewed, Of("건축법", "42").Status);   // 대지의 조경
        // 개별용도: 근린생활시설 = 이 건물 용도, 공장 = 아님, 현행 호 이름에 없는 이름은 가르지 않음
        Assert.Equal(CodeStatus.UsePresent, m.First(x => x.Provision.Use == "근린생활시설").Status);
        Assert.Equal(CodeStatus.UseAbsent, m.First(x => x.Provision.Use == "공장").Status);
        Assert.Equal(CodeStatus.Other, m.First(x => x.Provision.Use == "교정 및 군사 시설").Status);
        // 개별용도 줄(군사기지법 — 「교정 및 군사 시설」 용도)은 같은 법률 지역·지구(대공방어협조구역)가 있어도 용도로만 가른다
        Assert.Equal(CodeStatus.Other,
            m.First(x => x.Provision.Use == "교정 및 군사 시설" && x.Provision.LawName == "군사기지 및 군사시설 보호법").Status);
    }

    [Fact]
    public void 아래_단계_이름만_있으면_없음이라_하지_않는다()
    {
        var m = BuildingCodeMatch.Match(Code(), Zones(), new[] { "상대보호구역", "준주거지역" }, Array.Empty<string>(),
            Array.Empty<string>(), ChecklistLoader.LoadDefault());
        CodeMatch Of(string law, string article) => m.First(x => x.Provision.LawName == law && x.Provision.Article == article);
        // 교육환경보호구역(제8조) ⊃ 상대보호구역(제8조제1항제2호) — 확인서엔 아래 단계만 적힌다
        var edu = Of("교육환경 보호에 관한 법률", "9");
        Assert.Equal(CodeStatus.SameLawZone, edu.Status);
        Assert.Contains("상대보호구역", edu.Reason);
        // 용도지역 이름(도시지역·관리지역 — 단계가 겹침)으로는 가르지 않는다: 제79조(용도지역 미정 …)는 "없음" 아님
        Assert.NotEqual(CodeStatus.ZoneAbsent, Of("국토의 계획 및 이용에 관한 법률", "79").Status);
        // 용도구역(시가화조정구역 제39조)은 그대로 없음
        Assert.Equal(CodeStatus.ZoneAbsent, Of("국토의 계획 및 이용에 관한 법률", "81").Status);
    }

    [Fact]
    public void 확인서_이름_뒤_괄호는_이름이_아니다()
    {
        Assert.Equal("비행안전제6구역", BuildingCodeMatch.StripNote("비행안전제6구역(전술)"));
        Assert.Equal("가축사육제한구역", BuildingCodeMatch.StripNote("가축사육제한구역<가축분뇨의 관리 및 이용에 관한 법률>"));
    }
}

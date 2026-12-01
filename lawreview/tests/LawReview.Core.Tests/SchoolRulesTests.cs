using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 학교 시설(11-30) — 「고등학교 이하 각급 학교 설립·운영 규정」(2026-03-24 시행) 제3~6·9·12조와 별표 1·2,
/// 교육환경법 제6조, 학교시설사업 촉진법 제4조·제5조의2, 교육시설법 시행령 제13조 현행 원문을 픽스처로 둔다.
/// </summary>
public class SchoolRulesTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", name)));

    private static readonly Lazy<SchoolTable> Annex1 = new(() => SchoolTable.Parse(Fixture("school_decree_annex1.txt"))!);
    private static readonly Lazy<SchoolTable> Annex2 = new(() => SchoolTable.Parse(Fixture("school_decree_annex2.txt"))!);

    private static SchoolSources Sources() => new(
        Fixture("school_decree_annex1.txt"), Fixture("school_decree_annex2.txt"),
        Fixture("school_decree_art3.txt"), Fixture("school_decree_art4.txt"), Fixture("school_decree_art5.txt"),
        Fixture("school_decree_art6.txt"), Fixture("school_decree_art9.txt"), Fixture("school_decree_art12.txt"),
        Fixture("school_env_act_art6.txt"), Fixture("school_facility_act_art4.txt"), Fixture("school_facility_act_art5_2.txt"),
        Fixture("school_safety_decree_art13.txt"), "20260324");

    [Fact]
    public void 별표_1의_학교_줄과_계열_산식을_읽는다()
    {
        var t = Annex1.Value;
        var kinder = t.Find("유치원")!;
        Assert.Equal(new[] { "5N", "80+3N" }, kinder.Tiers.Select(x => x.Formula));
        var elem = t.Find("초등학교")!;
        Assert.Equal(new[] { "7N", "720+4N", "1,680+3N" }, elem.Tiers.Select(x => x.Formula));
        Assert.Equal(241, elem.Tiers[1].Min);
        Assert.Equal(960, elem.Tiers[1].Max);
        Assert.Equal(new[] { "14N", "1,080+5N", "1,800+4N" }, t.Find("중학교")!.Tiers.Select(x => x.Formula));
        // 고등학교는 계열별 — 120명이하 칸(14N)은 세 계열이 함께 쓰는 합친 칸이다.
        Assert.Equal(new[] { "인문계열", "전문계열", "예·체능계열" }, t.Tracks("고등학교"));
        Assert.Null(t.Find("고등학교"));                                      // 계열을 안 주면 고르지 않는다
        Assert.Equal(new[] { "14N", "720+8N", "2,160+6N" }, t.Find("고등학교", "전문")!.Tiers.Select(x => x.Formula));
        Assert.Equal(new[] { "14N", "480+10N", "1,920+8N" }, t.Find("고등학교", "예체능")!.Tiers.Select(x => x.Formula));
        Assert.StartsWith("고등학교·고등기술학교", t.Find("고등학교", "인문")!.School);
        Assert.Equal("고등학교·고등기술학교 등 — 인문계열", t.Find("고등학교", "인문")!.Label);
        Assert.Equal("초등학교·공민학교 등", t.Find("초등학교")!.Label);
        Assert.Equal("중학교·고등공민학교 등", Annex2.Value.Find("중학교")!.Label);   // 원문은 "및 이\n에 준하는" — 줄바꿈이 낱말 중간
    }

    [Fact]
    public void 별표_2의_상수_칸과_비고_공제_배수를_읽는다()
    {
        var t = Annex2.Value;
        Assert.Equal(new[] { "160", "120+N" }, t.Find("유치원")!.Tiers.Select(x => x.Formula));
        var high = t.Find("고등학교")!;
        Assert.Equal(new[] { "4,800", "3,600+2N", "5,400+N" }, high.Tiers.Select(x => x.Formula));
        Assert.Equal(4800, t.Compute("고등학교", null, 600)!.Area);
        Assert.Equal(3600 + 2 * 840, t.Compute("고등학교", null, 840)!.Area);
        Assert.Equal(5400 + 2000, t.Compute("고등학교", null, 2000)!.Area);
        Assert.Contains("실내체육시설 바닥면적의 2배", t.Notes.Replace("\n", ""));
    }

    [Fact]
    public void 전문계열_고등학교_840명의_교사_기준면적은_7200제곱미터다()
    {
        var a = Annex1.Value.Compute("고등학교", "전문", 840)!;
        Assert.Equal(2160 + 6 * 840, a.Area);
        Assert.Equal("2,160+6N (721명이상) = 2,160 + 6 × 840 = 7,200.00㎡", a.Expression);
        Assert.Equal(14 * 100, Annex1.Value.Compute("고등학교", "인문", 100)!.Area);    // 합친 칸 14N
    }

    private static SchoolInput Gwoldong(int students = 840, double? indoor = null, double? field = null, double site = 14010) =>
        new("고등학교", "전문", students, IsPublic: true, Vocational: true, NewSchool: true, indoor, field,
            SiteArea: site, BuildingArea: 4079.03, GrossFloorArea: 14148.25, MaxCoverage: 60, MaxFar: 250);

    [Fact]
    public void 궐동_조건의_학교_줄을_원문으로_정한다()
    {
        var lines = SchoolRules.Evaluate(Gwoldong(indoor: 929.13), Sources()).ToDictionary(l => l.Id);

        Assert.Equal("충족", lines["school_building"].Status);                    // 14,148.25 ≥ 7,200
        Assert.Contains("7,200.00", lines["school_building"].Verdict);

        // 체육장 3,600+2×840 = 5,280 − 실내체육관 929.13×2 = 3,421.74
        var field = lines["school_field"];
        Assert.Equal("적용", field.Status);
        Assert.Contains("3,421.74", field.Verdict);
        Assert.Contains("× 2 = 1,858.26", field.Calc);

        // 교사용 대지: 4,079.03÷60% = 6,798.38 / 14,148.25÷250% = 5,659.30 → 6,798.38(건폐율 기준)
        Assert.Contains("6,798.38", lines["school_lot"].Verdict);
        Assert.Contains("건폐율 기준", lines["school_lot"].Verdict);
        // 교지 6,798.38 + 3,421.74 = 10,220.12 ≤ 14,010
        Assert.Equal("충족", lines["school_site"].Status);
        Assert.Contains("10,220.12", lines["school_site"].Calc);

        Assert.Equal("적용", lines["school_lab"].Status);
        Assert.Equal("적용", lines["school_env"].Status);
        Assert.Contains("건축 협의 의제", lines["school_facility"].Verdict);
        Assert.Contains("제5조의2⑤", lines["school_facility"].Calc);
        Assert.Equal("적용", lines["school_safety"].Status);                     // 연면적 1백㎡ 이상
        Assert.Contains("100.00", lines["school_safety"].Verdict);
        Assert.DoesNotContain(lines.Values, l => l.Status == "확인필요");
    }

    [Fact]
    public void 교사_기준면적_미달이면_조례_완화_비율을_원문에서_읽어_조건부로_본다()
    {
        // 전문계열 840명 기준 7,200㎡. 5,000㎡면 1/3 완화 하한 4,800㎡ 이상 → 조건부
        var x = Gwoldong() with { GrossFloorArea = 5000 };
        var line = SchoolRules.Evaluate(x, Sources()).Single(l => l.Id == "school_building");
        Assert.Equal("조건부", line.Status);
        Assert.Contains("3분의 1", line.Calc);
        Assert.Contains("4,800.00", line.Calc);
        Assert.Contains("특성화고 완화 인가(제12조)", line.Verdict);

        // 일반고(인문) 300명: 960+6×300 = 2,760㎡. 1,500㎡는 완화 하한 1,840㎡ 아래 → 미달
        var y = new SchoolInput("고등학교", "인문", 300, true, false, true, null, null, 10000, 1000, 1500, 60, 250);
        Assert.Equal("미달", SchoolRules.Evaluate(y, Sources()).Single(l => l.Id == "school_building").Status);
    }

    [Fact]
    public void 넣지_않은_값은_무엇을_넣을지_알린다()
    {
        var x = new SchoolInput("고등학교", null, null, true, false, true, null, null, 0, 0, 0, null, null);
        var lines = SchoolRules.Evaluate(x, Sources()).ToDictionary(l => l.Id);
        Assert.Contains("학생 정원", lines["school_building"].Verdict);
        Assert.Contains("법정 건폐율", lines["school_lot"].Verdict);
        Assert.Equal("확인필요", lines["school_safety"].Status);
        // 계열이 빠지면 계열을 고르라고 한다
        var y = x with { Students = 600 };
        Assert.Contains("계열을 고르세요", SchoolRules.Evaluate(y, Sources()).Single(l => l.Id == "school_building").Verdict);
    }

    [Fact]
    public void 교지가_모자라면_체육장_완화_인가로_풀_수_있는지_가른다()
    {
        // 대지 9,000㎡ — 교사용 대지 6,798.38은 들어가지만 체육장까지는 모자람 → 조건부
        var line = SchoolRules.Evaluate(Gwoldong(indoor: 929.13, site: 9000), Sources()).Single(l => l.Id == "school_site");
        Assert.Equal("조건부", line.Status);
        Assert.Contains("체육장 완화 인가", line.Verdict);
        // 대지 6,000㎡ — 교사용 대지도 못 들어감 → 미달
        Assert.Equal("미달", SchoolRules.Evaluate(Gwoldong(site: 6000), Sources()).Single(l => l.Id == "school_site").Status);
    }

    [Fact]
    public void 증축이면_교육환경평가_대상이_아니고_사립은_감독청_승인이다()
    {
        var x = Gwoldong() with { NewSchool = false, IsPublic = false };
        var lines = SchoolRules.Evaluate(x, Sources()).ToDictionary(l => l.Id);
        Assert.Equal("해당없음", lines["school_env"].Status);
        Assert.Contains("감독청 승인", lines["school_facility"].Verdict);
    }
}

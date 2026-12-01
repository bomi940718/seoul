using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 소방시설 설치 대상(4-E) — 소방시설 설치 및 관리에 관한 법률 시행령 현행 원문(2026-10-02 시행판) [별표 4]·[별표 2]를 픽스처로 둔다.
/// 견줄 수 있는 숫자(연면적·층수·층별 바닥면적)만 충족·미충족으로 정하고, 수용인원·무창층 같은 조건은 모름으로 두는지 본다.
/// </summary>
public class FireSystemRulesTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", name)));

    private static readonly Lazy<FireSystemRules> Rules = new(() =>
        FireSystemRules.Parse(Fixture("fire_decree_annex4.txt"), Fixture("fire_decree_annex2.txt"), Fixture("fire_decree_annex5.txt"))!);

    private static FireBuilding Cafe(double area, int floors, bool perFloor = true) =>
        new("근린생활시설", new[] { "근린생활시설", "제2종 근린생활시설", "휴게음식점" }, area, area, floors, 0,
            perFloor ? Enumerable.Range(1, floors).Select(n => (n, false, area / floors)).ToList() : new List<(int, bool, double)>());

    private static FireResult Of(IReadOnlyList<FireResult> rs, string name) => rs.Single(r => r.Facility.Name == name);

    [Fact]
    public void 별표_4의_소방시설과_별표_2의_분류를_원문에서_읽는다()
    {
        var r = Rules.Value;
        Assert.Contains(r.Facilities, f => f is { Category: "소화설비", Mark: "가", Name: "소화기구" });
        Assert.Equal(5, r.Facilities.Single(f => f.Name == "옥내소화전설비").Conds.Count);
        Assert.Contains(r.Facilities, f => f.Name == "자동화재탐지설비" && f.Category == "경보설비");
        Assert.Contains("근린생활시설", r.Categories);
        Assert.Contains("복합건축물", r.Categories);
        Assert.Equal("근린생활시설", r.CategoryOf("제2종 근린생활시설"));
        Assert.Equal("항공기 및 자동차 관련 시설", r.CategoryOf("자동차 관련 시설"));
    }

    [Fact]
    public void 휴게음식점_1200제곱미터_5층은_소화기구와_자동화재탐지설비가_대상이다()
    {
        var rs = Rules.Value.Evaluate(Cafe(1200, 5));
        Assert.Equal(FireKind.대상, Of(rs, "소화기구").Kind);                     // 연면적 33㎡ 이상
        var alarm = Of(rs, "자동화재탐지설비");
        Assert.Equal(FireKind.대상, alarm.Kind);                                   // 근린생활시설(목욕장 제외) 연면적 600㎡ 이상
        Assert.StartsWith("3)", alarm.Verdict);
        // 옥내소화전: 연면적·층별 면적은 미달이지만 무창층은 설계 전에 모른다 — 정하지 않는다.
        Assert.Equal(FireKind.조건부, Of(rs, "옥내소화전설비").Kind);
    }

    [Fact]
    public void 작은_건물은_숫자_조건이_미달이면_해당_없음이다()
    {
        var rs = Rules.Value.Evaluate(Cafe(500, 2));
        Assert.NotEqual(FireKind.대상, Of(rs, "자동화재탐지설비").Kind);          // 500㎡ < 600㎡, 2층 < 6층
        Assert.Equal(FireKind.해당없음, Of(rs, "스프링클러설비").Kind == FireKind.대상 ? FireKind.대상 : FireKind.해당없음);
        Assert.Equal(FireKind.대상, Of(rs, "소화기구").Kind);
    }

    [Fact]
    public void 층수_6층_이상이면_스프링클러가_대상이고_용도변경은_단서를_확인한다()
    {
        var tall = Rules.Value.Evaluate(Cafe(3000, 6));
        Assert.Equal(FireKind.대상, Of(tall, "스프링클러설비").Kind);
        var change = Rules.Value.Evaluate(Cafe(3000, 6) with { UseChange = true });
        Assert.Equal(FireKind.조건부, Of(change, "스프링클러설비").Kind);          // 단서: 스프링클러 없는 기존 건물의 용도변경은 제외
    }

    [Fact]
    public void 한_줄에_붙은_다른_조건을_빼먹고_충족이라_하지_않는다()
    {
        // 지상 6층(층당 520㎡) + 지하 1층 650㎡, 연면적 3,770㎡ 근린생활시설 — 11-25 실제 조회에서 잘못 "설치"로 나왔던 줄들.
        var floors = Enumerable.Range(1, 6).Select(n => (n, false, 520.0)).Append((1, true, 650.0)).ToList();
        var b = new FireBuilding("근린생활시설", new[] { "근린생활시설", "휴게음식점" }, 3770, 520, 6, 1, floors);
        var rs = Rules.Value.Evaluate(b);
        Assert.NotEqual(FireKind.대상, Of(rs, "비상콘센트설비").Kind);            // 지하층의 층수가 3층 이상이고 … — 지하 1층
        Assert.NotEqual(FireKind.대상, Of(rs, "인명구조기구").Kind);              // 7층 이상인 것 중 관광호텔 용도
        var spray = Of(rs, "물분무등소화설비");
        Assert.DoesNotContain(spray.Conds, c => c.Mark == "2)" && c.State == FireMark.충족);   // 차고·주차용 건축물 … 연면적 800㎡
        Assert.Equal(FireKind.대상, Of(rs, "옥내소화전설비").Kind);               // 연면적 3천㎡ 이상
        Assert.Contains(Rules.Value.Facilities, f => f.Name == "누전경보기");
        Assert.Contains(Rules.Value.Facilities, f => f.Name == "상수도소화용수설비" && f.Conds.Count == 3);
    }

    /// <summary>지상 6층(층당 520㎡) + 지하 1층 650㎡, 연면적 3,770㎡ 근린생활시설(휴게음식점) — 11-26 다시 검수한 예.</summary>
    private static FireBuilding Tall() => new("근린생활시설", new[] { "근린생활시설", "제2종 근린생활시설", "휴게음식점" }, 3770, 3770, 6, 1,
        Enumerable.Range(1, 6).Select(n => (n, false, 520.0)).Append((1, true, 650.0)).ToList(), Fireproof: true);

    [Fact]
    public void 별표_2의_목_용도_이름과_가지_번호_호를_읽는다()
    {
        var r = Rules.Value;
        Assert.Contains("터널", r.Categories);                                    // 27의2. 터널
        Assert.Equal("의료시설", r.SubUses["병원"]);
        Assert.Equal("항공기 및 자동차 관련 시설", r.SubUses["차고"]);
        Assert.Equal("노유자 시설", r.SubUses["노유자생활시설"]);                  // 별표 4 안의 정의("이하 “노유자 생활시설”이라 한다")
        Assert.False(r.SubUses.ContainsKey("차량"));                              // 터널 목의 풀이 글은 용도 이름이 아니다
        Assert.Contains(r.Exemptions, e => e.Names.Contains("간이스프링클러설비"));
    }

    [Fact]
    public void 다른_용도의_세부_이름과_모든_특정소방대상물_조건을_가린다()
    {
        var rs = Rules.Value.Evaluate(Tall());
        Assert.Equal(FireKind.대상, Of(rs, "유도등").Kind);                       // "특정소방대상물에 설치한다" — 단서(축사·터널)는 다른 용도
        Assert.Equal(FireKind.해당없음, Of(rs, "옥외소화전설비").Kind);           // 문화유산 목조건축물·공장 — 다른 용도
        Assert.Equal(FireKind.해당없음, Of(rs, "화재알림설비").Kind);             // 판매시설 중 전통시장
        Assert.Equal(FireKind.해당없음, Of(rs, "누전경보기").Kind);               // 내화구조가 아닌 건축물만
        var escape = Of(rs, "피난기구");
        Assert.Equal(FireKind.대상, escape.Kind);
        Assert.Contains("지하 1층, 3~6층", escape.Verdict);
        // 근린생활시설로 쓰는 부분 1천㎡ 이상 — 대상이고, 별표 5 면제 기준(스프링클러설비)을 같이 보인다.
        var simple = Of(rs, "간이스프링클러설비");
        Assert.Equal(FireKind.대상, simple.Kind);
        Assert.Contains("별표 5", simple.Verdict);
        Assert.Contains("스프링클러설비", simple.Verdict);
    }

    [Fact]
    public void 건물_안_주차장_조건은_차고_용도로_읽지_않고_조건부로_남긴다()
    {
        var spray = Of(Rules.Value.Evaluate(Tall()), "물분무등소화설비");
        Assert.Equal(FireKind.조건부, spray.Kind);
        Assert.Equal(FireMark.모름, spray.Conds.Single(c => c.Mark == "3)").State);     // 건축물의 내부에 설치된 차고ㆍ주차장 …
        Assert.Equal(FireMark.모름, spray.Conds.Single(c => c.Mark == "4)").State);     // 기계장치에 의한 주차시설을 이용하여 …
        Assert.Equal(FireMark.해당없음, spray.Conds.Single(c => c.Mark == "2)").State); // 차고·주차용 건축물(용도)
    }

    [Fact]
    public void 신축은_지하층을_모르면_지하층_조건을_정하지_않는다()
    {
        var b = new FireBuilding("근린생활시설", new[] { "근린생활시설", "휴게음식점" }, 300, 300, 2, 0, Array.Empty<(int, bool, double)>(),
            BelowKnown: false, MaxFloorArea: 150);
        var rs = Rules.Value.Evaluate(b);
        Assert.Equal(FireKind.조건부, Of(rs, "피난기구").Kind);                    // 지상 1·2층은 제외 — 지하층을 두면 그 층
        var outlet = Of(rs, "비상콘센트설비");                                     // 지상 2층 < 11층 — 지하층 조건(지하 3층 이상·합계 1천㎡ 이상)만 남는다
        Assert.Equal(FireKind.조건부, outlet.Kind);
        Assert.Equal(FireMark.미충족, outlet.Conds.Single(c => c.Mark == "1)").State);
    }

    [Fact]
    public void 다른_용도만_적힌_조건은_해당_없음으로_본다()
    {
        var alarm = Of(Rules.Value.Evaluate(Cafe(1200, 5)), "자동화재탐지설비");
        var c1 = alarm.Conds.Single(c => c.Mark == "1)");                          // 공동주택 중 아파트등ㆍ기숙사 및 숙박시설
        Assert.Equal(FireMark.해당없음, c1.State);
        var c4 = alarm.Conds.Single(c => c.Mark == "4)");                          // 근린생활시설 중 목욕장 …
        Assert.Equal(FireMark.해당없음, c4.State);
    }
}

/// <summary>체크리스트 「소방시설 (소방시설법)」 줄과 건축사 탭의 층 이름 읽기.</summary>
public class FireCardsTests
{
    private static string Fixture(string name) =>
        File.ReadAllText(ChecklistTests.FindRepoFile(Path.Combine("tests", "LawReview.Core.Tests", "Fixtures", name)));

    [Fact]
    public void 신축_휴게음식점_1200제곱미터는_소방시설_설치_대상이_원문으로_나온다()
    {
        var fire = FireSystemRules.Parse(Fixture("fire_decree_annex4.txt"), Fixture("fire_decree_annex2.txt"));
        var catalog = UseCatalog.Parse(Fixture("bldg_decree_annex1.txt"));
        var f = new LawReview.Core.Entry.EntryFacts(LawReview.Core.Entry.EntryWork.신축, "휴게음식점", 1200, 3000, new[] { "일반상업지역" },
            null, null, null, null, catalog.Resolve("휴게음식점", 1200), Floors: 5, Fire: fire);
        var c = LawReview.Core.Entry.FireCards.Row(f);
        Assert.Equal(LawReview.Core.Entry.CardStatus.대상, c.Status);
        Assert.Contains("소화기구", c.Verdict);
        Assert.Contains("설치: 자동화재탐지설비", c.Calc);
        Assert.Equal(LawReview.Core.Entry.EngineCards.G소방, c.Group);
    }
}

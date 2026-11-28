using LawReview.Core.Entry;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 건축주·중개사 체크리스트 줄 구성(11-28 사용자 지시) — 기본사항·규모·추가 필요사항은 O·X·△, 소방·피난과 에너지·인증·심의는 나열만.
/// </summary>
public class EntryLayoutTests
{
    private static EntryFacts Facts(double? area) =>
        new(EntryWork.용도변경, "일반음식점", area, 200, new[] { "제2종일반주거지역" }, null, null, null, null);

    private static readonly JudgmentCard[] Cards =
    {
        new("zone", "용도지역", CardStatus.가능, "허용", Group: EntryCards.G입지, NeedsArchitect: false),
        new("parking", "주차", CardStatus.산정, "1대", Group: EntryCards.G규모, NeedsArchitect: false),
        new("accessible", "장애인 편의시설", CardStatus.확인필요, "면적을 넣으면 정합니다 — 기준 50㎡ 이상", Group: EntryCards.G설비),
        new(SewageCards.Id, "정화조 · 오수 (하수도법)", CardStatus.확인필요, "면적을 넣으면 오수량을 셉니다", Group: EntryCards.G설비),
    };

    [Fact]
    public void 면적이_없으면_주차_장애인_정화조를_면적_누락으로_알린다()
    {
        var rows = EntryLayout.Arrange(Cards, Facts(null), null, Array.Empty<ChecklistItem>());
        Assert.Equal("면적 누락으로 주차대수 산정 불가", rows.Single(r => r.Id == "parking").Verdict);
        Assert.Equal("면적 누락으로 편의시설 설치 대상 판단 불가", rows.Single(r => r.Id == "accessible").Verdict);
        var sep = rows.Single(r => r.Id == SewageCards.Id);
        Assert.Equal("면적 누락으로 오수량 · 원인자부담금 산정 불가", sep.Verdict);
        Assert.All(rows.Where(r => r.Id is "parking" or "accessible" or SewageCards.Id), r => Assert.Equal(EntryLayout.T, r.Mark));
    }

    [Fact]
    public void 소방_인증은_아래_칸에_엔진_판정_내용으로_싣고_못_받은_항목만_나열한다()
    {
        var checklist = new[]
        {
            new ChecklistItem { Id = "firefighter_window", Title = "소방관 진입창", Basis = new() { new LawBasis { LawName = "건축법" } } },
            new ChecklistItem { Id = "energy_plan", Title = "에너지 절약계획서 제출", Basis = new() { new LawBasis { LawName = "녹색건축물 조성 지원법" } } },
        };
        var engine = new[] { new JudgmentCard("eng-firefighter_window", "소방관 진입창", CardStatus.해당없음, "11층 이하 층 없음", NeedsArchitect: false, Result: "해당 없음") };
        var fire = new JudgmentCard("fire", "소방시설 (소방시설법)", CardStatus.적용, "스프링클러 등 3종", NeedsArchitect: false, Result: "설치 대상");
        var rows = EntryLayout.Arrange(Cards.Append(fire).ToArray(), Facts(120), null, checklist, engine);

        var lower = rows.Where(r => r.Section == EntryLayout.SectionDetail).ToList();
        Assert.Equal(new[] { "fire", "eng-firefighter_window", "eng-energy_plan" }, lower.Select(r => r.Id));
        Assert.Equal("11층 이하 층 없음", lower[1].Verdict);                      // 내용이 그대로 보인다
        Assert.Equal(EntryLayout.O, lower[1].Mark);
        Assert.False(lower[1].Listed);
        Assert.True(lower[2].Listed);                                             // 엔진 줄이 없으면 근거 법규만
        Assert.Equal("녹색건축물 조성 지원법", lower[2].Law);
        Assert.All(rows.Where(r => r.Group is EntryLayout.G기본 or EntryLayout.G규모 or EntryLayout.G추가), r => Assert.Equal("", r.Section));
    }

    [Fact]
    public void 정화조_줄은_원인자부담금을_못_정하면_세모_정하면_O()
    {
        var undecided = new JudgmentCard(SewageCards.Id, "정화조", CardStatus.산정, "1일 7.2㎥ · 원인자부담금 건축사 확인", NeedsArchitect: true);
        var decided = undecided with { Verdict = "1일 7.2㎥ · 원인자부담금 부과 대상 아님", NeedsArchitect = false };
        Assert.Equal(EntryLayout.T, EntryLayout.Arrange(new[] { undecided }, Facts(120), null, Array.Empty<ChecklistItem>()).Single(r => r.Id == SewageCards.Id).Mark);
        var row = EntryLayout.Arrange(new[] { decided }, Facts(120), null, Array.Empty<ChecklistItem>()).Single(r => r.Id == SewageCards.Id);
        Assert.Equal(EntryLayout.O, row.Mark);
        Assert.Equal("정화조 · 오수 · 원인자부담금", row.Title);
        Assert.Equal(EntryLayout.G추가, row.Group);
    }
}

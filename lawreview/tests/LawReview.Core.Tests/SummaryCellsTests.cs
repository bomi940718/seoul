using LawReview.Core.Ai;
using LawReview.Core.Models;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 11-23 사용자 지적 — 요약 검토서가 너무 길다. 레퍼런스 HWP처럼
/// 법적 기준 = 원문 핵심 구절(법령명 반복 없이), 설계 기준 = 이 사업의 값·산정식, 비고 = 판정만 싣는다.
/// "~에 해당하며 …", "~입니다", "확인해야 합니다" 같은 설명문은 칸에 넣지 않는다.
/// </summary>
public class SummaryCellsTests
{
    [Fact]
    public void 핵심_구절_그룹은_원문의_그_부분만_잇는다()
    {
        const string text = "② 제1항에 따른 건축물은 건축선 및 인접 대지경계선으로부터 6미터 이내의 범위에서 대통령령으로 정하는 바에 따라 " +
                            "해당 지방자치단체의 조례로 정하는 거리 이상을 띄워야 한다.";
        var hit = CriterionReader.Find(text,
            "(?<s>건축선 및 인접 대지경계선으로부터 (?<n>[0-9]+)미터 이내)의 범위에서 .{0,40}?(?<s>조례로 정하는 거리 이상)을 띄워야 한다");

        Assert.NotNull(hit);
        Assert.Equal(6, hit!.Number);
        Assert.Equal("건축선 및 인접 대지경계선으로부터 6미터 이내 · 조례로 정하는 거리 이상", hit.Short);
        Assert.StartsWith("건축선 및 인접 대지경계선으로부터 6미터 이내의 범위에서", hit.Excerpt);   // 발췌 전체는 그대로
    }

    [Fact]
    public void 핵심_구절_그룹이_없으면_발췌_전체()
    {
        var hit = CriterionReader.Find("연면적의 합계가 500제곱미터 이상인 건축물", "연면적의 합계가 (?<n>[0-9]+)제곱미터 이상인 건축물");
        Assert.Equal(hit!.Excerpt, hit.Short);
    }

    [Theory]
    [InlineData("「주차장법 시행령」 별표 1 비고 제10호에 따라 장애인 전용주차장을 설치하여야 하는 시설물에는 부설주차장 주차대수의 100분의 3 이상을 장애인 전용주차구획 (대전광역시 주차장 조례 제18조)",
                "부설주차장 주차대수의 100분의 3 이상")]
    [InlineData("확장형 주차단위구획을 주차단위구획 총수(평행주차형식의 주차단위구획 수는 제외한다)의 30퍼센트 이상 (주차장법 시행규칙 제6조제1항제14호)",
                "30퍼센트 이상")]
    [InlineData("영 제18조의6제1항 본문에서 “조례로 정하는 범위”란 100분의 5 이상 (대전광역시 환경친화적 자동차 보급 촉진 조례 제4조의3)",
                "100분의 5 이상")]
    public void 주차_비율은_비율_구절만(string excerpt, string expected)
        => Assert.Equal(expected, ReviewEngine.RatioPhrase(excerpt));

    [Fact]
    public void 조례_기준_끝의_출처_줄은_뗀다()
    {
        Assert.Equal("건축선: 3미터 이상\n인접대지경계선: 1.5미터 이상",
            ReviewEngine.WithoutSourceLine("건축선: 3미터 이상\n인접대지경계선: 1.5미터 이상\n(대전광역시 건축 조례 [별표 3])"));
        Assert.Equal("대지면적의 5% 이상 (6,030.10 x 0.05 = 301.51 m² 이상)",
            ReviewEngine.WithoutSourceLine("대지면적의 5% 이상 (6,030.10 x 0.05 = 301.51 m² 이상)"));   // 한 줄이면 그대로
    }

    private static ProjectInput Factory(bool isPublic = false) => new()
    {
        Mode = ProjectMode.신축, IsPublic = isPublic,
        Buildings = { new BuildingArea { Floors = { new FloorArea { ExclusiveArea = 2484.43 } } } },
    };

    [Fact]
    public void 설계_기준_칸에는_행위_주체_규모를_한_줄로()
    {
        var s = new ItemScreen { NewWorkOnly = true, PublicOnly = true, AreaBasis = "work" };
        Assert.Equal("신축 · 민간 · 연면적 2,484.43㎡ ≥ 1,000㎡",
            ReviewEngine.ScreenFacts(s, Factory(), new ScreenValues(MinArea: 1000)));
    }

    [Fact]
    public void 거른_사유도_사실만_짧게()
    {
        var s = new ItemScreen { NewWorkOnly = true, PublicOnly = true, AreaBasis = "total" };
        var r = ReviewEngine.ScreenOut(s, Factory(), new ScreenValues(MinArea: 3000))!.Value;
        Assert.Equal("민간 건축주 — 공공 건축물만 대상 / 연면적 2,484.43㎡ < 3,000㎡", r.Reason);
        Assert.DoesNotContain("따라서", r.Reason);
    }

    private static ReviewRow Row(JudgmentType j) => new() { Item = new ChecklistItem { Id = "x", Title = "x", Judgment = j } };

    [Fact]
    public void AI_판정_항목은_사실_줄과_사유_한_줄_법적_기준이_없으면_근거_원문()
    {
        var row = Row(JudgmentType.Ai);
        row.Applicability = Applicability.확인필요;
        row.Reason = "냉난방 설비 설치 여부 미확인\n근거 원문: 「냉방 및 난방 설비를 모두 설치하지 아니하는 건축물」";

        ReviewEngine.FinishSummaryCells(row, "연면적 2,484.43㎡ ≥ 500㎡", screenedOut: false);

        Assert.Equal("연면적 2,484.43㎡ ≥ 500㎡\n냉난방 설비 설치 여부 미확인", row.CalculationText);
        Assert.Equal("「냉방 및 난방 설비를 모두 설치하지 아니하는 건축물」", row.CriterionText);
    }

    [Fact]
    public void 요건으로_거른_항목은_사실_줄만()
    {
        var row = Row(JudgmentType.Ai);
        row.CriterionText = "연면적이 3천제곱미터 이상일 것";
        row.Reason = "민간 건축주 — 공공 건축물만 대상";
        ReviewEngine.FinishSummaryCells(row, "신축 · 민간 · 연면적 2,484.43㎡ < 3,000㎡", screenedOut: true);
        Assert.Equal("신축 · 민간 · 연면적 2,484.43㎡ < 3,000㎡", row.CalculationText);
        Assert.Equal("연면적이 3천제곱미터 이상일 것", row.CriterionText);   // 원문 구절이 있으면 그대로
    }

    [Fact]
    public void 해당없음이면_조례_수치는_빼고_대상_요건만()
    {
        var row = Row(JudgmentType.Ai);
        row.Applicability = Applicability.해당없음;
        row.CriterionText = "전용주거지역과 일반주거지역 안에서 건축하는 건축물\n정북방향 이격: 높이 10미터 이하인 부분: 1.5미터 이상";
        row.Reason = "일반공업지역 — 전용·일반주거지역 아님";
        ReviewEngine.FinishSummaryCells(row, null, screenedOut: false, conditions: "전용주거지역과 일반주거지역 안에서 건축하는 건축물");
        Assert.Equal("전용주거지역과 일반주거지역 안에서 건축하는 건축물", row.CriterionText);
        Assert.Equal("일반공업지역 — 전용·일반주거지역 아님", row.CalculationText);
    }

    [Fact]
    public void 정량_항목은_산정식을_건드리지_않는다()
    {
        var row = Row(JudgmentType.Quantitative);
        row.CalculationText = "1,453.22 m² / 6,030.10 m² x 100 = 24.10 %";
        row.Reason = "건폐율 24.10% ≤ 70.00%";
        ReviewEngine.FinishSummaryCells(row, null, screenedOut: false);
        Assert.Equal("1,453.22 m² / 6,030.10 m² x 100 = 24.10 %", row.CalculationText);
    }

    [Fact]
    public void AI_지시는_검토서_말투를_요구한다()
    {
        var prompt = typeof(ClaudeJudgmentProvider).GetField("SystemPrompt",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null) as string;
        Assert.Contains("명사형", prompt);
        Assert.Contains("40자 이내", prompt);
        Assert.DoesNotContain("한두 문장", prompt);
    }
}

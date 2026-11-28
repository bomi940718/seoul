using LawReview.Core.Ai;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>건축주 질의(6-E) — 자료 원문에 없는 인용이면 답을 버리고, 면책 문구는 코드가 붙인다.</summary>
public class ProjectQuestionsTests
{
    private static readonly string Src = ProjectQuestions.SourceText(new[]
    {
        new QuestionSource("부설주차장", "추가 설치 없음", "주차장법 시행령 제6조",
            "용도변경하는 경우에는 용도변경 시점의 부설주차장 설치기준에 따라 변경 후 용도의 주차대수와 변경 전 용도의 주차대수를 산정하여 그 차이에 해당하는 부설주차장을 추가로 확보하여야 한다"),
    });

    [Fact]
    public void 자료에_있는_인용만_통과()
    {
        var ok = ProjectQuestions.Check(
            "■ 질문 요지: 카페로 바꾸면 주차\n■ 답: 해당 없음\n■ 근거:\n1. 「변경 후 용도의 주차대수와 변경 전 용도의 주차대수를 산정하여」 — 주차장법 시행령 제6조", Src);
        Assert.True(ok.Ok);
        Assert.EndsWith(ProjectQuestions.Disclaimer, ok.Text);

        var bad = ProjectQuestions.Check("■ 답: 해당\n■ 근거: 「주차대수는 100분의 50을 더 확보하여야 한다」", Src);
        Assert.False(bad.Ok);
        Assert.Single(bad.Unverified);
        Assert.Contains("횟수는 줄지 않았습니다", bad.Message);
    }

    [Fact]
    public void 확인_결과_줄은_원문이_아니다()
    {
        var sources = new[]
        {
            new QuestionSource("부설주차장", "300.00 m² / 134.00 m² = 2.24 대 (2 대)", "서울특별시 주차장 설치 및 관리 조례 [별표 1]",
                "제1종 근린생활시설 … 시설면적 134㎡당 1대"),
        };
        var src = ProjectQuestions.OriginalText(sources);
        Assert.DoesNotContain("2.24", src);
        Assert.False(ProjectQuestions.Check("■ 답: 2대\n■ 근거: 「300.00 m² / 134.00 m² = 2.24 대 (2 대)」", src).Ok);
        Assert.True(ProjectQuestions.Check("■ 답: 확인 결과 2대\n■ 근거: 「시설면적 134㎡당 1대」 — 조례 [별표 1]", src).Ok);
        Assert.Contains("결과: 300.00", ProjectQuestions.SourceText(sources));
    }

    [Fact]
    public void 인용_없는_답은_건축사_확인일_때만()
    {
        Assert.False(ProjectQuestions.Check("■ 답: 해당 없음 — 주차는 늘지 않습니다", Src).Ok);
        Assert.True(ProjectQuestions.Check("■ 답: 건축사 확인 필요 — 도면으로 정해지는 사항", Src).Ok);
        // 법령 이름만 감싼 「」는 인용으로 보지 않는다
        Assert.True(ProjectQuestions.Check("■ 답: 건축사 확인 필요 — 「주차장법 시행령」으로 정해지지 않음", Src).Ok);
    }

    [Fact]
    public void 주소마다_횟수를_센다()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lawreview-quota-{Guid.NewGuid():N}.json");
        try
        {
            var q = new QuestionQuota(path);
            Assert.Equal(0, q.Used("서울특별시 마포구 동교동 147-1"));
            Assert.Equal(1, q.Add("서울특별시 마포구 동교동 147-1"));
            Assert.Equal(2, q.Add("서울특별시마포구 동교동147-1"));   // 띄어쓰기는 보지 않는다
            Assert.Equal(2, new QuestionQuota(path).Used("서울특별시 마포구 동교동 147-1"));
        }
        finally { File.Delete(path); }
    }
}

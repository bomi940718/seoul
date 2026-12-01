using LawReview.Core.LawApi;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>허가 당시 법령(6-B) — 판 고르기와 조문 견주기.</summary>
public class PermitTimeLawTests
{
    private static readonly LawVersion[] Versions =
    {
        new("건축법", "273437", "20260227", "20250826", "일부개정"),
        new("건축법", "94283", "20091210", "20090609", "타법개정"),
        new("건축법", "94000", "20091210", "20090401", "일부개정"),
        new("건축법", "80000", "20080321", "20080321", "전부개정"),
        new("건축법", "70000", "20060101", "20051201", "일부개정"),
    };

    [Fact]
    public void 그날_시행_중이던_판()
    {
        Assert.Equal("94283", MolegClient.VersionAt(Versions, "20100315")!.SerialNo);   // 같은 시행일이면 늦게 공포된 판
        Assert.Equal("80000", MolegClient.VersionAt(Versions, "20080321")!.SerialNo);   // 시행일 당일 포함
        Assert.Null(MolegClient.VersionAt(Versions, "20000101"));
    }

    private static LawText Law(string baseDate, params Article[] arts) => new("건축법", "20261112", arts) { BaseDate = baseDate };

    [Fact]
    public void 같은_번호로_견주고_개정_표시는_보지_않는다()
    {
        var cur = Law("20080321", new Article("61", "일조 등의 확보를 위한 건축물의 높이 제한", "제61조(일조 등) ① 전용주거지역과 일반주거지역 안에서 … 띄어 건축하여야 한다. <개정 2026. 8. 11.>"));
        var same = Law("", new Article("61", "일조 등의 확보를 위한 건축물의 높이 제한", "제61조(일조 등) ①  전용주거지역과 일반주거지역 안에서 … 띄어 건축하여야 한다."));
        var diff = Law("", new Article("61", "일조 등의 확보를 위한 건축물의 높이 제한", "제61조(일조 등) ① 전용주거지역과 일반주거지역 안에서 … 높이 이하로 하여야 한다."));
        Assert.Equal("같음", PermitTimeLaw.Compare(cur, "61", same, "2012-05-01").Status);
        var d = PermitTimeLaw.Compare(cur, "61", diff, "2012-05-01");
        Assert.Equal("다름", d.Status);
        Assert.StartsWith("당시 제61조", d.ThenLabel);
    }

    [Fact]
    public void 전부개정_전_허가면_제목이_같은_조문으로()
    {
        var cur = Law("20080321", new Article("61", "일조 등의 확보를 위한 건축물의 높이 제한", "① 현행 본문"));
        var old = Law("", new Article("53", "일조 등의 확보를 위한 건축물의 높이 제한", "① 옛 본문"),
            new Article("61", "건축물의 마감재료", "① 다른 조문"));
        var c = PermitTimeLaw.Compare(cur, "61", old, "2005-06-01");
        Assert.Equal("다름", c.Status);
        Assert.Equal("당시 제53조(일조 등의 확보를 위한 건축물의 높이 제한)", c.ThenLabel);
        Assert.Contains("전부개정(2008-03-21) 전", c.Note);
        Assert.Equal("당시 없음", PermitTimeLaw.Compare(cur, "61", Law("", new Article("53", "다른 제목", "x")), "2005-06-01").Status);
    }
}

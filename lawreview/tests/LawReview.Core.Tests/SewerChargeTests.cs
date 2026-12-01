using LawReview.Core.Entry;
using LawReview.Core.LawApi;
using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 하수도 원인자부담금(하수도법 제61조 · 지자체 조례) — 2026-11-28 법제처 연계로 받은 조례 조문 원문(앞부분)을 그대로 둔다.
/// </summary>
public class SewerChargeTests
{
    private const string Seoul =
        "제29조(원인자부담금 산정기준 등) ① 법 제61조제1항에 따른 원인자부담금의 산정기준은 다음 각 호와 같다.\n" +
        "2. 원인자부담금 부과대상 오수발생량은 신축ㆍ증축ㆍ용도변경 등 각각의 행정행위로 인한 오수발생량이 10㎥/일 이상인 경우 전체 오수발생량으로 한다.\n" +
        "4. 원인자부담금의 단위단가는 별표 6의 산정방식에 따라 산정한 금액을 초과하지 않는 범위에서 매년 2월말까지 공고한다.";
    private const string Anyang =
        "제17조(개별건축물 등에 대한 원인자부담금)① 법 제61조제1항에 따른 원인자부담금의 산정 기준 및 징수방법은 다음 각 호와 같다.2. 원인자부담금 부과대상 오수발생량은 " +
        "다음과 같이 산정하며 별표 5의 산정 예시와 같다.가. 건축물의 신축ㆍ증축ㆍ용도변경 등으로 인하여 1일 10세제곱미터이상의 오수가 발생할 경우에는 전체 오수발생량" +
        "나. 여러 차례에 걸친 건축물의 증축ㆍ용도변경 등으로 인하여 1일 10세제곱미터 이상의 오수가 발생할 경우에는 10세제곱미터를 초과하는 양";
    private const string Suwon =
        "제21조(건축물 등에 대한 원인자부담금) ① 법 제61조제1항에 따른 원인자부담금의 산정기준ㆍ징수방법 등은 다음 각 호와 같이 한다.2. 원인자부담금 부과대상 오수발생량은 " +
        "다음과 같이 산정한다.가. 신축ㆍ증축ㆍ용도변경 등 각각의 행정행위로 인한 오수발생량 1일 10세제곱미터 이상인 경우 전체 오수발생량 (개정 2012.11.14)";
    private const string DaejeonArticle =
        "제18조(건축물 등에 대한 원인자부담금)①법 제61조제1항에 따른 원인자부담금의 산정기준은 별표 4와 같다.②오수발생량에 대한 원인자부담금 단위단가는 별표 5의 산정방식에 따라 산정한 금액을 초과하지 않는 범위안에서 공고하여야 한다.";
    private const string OtherWork = "제18조(타공사의 원인자부담금)① 법 제61조제2항에 따른 타공사의 원인자부담금은 해당 공사에 소요되는 비용의 전부를 부담하여야 한다.";

    private const string Incheon =
        "제17조(개별건축물 등에 대한 원인자부담금)①법 제61조제1항에 의한 원인자부담금의 산정기준·징수방법 등은 다음과 같다.2. 원인자부담금 부과대상 오수발생량은 다음과 같이 산정한다." +
        "가. 신축·증축·용도변경·표시변경 등 각각의 행정행위로 인한 1일 오수발생량이 10세제곱미터 이상인 경우 전체오수발생량나. 수회에 걸쳐 …";

    private const string Yongin =
        "제15조(개별건축물 등에 대한 원인자부담금)① 법 제61조제1항에 따른 원인자부담금의 산정기준은 다음 각 호와 같다.2. 원인자부담금 부과대상 오수 발생량: 다음 각 목에 따라 산정할 것." +
        "가. 신축ㆍ증축ㆍ용도변경 등 각각의 행정행위(이하 “행정행위”라 한다)에 따라 제1호의 산정기준으로 산정한 1일 오수 발생량의 증가분이 10세제곱미터 이상인 경우 그 증가된 오수 발생량 전체나. …";

    [Theory]
    [InlineData("용인시 하수도 사용 조례", "15", "개별건축물 등에 대한 원인자부담금", Yongin, "제15조")]
    [InlineData("인천광역시 하수도 사용 조례", "17", "개별건축물 등에 대한 원인자부담금", Incheon, "제17조")]
    [InlineData("서울특별시 하수도 사용 조례", "29", "원인자부담금 산정기준 등", Seoul, "제29조")]
    [InlineData("안양시 하수도 조례", "17", "개별건축물 등에 대한 원인자부담금", Anyang, "제17조")]
    [InlineData("수원시 하수도 사용 조례", "21", "건축물 등에 대한 원인자부담금", Suwon, "제21조")]
    public void 조례_조문에서_부과_기준_10세제곱미터와_전체_부과를_읽는다(string name, string no, string title, string body, string label)
    {
        var r = SewerCharge.Parse(name, new[] { new Article("18", "타공사의 원인자부담금", OtherWork), new Article(no, title, body) })!;
        Assert.Equal(10, r.Threshold);
        Assert.True(r.Whole);
        Assert.Null(r.UnitPrice);                                         // 단가는 해마다 공고 — 조례에 금액 없음
        Assert.Equal($"{name} {label}", r.Where);
        Assert.Matches(@"(전체\s*오수발생량|발생량 전체)$", r.Quote);
    }

    [Fact]
    public void 조문에_숫자가_없으면_가리킨_별표에서_읽는다()
    {
        var article = new Article("18", "건축물 등에 대한 원인자부담금", DaejeonArticle);
        var none = SewerCharge.Parse("대전광역시 하수도 사용 조례", new[] { article })!;
        Assert.Null(none.Threshold);
        var annex = new AnnexLines("별표 4", "원인자부담금 산정기준", new[] { "1. 부과대상 오수발생량", "가. 건축물의 신축ㆍ증축ㆍ용도변경 등으로 1일 10㎥ 이상 오수가 증가하는 경우 전체 오수발생량" });
        var r = SewerCharge.Parse("대전광역시 하수도 사용 조례", new[] { article }, new[] { annex })!;
        Assert.Equal(10, r.Threshold);
        Assert.Equal("대전광역시 하수도 사용 조례 제18조 · 별표 4", r.Where);
    }

    [Fact]
    public void 부산_별표처럼_띄어쓰기_없는_전체오수발생량도_전체_부과로_읽는다()
    {
        var article = new Article("10", "원인자부담금", "제10조(원인자부담금) ① 법 제61조제1항에 따른 원인자부담금의 산정기준은 별표 1과 같다.");
        var annex = new AnnexLines("별표 1", "원인자부담금 산정기준", new[] { "1. 신축․증축․용도변경 등 각각의 행위로 인한 오수발생량이 10세제곱미터/일 이상인 경우 전체오수발생량을 오수발생량으로 봄." });
        var r = SewerCharge.Parse("부산광역시 하수도 사용 조례", new[] { article }, new[] { annex })!;
        Assert.Equal(10, r.Threshold);
        Assert.True(r.Whole);
        Assert.EndsWith("전체오수발생량", r.Quote);
    }

    [Fact]
    public void 묶음_별표에서_조문이_가리킨_별표_부분만_자른다()
    {
        var lines = new[] { "[별표 3] 점용료", "1일 50㎥ 이상 …", "[별표 4] 원인자부담금 산정기준", "1일 10㎥ 이상 전체 오수발생량", "[별표 5] 단위단가 산정방식", "…" };
        var sec = SewerCharge.Section(lines, new[] { "4", "5" })!.Value;
        Assert.Equal("별표 4", sec.Label);
        Assert.Equal(new[] { "[별표 4] 원인자부담금 산정기준", "1일 10㎥ 이상 전체 오수발생량" }, sec.Lines);
    }

    [Fact]
    public void 타공사_조문만_있으면_기준이_없다() =>
        Assert.Null(SewerCharge.Parse("안양시 하수도 조례", new[] { new Article("18", "타공사의 원인자부담금", OtherWork) }));

    [Fact]
    public void 기준_미만은_대상_아님_이상은_대상_단가는_공고()
    {
        var r = SewerCharge.Parse("서울특별시 하수도 사용 조례", new[] { new Article("29", "원인자부담금 산정기준 등", Seoul) });
        var (due, s, line) = SewerCharge.Judge(r, 7.5, "늘어나는 오수량");
        Assert.False(due);
        Assert.Equal("원인자부담금 부과 대상 아님", s);
        Assert.Contains("7.5㎥/일 < 10㎥/일", line);
        (due, s, line) = SewerCharge.Judge(r, 12.25, "신축 오수량");
        Assert.True(due);
        Assert.Contains("부과 오수량 12.25㎥/일(전체)", line);
        Assert.Contains("해마다 지자체 공고", line);
        Assert.Null(SewerCharge.Judge(null, 12, "신축 오수량").Due);
    }

    [Fact]
    public void 조례에_단가가_적혀_있으면_곱한다()
    {
        var body = Seoul.Replace("별표 6의 산정방식에 따라 산정한 금액을 초과하지 않는 범위에서 매년 2월말까지 공고한다", "1세제곱미터당 1,500,000원으로 한다");
        var r = SewerCharge.Parse("가상시 하수도 조례", new[] { new Article("29", "원인자부담금", body) })!;
        Assert.Equal(1_500_000, r.UnitPrice);
        Assert.Contains("= 약 18,000,000원", SewerCharge.Judge(r, 12, "신축 오수량").Line);
    }
}

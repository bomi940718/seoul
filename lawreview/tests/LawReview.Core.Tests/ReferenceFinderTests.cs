using LawReview.Core.Review;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>참고 해석(5-C) — 같은 조문 인용만 고르는 글자 규칙.</summary>
public class ReferenceFinderTests
{
    [Theory]
    [InlineData("서울특별시 - 「건축법」 제61조제2항에 따른 일조 등의 확보를 위한 높이 제한", "건축법", "61", true)]
    [InlineData("건축법 제61조, 건축법 시행령 제86조", "건축법", "61", true)]
    [InlineData("「건축법」제61조 적용 관련", "건축법", "61", true)]
    [InlineData("「건축법 시행령」 제61조제2항에 따른 외벽 마감재료", "건축법", "61", false)]   // 다른 법령
    [InlineData("구 건축법(2008. 3. 21. 전부 개정되기 전의 것) 제53조", "건축법", "53", false)]
    [InlineData("구 건축법 제61조", "건축법", "61", false)]                                  // 옛 법
    [InlineData("구 「건축법」 제61조", "건축법", "61", false)]
    [InlineData("「건축법」 제61조의2", "건축법", "61", false)]                              // 가지 조문은 다른 조문
    [InlineData("「건축법」 제61조의2", "건축법", "61의2", true)]
    [InlineData("「건축법」 제6조", "건축법", "61", false)]
    [InlineData("「건축법」 제611조", "건축법", "61", false)]
    [InlineData("「주택건축법」 제61조", "건축법", "61", false)]                              // 이름 안에 든 다른 법
    [InlineData("「장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률」 제7조", "장애인·노인·임산부 등의 편의증진 보장에 관한 법률", "7", true)]
    [InlineData("같은 법 제61조에 따라", "건축법", "61", false)]                              // 이름 없는 인용은 세지 않는다
    public void 같은_법령_같은_조문만(string text, string law, string article, bool expected)
    {
        Assert.Equal(expected, ReferenceFinder.Cites(text, law, article) is not null);
    }

    [Fact]
    public void 근거_문구가_든_조_항_호를_찾는다()
    {
        var body = "제61조(일조 등의 확보를 위한 건축물의 높이 제한) ① 전용주거지역과 일반주거지역 안에서 건축하는 건축물의 높이는 " +
                   "일조(日照) 등의 확보를 위하여 정북방향(正北方向)의 인접 대지경계선으로부터 다음 각 호의 범위에서 건축조례로 정하는 거리 이상을 띄어 건축하여야 한다.\n" +
                   "1. 높이 10미터 이하인 부분: 인접 대지경계선으로부터 1.5미터 이상\n" +
                   "2. 높이 10미터를 초과하는 부분: 인접 대지경계선으로부터 해당 건축물 각 부분 높이의 2분의 1 이상\n" +
                   "② 다음 각 호의 어느 하나에 해당하는 공동주택은 …";
        var cites = new[] { new LawReview.Core.Review.CitedArticle("건축법", "61", "일조 등의 확보를 위한 건축물의 높이 제한", body, "20261112") };
        Assert.Equal("건축법 제61조제1항제2호", QuoteLocator.Locate(cites, "높이 10미터를 초과하는 부분")?.Location);
        Assert.Equal("건축법 제61조제1항", QuoteLocator.Locate(cites, "전용주거지역과 일반주거지역 안에서")?.Location);
        Assert.Equal("건축법 제61조제2항", QuoteLocator.Locate(cites, "해당하는 공동주택은")?.Location);
        Assert.Null(QuoteLocator.Locate(cites, "원문에 없는 문구입니다"));
    }

    [Fact]
    public void 조문_표기()
    {
        Assert.Equal("제61조", ReferenceFinder.ArticleLabel("61"));
        Assert.Equal("제5조의5", ReferenceFinder.ArticleLabel("5의5"));
    }
}

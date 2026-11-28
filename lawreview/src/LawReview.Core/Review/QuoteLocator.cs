using System.Text.RegularExpressions;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>
/// 판정 카드(5단계 5-D)의 "근거 원문 위치" — 판정을 가른 원문 문구가 인용 조문의 어느 조·항·호·목에 있는지.
/// 위치는 원문 줄의 머리(①, 1., 가.)로만 정한다.
/// </summary>
public static class QuoteLocator
{
    private static readonly Regex HangRx = new(@"^([①-⑳])", RegexOptions.Compiled);
    private static readonly Regex HoRx = new(@"^(\d+)(?:의(\d+))?\.(?!\d)", RegexOptions.Compiled);
    private static readonly Regex MokRx = new(@"^([가-하])\.", RegexOptions.Compiled);

    /// <summary>문구가 든 인용 조문과 그 위치(“건축법 제61조제1항제2호”). 못 찾으면 null.</summary>
    public static (CitedArticle Citation, string Location)? Locate(IReadOnlyList<CitedArticle> citations, string? quote)
    {
        if (string.IsNullOrWhiteSpace(quote)) return null;
        var q = Norm(quote);
        if (q.Length < 4) return null;
        foreach (var c in citations)
        {
            if (!CriterionReader.ContainsLoosely($"{c.Title}\n{c.Body}", quote)) continue;
            var lines = ArticleText.ForDisplay(c.Body).Replace("\r", "").Split('\n');
            // 줄마다 붙여 가며 문구가 처음 나타나는 줄을 찾는다(문구가 여러 줄에 걸칠 수 있다).
            var joined = "";
            var at = -1;
            var starts = new List<int>();
            foreach (var l in lines) { starts.Add(joined.Length); joined += Norm(l); }
            var idx = joined.IndexOf(q, StringComparison.Ordinal);
            if (idx >= 0) at = starts.FindLastIndex(s => s <= idx);
            var art = c.ArticleNo is { Length: > 0 } and not "-" ? ReferenceFinder.ArticleLabel(c.ArticleNo) : "";
            var head = $"{c.LawName} {art}".TrimEnd();
            if (at < 0) return (c, head);
            string? hang = null, ho = null, mok = null;
            for (var i = 0; i <= at; i++)
            {
                var t = lines[i].Trim();
                if (HangRx.Match(t) is { Success: true } h) { hang = $"제{h.Groups[1].Value[0] - '①' + 1}항"; ho = mok = null; }
                else if (HoRx.Match(t) is { Success: true } o) { ho = $"제{o.Groups[1].Value}호" + (o.Groups[2].Success ? $"의{o.Groups[2].Value}" : ""); mok = null; }
                else if (MokRx.Match(t) is { Success: true } m && ho is not null) mok = $"{m.Groups[1].Value}목";
            }
            return (c, head + hang + ho + mok);
        }
        return null;
    }

    /// <summary>판정 사유를 "사유 본문"과 "근거 원문 문구"(「…」)로 나눈다.</summary>
    public static (string Head, string? Quote) SplitReason(string? reason) => ReviewEngine.SplitReason(reason);

    private static string Norm(string s) => new string(CriterionReader.Squeeze(s).Squeezed
        .Where(ch => ch is not ('"' or '“' or '”' or '\'' or '‘' or '’'))
        .Select(ch => ch is '·' or '・' or '•' ? 'ㆍ' : ch).ToArray());
}

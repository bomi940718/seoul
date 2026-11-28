using System.Text.RegularExpressions;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>허가 당시 조문과 현행 조문을 견준 결과. <paramref name="Status"/> = 같음 · 다름 · 당시 없음.</summary>
public sealed record ArticleThen(string Status, string Note, string? ThenLabel, string? ThenBody, string? CurrentBody);

/// <summary>
/// 허가 당시 법령(6단계 6-B) — 기존 건축물의 대장 허가일에 시행 중이던 판의 조문과 현행 조문을 견준다.
/// 조문 번호로 잇되, 허가일이 현행 본문의 마지막 전부개정(<see cref="LawText.BaseDate"/>) 전이면 번호가 바뀌었으므로
/// **조문 제목이 같은 조문**으로 잇고 그 사실을 적는다(건축법: 2008-03-21 전부개정 — 옛 제53조 → 현행 제61조 같은 일).
/// 본문 비교는 개정 표시(&lt;개정 …&gt;·[본조신설 …])와 띄어쓰기를 빼고 글자로만 한다.
/// </summary>
public static class PermitTimeLaw
{
    public static ArticleThen Compare(LawText current, string articleNo, LawText then, string permitDate)
    {
        var cur = current.FindArticle(articleNo);
        if (cur is null) return new("당시 없음", $"현행 제{articleNo}조를 찾지 못함", null, null, null);
        var crosses = current.BaseDate.Length == 8 && string.CompareOrdinal(Digits(permitDate), current.BaseDate) < 0;
        Article? old;
        var note = "";
        if (!crosses) old = then.FindArticle(articleNo);
        else
        {
            var key = Squeeze(cur.Title);
            old = key.Length == 0 ? null : then.Articles.FirstOrDefault(a => Squeeze(a.Title) == key);
            note = $"허가일이 전부개정({Fmt(current.BaseDate)}) 전 — 조문 번호가 달라 제목이 같은 조문으로 견줌";
        }
        if (old is null)
            return new("당시 없음", crosses ? $"{note} · 당시 같은 제목 조문 없음" : $"당시 제{articleNo}조 없음", null, null, cur.Body);
        var label = $"당시 제{old.Number.Replace("의", "조의")}{(old.Number.Contains('의') ? "" : "조")}({old.Title})";
        var same = Normalize(old.Body) == Normalize(cur.Body);
        return new(same ? "같음" : "다름", note, label, old.Body, cur.Body);
    }

    /// <summary>비교용 본문 — 조문 머리(제N조(제목)), 개정·신설 표시, 띄어쓰기, 가운뎃점 모양을 뺀다.</summary>
    public static string Normalize(string body)
    {
        var s = Regex.Replace(body, @"^\s*제\d+조(의\d+)?\s*(\([^)]*\))?", "");
        s = Regex.Replace(s, @"<(개정|신설|삭제|전문개정)[^>]*>|\[(본조신설|전문개정|제목개정|종전)[^\]]*\]", "");
        return Regex.Replace(s, @"[\s·ㆍ・]", "");
    }

    private static string Squeeze(string s) => Regex.Replace(s ?? "", @"[\s·ㆍ・]", "");
    private static string Digits(string d) => Regex.Replace(d ?? "", @"\D", "");
    private static string Fmt(string d) => d.Length == 8 ? $"{d[..4]}-{d[4..6]}-{d[6..]}" : d;
}

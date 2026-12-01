using System.Text.Json;
using System.Text.RegularExpressions;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>같은 조문을 인용한 참고 해석 한 건. <paramref name="Where"/> = 인용이 적힌 칸(안건명·참조조문·질의요지 …), <paramref name="Excerpt"/> = 그 문장.</summary>
public sealed record ReferenceHit(ReferenceCase Case, string Where, string Excerpt);

/// <summary>
/// 참고 해석(5단계 5-C) — 해석례·국토부 질의회신·판례·행정심판례 중 **검토 줄이 인용한 조문을 똑같이 인용한 것만** 고른다.
/// 조문이 아니므로 판정 근거로 쓰지 않는다(대원칙 — 인용은 현행 조문 원문만).
///
/// 고르는 규칙(모두 글자 그대로):
///  · 「법령 이름」 제N조(또는 띄어 쓴 법령 이름 바로 뒤 제N조)가 안건명·참조조문·질의요지·회답에 적혀 있다 — "같은 법"·"동법"처럼 이름 없는 인용은 세지 않는다.
///  · "구 건축법 …"처럼 옛 법을 가리킨 인용, "건축법 시행령 제N조"처럼 다른 법령은 세지 않는다.
///  · 해석·선고일이 현행 본문의 마지막 전부개정일(<see cref="LawText.BaseDate"/>) 앞이면 옛 조문 번호라 뺀다.
/// 법제처 검색은 낱말 검색(“건축법” 그리고 “제61조”)이라 후보를 받은 뒤 본문으로 다시 확인한다.
/// </summary>
public static class ReferenceFinder
{
    public static readonly ReferenceKind[] Kinds =
        { ReferenceKind.MinistryReply, ReferenceKind.Interpretation, ReferenceKind.Precedent, ReferenceKind.AdminAppeal };

    /// <summary>“61” → “제61조”, “5의5” → “제5조의5”.</summary>
    public static string ArticleLabel(string article) =>
        article.Contains('의') ? $"제{article.Replace("의", "조의")}" : $"제{article}조";

    /// <summary>
    /// 글에 이 법령·조문 인용이 있으면 그 문장(앞뒤 60자)을, 없으면 null.
    /// “「건축법」 제61조제2항”, “건축법 제61조”, “「건축법」제61조” — 다음 글자가 숫자·“의”면(제61조의2) 다른 조문이다.
    /// </summary>
    public static string? Cites(string? text, string lawName, string article)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        // 법령 이름 글자 사이 띄어쓰기·가운뎃점은 표기마다 다르다(“장애인ㆍ노인ㆍ임산부” / “장애인·노인·임산부”).
        var law = string.Join(@"[\s·ㆍ・]*", BuildingCode.Squeeze(lawName).Select(c => Regex.Escape(c.ToString())));
        var art = Regex.Escape(ArticleLabel(article)).Replace("조의", @"조\s*의\s*");
        var rx = new Regex($@"(?<![가-힣])(?<!구\s?)(?<!구\s?「)「?\s*{law}\s*」?\s*{art.Replace("제", @"제\s*")}(?!\s*의\s*\d)(?!\d)");
        foreach (Match m in rx.Matches(text))
        {
            var start = Math.Max(0, m.Index - 60);
            var end = Math.Min(text.Length, m.Index + m.Length + 60);
            return (start > 0 ? "…" : "") + Regex.Replace(text[start..end], @"\s+", " ").Trim() + (end < text.Length ? "…" : "");
        }
        return null;
    }

    /// <summary>
    /// 한 조문의 참고 해석. 종류마다 최신순 후보 <paramref name="candidates"/>건을 받고 안건명으로 먼저 확인,
    /// 그다음 본문을 최대 <paramref name="maxBodies"/>건 받아 확인한다. 종류마다 <paramref name="perKind"/>건까지.
    /// </summary>
    public static async Task<IReadOnlyList<ReferenceHit>> FindAsync(MolegClient moleg, string lawName, string article,
        string baseDate, int perKind = 3, int candidates = 20, int maxBodies = 8, CancellationToken ct = default)
    {
        var hits = new List<ReferenceHit>();
        var since = baseDate.Length == 8 ? $"{baseDate[..4]}.{baseDate[4..6]}.{baseDate[6..]}" : "";
        foreach (var kind in Kinds)
        {
            ReferenceSearchResult found;
            try
            {
                found = await moleg.SearchReferenceCasesAsync(kind, $"{lawName} {ArticleLabel(article)}", searchBody: true,
                    display: candidates, ct: ct, newestFirst: true);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException
                                       && !ct.IsCancellationRequested)
            {
                continue;
            }
            var pool = found.Items.Where(c => since.Length == 0 || string.CompareOrdinal(c.Date, since) >= 0)
                .GroupBy(c => c.Title).Select(g => g.First())
                // 같은 회신이 안건명만 달리 두 번 실린 것(안건번호·날짜가 같음)도 하나로
                .GroupBy(c => c.CaseNo.Length > 0 ? $"{c.CaseNo}|{c.Date}" : c.Id).Select(g => g.First()).ToList();
            var mine = new List<ReferenceHit>();
            foreach (var c in pool)
                if (mine.Count < perKind && Cites(c.Title, lawName, article) is { } t) mine.Add(new ReferenceHit(c, "안건명", t));
            var fetched = 0;
            foreach (var c in pool.Where(c => mine.All(h => h.Case.Id != c.Id)))
            {
                if (mine.Count >= perKind || fetched >= maxBodies) break;
                fetched++;
                ReferenceCaseBody? body;
                try { body = await moleg.GetReferenceCaseAsync(kind, c.Id, ct); }
                catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException
                                           && !ct.IsCancellationRequested) { continue; }
                if (body is null) continue;
                var where = kind == ReferenceKind.Precedent ? "참조조문" : "관련법령";
                var excerpt = Cites(body.RelatedLaws, lawName, article);
                if (excerpt is null && (excerpt = Cites(body.Question, lawName, article)) is not null)
                    where = kind == ReferenceKind.Precedent ? "판시사항" : kind == ReferenceKind.AdminAppeal ? "청구취지" : "질의요지";
                if (excerpt is null && (excerpt = Cites(body.Answer, lawName, article)) is not null)
                    where = kind == ReferenceKind.Precedent ? "판결요지" : kind == ReferenceKind.AdminAppeal ? "재결요지" : "회답";
                // 판례 전문은 수만 자라 다른 사건 법령도 섞인다 — 해석례·질의회신·행정심판의 이유만 본다.
                if (excerpt is null && kind != ReferenceKind.Precedent && (excerpt = Cites(body.Reason, lawName, article)) is not null)
                    where = "이유";
                if (excerpt is not null) mine.Add(new ReferenceHit(c, where, excerpt));
            }
            hits.AddRange(mine);
        }
        return hits;
    }
}

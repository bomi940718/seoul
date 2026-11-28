using LawReview.Core.LawApi;
using LawReview.Core.Models;

namespace LawReview.Core.Review;

/// <summary>
/// 다른 법령의 지역·지구(5단계 5-B) — 토지이용계획 지역·지구 이름 → 근거 법률(토지이용규제 기본법령 목록) →
/// 그 법률에서 허가 때 확인할 조문(한국건축규정 별표 1) → 「해당 지번 관련 주요 법규」에 조문 원문 행.
/// 두 목록 모두 공식 자료라 판단이 들어가지 않는다. 국토계획법 지역·지구는 설계개요·용도지역·지구단위계획 줄이 다룬다.
/// </summary>
public sealed partial class ReviewEngine
{
    internal const string SiteSection = "해당 지번 관련 주요 법규";

    /// <summary>다른 법령의 지역·지구 행을 더할지. 건축주·중개사 체크리스트(공개 입구)는 끈다.</summary>
    public bool WithSiteZones { get; init; } = true;

    private async Task AddZoneRowsAsync(ProjectInput project, IReadOnlyList<ChecklistItem> checklist, ReviewResult result,
        CancellationToken ct)
    {
        if (project.UseZones.Count == 0) return;
        Report("다른 법령의 지역·지구 — 토지이용규제 기본법령 목록·한국건축규정 읽는 중...");
        var zoneLaws = await BuildingCodeSource.ZonesAsync(_law, ct);
        if (zoneLaws is null)
        {
            Report("토지이용규제 기본법령 목록을 받지 못해 다른 법령의 지역·지구 행을 만들지 않았습니다.");
            return;
        }
        var code = await BuildingCodeSource.CodeAsync(_law, ct);

        // 체크리스트가 이미 인용하는 조문(예: 건축법 제60조 — 가로구역별 최고 높이 제한지역)은 그 줄이 다룬다.
        var cited = checklist.SelectMany(i => i.Basis)
            .Where(b => b.Target == LawTarget.Law && b.Article is { Length: > 0 })
            .Select(b => (BuildingCode.Squeeze(b.LawName), b.Article!)).ToHashSet();

        var unknown = new List<string>();
        var seen = new HashSet<string>();
        foreach (var zone in project.UseZones)
        {
            var key = BuildingCodeMatch.ZoneKey(zone);
            if (key.Length == 0 || !seen.Add(key)) continue;
            var laws = zoneLaws.Find(BuildingCodeMatch.StripNote(zone));
            if (laws.Count == 0) { unknown.Add(BuildingCodeMatch.StripNote(zone)); continue; }
            foreach (var z in laws.Where(l => !ZoneLaws.IsPlanningAct(l)).GroupBy(l => BuildingCode.Squeeze(l.LawName)).Select(g => g.First()))
            {
                if (z.Articles.Any(a => cited.Contains((BuildingCode.Squeeze(z.LawName), a)))) continue;
                result.Rows.Add(await ZoneRowAsync(BuildingCodeMatch.StripNote(zone), z, code, zoneLaws, result, ct));
            }
        }

        if (unknown.Count > 0)
            result.Rows.Add(new ReviewRow
            {
                Item = new ChecklistItem { Id = "zone:unlisted", Title = "그 밖의 지역·지구", Section = SiteSection, Judgment = JudgmentType.Manual },
                Applicability = Applicability.확인필요,
                Reason = $"토지이용계획: {string.Join(", ", unknown)}\n토지이용규제 기본법 [별표]·시행령 [별표 1]·시행령 제9조제4항에 없는 이름 — 근거 법률을 원문 목록으로 잇지 못함",
            });
    }

    /// <summary>
    /// 지역·지구 한 줄: 한국건축규정 조항 중 ① 조문 제목·체크항목 첫 줄에 이 이름이 든 것 → ② 없으면 같은 법률의 조항 →
    /// ③ 그것도 없으면 지정 근거 조문(토지이용규제 기본법령 목록의 근거 칸).
    /// </summary>
    private async Task<ReviewRow> ZoneRowAsync(string zone, ZoneLaw z, BuildingCode? code, ZoneLaws zoneLaws,
        ReviewResult result, CancellationToken ct)
    {
        var key = BuildingCode.Squeeze(zone);
        // 조항 이름이 이 지역·지구이거나 그 윗단계(교육환경보호구역 ⊃ 상대보호구역 — 근거 조·항·호가 앞부분)인 것
        var named = code?.Provisions.Where(p => p.Article is not null
            && BuildingCodeMatch.ZoneNames(p, zoneLaws).Any(n => BuildingCode.Squeeze(n) == key
                || zoneLaws.Find(n).Any(r => BuildingCodeMatch.SameArticle(r, z)))).ToList() ?? new();
        var sameLaw = named.Count > 0 ? new List<CodeProvision>()
            : code?.Provisions.Where(p => p.Article is not null && ZoneLaws.SameLaw(p.LawName, z.LawName)).ToList() ?? new();
        var picks = named.Count > 0 ? named : sameLaw;

        var lines = new List<string> { $"토지이용계획: {zone} — 근거 {z.Basis} ({z.Source})" };
        var row = new ReviewRow
        {
            Item = new ChecklistItem { Id = $"zone:{key}", Title = zone, Section = SiteSection, Judgment = JudgmentType.Manual },
            Applicability = Applicability.적용,
        };

        if (picks.Count > 0)
        {
            lines.Add((named.Count > 0 ? "한국건축규정에서 이 지역·지구를 다루는 조항: " : "한국건축규정에 실린 같은 법률 조항: ")
                      + string.Join(" · ", picks.Select(p => $"{p.Part[..1]} {p.No} {p.Label}")));
            foreach (var p in picks)
                row.Citations.Add(await ArticleCitationAsync(p.LawName, p.Article!, result, ct));
        }
        else
        {
            lines.Add("한국건축규정 별표 1에 이 법률 조항 없음 — 지정 근거 조문");
            foreach (var a in z.Articles)
                row.Citations.Add(await ArticleCitationAsync(z.LawName, a, result, ct));
        }
        row.Reason = string.Join("\n", lines);
        return row;
    }

    /// <summary>법령 이름과 조문 번호로 현행 원문 인용 한 건. 법령 이름이 현행과 다르면(옛 이름) 찾지 못했다고 적는다.</summary>
    private async Task<CitedArticle> ArticleCitationAsync(string lawName, string article, ReviewResult result, CancellationToken ct)
    {
        var text = await GetLawCachedAsync(lawName, LawTarget.Law, ct);
        if (text is null)
            return new CitedArticle(lawName, article, "(조회 실패)",
                "법제처에서 이 이름의 현행 법령을 찾지 못했습니다. 법령 이름이 바뀌었거나 폐지됐을 수 있습니다.", "");
        result.ReviewedLaws.TryAdd(text.Name.Length > 0 ? text.Name : lawName, text.EffectiveDate);
        var art = text.FindArticle(article);
        return art is null
            ? new CitedArticle(text.Name, article, "(조문 없음)", $"제{article}조를 현행 법령에서 찾지 못했습니다.", text.EffectiveDate)
            : new CitedArticle(text.Name, art.Number, art.Title, art.Body, text.EffectiveDate);
    }
}

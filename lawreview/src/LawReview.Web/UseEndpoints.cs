using System.Text.Json;
using LawReview.Core;
using LawReview.Core.LawApi;
using LawReview.Core.Review;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace LawReview.Web;

/// <summary>
/// 용도 분류(3-B) — 건축법 시행령 [별표 1] 현행 원문의 호·목 목록. 세 입구가 같이 쓴다(공개 모드에서도 열린다).
///  · GET /api/uses              → 호·목 전체(목록에서 고르기)
///  · GET /api/uses?q=휴게음식점&amp;area=350        → 원문에 그 낱말이 나오는 목 + 면적으로 정한 결과
///  · GET /api/uses?id=3-나&amp;q=휴게음식점&amp;area=350 → 고른 목에서 면적으로 정한 결과(기준을 넘으면 바뀐다)
/// </summary>
public static class UseEndpoints
{
    public static void Map(WebApplication app) =>
        app.MapGet("/api/uses", async (string? q, string? id, double? area) =>
        {
            var catalog = await CatalogAsync(AppSettings.Load());
            if (catalog is null) return Results.Ok(new { ok = false, message = "용도 목록(건축법 시행령 별표 1)을 법제처에서 받지 못했습니다." });

            var head = new { ok = true, source = catalog.Source, effective = catalog.EffectiveDate, areaNote = catalog.AreaNote };
            if (string.IsNullOrWhiteSpace(q) && string.IsNullOrWhiteSpace(id))
                return Results.Ok(new
                {
                    head.ok, head.source, head.effective, head.areaNote,
                    classes = catalog.Classes.Select(c => new { no = c.No, name = c.Name, head = c.Head, items = c.Items.Select(ItemDto) }),
                });

            var found = catalog.Search(q);
            var chosen = catalog.Find(id);
            var decision = chosen is not null ? catalog.Decide(chosen, area is > 0 ? area : null, q)
                : !string.IsNullOrWhiteSpace(q) ? catalog.Resolve(q, area is > 0 ? area : null) : null;
            return Results.Ok(new
            {
                head.ok, head.source, head.effective, head.areaNote,
                exact = found.Exact.Select(ItemDto),
                partial = found.Partial.Select(ItemDto),
                decision = decision is null ? null : DecisionDto(decision),
            });
        });

    private static readonly object Gate = new();
    private static (DateTime At, UseCatalog Catalog)? _cached;
    private static readonly Dictionary<string, (DateTime At, LawText Text)> _laws = new();
    private static (DateTime At, UseChangeRules Rules)? _rules;

    /// <summary>별표 1 목록 — 법제처 현행 원문을 받아 12시간 둔다. 키가 없거나 실패하면 null.</summary>
    internal static async Task<UseCatalog?> CatalogAsync(AppSettings s)
    {
        lock (Gate)
            if (_cached is { } c && DateTime.UtcNow - c.At < TimeSpan.FromHours(12)) return c.Catalog;
        var decree = await LawAsync(s, UseCatalog.DecreeId);
        var catalog = decree is null ? null : UseCatalog.FromDecree(decree);
        if (catalog is not null) lock (Gate) _cached = (DateTime.UtcNow, catalog);
        return catalog;
    }

    /// <summary>
    /// 법령 본문(시행 중인 판) — 법령ID별로 12시간 둔다. 건축법 시행령(별표 1·제14조)과 건축법(제19조·제61조)을 세 입구가 같이 쓴다.
    /// </summary>
    internal static async Task<LawText?> LawAsync(AppSettings s, string lawId)
    {
        lock (Gate)
            if (_laws.TryGetValue(lawId, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromHours(12)) return c.Text;
        if (s.MolegApiKey.Length == 0) return null;
        try
        {
            var text = await new MolegClient(ApiEndpoints.Http, s.MolegApiKey).GetLawTextByIdAsync(lawId);
            lock (Gate) _laws[lawId] = (DateTime.UtcNow, text);
            return text;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>용도변경 절차 규칙(건축법 제19조 + 시행령 제14조 원문). 시행령을 못 받으면 null, 법만 못 받으면 시설군 비교까지만.</summary>
    internal static async Task<UseChangeRules?> ChangeRulesAsync(AppSettings s)
    {
        lock (Gate)
            if (_rules is { } c && DateTime.UtcNow - c.At < TimeSpan.FromHours(12)) return c.Rules;
        var decree = await LawAsync(s, UseCatalog.DecreeId);
        if (decree is null) return null;
        var rules = UseChangeRules.FromLaws(decree, await LawAsync(s, UseChangeRules.ActId));
        if (rules is { HasAct: true }) lock (Gate) _rules = (DateTime.UtcNow, rules);
        return rules;
    }

    private static (DateTime At, AccessibilityRules Rules)? _bf;

    /// <summary>편의증진법 시행령 [별표 1]·[별표 2]·제5조(4-C). 12시간 보관.</summary>
    internal static async Task<AccessibilityRules?> AccessibilityAsync(AppSettings s)
    {
        lock (Gate)
            if (_bf is { } c && DateTime.UtcNow - c.At < TimeSpan.FromHours(12)) return c.Rules;
        var rules = AccessibilityRules.FromLaw(await LawAsync(s, AccessibilityRules.DecreeId));
        if (rules is not null) lock (Gate) _bf = (DateTime.UtcNow, rules);
        return rules;
    }

    private static (DateTime At, FireSystemRules Rules)? _fire;

    /// <summary>소방시설법 시행령 [별표 4]·[별표 2](4-E). 12시간 보관.</summary>
    private static (DateTime At, SewageRules? Rules, string Article)? _sewage;

    /// <summary>
    /// 오수발생량 고시 별표(행정규칙, 이름으로 찾음)와 하수도법 시행령 제24조 원문 — 12시간 보관. 못 받으면 (null, "").
    /// 고시는 법령ID가 없어 이름으로 찾고, 시행령도 이름이 같은 현행 법령을 고른다(본문 조회가 시행 전 판이면 법령ID로 현행을 다시 받는다).
    /// </summary>
    internal static async Task<(SewageRules? Rules, string Article)> SewageAsync(AppSettings s)
    {
        lock (Gate)
            if (_sewage is { } c && DateTime.UtcNow - c.At < TimeSpan.FromHours(12)) return (c.Rules, c.Article);
        if (s.MolegApiKey.Length == 0) return (null, "");
        try
        {
            var moleg = new MolegClient(ApiEndpoints.Http, s.MolegApiKey);
            SewageRules? rules = null;
            var hit = (await moleg.SearchAsync(SewageRules.NoticeName, LawTarget.AdminRule))
                .FirstOrDefault(h => h.Name.Replace(" ", "") == SewageRules.NoticeName.Replace(" ", ""));
            if (hit is not null)
            {
                var notice = await moleg.GetLawTextAsync(hit.SerialNo, LawTarget.AdminRule);
                var annex = notice.Annexes?.FirstOrDefault(a => a.Content.Length > 0);
                if (annex is not null) rules = SewageRules.Parse(annex.Content, notice.EffectiveDate);
            }
            var article = "";
            var law = (await moleg.SearchAsync("하수도법 시행령")).FirstOrDefault(h => h.Name.Replace(" ", "") == "하수도법시행령");
            if (law is not null && (await moleg.GetLawTextAsync(law.SerialNo)).FindArticle("24") is { } a24) article = a24.Body;
            lock (Gate) _sewage = (DateTime.UtcNow, rules, article);
            return (rules, article);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
        {
            return (null, "");
        }
    }

    private static readonly Dictionary<string, (DateTime At, SewerChargeRule? Rule)> _sewerCharge = new();

    /// <summary>하수도 원인자부담금 기준(하수도법 제61조를 받은 지자체 조례 — 기초 → 광역). 지자체마다 12시간 보관. 못 찾으면 null.</summary>
    internal static async Task<SewerChargeRule?> SewerChargeAsync(AppSettings s, string province, string city)
    {
        var key = $"{province}|{city}";
        lock (Gate)
            if (_sewerCharge.TryGetValue(key, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromHours(12)) return c.Rule;
        if (s.MolegApiKey.Length == 0) return null;
        try
        {
            var rule = await SewerCharge.FindAsync(new OrdinanceLocator(new MolegClient(ApiEndpoints.Http, s.MolegApiKey)), province, city);
            lock (Gate) _sewerCharge[key] = (DateTime.UtcNow, rule);
            return rule;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
        {
            return null;
        }
    }

    internal static async Task<FireSystemRules?> FireAsync(AppSettings s)
    {
        lock (Gate)
            if (_fire is { } c && DateTime.UtcNow - c.At < TimeSpan.FromHours(12)) return c.Rules;
        var rules = FireSystemRules.FromLaw(await LawAsync(s, FireSystemRules.DecreeId));
        if (rules is not null) lock (Gate) _fire = (DateTime.UtcNow, rules);
        return rules;
    }

    /// <summary>건축법 제61조제1항 원문(일조 대상 지역) — 첫 항 한 줄.</summary>
    /// <summary>건축법 제61조① 본문과 그 아래 호(“1. 높이 10미터 이하인 부분: …”) — ②가 나오기 전까지.</summary>
    internal static async Task<string?> SunlightTextAsync(AppSettings s)
    {
        var lines = (await LawAsync(s, UseChangeRules.ActId))?.FindArticle("61")?.Body.Replace("\r", "").Split('\n')
            .Select(l => l.Trim()).ToList();
        var start = lines?.FindIndex(l => l.StartsWith('①')) ?? -1;
        if (lines is null || start < 0) return null;
        var end = lines.FindIndex(start + 1, l => l.Length > 0 && l[0] is >= '②' and <= '⑳');
        return string.Join("\n", lines.Skip(start).Take((end < 0 ? lines.Count : end) - start).Where(l => l.Length > 0));
    }

    internal static object ItemDto(UseItem i) => new
    {
        id = i.Id,
        label = i.Label,
        basis = i.Basis,
        classNo = i.ClassNo,
        className = i.ClassName,
        mark = i.Mark,
        text = i.Text,
        limit = i.Limit is { } l ? new { value = l.Value, relation = l.Relation, phrase = l.Phrase, appliesTo = l.AppliesTo, more = l.MoreConditions } : null,
    };

    internal static object DecisionDto(UseDecision d) => new
    {
        status = d.Status,
        message = d.Message,
        notes = d.Notes,
        switched = d.Switched,
        areaUsed = d.AreaUsed,
        result = d.Result is null ? null : ItemDto(d.Result),
        chosen = d.Chosen is null ? null : ItemDto(d.Chosen),
        candidates = d.Candidates.Select(ItemDto),
    };
}

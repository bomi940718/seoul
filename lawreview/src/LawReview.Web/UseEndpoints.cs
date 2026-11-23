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

    /// <summary>별표 1 목록 — 법제처 현행 원문을 받아 12시간 둔다. 키가 없거나 실패하면 null.</summary>
    internal static async Task<UseCatalog?> CatalogAsync(AppSettings s)
    {
        lock (Gate)
            if (_cached is { } c && DateTime.UtcNow - c.At < TimeSpan.FromHours(12)) return c.Catalog;
        if (s.MolegApiKey.Length == 0) return null;
        try
        {
            var decree = await new MolegClient(ApiEndpoints.Http, s.MolegApiKey).GetLawTextByIdAsync(UseCatalog.DecreeId);
            var catalog = UseCatalog.FromDecree(decree);
            if (catalog is not null) lock (Gate) _cached = (DateTime.UtcNow, catalog);
            return catalog;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
        {
            return null;
        }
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

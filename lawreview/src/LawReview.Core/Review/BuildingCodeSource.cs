using System.Text.Json;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>
/// 한국건축규정(행정규칙, 이름으로 찾음)과 토지이용규제 기본법령(법령ID)을 법제처에서 받아 둔다 — 12시간 보관.
/// 검토 엔진(해당 지번 주요 법규)과 건축사 「한국건축규정」 탭이 같이 쓴다. 못 받으면 null.
/// </summary>
public static class BuildingCodeSource
{
    private static readonly object Gate = new();
    private static (DateTime At, BuildingCode? Code)? _code;
    private static (DateTime At, ZoneLaws? Zones)? _zones;
    private static readonly TimeSpan Keep = TimeSpan.FromHours(12);

    public static async Task<BuildingCode?> CodeAsync(MolegClient moleg, CancellationToken ct = default)
    {
        lock (Gate)
            if (_code is { } c && DateTime.UtcNow - c.At < Keep) return c.Code;
        BuildingCode? code = null;
        try
        {
            var hit = (await moleg.SearchAsync(BuildingCode.NoticeName, LawTarget.AdminRule, ct))
                .FirstOrDefault(h => BuildingCode.Squeeze(h.Name) == BuildingCode.Squeeze(BuildingCode.NoticeName));
            if (hit is not null)
            {
                var text = await moleg.GetLawTextAsync(hit.SerialNo, LawTarget.AdminRule, ct);
                var annexes = text.Annexes ?? Array.Empty<Annex>();
                async Task<string?> Content(string title)
                {
                    var a = annexes.FirstOrDefault(x => BuildingCode.Squeeze(x.Title) == BuildingCode.Squeeze(title));
                    if (a is null) return null;
                    return a.Content.Length > 0 ? a.Content : string.Join("\n", await moleg.DownloadAnnexTextAsync(a.Link, ct));
                }
                code = BuildingCode.Parse(await Content("한국건축규정"), await Content("한국건축규정 체크리스트"), text.EffectiveDate);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
        {
            if (ct.IsCancellationRequested) throw;
        }
        if (code is not null) lock (Gate) _code = (DateTime.UtcNow, code);
        return code;
    }

    public static async Task<ZoneLaws?> ZonesAsync(MolegClient moleg, CancellationToken ct = default)
    {
        lock (Gate)
            if (_zones is { } c && DateTime.UtcNow - c.At < Keep) return c.Zones;
        ZoneLaws? zones = null;
        try
        {
            var act = await moleg.GetLawTextByIdAsync(ZoneLaws.ActId, ct);
            var decree = await moleg.GetLawTextByIdAsync(ZoneLaws.DecreeId, ct);
            static string? Annex(LawText t, string titleWord) =>
                (t.Annexes ?? Array.Empty<Annex>()).FirstOrDefault(a => a.Title.Contains(titleWord, StringComparison.Ordinal)
                                                                        && a.Content.Length > 0)?.Content;
            zones = ZoneLaws.Parse(Annex(act, "토지이용규제를 하는"), Annex(decree, "토지이용규제를 하는"),
                decree.FindArticle("9")?.Body);
            if (zones.Rows.Count == 0) zones = null;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
        {
            if (ct.IsCancellationRequested) throw;
        }
        if (zones is not null) lock (Gate) _zones = (DateTime.UtcNow, zones);
        return zones;
    }
}

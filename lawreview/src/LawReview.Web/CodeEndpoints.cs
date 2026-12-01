using LawReview.Core;
using LawReview.Core.LawApi;
using LawReview.Core.Review;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace LawReview.Web;

/// <summary>
/// 건축사 「한국건축규정」 탭(5단계) — 고시 별표 1 조항 408개를 이 지번·이 건물과 원문 이름으로 잇는다.
/// 건축사 전용(공개 모드에는 등록하지 않는다).
/// </summary>
internal static class CodeEndpoints
{
    private static readonly object RefGate = new();
    private static readonly Dictionary<string, (DateTime At, object Body)> RefCache = new();
    private static readonly Dictionary<string, (DateTime At, object? Value)> LawCache = new();

    /// <summary>법령 판 목록·옛 판 본문 등 — 12시간 보관(옛 판은 바뀌지 않지만 메모리만 쓴다).</summary>
    private static async Task<T?> Cached<T>(string key, Func<Task<T?>> load) where T : class
    {
        lock (RefGate)
            if (LawCache.TryGetValue(key, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromHours(12)) return (T?)c.Value;
        var v = await load();
        if (v is not null) lock (RefGate) LawCache[key] = (DateTime.UtcNow, v);
        return v;
    }

    public static void Map(WebApplication app)
    {
        app.MapPost("/api/kbc", async (KbcDto dto) =>
        {
            var s = AppSettings.Load();
            if (s.MolegApiKey.Length == 0) return Results.Ok(new { ok = false, message = "설정에서 법제처 키를 먼저 입력하세요." });
            var moleg = new MolegClient(ApiEndpoints.Http, s.MolegApiKey);
            var code = await BuildingCodeSource.CodeAsync(moleg);
            var zoneLaws = await BuildingCodeSource.ZonesAsync(moleg);
            var catalog = await UseEndpoints.CatalogAsync(s);
            if (code is null || zoneLaws is null)
                return Results.Ok(new { ok = false, message = "한국건축규정 또는 토지이용규제 기본법령 원문을 받지 못했습니다." });

            // 이 건물 용도 = 면적표 용도를 건축법 시행령 별표 1 호로(면적 기준까지) — 못 가르면 입력 그대로.
            var uses = (dto.Floors ?? new()).Where(f => !string.IsNullOrWhiteSpace(f.Use))
                .GroupBy(f => f.Use!.Trim())
                .Select(g => catalog?.Resolve(g.Key, g.Sum(x => x.Area ?? 0)).Result?.ClassName ?? g.Key)
                .Append(dto.PrimaryUse ?? "").Where(u => u.Trim().Length > 0).Distinct().ToList();
            var allUses = catalog?.Classes.Select(c => c.Name).ToList() ?? new List<string>();
            var zones = (dto.Zones ?? new()).Where(z => z.Trim().Length > 0).ToList();
            var matches = BuildingCodeMatch.Match(code, zoneLaws, zones, uses, allUses, ChecklistLoader.LoadDefault());

            return Results.Ok(new
            {
                ok = true,
                notice = new { name = BuildingCode.NoticeName, effectiveDate = code.EffectiveDate },
                parts = code.Parts.Select(p => new { name = p.Part, stated = p.Stated, read = p.Read }),
                checkedCount = code.CheckedCount,
                uses,
                zones = zones.Select(z =>
                {
                    var laws = zoneLaws.Find(BuildingCodeMatch.StripNote(z));
                    return new
                    {
                        name = z,
                        laws = laws.Select(l => new { law = l.LawName, basis = l.Basis, source = l.Source, planning = ZoneLaws.IsPlanningAct(l) }),
                    };
                }),
                items = matches.Select(m => new
                {
                    part = m.Provision.Part, group = m.Provision.Group, use = m.Provision.Use, no = m.Provision.No,
                    label = m.Provision.Label, law = m.Provision.LawName, article = m.Provision.Article,
                    status = m.Status.ToString(), reason = m.Reason, checks = m.Provision.Checks,
                    reviewedBy = m.ReviewedBy.Select(r => new { id = r.Id, title = r.Title }),
                }),
            });
        });

        // 업무 유형 9종(6-A) — 정의 · 허가/신고 · 건축사 설계를 건축법·시행령 현행 원문에서.
        app.MapPost("/api/worktype", async (LawReview.Core.Models.ProjectInput p) =>
        {
            var s = AppSettings.Load();
            if (s.MolegApiKey.Length == 0) return Results.Ok(new { ok = false, message = "설정에서 법제처 키를 먼저 입력하세요." });
            var act = await UseEndpoints.LawAsync(s, WorkTypeRules.ActId);
            var decree = await UseEndpoints.LawAsync(s, WorkTypeRules.DecreeId);
            if (act is null || decree is null) return Results.Ok(new { ok = false, message = "건축법·시행령 원문을 받지 못했습니다." });
            var v = WorkTypeRules.Evaluate(act, decree, p);
            static object Line(WorkLine l) => new { result = l.Result, why = l.Why, where = l.Where, quote = l.Quote };
            return Results.Ok(new
            {
                ok = true, mode = v.Mode,
                definition = v.Definition.Select(d => new { where = d.Where, text = d.Text }),
                procedure = Line(v.Procedure), design = Line(v.Design),
                notes = v.Notes.Select(n => new { where = n.Where, text = n.Text }),
                effectiveDate = act.EffectiveDate,
            });
        });

        // 허가 당시 법령(6-B) — 대장 허가일에 시행 중이던 판의 같은 조문과 현행 조문을 견준다.
        app.MapGet("/api/article-at", async (string law, string article, string date) =>
        {
            var s = AppSettings.Load();
            if (s.MolegApiKey.Length == 0) return Results.Ok(new { ok = false, message = "설정에서 법제처 키를 먼저 입력하세요." });
            var day = new string(date.Where(char.IsDigit).ToArray());
            if (day.Length != 8) return Results.Ok(new { ok = false, message = "허가일(yyyy-MM-dd)이 필요합니다." });
            var moleg = new MolegClient(ApiEndpoints.Http, s.MolegApiKey);
            try
            {
                var lawId = await Cached($"id|{law}", () => moleg.FindLawIdAsync(law));
                if (lawId is null) return Results.Ok(new { ok = false, message = $"「{law}」 법령ID를 찾지 못했습니다." });
                var versions = await Cached($"v|{lawId}", async () => (IReadOnlyList<LawVersion>?)await moleg.GetLawVersionsAsync(lawId));
                var v = MolegClient.VersionAt(versions ?? Array.Empty<LawVersion>(), day);
                if (v is null) return Results.Ok(new { ok = false, message = $"{date}에는 「{law}」이(가) 시행 전이었습니다." });
                var current = await Cached($"cur|{lawId}", async () => (LawText?)await moleg.GetLawTextByIdAsync(lawId));
                var then = await Cached($"t|{v.SerialNo}|{v.EffectiveDate}", async () => (LawText?)await moleg.GetLawVersionTextAsync(v));
                if (current is null || then is null) return Results.Ok(new { ok = false, message = "법령 원문을 받지 못했습니다." });
                var c = PermitTimeLaw.Compare(current, article, then, day);
                static string Disp(string? b) => b is null ? "" : new CitedArticle("", "", "", b, "").DisplayBody;
                return Results.Ok(new
                {
                    ok = true, law = current.Name, article = ReferenceFinder.ArticleLabel(article),
                    version = new { name = v.Name, effectiveDate = v.EffectiveDate, promulgated = v.PromulgationDate, kind = v.Kind },
                    status = c.Status, note = c.Note, thenLabel = c.ThenLabel, thenBody = Disp(c.ThenBody), currentBody = Disp(c.CurrentBody),
                });
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException or TaskCanceledException)
            {
                return Results.Ok(new { ok = false, message = $"법제처 조회 실패 — {ex.Message}" });
            }
        });

        // 변경 재검토(6-C) — 저장한 검토서의 인용 조문을 현행 원문과 하나씩 견준다(법령 시행일이 바뀐 법령만 부른다).
        app.MapPost("/api/articles/check", async (ArticleCheckDto dto) =>
        {
            var s = AppSettings.Load();
            if (s.MolegApiKey.Length == 0) return Results.Ok(new { ok = false, message = "설정에서 법제처 키를 먼저 입력하세요." });
            var moleg = new MolegClient(ApiEndpoints.Http, s.MolegApiKey);
            var items = new List<object>();
            foreach (var g in (dto.Items ?? new()).Where(i => i.Law.Length > 0 && i.ArticleNo.Length > 0)
                         .GroupBy(i => (i.Law, i.ArticleNo)).Take(80))
            {
                string status;
                try
                {
                    var lawId = await Cached($"id|{g.Key.Law}", () => moleg.FindLawIdAsync(g.Key.Law));
                    var cur = lawId is null ? null : await Cached($"cur|{lawId}", async () => (LawText?)await moleg.GetLawTextByIdAsync(lawId));
                    var art = cur?.FindArticle(g.Key.ArticleNo);
                    // 저장한 본문은 호를 골라 실은 것(시행령 제2조 17·18호)일 수 있다 — 현행 본문 안에 그대로 들어 있으면 같음.
                    status = art is null ? (cur is null ? "확인 못 함" : "현행에 없음")
                        : PermitTimeLaw.Normalize(art.Body).Contains(PermitTimeLaw.Normalize(g.First().Body), StringComparison.Ordinal) ? "같음" : "바뀜";
                }
                catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException or TaskCanceledException)
                {
                    status = "확인 못 함";
                }
                items.Add(new { law = g.Key.Law, articleNo = g.Key.ArticleNo, status });
            }
            return Results.Ok(new { ok = true, items });
        });

        // 참고 해석(5-C) — 판정 카드를 펼치면 그 줄이 인용한 조문마다 부른다. 같은 조문을 인용한 것만, 12시간 보관.
        app.MapGet("/api/references", async (string law, string article) =>
        {
            var s = AppSettings.Load();
            if (s.MolegApiKey.Length == 0) return Results.Ok(new { ok = false, message = "설정에서 법제처 키를 먼저 입력하세요." });
            var key = $"{BuildingCode.Squeeze(law)}|{article}";
            lock (RefGate)
                if (RefCache.TryGetValue(key, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromHours(12)) return Results.Ok(c.Body);
            var moleg = new MolegClient(ApiEndpoints.Http, s.MolegApiKey);
            try
            {
                var hit = ReviewEngine.PickBestMatch(await moleg.SearchAsync(law), law);
                var text = hit is null ? null : await moleg.GetLawTextAsync(hit.SerialNo);
                var baseDate = text?.BaseDate ?? "";
                var hits = await ReferenceFinder.FindAsync(moleg, text?.Name ?? law, article, baseDate);
                object body = new
                {
                    ok = true, law = text?.Name ?? law, article = ReferenceFinder.ArticleLabel(article),
                    since = baseDate.Length == 8 ? $"{baseDate[..4]}.{baseDate[4..6]}.{baseDate[6..]}" : "",
                    items = hits.Select(h => new
                    {
                        kind = MolegClient.Label(h.Case.Kind), title = h.Case.Title, no = h.Case.CaseNo, organ = h.Case.Organ,
                        date = h.Case.Date, link = h.Case.Link, where = h.Where, excerpt = h.Excerpt,
                    }),
                };
                lock (RefGate) RefCache[key] = (DateTime.UtcNow, body);
                return Results.Ok(body);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException or TaskCanceledException)
            {
                return Results.Ok(new { ok = false, message = $"법제처 조회 실패 — {ex.Message}" });
            }
        });

        // 조항 하나의 현행 조문 원문(줄을 펼칠 때). 법령 이름이 옛 이름이면 찾지 못했다고 알린다.
        app.MapGet("/api/kbc/article", async (string law, string? article) =>
        {
            var s = AppSettings.Load();
            if (s.MolegApiKey.Length == 0) return Results.Ok(new { ok = false, message = "설정에서 법제처 키를 먼저 입력하세요." });
            var moleg = new MolegClient(ApiEndpoints.Http, s.MolegApiKey);
            try
            {
                var hits = await moleg.SearchAsync(law);
                var hit = ReviewEngine.PickBestMatch(hits, law);
                if (hit is null)
                    return Results.Ok(new { ok = false, message = $"「{law}」 — 이 이름의 현행 법령을 법제처에서 찾지 못했습니다(이름이 바뀌었거나 폐지됐을 수 있음)." });
                var text = await moleg.GetLawTextAsync(hit.SerialNo);
                if (article is not { Length: > 0 })
                    return Results.Ok(new { ok = true, law = text.Name, effectiveDate = text.EffectiveDate, title = "", body = "" });
                var art = text.FindArticle(article);
                return art is null
                    ? Results.Ok(new { ok = false, message = $"{text.Name} 제{article}조를 현행 법령에서 찾지 못했습니다." })
                    : Results.Ok(new
                    {
                        ok = true, law = text.Name, effectiveDate = text.EffectiveDate, title = art.Title,
                        body = new CitedArticle(text.Name, art.Number, art.Title, art.Body, text.EffectiveDate).DisplayBody,
                    });
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException or TaskCanceledException)
            {
                return Results.Ok(new { ok = false, message = $"법제처 조회 실패 — {ex.Message}" });
            }
        });
    }
}

public sealed record KbcDto(List<string>? Zones, string? PrimaryUse, List<FireFloorDto>? Floors);
public sealed record ArticleCheckItem(string Law, string ArticleNo, string Body);
public sealed record ArticleCheckDto(List<ArticleCheckItem>? Items);

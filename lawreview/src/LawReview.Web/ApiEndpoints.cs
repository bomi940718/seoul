using System.Text.Json;
using LawReview.Core;
using LawReview.Core.History;
using LawReview.Core.LandUse;
using LawReview.Core.LawApi;
using LawReview.Core.Models;
using LawReview.Core.Report;
using LawReview.Core.Review;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace LawReview.Web;

/// <summary>화면(HTML)이 호출하는 엔진 API. 계산·조회는 전부 LawReview.Core가 수행한다.</summary>
public static class ApiEndpoints
{
    internal static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        // 법제처 첨부파일(flDownload)은 User-Agent가 없으면 HWP 대신 HTML 안내 페이지를 돌려준다.
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) LawReview/1.0");
        return http;
    }

    /// <param name="publicMode">
    /// 공개 모드(중개사·건축주 입구만). 설정·키·프로젝트 저장·파일 열기 같은 건축사 전용 API를 아예 등록하지 않는다 —
    /// 이 모드로 띄운 서버에는 그 주소 자체가 없다(404).
    /// </param>
    public static void Map(WebApplication app, bool publicMode = false)
    {
        app.MapGet("/api/ping", () => Results.Ok(new { ok = true, mode = publicMode ? "public" : "architect", edition = Edition.IsAdmin ? "admin" : "user" }));

        // 공개 입구(개인·중개사) API — 두 모드 모두에 있다. 개인 무료 횟수(IP당 주소 2곳)는 공개 모드에서만 막는다.
        PublicEndpoints.Map(app, publicMode);
        if (publicMode) return;

        // ══ 여기부터 건축사 전용 ══════════════════════════════════════════

        // 한국건축규정 탭(5단계)
        CodeEndpoints.Map(app);

        // ── 설정 (키 보유 여부만 노출, 값은 내보내지 않는다) ──────────────
        app.MapGet("/api/settings", () =>
        {
            var s = AppSettings.Load();
            return Results.Ok(new
            {
                hasMoleg = s.MolegApiKey.Length > 0,
                hasClaude = s.ClaudeApiKey.Length > 0,
                hasVworld = s.VworldApiKey.Length > 0,
                hasDataGoKr = s.DataGoKrApiKey.Length > 0,
                hasKakaoMap = s.KakaoMapJsKey.Length > 0,
                claudeModel = s.ClaudeModel,
                vworldDomain = s.VworldDomain,
                queryLogRoot = s.QueryLogRoot,
                admin = Edition.IsAdmin,   // 사용자판이면 조회 기록 폴더 칸을 숨긴다(7단계)
            });
        });

        app.MapPost("/api/settings", (SettingsDto dto) =>
        {
            var s = AppSettings.Load();
            if (dto.MolegApiKey is not null) s.MolegApiKey = dto.MolegApiKey.Trim();
            if (dto.ClaudeApiKey is not null) s.ClaudeApiKey = dto.ClaudeApiKey.Trim();
            if (dto.VworldApiKey is not null) s.VworldApiKey = dto.VworldApiKey.Trim();
            if (dto.DataGoKrApiKey is not null) s.DataGoKrApiKey = dto.DataGoKrApiKey.Trim();
            if (dto.KakaoMapJsKey is not null) s.KakaoMapJsKey = dto.KakaoMapJsKey.Trim();
            if (!string.IsNullOrWhiteSpace(dto.ClaudeModel)) s.ClaudeModel = dto.ClaudeModel.Trim();
            if (!string.IsNullOrWhiteSpace(dto.VworldDomain)) s.VworldDomain = dto.VworldDomain.Trim();
            if (dto.QueryLogRoot is not null) s.QueryLogRoot = dto.QueryLogRoot.Trim();   // 비우면 NAS 기록을 끈다
            s.Save();
            return Results.Ok(new { saved = true });
        });

        // ── 주소 자동조회 (지역지구·대지면적·지목·지자체) ─────────────────
        app.MapPost("/api/lookup", async (LookupDto dto) =>
        {
            var s = AppSettings.Load();
            if (s.VworldApiKey.Length == 0)
                return Results.Ok(new { ok = false, message = "설정에서 VWorld 키를 먼저 입력하세요." });
            if (string.IsNullOrWhiteSpace(dto.Address))
                return Results.Ok(new { ok = false, message = "대지위치를 입력하세요(지번·도로명 모두 가능)." });

            try
            {
                var vworld = new VworldClient(Http, s.VworldApiKey, s.VworldDomain);
                var index = await vworld.GetLandUseIndexAsync(dto.Address.Trim());
                if (index is null)
                    return Results.Ok(new { ok = false, message = "조회 결과가 없습니다. 주소 표기를 확인하세요(지번·도로명 모두 조회합니다)." });

                // 용도지역이 정해지면 법정 건폐율·용적률도 지자체 도시계획조례에서 바로 가져온다.
                // (지구단위계획이 없어도 검토가 되어야 하므로 — 조례가 기본 기준)
                var limits = await ResolveZoningLimitsAsync(s, index.Province, index.City, index.Zones);

                // 같은 조회에서 건축물대장과 용도지역 허용·불허 용도까지 — 설계개요가 주소 한 번으로 다 채워져야 한다.
                var (register, registerError) = await ResolveRegisterAsync(s, index.Pnu);
                var rules = await ResolveZoneUseAsync(s, index.Province, index.City, index.Zones);

                return Results.Ok(new
                {
                    register = register is null ? null : RegisterDto(register),
                    registerError,
                    zoneUse = ZoneUseDto(rules, register),
                    ok = true,
                    pnu = index.Pnu,
                    address = index.RefinedAddress,
                    // 도로명으로 입력했으면 지번으로 바꿔 조회한 것이다 — 화면이 그 사실을 알린다.
                    fromRoadAddress = index.FromRoadAddress,
                    province = index.Province,
                    city = index.City,
                    zones = index.Zones,
                    area = index.Area,
                    category = index.Category,   // 지목 — 설계개요 대지면적 칸에 병기
                    limits = new
                    {
                        coverage = limits.CoverageRatio,
                        coverageBasis = limits.CoverageBasis,
                        far = limits.FloorAreaRatio,
                        farBasis = limits.FloorAreaBasis,
                        zone = limits.MatchedZone,
                    },
                    // 용도 칸이 비어 있으면 대장 주용도로 주차 기준을 찾는다 — 기존 건축물 검토는 용도부터 대장에 있다.
                    parking = await ResolveParkingAsync(s, index.Province, index.City,
                        dto.PrimaryUse is { Length: > 0 } u ? u
                        : register?.Buildings.FirstOrDefault(b => !b.IsAnnex)?.MainUse),
                    landscape = await ResolveLandscapeAsync(s, index.Province, index.City),
                });
            }
            catch (Exception ex)
            {
                return Results.Ok(new { ok = false, message = ex.Message });
            }
        });

        // ── 건축물대장 (기존 건축물 = 변경전 값) ─────────────────────────
        app.MapPost("/api/building-register", async (BuildingRegisterDto dto) =>
        {
            var s = AppSettings.Load();
            if (s.DataGoKrApiKey.Length == 0)
                return Results.Ok(new { ok = false, message = "설정에서 공공데이터포털 키(건축물대장)를 먼저 입력하세요." });

            try
            {
                var pnu = dto.Pnu?.Trim() ?? "";
                if (pnu.Length != 19)
                {
                    if (s.VworldApiKey.Length == 0)
                        return Results.Ok(new { ok = false, message = "설정에서 VWorld 키를 먼저 입력하세요(주소 → 필지번호)." });
                    if (string.IsNullOrWhiteSpace(dto.Address))
                        return Results.Ok(new { ok = false, message = "대지위치를 입력하세요." });
                    var found = await new VworldClient(Http, s.VworldApiKey, s.VworldDomain).AddressToPnuAsync(dto.Address.Trim());
                    if (found is null)
                        return Results.Ok(new { ok = false, message = "주소로 필지를 찾지 못했습니다. 주소 표기를 확인하세요." });
                    pnu = found.Pnu;
                }

                var reg = await new BuildingRegisterClient(Http, s.DataGoKrApiKey).GetAsync(pnu);
                return Results.Ok(new { ok = true, pnu, register = RegisterDto(reg) });
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException
                                           or TaskCanceledException or ArgumentException)
            {
                return Results.Ok(new { ok = false, message = ex.Message });
            }
        });

        // ── 발급 서류 PDF 읽기 (소유자·위반건축물·지목 — 공개 API에 없는 항목) ──────
        app.MapPost("/api/docs/parse", async (HttpRequest req) =>
        {
            var form = await req.ReadFormAsync();
            var file = form.Files.FirstOrDefault();
            if (file is null || file.Length == 0) return Results.Ok(new { ok = false, message = "PDF 파일을 고르세요." });
            if (file.Length > 30 * 1024 * 1024) return Results.Ok(new { ok = false, message = "30MB가 넘는 파일은 읽지 않습니다." });
            var kind = (string?)form["kind"] switch
            {
                "building" => IssuedDocKind.BuildingRegister,
                "land" => IssuedDocKind.LandRegister,
                _ => IssuedDocKind.LandUsePlan,
            };
            using var ms = new MemoryStream();
            await file.CopyToAsync(ms);
            var info = IssuedDocumentReader.Read(kind, ms.ToArray());
            return Results.Ok(new { ok = true, fileName = file.FileName, info });
        });

        // ── 발급 창에서 저장한 PDF 읽기 (앱 데이터 폴더의 docs 안 파일만) ─────────
        app.MapPost("/api/docs/parse-path", (DocPathDto dto) =>
        {
            var docs = Path.GetFullPath(Path.Combine(DataLocation.Root, "docs")) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(dto.Path ?? "");
            if (!full.StartsWith(docs, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                return Results.Ok(new { ok = false, message = "저장된 서류 파일을 찾지 못했습니다." });
            var kind = dto.Kind switch
            {
                "building" => IssuedDocKind.BuildingRegister,
                "land" => IssuedDocKind.LandRegister,
                _ => IssuedDocKind.LandUsePlan,
            };
            var info = IssuedDocumentReader.Read(kind, File.ReadAllBytes(full));
            return Results.Ok(new { ok = true, fileName = Path.GetFileName(full), path = full, info });
        });

        // ── 발급·열람 사이트를 기본 브라우저로 연다 (정해 둔 정부 사이트만) ─────────
        app.MapPost("/api/open-url", (OpenRequest req) =>
        {
            if (!Uri.TryCreate(req.Path, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps
                || !AllowedHosts.Contains(u.Host))
                return Results.Ok(new { ok = false, message = "허용하지 않은 주소입니다." });
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
            return Results.Ok(new { ok = true });
        });

        // ── 용도 판정 (변경후 용도를 사람이 바꿨을 때 다시 판정) ─────────────
        app.MapPost("/api/zone-use/judge", async (ZoneUseJudgeDto dto) =>
        {
            var s = AppSettings.Load();
            var rules = await ResolveZoneUseAsync(s, dto.Province ?? "", dto.City ?? "", dto.Zones ?? new List<string>());
            if (rules is null) return Results.Ok(new { ok = false, message = "용도지역 규칙을 찾지 못했습니다." });
            // 업종 낱말("일반음식점")의 호는 건축법 시행령 [별표 1] 원문에서 찾는다(5단계 — 코드의 업종 표를 지움).
            var catalog = await UseEndpoints.CatalogAsync(s);
            return Results.Ok(new
            {
                ok = true,
                judgments = (dto.Uses ?? new List<string>()).Where(u => !string.IsNullOrWhiteSpace(u)).Distinct()
                    .Select(u => ZoneUseResolver.Judge(rules, u, catalog?.Resolve(u, null).Result?.ClassNo.ToString())),
            });
        });

        // ── 설계개요 계산 ────────────────────────────────────────────────
        // 화면의 표 행(구분)에 그대로 대응하는 문자열을 돌려준다.
        // 표기 형식은 실무 표준 서식(HWP)을 따르며, 계산은 전부 엔진이 한다.
        app.MapPost("/api/overview", (ProjectInput project) =>
        {
            var o = QuantitativeCalculator.Calculate(project);
            var legalParking = o.ParkingAtLegalMax;

            return Results.Ok(new
            {
                grossFloorArea = o.GrossFloorArea,
                existingGrossFloorArea = o.ExistingGrossFloorArea,
                grossFloorAreaDelta = o.GrossFloorAreaDelta,
                rows = new Dictionary<string, object?>
                {
                    ["buildingArea"] = Row(o.BuildingAreaFormula, o.MaxBuildingAreaFormula is { } f
                        ? $"{f} 이하" : null),
                    ["coverage"] = Row(o.CoverageFormula,
                        project.Zoning.MaxCoverageRatio is double c ? $"{c:0.00} % 이하" : null,
                        o.ExistingCoverageFormula),
                    ["grossArea"] = Row(o.GrossAreaFormula, o.MaxGrossFloorAreaFormula is { } g
                        ? $"{g} 이하" : null, o.ExistingGrossAreaFormula),
                    ["floorRatio"] = Row(o.FloorAreaRatioFormula,
                        project.Zoning.MaxFloorAreaRatio is double r ? $"{r:0.00} % 이하" : null,
                        o.ExistingFloorAreaRatioFormula),
                    ["landscape"] = Row(null, o.LandscapeFormula),
                    ["parkingOut"] = Row(o.Parking.TotalFormula, legalParking?.TotalFormula,
                        o.ExistingParking?.TotalFormula),
                    ["parkingDis"] = Row(o.Parking.DisabledFormula, legalParking?.DisabledFormula, o.ExistingParking?.DisabledFormula),
                    ["parkingExt"] = Row(o.Parking.ExpandedFormula, legalParking?.ExpandedFormula, o.ExistingParking?.ExpandedFormula),
                    ["parkingEco"] = Row(o.Parking.EcoFormula, legalParking?.EcoFormula, o.ExistingParking?.EcoFormula),
                    ["parkingAll"] = Row(o.Parking.TotalDisplay, legalParking?.TotalDisplay,
                        o.ExistingParking?.TotalDisplay),
                },
                compliance = new
                {
                    coverage = o.CoverageCompliant,
                    floorArea = o.FloorAreaCompliant,
                    floors = o.FloorsCompliant,
                },
                // 신축이 아닐 때만 채워진다. 추가 확보 필요 여부는 판정하지 않는다
                // (주차장법 시행령 제6조제4항 단서에 면제 사유가 여럿 있다 — 원칙 5).
                change = o.GrossAreaChangeFormula is null ? null : new
                {
                    grossArea = o.GrossAreaChangeFormula,
                    additionalParking = o.AdditionalParkingFormula,
                    additionalParkingSpaces = o.AdditionalParkingSpaces,
                },
            });

            static object Row(string? planned, string? legal, string? before = null)
                => new { planned, legal, before };
        });

        // ── 법령 개정 감시 ───────────────────────────────────────────────
        // 저장해 둔 검토서가 아직 현행 법령에 근거하는지 확인한다. 검토서는 작성 후 몇 달씩
        // 쓰이는데 그 사이 법이 바뀌면 인용 조문이 구법이 된다(원칙 1이 무너진다).
        // 바뀐 법을 알려 줄 뿐 고치지는 않는다 — 다시 검토할지는 사람이 정한다.
        app.MapPost("/api/laws/check", async (LawCheckDto dto) =>
        {
            var s = AppSettings.Load();
            if (s.MolegApiKey.Length == 0)
                return Results.Ok(new { ok = false, message = "법제처 Open API 키(OC)가 필요합니다." });
            if (dto.Laws is not { Count: > 0 })
                return Results.Ok(new { ok = true, changed = Array.Empty<object>(), checkedCount = 0 });

            try
            {
                var moleg = new MolegClient(Http, s.MolegApiKey);
                var results = await LawAmendmentWatcher.CheckAsync(moleg, dto.Laws);
                return Results.Ok(new
                {
                    ok = true,
                    checkedCount = results.Count,
                    uncheckedCount = results.Count(r => r.Unchecked),
                    changed = results.Where(r => r.Changed).Select(r => new
                    {
                        name = r.LawName,
                        reviewed = r.ReviewedDate,
                        current = r.CurrentDate,
                    }),
                });
            }
            catch (Exception ex)
            {
                return Results.Ok(new { ok = false, message = ex.Message });
            }
        });

        // ── 검토 실행 (백그라운드 + 진행상황 폴링) ────────────────────────
        // stage=basic(기본, 주요 법규까지) | detail(장별 상세) | all
        app.MapPost("/api/review/start", (ProjectInput project, string? stage) =>
        {
            var job = ReviewJobs.Start(project, stage ?? "basic");
            return Results.Ok(new { jobId = job.Id });
        });

        app.MapGet("/api/review/{id}", (string id) =>
        {
            var job = ReviewJobs.Get(id);
            if (job is null) return Results.NotFound(new { message = "검토 작업을 찾을 수 없습니다." });

            string[] progress;
            lock (job.Progress) progress = job.Progress.ToArray();

            return Results.Ok(new
            {
                done = job.Done,
                error = job.Error,
                total = job.Total,
                progress,
                result = job.Result is null ? null : ReviewJobs.ToView(job.Result),
            });
        });

        // ── 프로젝트 저장/불러오기 ───────────────────────────────────────
        app.MapGet("/api/projects", () => Results.Ok(ProjectStore.List()));

        app.MapPost("/api/projects/{name}", (string name, JsonElement data) =>
        {
            try { ProjectStore.Save(name, data); return Results.Ok(new { saved = true }); }
            catch (Exception ex) { return Results.BadRequest(new { message = ex.Message }); }
        });

        app.MapGet("/api/projects/{name}", (string name) =>
        {
            var json = ProjectStore.Load(name);
            return json is null
                ? Results.NotFound(new { message = "저장된 프로젝트가 없습니다." })
                : Results.Content(json, "application/json");
        });

        app.MapDelete("/api/projects/{name}", (string name) =>
            ProjectStore.Delete(name) ? Results.Ok(new { deleted = true })
                                      : Results.NotFound(new { message = "없는 프로젝트입니다." }));

        // ── 이전 조회(사이드바) — 이 PC에서 자동조회한 주소마다 그때 화면 ─────────
        // 공개 모드에는 없다(위에서 return). 「건축주·중개사」 목록은 NAS 기록 폴더가 열릴 때만 —
        // 관리자판에서만 등록한다(Edition — 7단계).
        app.MapGet("/api/history", () => Results.Ok(new { pc = HistoryStore.Shared.Pc, items = HistoryStore.Shared.List() }));

        app.MapGet("/api/history/{id}", (string id) =>
            HistoryStore.Shared.Load(id) is { } json ? Results.Content(json, "application/json")
                                                     : Results.NotFound(new { message = "기록이 없습니다." }));

        app.MapPost("/api/history", (HistorySaveDto dto) =>
        {
            if (string.IsNullOrWhiteSpace(dto.Address)) return Results.BadRequest(new { message = "주소가 없는 화면은 남기지 않습니다." });
            var meta = HistoryStore.Shared.Save(dto.Id, dto.Address, dto.Mode ?? "", dto.ProjectName ?? "", dto.HasResult,
                dto.Snapshot.GetRawText(), DateTime.Now);
            return Results.Ok(meta);
        });

        // 「건축주·중개사」 조회 기록 보기 — 관리자판만(사용자판 exe에는 이 주소가 없다, 7단계).
        if (Edition.IsAdmin)
        {
            app.MapGet("/api/history/public", async () =>
            {
                // NAS가 끊긴 망 드라이브는 폴더 확인만으로 수십 초 멈출 수 있다 — 5초 안에 못 보면 "열리지 않음".
                // 이 PC 대기 폴더(NAS에 아직 못 옮긴 것)는 바로 읽고, NAS는 5초까지만 기다린다.
                var log = QueryLog.Shared;
                var now = DateTime.Now;
                var pending = PublicQueries.ListPending(log, now);
                var look = Task.Run(() => PublicQueries.ListNas(log, now));
                var nas = await Task.WhenAny(look, Task.Delay(TimeSpan.FromSeconds(5))) == look ? look.Result : null;
                var items = (nas ?? Array.Empty<PublicQueryRow>()).Concat(pending)
                    .GroupBy(r => r.Id).Select(g => g.First())
                    .OrderByDescending(r => r.Id, StringComparer.Ordinal).ToList();
                return Results.Ok(new { available = nas is not null || items.Count > 0, nasOnline = nas is not null, pending = pending.Count, root = log.Root, items });
            });

            app.MapGet("/api/history/public/{id}", async (string id) =>
            {
                var log = QueryLog.Shared;
                if (PublicQueries.Load(log, id, nas: false) is { } local) return Results.Content(local, "application/json");
                var look = Task.Run(() => PublicQueries.Load(log, id));
                if (await Task.WhenAny(look, Task.Delay(TimeSpan.FromSeconds(8))) != look)
                    return Results.NotFound(new { message = "NAS(조회 기록 폴더)에 연결되지 않아 기록을 읽지 못했습니다." });
                return look.Result is { } json ? Results.Content(json, "application/json")
                                               : Results.NotFound(new { message = "기록이 없습니다." });
            });
        }

        // ── 장애인 편의시설(4-C) — 면적표 용도별 대상 여부와 의무·권장 시설 ──────────
        // 편의증진법 시행령 [별표 1](대상)·제5조제3호(증축·대수선·용도변경)·[별표 2](의무·권장). 용도는 건축법 별표 1로 먼저 분류한다.
        app.MapPost("/api/accessibility", async (AccessibilityDto dto) =>
        {
            var s = AppSettings.Load();
            if (s.MolegApiKey.Length == 0) return Results.Ok(new { ok = false, message = "설정에서 법제처 키를 먼저 입력하세요." });
            var rules = await UseEndpoints.AccessibilityAsync(s);
            var catalog = await UseEndpoints.CatalogAsync(s);
            var law = await UseEndpoints.LawAsync(s, AccessibilityRules.DecreeId);
            if (rules is null || catalog is null)
                return Results.Ok(new { ok = false, message = "편의증진법 시행령 또는 건축법 시행령 별표 1 원문을 받지 못했습니다." });
            var work = (dto.Work ?? "").Trim() switch
            {
                "증축" => AccessibilityRules.Work.증축,
                "리모델링" or "대수선" => AccessibilityRules.Work.대수선,
                "용도변경" => AccessibilityRules.Work.용도변경,
                _ => AccessibilityRules.Work.신축,
            };
            var items = (dto.Items ?? new()).Where(i => !string.IsNullOrWhiteSpace(i.Use)).Select(i =>
            {
                var use = i.Use!.Trim();
                var area = i.Area is > 0 ? i.Area : null;
                if (work == AccessibilityRules.Work.용도변경 && !i.Changed)
                    return (object)new { dong = i.Dong ?? "", use, area, kind = "변경없음", verdict = "용도가 바뀌지 않는 부분 — 제5조제3호(용도변경할 때) 판정 대상 아님",
                        classification = (string?)null, mark = "", required = Array.Empty<object>(), recommended = Array.Empty<object>(),
                        lines = Array.Empty<string>(), basis = "", excerpt = "", rowLabel = "" };
                var d = catalog.Resolve(use, area);
                if (d.Result is not { } item)
                    return new { dong = i.Dong ?? "", use, area, kind = "확인필요", verdict = "건축법 시행령 별표 1로 분류되지 않음 — 용도 칸을 별표 1 낱말로 고치거나 건축사 확인",
                        classification = (string?)null, mark = "", required = Array.Empty<object>(), recommended = Array.Empty<object>(),
                        lines = new[] { d.Message }, basis = "", excerpt = "", rowLabel = "" };
                var r = rules.Decide(item.ClassName, item.Text, use, d.AreaUsed ?? area, work);
                return new
                {
                    dong = i.Dong ?? "", use, area, kind = r.Kind.ToString(), verdict = r.Verdict,
                    classification = (string?)item.Label, mark = r.Target?.Mark ?? "",
                    required = r.Required.Select(x => (object)new { x.Group, x.Name }).ToArray(),
                    recommended = r.Recommended.Select(x => (object)new { x.Group, x.Name }).ToArray(),
                    lines = r.Lines.ToArray(), basis = r.Basis, excerpt = r.Excerpt, rowLabel = r.RowLabel,
                };
            }).ToList();
            return Results.Ok(new
            {
                ok = true,
                law = new { name = AccessibilityRules.DecreeName, effectiveDate = law?.EffectiveDate ?? "" },
                art5 = rules.Art5Item3,
                proviso = rules.ProvisoText,
                items,
                general = rules.General?.Rows.Select(r => new { name = r[0], standard = r.Count > 1 ? r[1] : "" }) ?? Enumerable.Empty<object>(),
            });
        });

        // ── 소방시설(4-E) — 면적표 동별: 소방시설법 시행령 [별표 4] 설치 대상 ──────────────
        // 동 하나를 특정소방대상물로 본다. 층 이름("지하1층", "3층", "B1")에서 층 번호를 읽어 층별 바닥면적 조건까지 견준다.
        // ── 오수발생량·정화조 처리대상인원(4-D) — 면적표 용도별로 고시 별표 줄을 찾아 셈한다 ─────────────
        app.MapPost("/api/sewage", async (SewageDto dto) =>
        {
            var s = AppSettings.Load();
            if (s.MolegApiKey.Length == 0) return Results.Ok(new { ok = false, message = "설정에서 법제처 키를 먼저 입력하세요." });
            var (rules, article) = await UseEndpoints.SewageAsync(s);
            if (rules is null) return Results.Ok(new { ok = false, message = "오수발생량 고시 원문을 받지 못했습니다." });
            var uses = (dto.Floors ?? new()).Where(f => f.Area is > 0 && !string.IsNullOrWhiteSpace(f.Use))
                .GroupBy(f => f.Use!.Trim())
                .Select(g =>
                {
                    var area = g.Sum(x => x.Area!.Value);
                    var key = System.Text.RegularExpressions.Regex.Match(g.Key, @"\(([^()]+)\)\s*$") is { Success: true } m ? m.Groups[1].Value : g.Key;
                    var row = rules.Find(key);
                    var v = row?.Values.FirstOrDefault(x => x.PerSqm is not null) ?? row?.Values.FirstOrDefault();
                    double? m3 = v?.PerSqm is double p ? p * area / 1000 : null;
                    double? n = v?.PersonCoef is double c ? c * area : null;
                    return new
                    {
                        use = g.Key, area, found = row is not null,
                        row = row is null ? "" : (row.Group.Length > 0 ? row.Group + " — " : "") + row.Names,
                        rate = v?.Rate ?? "", persons = v?.Persons ?? "", m3, n,
                        options = row is null || row.Values.Count < 2 ? Array.Empty<string>() : row.Values.Select(x => $"{x.Note}: {x.Rate} · {x.Persons}").ToArray(),
                    };
                }).ToList();
            var total = uses.Sum(u => u.m3 ?? 0);
            var persons = uses.Sum(u => u.n ?? 0);
            return Results.Ok(new
            {
                ok = true,
                notice = new { name = SewageRules.NoticeName, effectiveDate = rules.EffectiveDate },
                threshold = SewageRules.OutsideThreshold(article),
                uses, total, persons, missing = uses.Count(u => !u.found || u.m3 is null),
            });
        });

        // ── 학교 시설(11-30) — 학교 제안공모 첫 검토: 설립·운영 규정 별표 1·2, 교사용 대지·교지, 교육환경평가, 학교시설사업, 안전인증 ──
        // 면적·건폐율·용적률은 설계개요(ProjectInput)에서, 학교급·계열·학생 정원은 공모 지침에서 넣는다.
        app.MapPost("/api/school", async (SchoolDto dto) =>
        {
            var s = AppSettings.Load();
            if (s.MolegApiKey.Length == 0) return Results.Ok(new { ok = false, message = "설정에서 법제처 키를 먼저 입력하세요." });
            var decree = await UseEndpoints.LawAsync(s, SchoolRules.DecreeId);
            if (decree is null) return Results.Ok(new { ok = false, message = $"「{SchoolRules.DecreeName}」 원문을 받지 못했습니다." });
            var env = await UseEndpoints.LawAsync(s, SchoolRules.EnvActId);
            var facility = await UseEndpoints.LawAsync(s, SchoolRules.FacilityActId);
            var safety = await UseEndpoints.LawAsync(s, SchoolRules.SafetyDecreeId);
            static string Art(LawText? t, string no) => t?.FindArticle(no)?.Body ?? "";
            var src = new SchoolSources(
                decree.FindAnnex("별표 1")?.Content ?? "", decree.FindAnnex("별표 2")?.Content ?? "",
                Art(decree, "3"), Art(decree, "4"), Art(decree, "5"), Art(decree, "6"), Art(decree, "9"), Art(decree, "12"),
                Art(env, "6"), Art(facility, "4"), Art(facility, "5의2"), Art(safety, "13"), decree.EffectiveDate);
            var p = dto.Project ?? new ProjectInput();
            var input = new SchoolInput(
                (dto.Level ?? "").Trim(), dto.Track, dto.Students, dto.IsPublic ?? p.IsPublic, dto.Vocational ?? false, dto.NewSchool ?? true,
                dto.Indoor, dto.Field, p.SiteArea, p.PlannedBuildingArea, p.GrossFloorArea, p.Zoning.MaxCoverageRatio, p.Zoning.MaxFloorAreaRatio);
            var lines = SchoolRules.Evaluate(input, src);
            static string Date(string? d) => d is { Length: 8 } ? $"{d[..4]}-{d[4..6]}-{d[6..]}" : d ?? "";
            return Results.Ok(new
            {
                ok = true,
                laws = new[]
                {
                    new { name = decree.Name, effectiveDate = Date(decree.EffectiveDate) },
                    new { name = env?.Name ?? "교육환경 보호에 관한 법률", effectiveDate = Date(env?.EffectiveDate) },
                    new { name = facility?.Name ?? "학교시설사업 촉진법", effectiveDate = Date(facility?.EffectiveDate) },
                    new { name = safety?.Name ?? "교육시설 등의 안전 및 유지관리 등에 관한 법률 시행령", effectiveDate = Date(safety?.EffectiveDate) },
                },
                tracks = SchoolTable.Parse(src.Annex1)?.Tracks("고등학교") ?? Array.Empty<string>(),
                input = new { input.Level, input.Track, input.Students, input.IsPublic, input.Vocational, input.NewSchool,
                    input.SiteArea, input.BuildingArea, input.GrossFloorArea, input.MaxCoverage, input.MaxFar },
                lines = lines.Select(l => new { l.Id, l.Title, l.Law, l.Status, l.Verdict, l.Calc, excerpt = l.Excerpt }),
                counts = lines.GroupBy(l => l.Status).ToDictionary(g => g.Key, g => g.Count()),
            });
        });

        app.MapPost("/api/fire", async (FireDto dto) =>
        {
            var s = AppSettings.Load();
            if (s.MolegApiKey.Length == 0) return Results.Ok(new { ok = false, message = "설정에서 법제처 키를 먼저 입력하세요." });
            var rules = await UseEndpoints.FireAsync(s);
            var catalog = await UseEndpoints.CatalogAsync(s);
            var law = await UseEndpoints.LawAsync(s, FireSystemRules.DecreeId);
            if (rules is null || catalog is null)
                return Results.Ok(new { ok = false, message = "소방시설법 시행령 또는 건축법 시행령 별표 1 원문을 받지 못했습니다." });
            var useChange = (dto.Work ?? "").Trim() == "용도변경";
            static object Cond(FireCondResult c) => new { c.Mark, c.Text, state = c.State.ToString(), c.Why, children = c.Children.Select(Cond).ToArray() };
            var rank = new Dictionary<FireKind, int> { [FireKind.대상] = 3, [FireKind.조건부] = 2, [FireKind.확인필요] = 1, [FireKind.해당없음] = 0 };

            var buildings = (dto.Floors ?? new()).Where(f => f.Area is > 0)
                .GroupBy(f => (f.Dong ?? "").Trim())
                .Select(g =>
                {
                    var floors = g.Select(f => (No: FloorNo(f.Floor), f.Area!.Value)).ToList();
                    var perFloor = floors.Where(x => x.No is not null).GroupBy(x => x.No!.Value)
                        .Select(x => (x.Key.N, x.Key.Below, x.Sum(y => y.Value))).ToList();
                    var total = floors.Sum(x => x.Value);
                    var above = perFloor.Where(x => !x.Below).Select(x => x.N).DefaultIfEmpty(0).Max();
                    var below = perFloor.Where(x => x.Below).Select(x => x.N).DefaultIfEmpty(0).Max();
                    var uses = g.Where(f => !string.IsNullOrWhiteSpace(f.Use)).GroupBy(f => f.Use!.Trim())
                        .Select(u =>
                        {
                            var area = u.Sum(x => x.Area!.Value);
                            var item = catalog.Resolve(u.Key, area).Result;
                            return (Use: u.Key, Area: area, Class: item?.ClassName, Cat: item is null ? null : rules.CategoryOf(item.ClassName));
                        }).ToList();
                    var cats = uses.Where(u => u.Cat is not null).GroupBy(u => u.Cat!).ToList();
                    var results = cats.SelectMany(c => rules.Evaluate(new FireBuilding(c.Key,
                            c.SelectMany(u => new[] { u.Use, u.Class ?? "" }).Append(c.Key).Where(w => w.Length > 0).Distinct().ToList(),
                            total, c.Sum(u => u.Area), above, below, perFloor, useChange, Fireproof: above >= 3)).Select(r => (Cat: c.Key, R: r)))
                        .GroupBy(x => x.R.Facility.Category + "|" + x.R.Facility.Name)
                        .Select(x => x.OrderByDescending(y => rank[y.R.Kind]).First())
                        .Select(x => new
                        {
                            group = x.R.Facility.Category, name = x.R.Facility.Name, kind = x.R.Kind.ToString(), verdict = x.R.Verdict,
                            by = x.Cat, conds = x.R.Conds.Select(Cond).ToArray(),
                        }).ToList();
                    var unclassified = uses.Where(u => u.Cat is null).Select(u => u.Use).ToList();
                    var note = new List<string>();
                    if (cats.Count > 1) note.Add($"용도가 둘 이상({string.Join(", ", cats.Select(c => c.Key))}) — 복합건축물(별표 2 제30호)인지 건축사 확인");
                    if (unclassified.Count > 0) note.Add($"별표 2로 잇지 못한 용도: {string.Join(", ", unclassified)}");
                    return new
                    {
                        dong = g.Key, total, floorsAbove = above, floorsBelow = below,
                        categories = cats.Select(c => c.Key).ToArray(), note, results,
                    };
                }).ToList();
            return Results.Ok(new
            {
                ok = true,
                law = new { name = FireSystemRules.DecreeName, effectiveDate = law?.EffectiveDate ?? "" },
                buildings,
            });
        });

        // ── 검토서 저장 (DOCX) ───────────────────────────────────────────
        // 검토를 돌린 결과가 있으면 그것을, 없으면 설계개요만으로 문서를 만든다.
        app.MapPost("/api/report", (ReportRequest req) =>
        {
            try
            {
                var result = ReviewJobs.LatestResult();
                if (result is null || req.Project is not null)
                {
                    var project = req.Project ?? new ProjectInput();
                    result ??= new ReviewResult { Project = project };
                    // 저장 시점의 설계개요 입력을 문서에 반영한다.
                    if (req.Project is not null) result = CloneWithProject(result, req.Project);
                }

                // 사람이 화면에서 고친 판정을 얹는다. 검토서에 나가는 것은 사람이 확정한 값이다.
                var edited = JudgmentOverrides.CountApplied(result, req.Overrides);
                result = JudgmentOverrides.Apply(result, req.Overrides);

                var dir = string.IsNullOrWhiteSpace(req.Folder)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "법규검토서")
                    : req.Folder!;
                Directory.CreateDirectory(dir);

                var name = ProjectStore.SafeName(
                    string.IsNullOrWhiteSpace(req.FileName)
                        ? $"{result.Project.ProjectName}_법규검토서_{DateTime.Now:yyyyMMdd}"
                        : req.FileName!);
                if (name.Length == 0) name = $"법규검토서_{DateTime.Now:yyyyMMdd}";
                var path = Path.Combine(dir, name + ".docx");

                new DocxReportBuilder().Build(result, path);
                return Results.Ok(new { ok = true, path, size = new FileInfo(path).Length, edited });
            }
            catch (Exception ex)
            {
                return Results.Ok(new { ok = false, message = ex.Message });
            }
        });

        // Excel(6-D) — 검토서와 같은 값(고친 판정 포함)을 표 그대로.
        app.MapPost("/api/report/xlsx", (ReportRequest req) =>
        {
            try
            {
                var result = ReviewJobs.LatestResult();
                if (result is null) return Results.Ok(new { ok = false, message = "검토를 먼저 실행하세요." });
                if (req.Project is not null) result = CloneWithProject(result, req.Project);
                result = JudgmentOverrides.Apply(result, req.Overrides);
                var dir = string.IsNullOrWhiteSpace(req.Folder)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "법규검토서")
                    : req.Folder!;
                Directory.CreateDirectory(dir);
                var name = ProjectStore.SafeName(string.IsNullOrWhiteSpace(req.FileName)
                    ? $"{result.Project.ProjectName}_법규검토_{DateTime.Now:yyyyMMdd}" : req.FileName!);
                if (name.Length == 0) name = $"법규검토_{DateTime.Now:yyyyMMdd}";
                var path = Path.Combine(dir, name + ".xlsx");
                new LawReview.Core.Report.XlsxReportBuilder().Build(result, path);
                return Results.Ok(new { ok = true, path, size = new FileInfo(path).Length });
            }
            catch (Exception ex)
            {
                return Results.Ok(new { ok = false, message = ex.Message });
            }
        });

        // 저장한 문서를 바로 열어본다.
        app.MapPost("/api/report/open", (OpenRequest req) =>
        {
            if (!File.Exists(req.Path)) return Results.NotFound(new { message = "파일이 없습니다." });
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(req.Path) { UseShellExecute = true });
            return Results.Ok(new { opened = true });
        });
    }

    /// <summary>
    /// 용도 하나의 부설주차장 설치기준만 가져온다(공개 입구 카드용). 기초 조례 → 광역 조례 → 주차장법 시행령 별표 1.
    /// 비율(장애인·확장형·친환경)은 읽지 않는다 — 그것은 건축사 검토의 몫이다.
    /// </summary>
    internal static async Task<ParkingStandard?> ResolveParkingStandardAsync(
        AppSettings s, string province, string city, string use)
    {
        if (s.MolegApiKey.Length == 0 || string.IsNullOrWhiteSpace(use)) return null;
        try
        {
            var moleg = new MolegClient(Http, s.MolegApiKey);
            var decree = await moleg.GetLawTextByIdAsync(ParkingRatioResolver.ParkingDecreeId);
            var annexes = new List<OrdinanceAnnex>();
            foreach (var authority in Municipality.OrdinanceHierarchy(province, city))
                if (await ParkingRatioResolver.FindParkingOrdinanceAsync(moleg, authority) is { } ord)
                    annexes.Add(new OrdinanceAnnex(ord.Name, ord.Link, ord.AnnexLines));
            return ParkingStandardResolver.ResolveChain(annexes, decree, use.Trim());
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// 부설주차장 설치기준(시설면적 N㎡당 1대)을 조례 별표 → 주차장법 시행령 별표 1 순으로 가져오고,
    /// 장애인전용·확장형·친환경 비율을 현행 원문(시행령·시행규칙·조례)에서 읽어 함께 준다.
    /// 용도를 모르면 설치기준은 건너뛰고 비율만 준다(비율은 용도와 상관없이 읽힌다).
    /// </summary>
    private static async Task<object?> ResolveParkingAsync(
        AppSettings s, string province, string city, string? primaryUse)
    {
        if (s.MolegApiKey.Length == 0) return null;

        try
        {
            var moleg = new MolegClient(Http, s.MolegApiKey);
            var decree = await moleg.GetLawTextByIdAsync(ParkingRatioResolver.ParkingDecreeId);

            // 법 위계대로 조례를 모은다: 기초(시·군) → 광역(도). 본문과 별표(HWP)를 함께 받는다.
            // 별표가 여러 개면(주차요금표·표지판 등) 어느 것이 설치기준인지 제목만으로는 모르므로 전부 이어 붙여 찾는다.
            var sources = new List<OrdinanceSource>();
            foreach (var authority in Municipality.OrdinanceHierarchy(province, city))
                if (await ParkingRatioResolver.FindParkingOrdinanceAsync(moleg, authority) is { } ord) sources.Add(ord);
            var annexes = sources.Select(o => new OrdinanceAnnex(o.Name, o.Link, o.AnnexLines)).ToList();

            // 장애인전용·확장형·친환경 비율 — 같은 조례·시행령을 다시 받지 않고 원문에서 읽는다.
            var ratios = await ParkingRatioResolver.ResolveAsync(moleg, province, city, sources, decree);
            if (string.IsNullOrWhiteSpace(primaryUse)) return new { ratios };

            // 기초 조례 → 광역 조례 → 모법 → (모법의 "그 밖의 건축물")
            var std = ParkingStandardResolver.ResolveChain(annexes, decree, primaryUse!);
            if (std.AreaPerSpace is null) return new { ratios };

            return new
            {
                areaPerSpace = std.AreaPerSpace,
                basis = std.Basis,
                matchedUse = std.MatchedUse,
                note = std.Note,
                ordinanceName = annexes.FirstOrDefault()?.Name,
                ordinanceAnnexLink = annexes.FirstOrDefault()?.Link,
                checkedOrdinances = annexes.Select(a => a.Name),
                ratios,
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// 법정 조경면적 비율을 건축조례에서 가져온다. 연면적 구간별로 갈리므로 구간표를 통째로 넘기고,
    /// 실제 적용 비율은 화면이 현재 연면적으로 고른다(연면적은 자동조회 시점에 아직 없을 수 있다).
    /// 법 위계는 주차와 동일하게 기초 조례 → 광역 조례 순으로 본다.
    /// </summary>
    private static async Task<object?> ResolveLandscapeAsync(AppSettings s, string province, string city)
    {
        if (s.MolegApiKey.Length == 0) return null;
        try
        {
            var moleg = new MolegClient(Http, s.MolegApiKey);
            // 건축법 시행령 제27조(대지의 조경)를 받은 조례 조문을 연계로 찾는다. 연계가 없으면 "○○ 건축 조례" 이름 검색.
            var chain = await new OrdinanceLocator(moleg).LocateChainAsync(ParentArticles.Landscape, province, city,
                a => OrdinanceLocator.ByName(moleg, $"{a} 건축 조례"), "건축");
            foreach (var located in chain)
            {
                var std = LandscapeRatioResolver.Resolve(located.Text, located.Linked);
                if (std.Rules.Count == 0) continue;

                return new
                {
                    basis = std.Basis,
                    rules = std.Rules.Select(r => new
                    {
                        minGrossArea = r.MinGrossArea,
                        maxGrossArea = r.MaxGrossArea,
                        ratio = r.Ratio,
                        text = r.Text,
                    }),
                };
            }
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException)
        {
            return null;
        }
    }


    /// <summary>검토 결과의 판정은 유지하고 프로젝트 정보만 최신 입력으로 바꾼다.</summary>
    private static ReviewResult CloneWithProject(ReviewResult src, ProjectInput project)
    {
        var copy = new ReviewResult { Project = project, Overview = QuantitativeCalculator.Calculate(project) };
        foreach (var row in src.Rows) copy.Rows.Add(row);
        foreach (var (k, v) in src.ReviewedLaws) copy.ReviewedLaws[k] = v;
        return copy;
    }

    /// <summary>건축물대장. 키가 없으면 (null, 안내), 조회 실패면 (null, 오류) — 주소 조회 자체는 살린다.</summary>
    internal static async Task<(BuildingRegister? Register, string? Error)> ResolveRegisterAsync(AppSettings s, string pnu)
    {
        if (s.DataGoKrApiKey.Length == 0) return (null, "설정에서 공공데이터포털 키를 넣으면 건축물대장도 함께 채웁니다.");
        try { return (await new BuildingRegisterClient(Http, s.DataGoKrApiKey).GetAsync(pnu), null); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException
                                       or TaskCanceledException or ArgumentException)
        { return (null, ex.Message); }
    }

    private static object RegisterDto(BuildingRegister reg) => new
    {
        hasBuildings = reg.HasBuildings,
        totalBuildingArea = reg.TotalBuildingArea,
        totalGrossFloorArea = reg.TotalGrossFloorArea,
        siteArea = reg.SiteArea,
        zones = reg.Zones,
        recap = reg.Recap,
        buildings = reg.Buildings.Select(b => new
        {
            name = b.DisplayName,
            b.IsAnnex, b.RegisterKind, b.Address, b.MainUse, b.MainUseCode, b.OtherUse, b.Structure,
            b.SiteArea, b.BuildingArea, b.CoverageRatio, b.GrossFloorArea, b.FarFloorArea, b.FloorAreaRatio,
            b.Height, b.FloorsAbove, b.FloorsBelow,
            b.ParkingIndoor, b.ParkingOutdoor, b.ParkingMechanical,
            b.Households, b.Units, b.ApprovalDate, b.PermitDate,
            floors = b.Floors.Select(f => new { f.Label, f.Use, f.MainUseCode, f.Area, f.ExcludedFromGross }),
        }),
    };

    /// <summary>
    /// 허용·불허 용도 요약과 대장 용도별 판정. 대장 층별 용도는 용도코드로 분류를 정한다(이름보다 정확).
    /// </summary>
    private static object? ZoneUseDto(ZoneUseRules? rules, BuildingRegister? reg)
    {
        if (rules is null) return null;
        var (allowed, disallowed, basis) = ZoneUseResolver.Summarize(rules);
        var uses = (reg?.Buildings ?? new List<RegisterBuilding>())
            // 표제부 주용도는 분류만 있어(예: 제2종근린생활시설) 늘 "조건부"가 된다 — 층별 용도가 있으면 그것으로 판정한다.
            .SelectMany(b => b.Floors.Count > 0
                ? b.Floors.Select(f => (f.Use, Code: f.MainUseCode))
                : new[] { (Use: b.MainUse, Code: b.MainUseCode) })
            .Where(u => u.Use.Length > 0)
            .GroupBy(u => u.Use).Select(g => g.First());
        return new
        {
            zone = rules.Zone,
            permissive = rules.Permissive,
            allowed, disallowed, basis,
            ordinanceFound = rules.OrdinanceClauses.Count > 0,
            registerUses = uses.Select(u =>
                ZoneUseResolver.Judge(rules, u.Use, BuildingRegisterClient.CategoryNoFromCode(u.Code))),
        };
    }

    /// <summary>서류 발급·열람 사이트 — 이 밖의 주소는 열지 않는다.</summary>
    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
        { "www.gov.kr", "plus.gov.kr", "www.eum.go.kr", "cloud.eais.go.kr" };

    // 시행령은 지역과 무관하므로 한 번만 받는다. 조례 별표는 (조례, 용도지역)마다 한 번.
    private static LawText? _decree;
    private static readonly Dictionary<string, ZoneUseRules?> ZoneRuleCache = new();

    /// <summary>
    /// 용도지역 허용·불허 용도 규칙: 국토계획법 시행령 별표(제1호·제2호) + 지자체 도시계획 조례 별표.
    /// 법제처 키가 없거나 실패하면 null (주소 조회는 살린다).
    /// </summary>
    internal static async Task<ZoneUseRules?> ResolveZoneUseAsync(
        AppSettings s, string province, string city, IReadOnlyList<string> zones)
    {
        var zone = ZoneUseResolver.PickUseZone(zones);
        if (s.MolegApiKey.Length == 0 || zone is null) return null;
        var authority = province.Length == 0 ? "" : Municipality.OrdinanceAuthority(province, city);
        var cacheKey = $"{authority}|{zone}";
        lock (ZoneRuleCache) if (ZoneRuleCache.TryGetValue(cacheKey, out var cached) && cached is not null) return cached;

        try
        {
            var moleg = new MolegClient(Http, s.MolegApiKey);
            if (_decree is null)
            {
                var hits = await moleg.SearchAsync(ZoneUseResolver.DecreeName, LawTarget.Law);
                var best = ReviewEngine.PickBestMatch(hits, ZoneUseResolver.DecreeName);
                if (best is null) return null;
                _decree = await moleg.GetLawTextAsync(best.SerialNo, LawTarget.Law);
            }

            // 도시계획 조례의 같은 용도지역 별표 (HWP 첨부)
            string? ordName = null, annexTitle = null;
            IReadOnlyList<string>? lines = null;
            if (authority.Length > 0)
            {
                // 조례 이름은 연계로 정한다(건폐율 조문을 받은 그 도시계획 조례) — 군은 "○○군 군계획 조례"다(3-A).
                var located = (await new OrdinanceLocator(moleg).LocateAsync(ParentArticles.Coverage, authority,
                    OrdinanceLocator.ByName(moleg, $"{authority} 도시계획 조례"), "계획")).FirstOrDefault();
                var name = located?.Text.Name is { Length: > 0 } n ? n : $"{authority} 도시계획 조례";
                var annexes = await moleg.SearchOrdinanceAnnexesAsync(name);
                var hit = annexes.FirstOrDefault(a =>
                    ZoneUseResolver.Norm(a.LawName) == ZoneUseResolver.Norm(name)
                    && ZoneUseResolver.Norm(a.Name).Contains(zone)
                    && ZoneUseResolver.Norm(a.Name).Contains("건축할수"));
                // 별표 검색 색인에 없으면 본문 조회에 딸려 온 별표 목록에서 찾는다.
                if (hit is null && located?.Text.Annexes?.FirstOrDefault(a =>
                        ZoneUseResolver.Norm(a.Title).Contains(zone) && ZoneUseResolver.Norm(a.Title).Contains("건축할수")
                        && a.Link.Length > 0) is { } own)
                    hit = new AnnexSummary(name, own.Title, own.Number, own.Kind, own.Link);
                if (hit is not null)
                {
                    lines = await moleg.DownloadAnnexTextAsync(hit.Link);
                    if (lines.Count > 0)
                    {
                        ordName = hit.LawName;
                        annexTitle = lines.FirstOrDefault(l => l.Contains("별표")) ?? $"별표 {hit.Number}";
                    }
                }
                // 별표가 한 파일에 모여 있는 조례("별표 1 ~ 별표 25" — 가평군 군계획 조례, 2026-11-23 확인):
                // 파일을 받아 그 용도지역 별표("제2종일반주거지역안에서 건축할 수 있는 건축물") 부분만 자른다.
                if (lines is not { Count: > 0 } && located?.Text.Annexes is { Count: > 0 } all)
                {
                    foreach (var bundle in all.Where(a => a.Link.Length > 0 && (all.Count == 1 || a.Title.Contains('~'))))
                    {
                        var whole = await moleg.DownloadAnnexTextAsync(bundle.Link);
                        var part = AnnexText.Section(whole, zone + "안에서건축할") is { Count: > 0 } p1 ? p1
                                 : AnnexText.Section(whole, zone + "에서건축할");
                        if (part.Count == 0) continue;
                        lines = part;
                        ordName = name;
                        annexTitle = part.FirstOrDefault(l => l.Contains("별표")) ?? bundle.Title;
                        break;
                    }
                }
            }

            var rules = ZoneUseResolver.Build(zone, _decree, ordName, annexTitle, lines);
            lock (ZoneRuleCache) ZoneRuleCache[cacheKey] = rules;
            return rules;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// 지자체 도시계획조례에서 용도지역별 법정 건폐율·용적률을 찾는다.
    /// 법제처 키가 없거나 조회에 실패하면 조용히 빈 결과를 돌려준다(자동조회 자체는 살린다).
    /// </summary>
    internal static async Task<ZoningLimitLookup> ResolveZoningLimitsAsync(
        AppSettings s, string province, string city, IReadOnlyList<string> zones)
    {
        if (s.MolegApiKey.Length == 0 || province.Length == 0 || zones.Count == 0)
            return new ZoningLimitLookup();

        try
        {
            var moleg = new MolegClient(Http, s.MolegApiKey);
            // 도시계획조례를 제정하는 지자체를 골라야 한다(도 산하는 시·군이 제정).
            // 법제처 연계(시행령 제84조·제85조 → 조례 조문)로 찾는다 — 군은 이름이 "○○군 군계획 조례"라 이름 짐작으로는 못 찾는다(3-A).
            var (cov, far) = await LocateZoningOrdinancesAsync(moleg, province, city);
            return await ZoningLimitResolver.ResolveAsync(new OrdinanceLocator(moleg), cov, far, zones);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException)
        {
            return new ZoningLimitLookup();
        }
    }

    /// <summary>건폐율(시행령 제84조)·용적률(제85조)을 받은 도시계획 조례. 연계가 없으면 "○○ 도시계획 조례" 이름 검색.</summary>
    internal static async Task<(LocatedOrdinance? Coverage, LocatedOrdinance? FloorArea)> LocateZoningOrdinancesAsync(
        MolegClient moleg, string province, string city)
    {
        var authority = Municipality.OrdinanceAuthority(province, city);
        var locator = new OrdinanceLocator(moleg);
        var byName = OrdinanceLocator.ByName(moleg, $"{authority} 도시계획 조례");
        var cov = locator.LocateAsync(ParentArticles.Coverage, authority, byName, "계획");
        var far = locator.LocateAsync(ParentArticles.FloorArea, authority, byName, "계획");
        return ((await cov).FirstOrDefault(), (await far).FirstOrDefault());
    }

    /// <summary>면적표 층 이름 → (층 번호, 지하인가). "지하1층"·"B1" → (1, 지하), "3층"·"3F"·"3" → (3, 지상). PIT·옥탑·지붕층은 null.</summary>
    internal static (int N, bool Below)? FloorNo(string? label)
    {
        var s = (label ?? "").Replace(" ", "");
        if (System.Text.RegularExpressions.Regex.Match(s, @"^(?:지하|B)(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } b)
            return (int.Parse(b.Groups[1].Value), true);
        if (System.Text.RegularExpressions.Regex.Match(s, @"^(?:지상)?(\d+)(?:층|F)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } a)
            return (int.Parse(a.Groups[1].Value), false);
        return null;
    }
}

public sealed record SettingsDto(string? MolegApiKey, string? ClaudeApiKey, string? VworldApiKey,
    string? ClaudeModel, string? VworldDomain, string? DataGoKrApiKey = null, string? QueryLogRoot = null, string? KakaoMapJsKey = null);

/// <summary>발급 창이 저장한 서류 PDF 경로.</summary>
public sealed record DocPathDto(string? Kind, string? Path);

/// <summary>용도 판정 요청 — 화면에서 변경후 용도를 바꿨을 때.</summary>
public sealed record ZoneUseJudgeDto(string? Province, string? City, List<string>? Zones, List<string>? Uses);

/// <summary>건축물대장 조회 요청. PNU가 있으면 그대로 쓰고, 없으면 주소로 PNU를 찾는다.</summary>
public sealed record BuildingRegisterDto(string? Pnu, string? Address);

public sealed record LookupDto(string? Address, string? PrimaryUse);

/// <summary>개정 확인 요청. 법령명 → 검토 당시 시행일자.</summary>
public sealed record LawCheckDto(Dictionary<string, string>? Laws);

/// <summary>검토서 저장 요청. Overrides는 화면에서 사람이 고친 판정·사유다(없으면 AI 판정 그대로).</summary>
public sealed record ReportRequest(ProjectInput? Project, string? Folder, string? FileName,
    List<JudgmentOverride>? Overrides);

public sealed record OpenRequest(string Path);

/// <summary>이전 조회 저장 — Id가 없으면 새 항목, 있으면 그 항목을 고쳐 쓴다. Snapshot = 화면 상태(app.js snapshot()).</summary>
public sealed record HistorySaveDto(string? Id, string? Address, string? Mode, string? ProjectName, bool HasResult, JsonElement Snapshot);

/// <summary>장애인 편의시설 탭 — 공사 종류와 면적표에서 모은 용도별 합계(동·용도·면적·바뀌는지).</summary>
public sealed record AccessibilityDto(string? Work, List<AccessibilityItemDto>? Items);
public sealed record AccessibilityItemDto(string? Dong, string? Use, double? Area, bool Changed = true);

/// <summary>소방시설 탭 — 공사 종류와 면적표 줄(동·층·용도·면적).</summary>
public sealed record SewageDto(string? Work, List<FireFloorDto>? Floors);
/// <summary>학교 시설 검토 — 설계개요 전체(Project)와 공모 지침 값(학교급·계열·학생 정원 …).</summary>
public sealed record SchoolDto(ProjectInput? Project, string? Level, string? Track, int? Students, bool? IsPublic, bool? Vocational,
    bool? NewSchool, double? Indoor, double? Field);
public sealed record FireDto(string? Work, List<FireFloorDto>? Floors);
public sealed record FireFloorDto(string? Dong, string? Floor, string? Use, double? Area);

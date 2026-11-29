using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using LawReview.Core;
using LawReview.Core.Ai;
using LawReview.Core.LawApi;
using LawReview.Core.Entry;
using LawReview.Core.History;
using LawReview.Core.LandUse;
using LawReview.Core.Review;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace LawReview.Web;

/// <summary>
/// 공개 입구(개인 /owner · 중개사 /agent)가 부르는 API. 두 입구는 하는 일이 같다(11-29 사용자 지시 — 신축·증축·용도변경 모두, 전면 탭만 다름).
/// 다른 점은 요금뿐: 개인 = 한 사람(IP · 브라우저 표식)에 주소 2곳 무료(<see cref="FreeQuota"/>), 중개사 = 월 구독.
/// 중개사 구독은 계정(로그인)이 생겨야 가릴 수 있어서, 그 전까지는 중개사 화면도 같은 무료 횟수로 센다(11-29 둘째 지시 — /agent로 피해 가지 못하게).
/// 키·설정·파일 API는 여기 없다 — 공개 모드 서버에는 이것과 /api/ping만 열린다(<see cref="ApiEndpoints.Map"/>).
/// 키는 서버의 설정에만 있고 응답으로 나가지 않는다.
/// </summary>
public static class PublicEndpoints
{
    /// <param name="enforceFree">
    /// 개인 무료 횟수를 막는지 — 공개 모드 서버만 true. 건축사 exe 서버(관리자가 이 PC에서 보는 화면)는 세지도 막지도 않는다
    /// (우리가 확인하느라 쓰는 조회가 횟수를 먹지 않게).
    /// </param>
    public static void Map(WebApplication app, bool enforceFree = false)
    {
        _enforceFree = enforceFree;
        app.MapPost("/api/public/check", (PublicCheckDto dto, HttpContext ctx) => CheckAsync(dto, IpOf(ctx), _enforceFree ? DeviceOf(ctx) : ""));
        // 개인 무료 횟수 — 화면이 열릴 때 남은 횟수를 묻는다.
        app.MapGet("/api/public/free", (HttpContext ctx) =>
        {
            var used = _enforceFree ? FreeQuota.Shared.Used(IpOf(ctx), DeviceOf(ctx)) : 0;
            return Results.Ok(new { max = FreeQuota.Max, used, left = Math.Max(0, FreeQuota.Max - used), enforced = _enforceFree });
        });
        // 상담(11-29) — 등록 건축사 목록과 상담 신청. 신청은 연락처가 들어 있어 조회 기록과 다른 폴더(상담신청)에 남는다.
        app.MapGet("/api/public/architects", () => Results.Ok(RegisteredArchitects.Load().Select(a => new
        {
            a.Id, a.Name, a.Region, a.Intro, a.Phone, a.Email, a.Kakao, a.Instagram, a.Address, kakaoChat = a.KakaoChatUrl,
        })));
        app.MapPost("/api/public/consult", (ConsultDto dto) => Consult(dto));
        // 일시 점검 상태 — 처음·건축주·중개사 화면이 열릴 때 묻는다(대장 서버가 응답하지 않은 뒤 몇 분 동안 점검 화면).
        app.MapGet("/api/public/status", () =>
        {
            var (active, what, until) = PublicStatus.Now();
            return Results.Ok(new { maintenance = active, message = active ? PublicStatus.Message(what) : "", until = active ? until.ToString("HH:mm") : "" });
        });
        // 카카오 지도 JavaScript 키 — 결과 화면 로드뷰(11-29). 브라우저가 쓰는 키라 그대로 준다(카카오가 등록 도메인에서만 열어 준다).
        app.MapGet("/api/public/mapkey", () => Results.Ok(new { kakao = AppSettings.Load().KakaoMapJsKey }));
        // 결과 화면 사진 칸 — 그 자리 항공사진(브이월드, 11-29). 키는 서버에만 있고 화면은 좌표만 보낸다.
        // 한국 범위 밖 좌표는 받지 않고, 같은 자리는 한 번만 받아 둔다(공개 주소라 남이 키를 쓰게 두지 않으려고).
        app.MapGet("/api/public/aerial", async (double x, double y) =>
        {
            if (x is < 124 or > 132 || y is < 33 or > 39) return Results.BadRequest();
            var key = FormattableString.Invariant($"{Math.Round(x, 5)},{Math.Round(y, 5)}");
            if (!AerialCache.TryGetValue(key, out var img))
            {
                var s = AppSettings.Load();
                if (s.VworldApiKey.Length == 0) return Results.NotFound();
                (byte[] Bytes, string ContentType)? got;
                try { got = await new VworldClient(ApiEndpoints.Http, s.VworldApiKey, s.VworldDomain).GetAerialImageAsync(x, y); }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { got = null; }
                if (got is null) return Results.NotFound();
                if (AerialCache.Count > 300) AerialCache.Clear();
                AerialCache[key] = img = got.Value;
            }
            return Results.File(img.Bytes, img.ContentType);
        });
        UseEndpoints.Map(app);

        // 건축주 질의(6단계 6-E) — 주소 하나에 5회. 근거는 그 주소 확인 결과에 실린 원문뿐(인용 대조).
        app.MapGet("/api/public/ask/quota", (string address) =>
            Results.Ok(new { max = ProjectQuestions.MaxPerAddress, used = QuestionQuota.Shared.Used(address) }));
        app.MapPost("/api/public/ask", (AskDto dto) => AskAsync(dto));
    }

    private static bool _enforceFree;
    private static readonly ConcurrentDictionary<string, (byte[] Bytes, string ContentType)> AerialCache = new();

    private static string IpOf(HttpContext ctx) => FreeQuota.ClientIp(
        ctx.Request.Headers["CF-Connecting-IP"].ToString(), ctx.Request.Headers["X-Forwarded-For"].ToString(),
        ctx.Connection.RemoteIpAddress?.ToString());

    private const string DeviceCookie = "lr_fid";

    /// <summary>
    /// 브라우저 표식 — 무료 횟수를 IP와 함께 세는 쿠키(망을 바꿔도 같은 브라우저면 같은 사람). 처음 오면 무작위 값으로 만든다
    /// (사람을 알아볼 수 있는 값이 아니고, 서버에도 해시로만 남는다). 공개 서버에서만 쓴다.
    /// </summary>
    private static string DeviceOf(HttpContext ctx)
    {
        var v = ctx.Request.Cookies[DeviceCookie];
        if (v is { Length: 32 } && v.All(Uri.IsHexDigit)) return v;
        v = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        ctx.Response.Cookies.Append(DeviceCookie, v, new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", MaxAge = TimeSpan.FromDays(365), IsEssential = true,
            // 터널(https) 뒤에서는 Secure — 이 PC의 확인용 http 주소에서는 붙이지 않는다.
            Secure = ctx.Request.IsHttps || ctx.Request.Headers["X-Forwarded-Proto"].ToString() == "https",
        });
        return v;
    }

    /// <summary>
    /// 상담 신청을 남긴다. 기록을 남길 곳이 없는 서버(사용자판)는 saved=false — 화면이 바로 연락하는 길(카카오톡·전화·이메일)을 보인다.
    /// 카카오톡 채널로 이어지는 신청(Via = kakao)은 답을 카카오톡으로 받으므로 전화번호가 없어도 된다 —
    /// 이름·연락처를 적었을 때만 개인정보 동의를 받는다.
    /// </summary>
    private static IResult Consult(ConsultDto dto)
    {
        var phone = (dto.Phone ?? "").Trim();
        var name = (dto.Name ?? "").Trim();
        var kakao = dto.Via == "kakao";
        if (!kakao && phone.Count(char.IsDigit) < 9)
            return Results.Ok(new { ok = false, message = "연락받을 전화번호를 적어 주세요." });
        if (phone.Length > 0 && phone.Count(char.IsDigit) < 9)
            return Results.Ok(new { ok = false, message = "전화번호를 다시 확인해 주세요." });
        if ((phone.Length > 0 || name.Length > 0) && dto.Agree != true)
            return Results.Ok(new { ok = false, message = "이름 · 연락처를 남기려면 개인정보 수집 · 이용에 동의해 주세요." });
        var arch = RegisteredArchitects.Load().FirstOrDefault(a => a.Id == dto.ArchitectId);
        if (arch is null) return Results.Ok(new { ok = false, message = "상담할 건축사를 고르세요." });

        static string Cut(string? s, int max) { s = (s ?? "").Trim(); return s.Length > max ? s[..max] : s; }
        var at = DateTime.Now;
        var entry = dto.Entry is "agent" or "owner" ? dto.Entry : "owner";
        var c = new ConsultRequest(QueryLog.NewId(at, "consult"), at, entry, arch.Id, arch.Name,
            Cut(name, 40), Cut(phone, 30), Cut(dto.When, 60), Cut(dto.Message, 1000),
            Cut(dto.Address, 120), Cut(dto.Work, 10), Cut(dto.Use, 60), Cut(dto.Area, 20), Cut(dto.Summary, 300), kakao ? "kakao" : "");
        var log = QueryLog.Shared;
        var saved = Edition.IsAdmin || log.Root.Length > 0;   // 사용자판은 기록하지 않는다(QueryLog.Enqueue)
        try { log.Enqueue(Consultations.Writes(c)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or JsonException) { saved = false; }
        return Results.Ok(new { ok = true, saved, id = c.Id, architect = arch.Name });
    }

    private static async Task<IResult> AskAsync(AskDto dto)
    {
        var address = (dto.Address ?? "").Trim();
        var question = (dto.Question ?? "").Trim();
        var max = ProjectQuestions.MaxPerAddress;
        if (address.Length == 0 || dto.Cards is not { Count: > 0 })
            return Results.Ok(new { ok = false, message = "먼저 주소로 확인하기를 눌러 결과를 받으세요.", used = 0, max });
        if (question.Length < 2 || question.Length > 500)
            return Results.Ok(new { ok = false, message = "질문은 2자 이상 500자 이하로 적어 주세요.", used = QuestionQuota.Shared.Used(address), max });
        var used = QuestionQuota.Shared.Used(address);
        if (used >= max)
            return Results.Ok(new { ok = false, message = $"이 주소의 질문 {max}회를 모두 쓰셨습니다 — 건축사에게 문의하세요.", used, max });
        var s = AppSettings.Load();
        if (s.ClaudeApiKey.Length == 0)
            return Results.Ok(new { ok = false, message = "질문 기능이 아직 켜지지 않았습니다.", used, max });

        // 결과(판정·산정) = 우리 확인 결과, 근거 = 법령·위치, 원문 = 카드의 원문 발췌만 — 「인용」 대조는 원문 줄로만 한다.
        var sources = dto.Cards.Select(c => new QuestionSource(c.Title ?? "",
            string.Join(" / ", new[] { c.Result, c.Verdict, c.Calc }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()).Distinct()),
            string.Join(" · ", new[] { c.Law, c.Basis }.Where(x => !string.IsNullOrWhiteSpace(x))),
            (c.Excerpt ?? "").Trim())).ToList();
        QuestionAnswer a;
        try
        {
            a = await ProjectQuestions.AskAsync(ApiEndpoints.Http, s.ClaudeApiKey, s.ClaudeModel, address, (dto.Work ?? "").Trim(), sources, question);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            a = new QuestionAnswer(false, "", "답을 만들지 못했습니다 — 잠시 뒤 다시 물어보세요. (횟수는 줄지 않았습니다)", Array.Empty<string>());
        }
        if (a.Ok) used = QuestionQuota.Shared.Add(address);
        LogQuestion(dto, address, question, a, used);
        return Results.Ok(new { ok = a.Ok, answer = a.Text, message = a.Message, used, max });
    }

    /// <summary>질문과 답(보여 주지 않은 답도 사유와 함께)을 공개 조회 기록에 남긴다 — 문의 응대용.</summary>
    private static void LogQuestion(AskDto dto, string address, string question, QuestionAnswer a, int used)
    {
        try
        {
            var at = DateTime.Now;
            var entry = dto.Entry is "agent" ? "agent" : "owner";
            var q = new PublicQuery(QueryLog.NewId(at, entry), at, entry, "질의", address, address, "", "", "", "", "",
                $"질의 {used}/{ProjectQuestions.MaxPerAddress}: {(question.Length > 40 ? question[..40] + "…" : question)}{(a.Ok ? "" : " — 답 보류")}");
            var json = JsonSerializer.Serialize(new
            {
                id = q.Id, at = at.ToString("yyyy-MM-dd HH:mm:ss"), entry, who = q.Who + " 질의",
                address, work = dto.Work, question, ok = a.Ok, answer = a.Text, message = a.Message, unverified = a.Unverified,
            }, QueryLog.JsonOptions);
            QueryLog.Shared.Enqueue(PublicQueries.Writes(q, json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or JsonException)
        {
            // 기록이 실패해도 답은 나가야 한다.
        }
    }

    /// <summary>
    /// 조회하고, 주소를 넣은 조회는 결과와 함께 기록한다(11-25 사용자 지시 — 문의 응대·관심 지역 파악).
    /// 실패한 조회(주소를 못 찾음 등)도 남긴다 — 무엇을 찾으려 했는지가 문의 때 필요하다.
    /// </summary>
    private static async Task<IResult> CheckAsync(PublicCheckDto dto, string ip, string device)
    {
        var at = DateTime.Now;
        var (body, refined) = await RunCheckAsync(dto, ip, device);
        if (!string.IsNullOrWhiteSpace(dto.Address))
            LogQuery(dto, at, body, refined);
        return Results.Ok(body.ToResponse());
    }

    private sealed record CheckBody(bool Ok, string? Message, object? Data, IReadOnlyList<JudgmentCard>? Cards = null, bool Maintenance = false,
        bool FreeUsedUp = false)
    {
        public object ToResponse() => Data ?? (Maintenance ? new { ok = false, maintenance = true, message = Message }
            : FreeUsedUp ? new { ok = false, freeUsedUp = true, message = Message }
            : new { ok = false, message = Message });
    }

    /// <summary>개인 무료 확인(IP당 주소 2곳)을 다 씀 — 화면은 입력 대신 건축사 상담 칸을 보인다.</summary>
    private static CheckBody FreeUsedUp() => new(false,
        $"무료 확인(주소 {FreeQuota.Max}곳)을 모두 쓰셨습니다. 이미 확인한 주소는 다시 볼 수 있습니다. 다른 주소는 아래에서 건축사에게 상담을 신청해 주세요.",
        null, FreeUsedUp: true);

    /// <summary>외부 서버(건축물대장·토지이용계획)가 응답하지 않음 — 반쪽 결과 대신 점검 화면으로.</summary>
    private static CheckBody Maintenance(string what)
    {
        PublicStatus.Mark(what);
        return new CheckBody(false, PublicStatus.Message(what), null, Maintenance: true);
    }

    private static void LogQuery(PublicCheckDto dto, DateTime at, CheckBody body, string refined)
    {
        try
        {
            var entry = dto.Entry is "agent" or "owner" ? dto.Entry : "unknown";
            var work = (dto.Work ?? "").Trim();
            var q = new PublicQuery(QueryLog.NewId(at, entry), at, entry, work, dto.Address!.Trim(), refined,
                (dto.Dong ?? "").Trim(), (dto.Floor ?? "").Trim(), (dto.Ho ?? "").Trim(),
                (dto.Use ?? "").Trim(), dto.Area is > 0 ? dto.Area.Value.ToString("0.##") : "",
                body.Ok ? Outcome(body.Cards) : "조회 실패: " + body.Message);
            var json = JsonSerializer.Serialize(new
            {
                id = q.Id,
                at = at.ToString("yyyy-MM-dd HH:mm:ss"),
                entry,
                who = q.Who,
                input = dto,
                response = body.ToResponse(),
            }, QueryLog.JsonOptions);
            QueryLog.Shared.Enqueue(PublicQueries.Writes(q, json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or JsonException)
        {
            // 기록이 실패해도 조회 응답은 나가야 한다.
        }
    }

    /// <summary>목록 CSV의 "결과" 칸 — 용도 분류 · 용도지역 · 절차 · 건축사 확인 건수. 카드에 적힌 것만 옮긴다.</summary>
    internal static string Outcome(IReadOnlyList<JudgmentCard>? cards)
    {
        if (cards is null) return "";
        var parts = new List<string>();
        if (cards.FirstOrDefault(c => c.Id == "use") is { } use) parts.Add(use.Status == CardStatus.분류 ? use.Verdict : "용도 분류 " + use.Status);
        if (cards.FirstOrDefault(c => c.Id == "zone") is { } zone) parts.Add("용도지역 " + zone.Status);
        if (cards.FirstOrDefault(c => c.Id == "procedure") is { } proc) parts.Add(proc.Verdict.Length > 0 ? proc.Verdict : proc.Status);
        var arch = cards.Count(c => c.NeedsArchitect && c.Status != CardStatus.준비중);
        if (arch > 0) parts.Add($"건축사 확인 {arch}건");
        return string.Join(" · ", parts);
    }

    private static async Task<(CheckBody Body, string Refined)> RunCheckAsync(PublicCheckDto dto, string ip = "", string device = "")
    {
        var s = AppSettings.Load();
        if (s.VworldApiKey.Length == 0 || s.MolegApiKey.Length == 0)
            return (Fail("서버 설정이 아직 끝나지 않았습니다. 건축사에게 문의하세요."), "");

        // 개인·중개사 모두 신축 · 증축 · 용도변경(11-29 사용자 지시 — 예전에는 중개사가 용도변경만).
        var work = EntryCards.ParseWork(dto.Work);
        if (work is null) return (Fail("공사 종류(신축 · 증축 · 용도변경)를 고르세요."), "");
        if (string.IsNullOrWhiteSpace(dto.Address)) return (Fail("주소를 넣으세요(지번·도로명 모두 됩니다)."), "");

        var refined = "";
        try
        {
            LandUseIndex? index;
            try
            {
                index = await new VworldClient(ApiEndpoints.Http, s.VworldApiKey, s.VworldDomain).GetLandUseIndexAsync(dto.Address.Trim());
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return (Maintenance("토지이용계획(VWorld)"), "");
            }
            if (index is null) return (Fail("주소를 찾지 못했습니다. 표기를 확인하세요."), "");
            refined = index.RefinedAddress ?? "";
            // 무료 횟수(공개 서버만) — 주소를 지번으로 바로잡은 뒤에 센다(도로명·지번으로 같은 땅을 두 번 세지 않게).
            // 중개사도 계정(월 구독)이 생기기 전까지는 같이 센다.
            var free = _enforceFree;
            var freeKey = refined.Length > 0 ? refined : dto.Address.Trim();
            if (free && !FreeQuota.Shared.Allows(ip, freeKey, device)) return (FreeUsedUp(), refined);

            var use = (dto.Use ?? "").Trim();
            var area = dto.Area is > 0 ? dto.Area : null;
            var registerTask = ApiEndpoints.ResolveRegisterAsync(s, index.Pnu);
            var rulesTask = ApiEndpoints.ResolveZoneUseAsync(s, index.Province, index.City, index.Zones);
            var limitsTask = work == EntryWork.용도변경
                ? Task.FromResult(new ZoningLimitLookup())
                : ApiEndpoints.ResolveZoningLimitsAsync(s, index.Province, index.City, index.Zones);

            // 용도 분류(별표 1) — 주차 설치기준은 분류한 호 이름으로 찾으므로 먼저 정한다. 대장의 같은 업종 칸은 대장이 온 뒤 붙인다.
            var catalog = await UseEndpoints.CatalogAsync(s);
            UseDecision? Classify(IReadOnlyList<UseFloor>? elsewhere) =>
                catalog is null || (use.Length == 0 && dto.UseId is null) ? null
                : catalog.Find(dto.UseId) is { } chosen ? catalog.Decide(chosen, area, use.Length > 0 ? use : null, elsewhere)
                : catalog.Resolve(use, area, elsewhere);
            var first = Classify(null);
            var parkingUse = first?.Result?.ClassName ?? use;
            var parkingTask = ApiEndpoints.ResolveParkingStandardAsync(s, index.Province, index.City, parkingUse);
            await Task.WhenAll(registerTask, rulesTask, limitsTask, parkingTask);

            var (register, registerError) = registerTask.Result;
            // 대장 서버가 응답하지 않으면(재시도 뒤에도 503·시간 초과) 대장 없이 판정하지 않는다 — 점검 화면(11-28 사용자 지시).
            // 대장에 건물이 없는 땅은 오류가 아니라 빈 대장(register.HasBuildings = false)으로 온다.
            if (register is null && registerError is not null) return (Maintenance("건축물대장(국토교통부 건축HUB)"), refined);
            var unit = EntryCards.UnitFloors(register, dto.Dong, dto.Floor);
            var classification = Classify(SameUseElsewhere(register, unit, use));
            var parking = parkingTask.Result;
            // 단란주점처럼 모두 합산해 호가 바뀌었으면(비고 제2호가목) 그 호로 설치기준을 다시 찾는다.
            if (classification?.Result?.ClassName is { } cls && cls != parkingUse)
                parking = await ApiEndpoints.ResolveParkingStandardAsync(s, index.Province, index.City, cls);

            // 용도변경 절차(4-B) — 지금 용도는 대장 층별 개요의 해당 칸(동·층), 시설군은 시행령 제14조 원문.
            var changeRules = work == EntryWork.용도변경 ? await UseEndpoints.ChangeRulesAsync(s) : null;
            var before = changeRules is not null && catalog is not null
                ? unit.Select(u => u.Use).Where(u => !string.IsNullOrWhiteSpace(u)).Distinct()
                    .Select(u => UseChangeRules.ReadRegisterUse(catalog, u)).ToList()
                : null;
            var sunlight = work == EntryWork.용도변경 ? null : await UseEndpoints.SunlightTextAsync(s);
            var accessibility = await UseEndpoints.AccessibilityAsync(s);
            // 절차 줄 원문(건축법 제23조 · 시행규칙 제12조의2 · 건축물관리법 제30조·제31조) — 12시간 보관된 것을 쓴다.
            var texts = ProcedureTexts.From(await UseEndpoints.LawAsync(s, ProcedureTexts.ActId),
                await UseEndpoints.LawAsync(s, ProcedureTexts.RuleId), await UseEndpoints.LawAsync(s, ProcedureTexts.ManageActId));

            // 11-29 여섯 줄(지목 · 도로 접면 · 교육환경 · 군사 · 승강기 · 다중이용업) — 법령 원문(12시간 보관)과 토지특성(도로접면).
            var siteLawTasks = SiteTexts.LawIds.Distinct().ToDictionary(id => id, id => UseEndpoints.LawAsync(s, id));
            LandCharacteristics? landChar = null;
            try
            {
                landChar = await new VworldClient(ApiEndpoints.Http, s.VworldApiKey, s.VworldDomain).GetLandCharacteristicsAsync(index.Pnu);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
            {
                // 도로접면은 있으면 좋은 사실 — 못 받으면 그 줄만 "도로 확인"으로 남는다.
            }
            await Task.WhenAll(siteLawTasks.Values);
            var siteTexts = SiteTexts.From(siteLawTasks.ToDictionary(kv => kv.Key, kv => kv.Value.Result));

            var (sewage, sewerText) = await UseEndpoints.SewageAsync(s);
            var sewerCharge = await UseEndpoints.SewerChargeAsync(s, index.Province, index.City);
            // 용도변경·증축 주차(주차장법 시행령 제6조④ · 별표 1 비고 5·7) — 변경 전 용도(대장 칸의 호)의 설치기준도 찾는다.
            var parkingChange = work == EntryWork.신축 ? null
                : ParkingChangeRules.Parse(await UseEndpoints.LawAsync(s, ParkingRatioResolver.ParkingDecreeId));
            var beforeClasses = before?.SelectMany(b => b.Classes).Select(c => c.Name).Distinct().ToList();
            var parkingBefore = beforeClasses is { Count: 1 }
                ? await ApiEndpoints.ResolveParkingStandardAsync(s, index.Province, index.City, beforeClasses[0]) : null;
            var violation = dto.Violation is "있음" or "없음" ? dto.Violation : null;
            var facts = new EntryFacts(work.Value, use, area, index.Area, index.Zones,
                rulesTask.Result, limitsTask.Result, register, parking, classification, changeRules, before, sunlight, accessibility,
                dto.Floors is > 0 ? dto.Floors : null, dto.BuildingArea is > 0 ? dto.BuildingArea : null, texts,
                await UseEndpoints.FireAsync(s), dto.Dong, dto.FloorsBelow is >= 0 ? dto.FloorsBelow : null, sewage, sewerText,
                parkingBefore, parkingChange, violation, sewerCharge,
                Site: siteTexts,
                SiteCategory: index.Category is { Length: > 0 } cat ? cat : landChar?.Category,
                RoadSide: landChar?.RoadSide, SiteYear: landChar?.Year, SiteUseSituation: landChar?.UseSituation,
                UnitFloorLabel: work == EntryWork.용도변경 ? dto.Floor : null);

            // 체크리스트 줄 구성(11-28 사용자 지시) — 기본사항·규모·추가 필요사항은 판정, 소방·피난과 에너지·인증·심의는 항목·근거 법규만
            // (검토하지 않으므로 엔진을 돌리지 않는다). 신축·증축의 허가·신고는 건축법 제14조①·영 제11조 원문(6-A WorkTypeRules).
            WorkLine? workLine = null;
            if (work != EntryWork.용도변경)
            {
                var act = await UseEndpoints.LawAsync(s, WorkTypeRules.ActId);
                var decree = await UseEndpoints.LawAsync(s, WorkTypeRules.DecreeId);
                if (act is not null && decree is not null)
                {
                    var p = EngineCards.ToProject(facts, index.RefinedAddress ?? "", index.Province, index.City, dto.Floors, dto.BuildingArea);
                    if (register?.Buildings.FirstOrDefault(b => !b.IsAnnex) is { FloorsAbove: > 0 } main) p.ExistingScale = $"지상 {main.FloorsAbove}층";
                    workLine = WorkTypeRules.Evaluate(act, decree, p).Procedure;
                }
            }
            // 아래 칸 「건축사 세부 확인 필요 사항」(소방·피난, 에너지·인증·심의)은 예전처럼 엔진 규칙 판정 내용을 싣는다(11-28 둘째 지시).
            var checklist = ChecklistLoader.LoadDefault();
            var engineRows = await EngineRowsAsync(s, facts, index.RefinedAddress ?? "", index.Province, index.City, dto, checklist);
            var cards = EntryLayout.Arrange(EntryCards.Build(facts), facts, workLine, checklist, engineRows);
            PublicStatus.Clear();
            var freeUsed = free ? FreeQuota.Shared.Add(ip, freeKey, device) : 0;
            return (new CheckBody(true, null, new
            {
                ok = true,
                work = work.Value.ToString(),
                free = free ? new { max = FreeQuota.Max, used = freeUsed, left = Math.Max(0, FreeQuota.Max - freeUsed) } : null,
                site = new
                {
                    address = index.RefinedAddress,
                    fromRoadAddress = index.FromRoadAddress,
                    zones = index.Zones,
                    area = index.Area,
                    category = index.Category,
                    roadSide = landChar?.RoadSide,
                    x = index.X,
                    y = index.Y,
                },
                building = register is null ? null : new
                {
                    exists = register.HasBuildings,
                    mainUse = register.Buildings.FirstOrDefault(b => !b.IsAnnex)?.MainUse ?? "",
                    buildingArea = register.TotalBuildingArea,
                    grossFloorArea = register.TotalGrossFloorArea,
                    approvalDate = register.Buildings.FirstOrDefault(b => !b.IsAnnex)?.ApprovalDate ?? "",
                    // 기본정보 표(11-28): 동마다 높이·층수, 층마다 용도·면적 — 대장에 있는 값만(높이가 없으면 비움).
                    buildings = register.Buildings.Select(b => new
                    {
                        dong = b.DisplayName, height = b.Height, floorsAbove = b.FloorsAbove, floorsBelow = b.FloorsBelow, annex = b.IsAnnex,
                        floors = b.Floors.OrderByDescending(x => x.SortKey).Select(x => new { label = x.Label, use = x.Use, area = x.Area }),
                    }),
                },
                registerError,
                unit = unit.Select(f => new { f.DongName, f.Label, f.Use, f.Area }),
                classification = classification is null ? null : UseEndpoints.DecisionDto(classification),
                cards,
            }, cards), refined);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
        {
            return (Fail("조회 중 문제가 생겼습니다. 잠시 뒤 다시 해 보세요."), refined);
        }
    }

    private static CheckBody Fail(string message) => new(false, message, null);

    // 요청마다 같은 법령·조례를 다시 받지 않게 함께 쓴다(12시간 뒤 새로).
    private static ReviewCache _engineCache = new();

    /// <summary>
    /// 건축사 검토 엔진을 AI 없이(원문 규칙 판정 <see cref="RuleJudge"/>) 돌려 아래 칸(소방·피난, 에너지·인증·심의) 줄을 만든다.
    /// 엔진이 실패해도 위 칸은 나가야 하므로 빈 목록을 돌려준다(그때 아래 칸은 항목·근거 법규만).
    /// </summary>
    private static async Task<IReadOnlyList<JudgmentCard>> EngineRowsAsync(AppSettings s, EntryFacts f, string address,
        string province, string city, PublicCheckDto dto, IReadOnlyList<ChecklistItem> all)
    {
        if (_engineCache.Expired) _engineCache = new ReviewCache();
        var pick = EntryLayout.DetailItems
            .Select(x => (Item: all.FirstOrDefault(i => i.Id == x.Id), x.Group))
            .Where(x => x.Item is not null).ToList();
        var project = EngineCards.ToProject(f, address, province, city, dto.Floors, dto.BuildingArea);
        var catalog = await UseEndpoints.CatalogAsync(s);
        var judge = new RuleJudge(EngineCards.RuleFactsOf(f, dto.Floors, dto.BuildingArea,
            catalog?.Classes.Select(c => c.Name) ?? Array.Empty<string>()));
        var engine = new ReviewEngine(new MolegClient(ApiEndpoints.Http, s.MolegApiKey), judge,
            shared: _engineCache) { WithInterpretations = false, WithSiteZones = false };
        try
        {
            var result = await engine.RunAsync(project, pick.Select(p => p.Item!).ToList());
            return result.Rows.Select(r => EngineCards.FromRow(r, pick.First(p => p.Item!.Id == r.Item.Id).Group)).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException)
        {
            return Array.Empty<JudgmentCard>();
        }
    }

    /// <summary>
    /// 대장의 다른 칸 중 같은 업종(층별 용도에 그 낱말이 든 것) — 합산하면 용도가 바뀌는지 알리는 데 쓴다(비고 제2호).
    /// 이번에 바꾸는 칸(동·층)은 뺀다.
    /// </summary>
    internal static IReadOnlyList<UseFloor> SameUseElsewhere(BuildingRegister? reg, IReadOnlyList<RegisterFloor> unit, string use)
    {
        var key = UseCatalog.Squash(use);
        if (reg is null || key.Length < 2) return Array.Empty<UseFloor>();
        return reg.Buildings.SelectMany(b => b.Floors)
            .Where(f => !unit.Contains(f) && f.Area is > 0 && UseCatalog.Squash(f.Use).Contains(key))
            .Select(f => new UseFloor($"{f.DongName} {f.Label}".Trim(), f.Use, f.Area))
            .ToList();
    }
}

/// <summary>
/// 공개 입구 요청. Entry = agent(중개사) | owner(개인 — 예전 이름 건축주). 동·층·호는 용도변경에서 대장의 해당 칸을 찾는 데 쓴다.
/// UseId는 용도 목록에서 고른 목("3-나"). 없으면 Use(낱말)로 원문에서 찾는다.
/// Violation은 중개사가 대장 발급본을 보고 고른 위반건축물 표시("있음"·"없음", 모르면 비움) — 공개 조회 자료에는 없다.
/// </summary>
public sealed record PublicCheckDto(string? Entry, string? Work, string? Address, string? Dong, string? Floor, string? Ho,
    string? Use, double? Area, string? UseId = null, int? Floors = null, double? BuildingArea = null, int? FloorsBelow = null,
    string? Violation = null);

/// <summary>질의(6-E) — 주소와 질문, 그 주소 확인 결과 줄(화면에 보인 그대로). Entry = owner(개인) · agent(중개사).</summary>
public sealed record AskDto(string? Address, string? Work, string? Question, List<AskCard>? Cards, string? Entry = null);
public sealed record AskCard(string? Title, string? Result, string? Verdict, string? Calc, string? Basis, string? Excerpt, string? Law);

/// <summary>
/// 상담 신청(11-29) — 고른 건축사, 연락처, 그 화면의 확인 결과 요약. Agree = 개인정보 수집 · 이용 동의(없으면 받지 않는다).
/// </summary>
public sealed record ConsultDto(string? Entry, string? ArchitectId, string? Name, string? Phone, string? When, string? Message,
    string? Address, string? Work, string? Use, string? Area, string? Summary, bool? Agree, string? Via = null);

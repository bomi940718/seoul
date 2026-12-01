// 법령 도구(MCP) — Claude 프로젝트 "법규 질의"용(6단계 6-F).
// 전송: stdio, 한 줄에 JSON-RPC 메시지 하나(MCP stdio). 표준 출력에는 응답만 쓴다 — 알림·오류 글은 표준 오류로.
// 법제처 키: 환경 변수 LAWREVIEW_OC → 앱 설정(%APPDATA%\LawReview)의 법제처 키 순서.
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LawReview.Core;
using LawReview.Core.LawApi;
using LawReview.Core.Review;

Console.InputEncoding = Encoding.UTF8;
var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
var oc = Environment.GetEnvironmentVariable("LAWREVIEW_OC") is { Length: > 0 } envOc ? envOc : AppSettings.Load().MolegApiKey;
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("LawReview-Mcp/0.6");
var moleg = new MolegClient(http, oc);
var tools = new LawTools(moleg);

string? line;
while ((line = await Console.In.ReadLineAsync()) is not null)
{
    if (line.Trim().Length == 0) continue;
    JsonNode? msg;
    try { msg = JsonNode.Parse(line); }
    catch (JsonException) { continue; }
    var id = msg?["id"];
    var method = msg?["method"]?.GetValue<string>() ?? "";
    if (id is null) continue;   // 알림(notifications/initialized 등)에는 답하지 않는다
    JsonNode result;
    try
    {
        result = method switch
        {
            "initialize" => new JsonObject
            {
                ["protocolVersion"] = msg?["params"]?["protocolVersion"]?.GetValue<string>() ?? "2025-06-18",
                ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                ["serverInfo"] = new JsonObject { ["name"] = "lawreview", ["version"] = "0.6" },
                ["instructions"] = "건축 법령 현행 원문 도구. 조문을 인용하기 전에 law_article로 원문을 연다. 숫자 기준은 원문에서만 읽는다.",
            },
            "ping" => new JsonObject(),
            "tools/list" => new JsonObject { ["tools"] = LawTools.List() },
            "tools/call" => await tools.CallAsync(msg?["params"]?["name"]?.GetValue<string>() ?? "",
                msg?["params"]?["arguments"] as JsonObject ?? new JsonObject()),
            _ => throw new McpError(-32601, $"알 수 없는 메서드: {method}"),
        };
    }
    catch (McpError e)
    {
        await Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["error"] = new JsonObject { ["code"] = e.Code, ["message"] = e.Message } });
        continue;
    }
    await Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result });
}

async Task Write(JsonObject o) => await stdout.WriteLineAsync(o.ToJsonString());

internal sealed class McpError(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}

/// <summary>도구 7가지 — 모두 법제처 현행(또는 그날 시행) 원문을 돌려준다. 요약·판단은 하지 않는다.</summary>
internal sealed class LawTools(MolegClient moleg)
{
    private static JsonObject Tool(string name, string description, params (string Name, string Type, string Desc, bool Required)[] args)
    {
        var props = new JsonObject();
        foreach (var a in args) props[a.Name] = new JsonObject { ["type"] = a.Type, ["description"] = a.Desc };
        return new JsonObject
        {
            ["name"] = name, ["description"] = description,
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object", ["properties"] = props,
                ["required"] = new JsonArray(args.Where(a => a.Required).Select(a => (JsonNode)a.Name).ToArray()),
            },
        };
    }

    public static JsonArray List() => new(
        Tool("law_search", "법령·자치법규·행정규칙 이름 검색(법제처). 결과: 이름 · 일련번호 · 시행일.",
            ("query", "string", "검색어(법령 이름 일부)", true), ("kind", "string", "law(기본) | ordinance(자치법규) | admrul(행정규칙·고시)", false)),
        Tool("law_article", "현행(오늘 시행 중) 조문 원문. 법률·시행령·시행규칙은 법령ID로 시행 중인 판을, 조례는 이름으로 찾는다.",
            ("law", "string", "법령 이름 그대로(예: 건축법 시행령, 서울특별시 건축 조례)", true),
            ("article", "string", "조문 번호 “61”, “5의5”, 또는 “별표1”", true)),
        Tool("law_article_at", "그날 시행 중이던 판의 조문(허가 당시) + 현행과 같은지. 전부개정 전이면 같은 제목 조문으로 잇는다.",
            ("law", "string", "법령 이름(법률·시행령·시행규칙)", true), ("article", "string", "현행 조문 번호", true),
            ("date", "string", "날짜 yyyy-MM-dd(예: 건축물대장 허가일)", true)),
        Tool("references", "같은 조문을 「법령」 제N조로 그대로 인용한 해석례·국토부 질의회신·판례·행정심판례(전부개정 전 것 뺌). 참고 자료일 뿐 근거가 아니다.",
            ("law", "string", "법령 이름", true), ("article", "string", "조문 번호", true)),
        Tool("korean_building_code", "한국건축규정(국토교통부 고시) 별표 1 조항과 별표 2 체크항목 — 법령 이름 일부로 찾는다.",
            ("law", "string", "법령 이름 일부(예: 주차장법). 비우면 대분류·묶음 개수만", false)),
        Tool("zone_law", "토지이용계획확인서의 지역·지구 이름 → 근거 법률(토지이용규제 기본법 [별표]·시행령 [별표 1]·시행령 제9조④).",
            ("zone", "string", "지역·지구 이름(예: 과밀억제권역)", true)),
        Tool("changed_articles", "그날 법제처에 등록된 바뀐 조문 목록(법령 이름 · 조문 · 변경 사유 · 시행일).",
            ("date", "string", "날짜 yyyy-MM-dd", true), ("law", "string", "법령 이름으로 거르기(선택)", false)));

    public async Task<JsonNode> CallAsync(string name, JsonObject args)
    {
        string A(string key) => args[key]?.GetValue<string>()?.Trim() ?? "";
        string text;
        try
        {
            text = name switch
            {
                "law_search" => await Search(A("query"), A("kind")),
                "law_article" => await Article(A("law"), A("article")),
                "law_article_at" => await ArticleAt(A("law"), A("article"), A("date")),
                "references" => await References(A("law"), A("article")),
                "korean_building_code" => await Code(A("law")),
                "zone_law" => await Zone(A("zone")),
                "changed_articles" => await Changed(A("date"), A("law")),
                _ => throw new McpError(-32602, $"알 수 없는 도구: {name}"),
            };
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or JsonException or TaskCanceledException or FormatException)
        {
            return Result($"법제처 조회 실패 — {e.Message}", true);
        }
        return Result(text, false);
    }

    private static JsonObject Result(string text, bool error) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = error,
    };

    private async Task<string> Search(string query, string kind)
    {
        var target = kind switch { "ordinance" => LawTarget.Ordinance, "admrul" => LawTarget.AdminRule, _ => LawTarget.Law };
        var hits = await moleg.SearchAsync(query, target);
        return hits.Count == 0 ? "검색 결과 없음" : string.Join("\n", hits.Take(20).Select(h => $"{h.Name} | 일련번호 {h.SerialNo} | 시행 {h.EffectiveDate} | {h.Kind}"));
    }

    /// <summary>법률·시행령·시행규칙은 법령ID로 오늘 시행 중인 판(공포판 아님), 그 밖(조례·고시)은 이름으로.</summary>
    private async Task<LawText?> Current(string law)
    {
        if (await moleg.FindLawIdAsync(law) is { } id) return await moleg.GetLawTextByIdAsync(id);
        foreach (var target in new[] { LawTarget.Ordinance, LawTarget.AdminRule })
        {
            var hit = ReviewEngine.PickBestMatch(await moleg.SearchAsync(law, target), law);
            if (hit is not null) return await moleg.GetLawTextAsync(hit.SerialNo, target);
        }
        return null;
    }

    private async Task<string> Article(string law, string article)
    {
        var text = await Current(law);
        if (text is null) return $"「{law}」 — 이 이름의 현행 법령을 찾지 못함(이름이 바뀌었거나 폐지됐을 수 있음).";
        if (article.StartsWith("별표"))
        {
            var no = article.Replace("별표", "").Replace(" ", "");
            var an = (text.Annexes ?? Array.Empty<Annex>()).FirstOrDefault(a => a.Number == no);
            if (an is null) return $"{text.Name} [별표 {no}] 없음";
            var body = an.Content.Length > 0 ? an.Content : string.Join("\n", await moleg.DownloadAnnexTextAsync(an.Link));
            return $"{text.Name} [별표 {an.Number}] {an.Title} (시행 {text.EffectiveDate})\n{body}";
        }
        var art = text.FindArticle(article);
        return art is null ? $"{text.Name} 제{article}조를 현행에서 찾지 못함"
            : $"{text.Name} {ReferenceFinder.ArticleLabel(article)}({art.Title}) [시행 {text.EffectiveDate}]\n{new CitedArticle(text.Name, art.Number, art.Title, art.Body, text.EffectiveDate).DisplayBody}";
    }

    private async Task<string> ArticleAt(string law, string article, string date)
    {
        var day = new string(date.Where(char.IsDigit).ToArray());
        if (day.Length != 8) return "날짜는 yyyy-MM-dd로 주세요.";
        var id = await moleg.FindLawIdAsync(law);
        if (id is null) return $"「{law}」 법령ID를 찾지 못함 — 법률·시행령·시행규칙만 연혁을 본다.";
        var v = MolegClient.VersionAt(await moleg.GetLawVersionsAsync(id), day);
        if (v is null) return $"{date}에는 「{law}」이(가) 시행 전.";
        var then = await moleg.GetLawVersionTextAsync(v);
        var cur = await moleg.GetLawTextByIdAsync(id);
        var c = PermitTimeLaw.Compare(cur, article, then, day);
        var sb = new StringBuilder($"{cur.Name} {ReferenceFinder.ArticleLabel(article)} — {date} 시행 판: 시행 {v.EffectiveDate} ({v.Kind}, 공포 {v.PromulgationDate})\n");
        sb.AppendLine($"현행과 견줌: {c.Status}{(c.Note.Length > 0 ? " · " + c.Note : "")}");
        if (c.ThenBody is not null) sb.AppendLine($"\n[{c.ThenLabel}]\n{new CitedArticle("", "", "", c.ThenBody, "").DisplayBody}");
        if (c.Status != "같음" && c.CurrentBody is not null) sb.AppendLine($"\n[현행]\n{new CitedArticle("", "", "", c.CurrentBody, "").DisplayBody}");
        return sb.ToString();
    }

    private async Task<string> References(string law, string article)
    {
        var id = await moleg.FindLawIdAsync(law);
        var cur = id is null ? null : await moleg.GetLawTextByIdAsync(id);
        var hits = await ReferenceFinder.FindAsync(moleg, cur?.Name ?? law, article, cur?.BaseDate ?? "");
        if (hits.Count == 0) return $"{law} {ReferenceFinder.ArticleLabel(article)}을(를) 그대로 인용한 참고 해석을 최신 후보에서 찾지 못함.";
        return $"{law} {ReferenceFinder.ArticleLabel(article)} — 같은 조문을 인용한 참고 해석(근거 아님){(cur?.BaseDate is { Length: 8 } b ? $", {b} 전부개정 이후" : "")}\n" +
               string.Join("\n", hits.Select(h => $"- [{MolegClient.Label(h.Case.Kind)}] {h.Case.Title} · {h.Case.Organ} {h.Case.CaseNo} ({h.Case.Date}) · {h.Where}" +
                                                 (h.Where == "안건명" ? "" : $"\n  {h.Excerpt}") + (h.Case.Link.Length > 0 ? $"\n  {h.Case.Link}" : "")));
    }

    private async Task<string> Code(string law)
    {
        var code = await BuildingCodeSource.CodeAsync(moleg);
        if (code is null) return "한국건축규정 고시 원문을 받지 못함";
        var head = $"한국건축규정(국토교통부 고시, 시행 {code.EffectiveDate}) — " + string.Join(" · ", code.Parts.Select(p => $"{p.Part} {p.Read}개"));
        if (law.Length == 0) return head;
        var key = BuildingCode.Squeeze(law);
        var picks = code.Provisions.Where(p => BuildingCode.Squeeze(p.LawName).Contains(key, StringComparison.Ordinal)).Take(30).ToList();
        if (picks.Count == 0) return head + $"\n「{law}」 조항 없음";
        return head + "\n" + string.Join("\n\n", picks.Select(p =>
            $"[{p.Part[..1]} {p.Group}{(p.Use is null ? "" : " › " + p.Use)} {p.No}] {p.Label}" +
            (p.Checks.Count > 0 ? "\n  별표 2 체크항목:\n  " + string.Join("\n  ", p.Checks.Select(c => c.Replace("\n", " / "))) : "")));
    }

    private async Task<string> Zone(string zone)
    {
        var zones = await BuildingCodeSource.ZonesAsync(moleg);
        if (zones is null) return "토지이용규제 기본법령 목록을 받지 못함";
        var hits = zones.Find(BuildingCodeMatch.StripNote(zone));
        return hits.Count == 0 ? $"「{zone}」 — 토지이용규제 기본법 [별표]·시행령 [별표 1]·시행령 제9조④에 없는 이름"
            : string.Join("\n", hits.Select(h => $"{h.Zone} — 근거 {h.Basis} ({h.Source})"));
    }

    private async Task<string> Changed(string date, string law)
    {
        if (!DateOnly.TryParse(date, out var d)) return "날짜는 yyyy-MM-dd로 주세요.";
        var list = await moleg.GetChangedArticlesAsync(d);
        var rows = list.Where(c => law.Length == 0 || c.LawName.Replace(" ", "").Contains(law.Replace(" ", ""))).Take(200).ToList();
        return rows.Count == 0 ? $"{date}에 바뀐 조문 없음{(law.Length > 0 ? $"(「{law}」)" : "")}"
            : string.Join("\n", rows.Select(c => $"{c.LawName} {ReferenceFinder.ArticleLabel(c.ArticleNo)} · {c.ChangeReason} · 시행 {c.ArticleEffectiveDate}"));
    }
}

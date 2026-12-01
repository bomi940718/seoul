using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LawReview.Core.Models;
using LawReview.Core.Review;

namespace LawReview.Core.Ai;

/// <summary>Anthropic Messages API를 사용하는 판정자.</summary>
public sealed class ClaudeJudgmentProvider : IJudgmentProvider
{
    private const string Endpoint = "https://api.anthropic.com/v1/messages";
    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string _model;

    public ClaudeJudgmentProvider(HttpClient http, string apiKey, string model = AppSettings.DefaultClaudeModel)
    {
        _http = http;
        _apiKey = apiKey;
        _model = model;
    }

    public async Task<Judgment> JudgeAsync(ChecklistItem item, IReadOnlyList<CitedArticle> articles,
        ProjectInput project, CancellationToken ct = default)
    {
        var userPrompt = BuildPrompt(item, articles, project);

        var body = JsonSerializer.Serialize(new
        {
            model = _model,
            // 사유가 길어져 응답이 잘리면 판정을 통째로 잃는다(실제로 "건축물의 내화구조"에서 발생).
            // 여유를 두고, 그래도 잘린 경우는 ParsePartial이 판정을 살린다.
            // Sonnet 5.5부터는 답하기 전에 거의 매번 생각하고 그 토큰도 이 한도에 들어간다 —
            // 2048이면 생각만 하다 판정 JSON이 잘릴 수 있어 넉넉히 둔다(쓴 만큼만 과금).
            max_tokens = 8192,
            system = SystemPrompt,
            messages = new[] { new { role = "user", content = userPrompt } },
        });

        using var req = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        req.Headers.Add("x-api-key", _apiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");
        req.Content = new StringContent(body, Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req, ct);
        var respText = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Claude API 오류 ({(int)resp.StatusCode}): {respText}");

        using var doc = JsonDocument.Parse(respText);
        var text = ExtractText(doc.RootElement);
        if (text is null)
        {
            // content[0]이 text 블록이 아닐 수 있다(사고 블록 등). 예전에는 여기서 예외가 나
            // 검토 전체가 중단됐다 — 이제는 해당 항목만 확인필요로 두고 계속 진행한다.
            var stop = doc.RootElement.TryGetProperty("stop_reason", out var s) ? s.GetString() : null;
            return new Judgment(Applicability.확인필요,
                $"판정 응답에서 텍스트를 찾지 못했습니다 (stop_reason: {stop ?? "?"}). 조문 원문을 직접 확인하세요.");
        }
        return ParseJudgment(text);
    }

    /// <summary>응답의 content 블록 중 첫 번째 text 블록을 꺼낸다. 없으면 null.</summary>
    internal static string? ExtractText(JsonElement root)
    {
        if (!root.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var block in content.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object) continue;
            if (block.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String)
                return t.GetString();
        }
        return null;
    }

    // 2026-11-22(대원칙 2): 판정은 제시된 원문에 적힌 요건으로만 한다. 원문에 없는 기준을 만들거나 추정하지 않는다.
    // 근거문구는 원문에서 그대로 옮기게 하고, 엔진이 실제 원문에 있는지 확인한다(없으면 판정을 버린다).
    // 근거문구를 사유보다 앞에 두는 이유: 응답이 잘려도 근거문구는 남게 하려는 것.
    private const string SystemPrompt =
        "당신은 건축 인허가 법규검토서의 판정을 돕는다. 제시된 조문 원문과 프로젝트 개요만 근거로, " +
        "해당 검토 항목이 이 프로젝트에 적용되는지 판정한다. " +
        "반드시 JSON 하나만 출력한다: {\"판정\":\"적용|해당없음|확인필요\",\"근거문구\":\"판정을 가른 요건 구절\",\"사유\":\"판정을 가른 프로젝트 사실\"}. " +
        "근거문구는 아래 조문 원문에서 판정을 가른 요건 구절만 한 글자도 바꾸지 말고 그대로 옮긴다(띄어쓰기 포함, 10~80자). 원문에 없는 문장을 쓰면 판정이 무효가 된다. " +
        // 11-23 사용자: 검토서는 "신축, 증축 해당"처럼 끝난다 — "~에 해당하며 …", "~입니다", "확인해야 합니다" 같은 설명·권유 문장 금지.
        "사유는 법규검토서 칸에 그대로 실리는 한 줄(40자 이내)이다. 판정을 가른 이 사업의 사실과 요건 대비만 명사형으로 적는다. " +
        "예: \"일반공업지역 — 전용·일반주거지역 아님\", \"대지면적 [값]㎡ ≥ [원문 기준]㎡\", \"민간 공장 — 의무인증시설 아님\", \"냉난방 설비 설치 여부 미확인\". " +
        "문장(~이다/~입니다/~한다), 조문 번호 나열, 설명·권유(~해야 합니다, ~확인하세요)는 쓰지 않는다. " +
        "규칙: (1) 제시된 조문 원문에 적힌 요건(건축 주체·행위·규모·용도·지역)으로만 판정한다. 원문에 없는 기준을 만들거나 추정하지 않는다. " +
        "(2) 조문 제목이나 표현이 달라도 같은 제도를 정한 조문이면 그 조문 원문으로 판정한다(예: 조례의 '기능 및 절차' 조문이 정한 건축위원회 심의사항 = 심의 대상). " +
        "(3) 원문의 요건 중 하나라도 프로젝트 개요로 명백히 충족되지 않으면 '해당없음'이고, 그 요건 문구를 근거문구로 쓴다. " +
        "(4) '확인필요'는 원문만으로 정할 수 없거나 필요한 프로젝트 사실이 개요에 없을 때만 쓰고, 빠진 사실을 사유에 적는다(예: \"가로구역 높이 지정·공고 여부 미확인\").";

    internal static string BuildPrompt(ChecklistItem item, IReadOnlyList<CitedArticle> articles, ProjectInput p)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## 프로젝트 개요");
        sb.AppendLine($"- 사업명: {p.ProjectName}");
        sb.AppendLine($"- 대지위치: {p.SiteAddress} ({p.Province} {p.City})");
        // 토지이용계획확인원의 지역·지구 전체다. 여기 없는 지역·지구·구역(가로구역별 최고높이 제한지역,
        // 경관지구, 지구단위계획구역 등)은 지정되지 않은 것으로 보고 판단하게 한다 — 안 그러면 "지정 여부 확인필요"가 나온다.
        sb.AppendLine($"- 지역/지구(토지이용계획확인원 전체 목록 — 여기 없는 지역·지구·구역은 지정되지 않음): {string.Join(", ", p.UseZones)}");
        sb.AppendLine($"- 용도: {p.PrimaryUse}, 대지면적: {p.SiteArea:#,##0.00} ㎡");
        sb.AppendLine($"- 공사 종류: {p.Mode}" + (p.Mode == ProjectMode.신축 ? "" :
            $" (기존 연면적 {p.ExistingGrossFloorArea:#,##0.00} ㎡ → 변경후 {p.GrossFloorArea:#,##0.00} ㎡, 증감 {p.GrossFloorAreaDelta:+#,##0.00;-#,##0.00;0} ㎡)"));
        sb.AppendLine($"- 건축주 구분: {(p.IsPublic ? "공공(국가·지방자치단체·공공기관)" : "민간")}");
        if (p.Mode != ProjectMode.신축 && (p.ExistingHeight is { Length: > 0 } || p.ExistingScale is { Length: > 0 }))
        {
            string Same(string? a, string? b) => (a ?? "").Trim() == (b ?? "").Trim() ? " (변경 없음)" : "";
            sb.AppendLine($"- 최고높이: 변경전 {p.ExistingHeight} m → 변경후 {p.PlannedHeight} m{Same(p.ExistingHeight, p.PlannedHeight)}");
            sb.AppendLine($"- 건축규모: 변경전 {p.ExistingScale} → 변경후 {p.PlannedScale}{Same(p.ExistingScale, p.PlannedScale)}");
        }
        else if (p.PlannedHeight is { Length: > 0 }) sb.AppendLine($"- 최고높이: {p.PlannedHeight} m");
        sb.AppendLine($"- 규모: 지상 {p.PlannedFloorsAbove}층 / 지하 {p.PlannedFloorsBelow}층, 연면적 {p.GrossFloorArea:#,##0.00} ㎡, 건축면적 {p.PlannedBuildingArea:#,##0.00} ㎡");
        sb.AppendLine();
        // 사람이 쓴 "법적 기준 요약"은 넘기지 않는다 — 옛 기준이 섞여 판정을 흐렸다(2026-11-22 1단계).
        sb.AppendLine($"## 검토 항목: {item.Title}");
        sb.AppendLine();
        sb.AppendLine("## 조문 원문 (법제처 현행)");
        foreach (var a in articles)
        {
            sb.AppendLine($"### {a.LawName} 제{a.ArticleNo}조 {a.Title} (시행 {a.EffectiveDate})");
            sb.AppendLine(a.Body);
            sb.AppendLine();
        }
        sb.AppendLine("이 항목이 위 프로젝트에 적용되는가?");
        return sb.ToString();
    }

    internal static Judgment ParseJudgment(string text)
    {
        // 응답에서 첫 JSON 객체를 찾아 파싱한다.
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            try
            {
                using var doc = JsonDocument.Parse(text[start..(end + 1)]);
                var verdict = doc.RootElement.TryGetProperty("판정", out var v) ? v.GetString() : null;
                var reason = doc.RootElement.TryGetProperty("사유", out var r) ? r.GetString() : null;
                var quote = doc.RootElement.TryGetProperty("근거문구", out var q) ? q.GetString() : null;
                return new Judgment(ToApplicability(verdict), reason ?? "", quote);
            }
            catch (JsonException) { /* 아래 부분 파싱으로 복구 */ }
        }
        return ParsePartial(text);
    }

    private static readonly Regex VerdictPattern =
        new("\"판정\"\\s*:\\s*\"(적용|해당없음|확인필요)\"", RegexOptions.Compiled);
    private static readonly Regex ReasonPattern =
        new("\"사유\"\\s*:\\s*\"(.*)", RegexOptions.Compiled | RegexOptions.Singleline);

    /// <summary>
    /// JSON이 미완성인 응답(max_tokens 초과로 문장 중간에 잘린 경우 등)에서 판정과 사유를 살린다.
    /// 판정 자체는 응답 앞부분에 있으므로, 사유가 잘렸다고 판정까지 버리면 안 된다.
    /// </summary>
    internal static Judgment ParsePartial(string text)
    {
        var verdict = VerdictPattern.Match(text);
        if (!verdict.Success)
            return new Judgment(Applicability.확인필요, $"판정 응답 해석 실패: {text}");

        var reason = "";
        if (ReasonPattern.Match(text) is { Success: true } m)
        {
            // 닫는 따옴표까지만 취하고(잘렸으면 끝까지), JSON 이스케이프를 되돌린다.
            var raw = m.Groups[1].Value;
            var sb = new StringBuilder();
            for (var i = 0; i < raw.Length; i++)
            {
                var c = raw[i];
                if (c == '\\' && i + 1 < raw.Length)
                {
                    sb.Append(raw[++i] switch { 'n' => '\n', 't' => '\t', var other => other });
                    continue;
                }
                if (c == '"') break;
                sb.Append(c);
            }
            reason = sb.ToString().TrimEnd();
            if (!text.TrimEnd().EndsWith('}'))
                reason += " (응답이 잘려 사유가 일부만 기록되었습니다.)";
        }
        // 근거문구는 끝까지 온 것만 쓴다(잘린 문구로는 원문 확인을 할 수 없다).
        var quote = QuotePattern.Match(text) is { Success: true } qm ? Regex.Unescape(qm.Groups[1].Value) : null;
        return new Judgment(ToApplicability(verdict.Groups[1].Value), reason, quote);
    }

    private static readonly Regex QuotePattern =
        new("\"근거문구\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);

    private static Applicability ToApplicability(string? verdict) => verdict switch
    {
        "적용" => Applicability.적용,
        "해당없음" => Applicability.해당없음,
        _ => Applicability.확인필요,
    };
}

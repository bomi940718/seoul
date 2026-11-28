using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LawReview.Core.Review;

namespace LawReview.Core.Ai;

/// <summary>건축주 질의(6단계 6-E)의 근거 자료 한 줄 — 그 주소 확인 결과(체크리스트)의 줄.</summary>
public sealed record QuestionSource(string Title, string Result, string Law, string Text);

/// <summary>답 하나. Ok가 false면 보여 주지 않는다(근거 원문으로 확인되지 않은 답 등) — 횟수도 세지 않는다.</summary>
public sealed record QuestionAnswer(bool Ok, string Text, string Message, IReadOnlyList<string> Unverified);

/// <summary>
/// 건축주 프로젝트 질의 — 주소 하나에 정해진 횟수(5회)까지. 답의 근거는 **그 주소 확인 결과에 실린 법령 원문뿐**이다:
/// 답에 쓴 「인용」이 자료 원문에 글자 그대로(띄어쓰기·따옴표 모양 무시) 없으면 답을 버린다(대원칙 — 판단 금지, 원문만).
/// 답 끝에는 고정 면책 문구를 코드가 붙인다(모델이 고치지 못하게).
/// </summary>
public static class ProjectQuestions
{
    public const int MaxPerAddress = 5;

    public const string Disclaimer =
        "※ 이 답은 이 주소의 확인 결과와 현행 법령 원문을 정리한 참고 자료이며, 인허가 판단은 허가권자와 담당 건축사가 합니다.";

    public const string SystemPrompt =
        "너는 건축주의 질문에 답하는 법규 안내 보조다. 아래 [자료]는 이 주소를 법제처 현행 원문으로 확인한 결과다.\n" +
        "규칙:\n" +
        "1. 답의 근거는 [자료]의 \"원문:\" 줄(법령 원문)뿐이다. 원문을 인용할 때는 「」 안에 \"원문:\" 줄의 글자를 한 글자도 바꾸지 말고 옮긴다(10~80자).\n" +
        "   \"결과:\" 줄은 이 주소를 확인한 결과·산정이다 — 따옴표 없이 \"확인 결과 …\"로만 말하고 「」로 감싸지 않는다.\n" +
        "2. 판단을 넣지 않는다. [자료]로 정해지지 않는 것(도면·설계·현장으로 정해지는 것, [자료]에 없는 법령)은 결론을 내지 말고 \"건축사 확인 필요 — 이유\"로 쓴다.\n" +
        "3. 숫자(면적·대수·비율·층수·거리)는 [자료]에 적힌 것만 쓴다. 계산을 새로 하지 않는다.\n" +
        "4. 쉬운 말로, 짧게. 서식:\n" +
        "■ 질문 요지: (한 줄)\n■ 답: (결론 한두 줄 — 해당 / 해당 없음 / 건축사 확인 필요)\n■ 근거: (번호 목록, 줄마다 「원문 인용」과 그 위치 — 법령명 제N조)\n" +
        "5. 면책 문구는 쓰지 않는다(시스템이 붙인다).";

    /// <summary>자료 글 — 줄마다 "■ 제목 / 결과: 확인 결과·산정 / 근거: 법령 / 원문: 법령 원문".</summary>
    public static string SourceText(IEnumerable<QuestionSource> sources) =>
        string.Join("\n\n", sources.Where(s => s.Title.Length > 0).Select(s =>
            $"■ {s.Title}" + (s.Result.Length > 0 ? $"\n결과: {s.Result}" : "") + (s.Law.Length > 0 ? $"\n근거: {s.Law}" : "")
            + (s.Text.Length > 0 ? $"\n원문: {s.Text}" : "")));

    /// <summary>인용 대조에 쓰는 글 — "원문:" 줄(법령 원문)만. 확인 결과·산정 줄의 글은 원문이 아니다.</summary>
    public static string OriginalText(IEnumerable<QuestionSource> sources) =>
        string.Join("\n", sources.Select(s => s.Text).Where(t => t.Length > 0));

    public static string UserPrompt(string address, string work, string sourceText, string question) =>
        $"[주소] {address}\n[공사] {work}\n\n[자료]\n{sourceText}\n\n[질문]\n{question}";

    private static readonly Regex QuoteRx = new("「([^」]{4,})」", RegexOptions.Compiled);

    /// <summary>답의 「인용」 중 자료에 없는 것. 법령 이름만 감싼 짧은 「」(「건축법」)는 보지 않는다.</summary>
    public static IReadOnlyList<string> Unverified(string answer, string sourceText) =>
        QuoteRx.Matches(answer).Select(m => m.Groups[1].Value.Trim())
            .Where(q => !Regex.IsMatch(q, @"^[가-힣\sㆍ·]+(법|령|규칙|조례|고시)$"))
            .Where(q => !CriterionReader.ContainsLoosely(sourceText, q)).Distinct().ToList();

    /// <summary>Claude에 묻고 인용을 대조한다. 인용이 하나도 없거나 자료에 없는 인용이 있으면 Ok=false.</summary>
    public static async Task<QuestionAnswer> AskAsync(HttpClient http, string apiKey, string model, string address, string work,
        IReadOnlyList<QuestionSource> sources, string question, CancellationToken ct = default)
    {
        var src = SourceText(sources);
        var body = JsonSerializer.Serialize(new
        {
            model, max_tokens = 4096, system = SystemPrompt,
            messages = new[] { new { role = "user", content = UserPrompt(address, work, src, question) } },
        });
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
        req.Headers.Add("x-api-key", apiKey);
        req.Headers.Add("anthropic-version", "2023-06-01");
        req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var resp = await http.SendAsync(req, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            return new QuestionAnswer(false, "", $"답을 만들지 못했습니다 (오류 {(int)resp.StatusCode}) — 잠시 뒤 다시 물어보세요.", Array.Empty<string>());
        using var doc = JsonDocument.Parse(text);
        var answer = ClaudeJudgmentProvider.ExtractText(doc.RootElement)?.Trim() ?? "";
        return Check(answer, OriginalText(sources));
    }

    /// <summary>모델 답을 대조해 내보낼지 정한다(테스트에서도 쓴다).</summary>
    public static QuestionAnswer Check(string answer, string sourceText)
    {
        if (answer.Length == 0) return new(false, "", "답을 만들지 못했습니다 — 잠시 뒤 다시 물어보세요.", Array.Empty<string>());
        var bad = Unverified(answer, sourceText);
        var quoted = QuoteRx.Matches(answer).Count;
        var needsArchitect = answer.Contains("건축사 확인 필요", StringComparison.Ordinal);
        if (bad.Count > 0)
            return new(false, "", "근거 원문으로 확인되지 않는 답이라 보여 드리지 않습니다 — 건축사에게 문의하세요. (횟수는 줄지 않았습니다)", bad);
        if (quoted == 0 && !needsArchitect)
            return new(false, "", "원문 인용이 없는 답이라 보여 드리지 않습니다 — 건축사에게 문의하세요. (횟수는 줄지 않았습니다)", bad);
        return new(true, $"{answer}\n\n{Disclaimer}", "", bad);
    }
}

/// <summary>주소별 질의 횟수 — 이 PC(DataLocation)에 JSON 하나. 주소는 띄어쓰기를 빼고 센다.</summary>
public sealed class QuestionQuota(string path)
{
    private static readonly object Gate = new();
    public static QuestionQuota Shared { get; } = new(Path.Combine(DataLocation.Root, "ask", "quota.json"));

    public static string Key(string address) => Regex.Replace(address ?? "", @"\s+", "");

    public int Used(string address)
    {
        lock (Gate) return Load().TryGetValue(Key(address), out var n) ? n : 0;
    }

    public int Add(string address)
    {
        lock (Gate)
        {
            var map = Load();
            var k = Key(address);
            map[k] = (map.TryGetValue(k, out var n) ? n : 0) + 1;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(map));
            return map[k];
        }
    }

    private Dictionary<string, int> Load()
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(path)) ?? new() : new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }
}

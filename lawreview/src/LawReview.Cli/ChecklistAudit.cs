using System.Text;
using System.Text.Json;

/// <summary>
/// 체크리스트 점검표 — 예전 체크리스트(git의 이전 판)와 지금 체크리스트를 항목별로 나란히 적는다(--checklist-audit).
/// 손으로 옮기면 틀리므로 두 JSON에서 직접 뽑는다. 예전 판은 지금 코드의 형식과 달라(거르기 숫자가 그냥 숫자) JsonDocument로 읽는다.
/// </summary>
internal static class ChecklistAudit
{
    private static readonly JsonDocumentOptions Options = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static string Build(string oldJson, string newJson, string oldLabel)
    {
        var olds = Items(oldJson);
        var news = Items(newJson);
        var sb = new StringBuilder();
        sb.AppendLine("| # | 항목 (id) | 판정 | 근거 조문 (지금) | 이전 방식 — 손으로 쓴 기준·숫자 | 지금 — 현행 원문에서 읽는 것 | 바뀐 점 |");
        sb.AppendLine("|---|---|---|---|---|---|---|");
        var n = 0;
        foreach (var (id, item) in news)
        {
            n++;
            olds.TryGetValue(id, out var old);
            sb.AppendLine($"| {n} | {Esc(Str(item, "title"))} (`{id}`) | {Str(item, "judgment")} | {Esc(BasisText(item))} | " +
                          $"{Esc(OldWay(old))} | {Esc(NewWay(item))} | {Esc(Changes(old, item))} |");
        }
        foreach (var (id, old) in olds.Where(o => !news.ContainsKey(o.Key)))
        {
            n++;
            sb.AppendLine($"| {n} | ~~{Esc(Str(old, "title"))}~~ (`{id}`) | {Str(old, "judgment")} | {Esc(BasisText(old))} | " +
                          $"{Esc(OldWay(old))} | (삭제) | 지금 체크리스트에서 뺌 — 현행 원문에 없는 제도 |");
        }
        return sb.ToString();
    }

    private static Dictionary<string, JsonElement> Items(string json)
    {
        using var doc = JsonDocument.Parse(json, Options);
        var root = doc.RootElement;
        var arr = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("items");
        var dict = new Dictionary<string, JsonElement>();
        foreach (var e in arr.EnumerateArray())
            if (e.TryGetProperty("id", out var id)) dict[id.GetString()!] = e.Clone();
        return dict;
    }

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private static string BasisText(JsonElement item)
    {
        if (!item.TryGetProperty("basis", out var b)) return "";
        return string.Join("<br>", b.EnumerateArray().Select(x =>
        {
            var law = Str(x, "lawName");
            var art = Str(x, "article");
            var kw = Str(x, "articleTitleKeyword");
            var annex = Str(x, "annex");
            var id = Str(x, "lawId");
            var parts = new List<string> { law };
            if (art.Length > 0) parts.Add($"제{Jo(art)}");
            else if (kw.Length > 0) parts.Add($"[제목: {kw}]");
            if (annex.Length > 0) parts.Add($"[{annex}]");
            if (id.Length > 0) parts.Add($"(ID {id})");
            return string.Join(" ", parts);
        }));
    }

    private static string Jo(string a) => a.Contains('의') ? $"{a.Split('의')[0]}조의{a.Split('의')[1]}" : $"{a}조";

    private static string OldWay(JsonElement old)
    {
        if (old.ValueKind != JsonValueKind.Object) return "(새 항목)";
        var parts = new List<string>();
        var lc = Str(old, "legalCriterion");
        if (lc.Length > 0) parts.Add($"법적 기준 칸: \"{lc}\"");
        if (old.TryGetProperty("screen", out var s))
        {
            var nums = new List<string>();
            foreach (var p in s.EnumerateObject())
                if (p.Value.ValueKind is JsonValueKind.Number or JsonValueKind.True)
                    nums.Add(p.Name switch
                    {
                        "minArea" => $"면적 {p.Value} 이상",
                        "minFloors" => $"{p.Value}층 이상",
                        "minHeight" => $"높이 {p.Value}m",
                        "newWorkOnly" => "신축·증축만",
                        "publicOnly" => "공공만",
                        _ => $"{p.Name}={p.Value}",
                    });
            if (nums.Count > 0) parts.Add("거르기(코드 숫자): " + string.Join(", ", nums));
        }
        if (parts.Count == 0)
            parts.Add(Str(old, "judgment") switch
            {
                "Quantitative" => Str(old, "id") == "parking"
                    ? "코드 계산 — 설치기준은 조례, 장애인 3%·확장형 30%·친환경 5%(기축 2%)는 코드 숫자"
                    : "코드 계산(값은 조례·원문에서 조회)",
                "Manual" => "사람 확인(도서·지침)",
                _ => "조문 인용 + AI 판정(AI 근거 문구 대조 없음)",
            });
        var missingId = old.TryGetProperty("basis", out var b) && b.EnumerateArray().Any(x => Str(x, "target") == "Law" && Str(x, "lawId").Length == 0);
        if (missingId) parts.Add("법령을 이름으로 검색(첫 결과 사용 가능)");
        return string.Join("; ", parts);
    }

    private static string NewWay(JsonElement item)
    {
        var parts = new List<string>();
        if (item.TryGetProperty("screen", out var s))
        {
            foreach (var key in new[] { "minArea", "minFloors", "minHeight" })
                if (s.TryGetProperty(key, out var src) && src.ValueKind == JsonValueKind.Object)
                    parts.Add($"{Label(key)}: {Str(src, "label")} ← {Str(src, "lawName")} {Where(src)}");
            if (s.TryGetProperty("anchors", out var anchors))
                foreach (var a in anchors.EnumerateArray())
                    parts.Add($"조건 문구 확인: {Str(a, "label")} ← {Str(a, "lawName")} {Where(a)}");
            var flags = new List<string>();
            if (s.TryGetProperty("newWorkOnly", out var nw) && nw.ValueKind == JsonValueKind.True) flags.Add("신축·증축만");
            if (s.TryGetProperty("publicOnly", out var po) && po.ValueKind == JsonValueKind.True) flags.Add("공공만");
            if (s.TryGetProperty("areaBasis", out var ab)) flags.Add(ab.GetString() == "total" ? "면적=공사 뒤 연면적 전체" : "면적=공사 면적");
            if (s.TryGetProperty("combine", out var cb) && cb.GetString() == "any") flags.Add("요건 중 하나라도");
            if (flags.Count > 0) parts.Add("거르기 조건: " + string.Join(", ", flags));
        }
        if (item.TryGetProperty("criteria", out var c))
            foreach (var x in c.EnumerateArray())
                parts.Add($"법적 기준 칸 발췌: {Str(x, "label")} ← {Str(x, "lawName")} {Where(x)}");
        if (Str(item, "id") == "parking")
            parts.Add("코드 계산 — 설치기준은 조례 별표, 장애인·확장형·친환경 비율·대상 규모·끝수는 시행령·시행규칙·조례 원문에서 읽음(ParkingRatioResolver)");
        if (parts.Count == 0)
            parts.Add(Str(item, "judgment") switch
            {
                "Quantitative" => "코드 계산(값은 조례·원문에서 조회)",
                "Manual" => "사람 확인(도서·지침)",
                _ => "조문 원문 인용 + AI 판정(근거 문구 원문 대조)",
            });
        return string.Join("; ", parts);
    }

    private static string Label(string key) => key switch { "minArea" => "면적 기준", "minFloors" => "층수 기준", "minHeight" => "높이 기준", _ => key };

    private static string Where(JsonElement src)
    {
        var art = Str(src, "article");
        var annex = Str(src, "annex");
        return annex.Length > 0 ? $"[{annex}]" : art.Length > 0 ? $"제{Jo(art)}" : "";
    }

    private static string Changes(JsonElement old, JsonElement item)
    {
        if (old.ValueKind != JsonValueKind.Object) return "새 항목";
        var list = new List<string>();
        if (Str(old, "title") != Str(item, "title")) list.Add($"이름 \"{Str(old, "title")}\" → \"{Str(item, "title")}\"");
        if (Str(item, "id") == "parking") list.Add("주차 비율 3종 코드 숫자 → 현행 원문(위 '표 밖에서 바뀐 것' 참고)");
        if (Str(item, "judgment") == "Ai") list.Add("AI 근거 문구를 원문과 대조(없으면 판정 버림)");
        if (Str(old, "legalCriterion").Length > 0) list.Add("손으로 쓴 법적 기준 삭제 → 원문 발췌");
        var oldNum = old.TryGetProperty("screen", out var os) && os.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.Number);
        if (oldNum) list.Add("코드 숫자 → 현행 원문에서 읽음");
        var ob = BasisSet(old);
        var nb = BasisSet(item);
        var added = nb.Keys.Except(ob.Keys).ToList();
        var removed = ob.Keys.Except(nb.Keys).ToList();
        if (added.Count > 0) list.Add("근거 추가: " + string.Join(", ", added.Select(k => nb[k])));
        if (removed.Count > 0) list.Add("근거 삭제: " + string.Join(", ", removed.Select(k => ob[k])));
        if (old.TryGetProperty("basis", out var b) && b.EnumerateArray().Any(x => Str(x, "target") == "Law" && Str(x, "lawId").Length == 0)
            && item.TryGetProperty("basis", out var b2) && b2.EnumerateArray().All(x => Str(x, "target") != "Law" || Str(x, "lawId").Length > 0))
            list.Add("법령ID로 조회");
        return list.Count == 0 ? "같음" : string.Join("; ", list);
    }

    /// <summary>근거 비교 키 — 법령명은 이름이 바뀐 경우가 있어 법령ID가 있으면 ID, 조문·별표까지.</summary>
    private static Dictionary<string, string> BasisSet(JsonElement item)
    {
        var d = new Dictionary<string, string>();
        if (!item.TryGetProperty("basis", out var b)) return d;
        foreach (var x in b.EnumerateArray())
        {
            var law = Str(x, "lawName");
            var shortLaw = law.Replace("장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률", "편의증진법");
            var key = $"{law}|{Str(x, "article")}|{Str(x, "articleTitleKeyword")}|{Str(x, "annex")}";
            var label = $"{shortLaw} {(Str(x, "article").Length > 0 ? $"제{Jo(Str(x, "article"))}" : "")}{(Str(x, "annex").Length > 0 ? $"[{Str(x, "annex")}]" : "")}".Trim();
            d[key] = label;
        }
        return d;
    }

    private static string Esc(string s) => s.Replace("|", "\\|").Replace("\n", "<br>");
}

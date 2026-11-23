using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>
/// 건축법 시행령 [별표 1] 「용도별 건축물의 종류」 — **현행 원문에서 읽은** 호·목 목록과 면적 기준 (3-B).
///
/// 코드에 용도 목록을 박지 않는다. 검토할 때 법제처에서 받은 별표 본문을 읽는다(11-20 사용자 원칙: 법제처에서 구분이 명확한 것만).
///  · 업종 이름은 원문에 **낱말 그대로** 나오는 목만 찾는다("고시원"은 원문에 "고시원업"으로만 있어 바로 정하지 않는다).
///  · 면적 기준은 "같은 건축물에 해당 용도로 쓰는 바닥면적의 합계가 N제곱미터 미만인 것" 문구에서 읽는다.
///  · 기준을 넘으면 바뀌는 목도 원문에 적힌 관계로만 찾는다 — 같은 앞말(휴게음식점 제3호나목 ↔ 제4호아목),
///    "제3호가목에 해당하는 용도"(판매시설 다목), "제2종 근린생활시설에 해당하지 아니하는 것"(교육연구시설·위락시설 등).
///  · 면적 산정은 비고 제2호를 따른다: 나눠 쓰면 **구분된 면적 단위**, 단란주점(가목)은 모두 합산,
///    같은 사람(나목)·연계 사용(다목)은 합산 — 이 둘은 대장으로 알 수 없어 "합산하면 바뀜"으로 알린다.
/// </summary>
public sealed class UseCatalog
{
    public const string DecreeId = "002118";

    public string Source { get; init; } = "건축법 시행령 [별표 1]";
    public string EffectiveDate { get; init; } = "";
    public IReadOnlyList<UseClass> Classes { get; init; } = Array.Empty<UseClass>();
    /// <summary>비고 각 호 원문.</summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
    /// <summary>비고 제2호 가목처럼 "모두 합산"하는 목(예: "4-더").</summary>
    public IReadOnlySet<string> AlwaysSummed { get; init; } = new HashSet<string>();

    public IEnumerable<UseItem> Items => Classes.SelectMany(c => c.Items);

    /// <summary>"비고 제2호" 원문 — 면적 산정 방법(구분된 면적 단위·합산).</summary>
    public string? AreaNote => Notes.FirstOrDefault(n => Squash(n).Contains("구분된면적단위"));

    // ═════════════════════════════════════════════════════════════
    //  읽기
    // ═════════════════════════════════════════════════════════════

    public static UseCatalog? FromDecree(LawText decree)
    {
        var annex = decree.FindAnnex("별표 1");
        return annex is null || annex.Content.Length == 0 ? null : Parse(annex.Content, decree.EffectiveDate);
    }

    private const string Marks = "가나다라마바사아자차카타파하거너더러머버서어저처커터퍼허";
    private static readonly Regex ClassLine = new(@"^ {1,3}(\d{1,2})\.\s+(\S.*)$", RegexOptions.Compiled);
    private static readonly Regex ItemLine = new(@"^ {2,4}([가-힣])\.\s*(.*)$", RegexOptions.Compiled);
    private static readonly Regex NoteLine = new(@"^\s*(\d{1,2})\.\s+(\S.*)$", RegexOptions.Compiled);

    public static UseCatalog Parse(string content, string effectiveDate = "")
    {
        var raw = (content ?? "").Replace("\r", "").Split('\n').Select(l => l.TrimEnd()).ToList();
        var source = raw.Select(l => l.Trim()).FirstOrDefault(l => l.Contains("[별표 1]")) is { } head
            ? Regex.Replace(head.TrimStart('■', ' '), @"\s+", " ") : "건축법 시행령 [별표 1]";

        // Head: 호 첫 줄의 글, More: 그 아래 들여쓴 머리말(제17호 공장처럼 목이 없으면 이것이 곧 그 호의 내용).
        var classes = new List<(int No, StringBuilder Head, StringBuilder More, List<(string Mark, StringBuilder Text)> Items)>();
        StringBuilder? current = null;
        string? prevLine = null;
        var notes = new List<StringBuilder>();
        var inNotes = false;

        foreach (var line in raw)
        {
            if (line.Trim().Length == 0) { prevLine = null; continue; }
            if (!inNotes && line.Trim() == "비고") { inNotes = true; current = null; prevLine = null; continue; }

            if (inNotes)
            {
                var nm = NoteLine.Match(line);
                if (nm.Success && int.Parse(nm.Groups[1].Value) == notes.Count + 1)
                {
                    notes.Add(new StringBuilder(nm.Groups[2].Value.Trim()));
                    current = notes[^1];
                }
                else if (current is not null) Append(current, prevLine, line);
                prevLine = line;
                continue;
            }

            var cm = ClassLine.Match(line);
            if (cm.Success && int.Parse(cm.Groups[1].Value) == classes.Count + 1)
            {
                classes.Add((classes.Count + 1, new StringBuilder(cm.Groups[2].Value.Trim()), new StringBuilder(), new()));
                current = classes[^1].Head;
                prevLine = line;
                continue;
            }
            if (classes.Count > 0)
            {
                var c = classes[^1];
                var im = ItemLine.Match(line);
                var expected = c.Items.Count < Marks.Length ? Marks[c.Items.Count] : '\0';
                if (im.Success && im.Groups[1].Value[0] == expected)
                {
                    c.Items.Add((im.Groups[1].Value, new StringBuilder(im.Groups[2].Value.Trim())));
                    current = c.Items[^1].Text;
                    prevLine = line;
                    continue;
                }
                // 호 첫 줄 아래 더 들여쓴 줄은 머리말이다(위험물 저장 및 처리 시설의 "「위험물안전관리법」… 다음 각 목의 …").
                if (c.Items.Count == 0 && (current == c.Head && line.StartsWith("    ") || current == c.More))
                {
                    if (c.More.Length == 0) c.More.Append(line.Trim()); else Append(c.More, prevLine, line);
                    current = c.More;
                    prevLine = line;
                    continue;
                }
            }
            if (current is not null) Append(current, prevLine, line);
            prevLine = line;
        }

        var built = classes.Select(c =>
        {
            var first = Clean(c.Head.ToString());
            var more = Clean(c.More.ToString());
            var headText = more.Length > 0 ? $"{first} {more}" : first;
            var name = ClassName(first);
            var items = c.Items.Select(i => MakeItem(c.No, name, i.Mark, Clean(i.Text.ToString()), headText)).ToList();
            // 목이 없는 호(제17호 공장)는 머리말이 곧 그 호의 내용이다.
            if (items.Count == 0 && more.Length > 0) items.Add(MakeItem(c.No, name, "", more, headText));
            if (items.Count == 0) items.Add(MakeItem(c.No, name, "", first, headText));
            return new UseClass(c.No, name, headText, items);
        }).ToList();

        var noteTexts = notes.Select(n => Clean(n.ToString())).ToList();
        var summed = new HashSet<string>();
        foreach (var n in noteTexts)
            foreach (Match m in Regex.Matches(Squash(n), @"제(\d+)호([가-힣])목에해당하는건축물의경우에는[^.]*?모두합산"))
                summed.Add($"{m.Groups[1].Value}-{m.Groups[2].Value}");

        return new UseCatalog
        {
            Source = source, EffectiveDate = effectiveDate, Classes = built, Notes = noteTexts, AlwaysSummed = summed,
        };
    }

    /// <summary>
    /// 줄을 이어 붙인다. 원문은 **글자 단위로** 줄을 끊어("지역아동센 / 터", "300제곱미 / 터") 기본은 붙인다.
    /// 앞 줄이 문장부호로 끝났거나 다음 줄이 하위 항목("1) …")이면 띄운다. 낱말 경계에서 끊긴 곳은 붙어 보일 수 있으나
    /// 면적 기준·낱말 찾기는 공백을 지우고 하므로 결과에는 영향이 없다.
    /// </summary>
    private static void Append(StringBuilder sb, string? prev, string line)
    {
        var t = line.Trim();
        var sub = Regex.IsMatch(t, @"^\d+\)") || Regex.IsMatch(t, @"^[가-힣]\.\s");
        var punct = prev is not null && Regex.IsMatch(prev.TrimEnd(), @"[,.)\]」:>]$");
        sb.Append(sub || punct || prev is null ? " " : "").Append(t);
    }

    private static string Clean(string s) => Regex.Replace(s, @"\s{2,}", " ").Trim();

    /// <summary>"10. 교육연구시설(제2종 근린생활시설에 해당하는 것은 제외한다)" → "교육연구시설".</summary>
    private static string ClassName(string head)
    {
        var cut = head.IndexOfAny(new[] { '(', '[' });
        return (cut > 0 ? head[..cut] : head).Trim();
    }

    // 공백을 모두 지운 글에서 찾는다 — 원문 줄바꿈 때문에 "바 닥면적", "300제곱미 터"처럼 낱말 중간에 공백이 낀다.
    private static readonly Regex AreaLimitRx = new(
        @"해당용도로쓰는바닥면적의합계가(?<v>[0-9,]+[천만]?)제곱미터(?<rel>미만|이상|이하|초과)", RegexOptions.Compiled);

    private static UseItem MakeItem(int classNo, string className, string mark, string text, string classHead)
    {
        UseAreaLimit? limit = null;
        var flat = Squash(text);
        var m = AreaLimitRx.Match(flat);
        if (m.Success && CriterionReader.ParseKoreanNumber(m.Groups["v"].Value) is double v)
        {
            // "통신용 시설(해당 용도로 쓰는 … 1천제곱미터 미만인 것에 한정한다)"처럼 괄호 안이면 괄호 앞 낱말에만 걸린다.
            string? appliesTo = null;
            var before = flat[..m.Index];
            if (before.EndsWith("("))
            {
                var seg = before[..^1];
                var start = Math.Max(seg.LastIndexOf(','), seg.LastIndexOf('등'));
                appliesTo = seg[(start < 0 ? 0 : start + 1)..];
            }
            var after = flat[(m.Index + m.Length)..];
            var more = Regex.IsMatch(after, @"^(인것)?이고|^[^.]{0,6}다음요건");
            var same = before.EndsWith("같은건축물에") || Regex.IsMatch(before, @"같은건축물\([^)]*\)에$");
            var phrase = $"{(same ? "같은 건축물에 " : "")}해당 용도로 쓰는 바닥면적의 합계가 {m.Groups["v"].Value}제곱미터 {m.Groups["rel"].Value}";
            limit = new UseAreaLimit(v, m.Groups["rel"].Value, phrase, appliesTo, more);
        }
        return new UseItem(classNo, className, mark, text, limit, classHead);
    }

    // ═════════════════════════════════════════════════════════════
    //  찾기
    // ═════════════════════════════════════════════════════════════

    public UseItem? Find(string? id) => id is null ? null : Items.FirstOrDefault(i => i.Id == id.Trim());

    /// <summary>"제2종근린생활시설(사무소)" → (제4호, "사무소"). 괄호 앞이 호 이름이 아니면 null.</summary>
    internal (UseClass Class, string Inner)? SplitClassForm(string? s)
    {
        var m = Regex.Match(s ?? "", @"^\s*(.+?)\s*\((.+)\)\s*$");
        if (!m.Success) return null;
        var cls = Classes.FirstOrDefault(c => Squash(c.Name) == Squash(m.Groups[1].Value));
        return cls is null ? null : (cls, m.Groups[2].Value.Trim());
    }

    /// <summary>
    /// 업종·용도 이름으로 목을 찾는다. <see cref="UseSearch.Exact"/>는 원문에 그 낱말이 그대로(앞뒤가 다른 낱말이 아니게) 나오는 목,
    /// 호 이름이 맞으면 그 호의 목 전부. <see cref="UseSearch.Partial"/>은 낱말 일부로만 나오는 목("고시원" → "고시원업") — 사람이 고른다.
    /// 제외 괄호 안("자동차학원·무도학원 … 제외한다")은 찾지 않는다.
    /// </summary>
    public UseSearch Search(string? query)
    {
        var q = Squash(query ?? "");
        if (q.Length < 2) return new UseSearch(Array.Empty<UseItem>(), Array.Empty<UseItem>());
        var byClass = Classes.Where(c => Squash(c.Name) == q).SelectMany(c => c.Items).ToList();
        if (byClass.Count > 0) return new UseSearch(byClass, Array.Empty<UseItem>());

        var exact = new List<UseItem>();
        var partial = new List<UseItem>();
        foreach (var i in Items)
        {
            var spaced = Regex.Replace(NoExclusion(i.Text), @"\s+", " ");
            var plain = Squash(spaced);
            if (HasToken(plain, q) || HasSpacedToken(spaced, q)) exact.Add(i);
            else if (plain.Contains(q, StringComparison.Ordinal)) partial.Add(i);
        }
        return new UseSearch(exact, partial);
    }

    /// <summary>
    /// 띄어 쓴 원문에서 꾸밈말 뒤에 오는 낱말 — "일용품을 판매하는 소매점으로서"의 "소매점".
    /// 앞 낱말이 꾸밈 끝(는·한·된·인·은·을·를·의·른)일 때만 인정한다("건강보험공단 사무소"의 "사무소"는 아니다).
    /// </summary>
    internal static bool HasSpacedToken(string spaced, string q)
    {
        var words = spaced.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var w = 1; w < words.Length; w++)
        {
            if (!words[w].StartsWith(q, StringComparison.Ordinal)) continue;
            var rest = words[w][q.Length..];
            var okAfter = rest.Length == 0 || !IsHangul(rest[0]) || Followers.Any(f => rest.StartsWith(f, StringComparison.Ordinal));
            var prev = words[w - 1];
            if (okAfter && prev.Length > 0 && "는한된인은을를의른".Contains(prev[^1])) return true;
        }
        return false;
    }

    private static readonly string[] Followers = { "으로서", "로서", "으로", "이나", "등", "과", "와", "및", "을", "를", "의", "에", "이" };

    internal static bool HasToken(string text, string q)
    {
        for (var i = text.IndexOf(q, StringComparison.Ordinal); i >= 0; i = text.IndexOf(q, i + 1, StringComparison.Ordinal))
        {
            var okBefore = i == 0 || !IsHangul(text[i - 1]);
            var rest = text[(i + q.Length)..];
            var okAfter = rest.Length == 0 || !IsHangul(rest[0]) || Followers.Any(f => rest.StartsWith(f, StringComparison.Ordinal));
            if (okBefore && okAfter) return true;
        }
        return false;
    }

    private static bool IsHangul(char c) => c >= '가' && c <= '힣';

    /// <summary>공백을 모두 지운다 — 원문 줄바꿈으로 낱말 중간에 낀 공백까지.</summary>
    public static string Squash(string s) => Regex.Replace(s ?? "", @"\s", "");

    /// <summary>"제외"가 든 괄호를 지운다(안쪽부터). "학원(자동차학원·무도학원 … 제외한다)" → "학원".</summary>
    internal static string NoExclusion(string s)
    {
        var text = s ?? "";
        for (var guard = 0; guard < 20; guard++)
        {
            var m = Regex.Match(text, @"\([^()]*\)");
            var found = false;
            foreach (Match g in Regex.Matches(text, @"\([^()]*\)"))
            {
                if (!g.Value.Contains("제외")) continue;
                text = text.Remove(g.Index, g.Length);
                found = true;
                break;
            }
            if (!found || !m.Success) break;
        }
        return text;
    }

    // ═════════════════════════════════════════════════════════════
    //  면적으로 정하기
    // ═════════════════════════════════════════════════════════════

    /// <summary>앞말 — 면적 문구 앞까지(제외 괄호 빼고). 같은 앞말이면 면적으로만 갈리는 한 쌍이다(휴게음식점 제3호나목·제4호아목).</summary>
    internal static string Lead(UseItem i)
    {
        var t = Squash(NoExclusion(i.Text));
        var cut = t.IndexOf("같은건축물에", StringComparison.Ordinal);
        if (cut < 0 && i.Limit is not null) cut = t.IndexOf("해당용도로쓰는바닥면적", StringComparison.Ordinal);
        var lead = cut > 0 ? t[..cut] : t;
        return Regex.Replace(lead, "(으로서|로서)$", "");
    }

    /// <summary>"…{호 이름}에 해당하지 아니하는 것" / "…에 해당하는 것은 제외" / "…{호 이름} … 따로 분류되지 아니한 것".</summary>
    internal static bool Excludes(string text, string className)
    {
        var t = Squash(text);
        var n = Regex.Escape(Squash(className));
        return Regex.IsMatch(t, $"{n}(및[^,.]{{0,20}})?에해당하지(아니|않)")
               || Regex.IsMatch(t, $"{n}에해당하는것(은|과)?제외")
               || Regex.IsMatch(t, $"{n}[^.]{{0,80}}분류되지아니한");
    }

    /// <summary>
    /// 기준을 넘으면 넘어갈 수 있는 목들과 그 관계(작을수록 직접적).
    /// 1 같은 앞말 · 2 "제N호X목" 참조(제외 괄호 밖) · 3 같은 업종 낱말 + 한쪽이 다른 쪽 호를 제외 · 4 목 없는 호가 이 호를 "따로 분류되지 아니한"으로 뺌.
    /// 같은 호 안에서는 바뀌지 않는다.
    /// </summary>
    public IReadOnlyList<(UseItem Item, int Rank)> Family(UseItem x, string? keyword = null)
    {
        var res = new List<(UseItem, int)>();
        var xLead = Lead(x);
        var xRef = x.Mark.Length > 0 ? $"제{x.ClassNo}호{x.Mark}목" : null;
        var xFull = x.ClassHead + " " + x.Text;
        var tokens = keyword is { Length: > 0 } k ? new[] { Squash(k) } : LeadTokens(x);
        foreach (var y in Items.Where(y => y.ClassNo != x.ClassNo))
        {
            var yPlain = Squash(NoExclusion(y.Text));
            var yFull = y.ClassHead + " " + y.Text;
            if (xLead.Length >= 4 && Lead(y) == xLead) res.Add((y, 1));
            else if (xRef is not null && yPlain.Contains(xRef, StringComparison.Ordinal)) res.Add((y, 2));
            else if (tokens.Any(t => HasToken(yPlain, t)) && (Excludes(yFull, x.ClassName) || Excludes(xFull, y.ClassName))) res.Add((y, 3));
        }
        if (res.Count == 0)
            foreach (var c in Classes.Where(c => c.No != x.ClassNo && c.Items.Count == 1 && c.Items[0].Mark.Length == 0))
                if (Excludes(c.Items[0].Text, x.ClassName)) res.Add((c.Items[0], 4));
        return res;
    }

    /// <summary>앞말의 첫 낱말들("금융업소, 사무소, …" → 금융업소·사무소…). 검색어 없이 목록에서 골랐을 때 쓴다.</summary>
    private static string[] LeadTokens(UseItem x) =>
        Regex.Split(Regex.Replace(NoExclusion(x.Text), @"\s+", ""), @"[,·]|등")
            .Select(s => s.Trim()).Where(s => s.Length >= 2 && s.Length <= 12 && s.All(IsHangul)).Take(6).ToArray();

    private static double Upper(UseAreaLimit? l) => l is { Relation: "미만" or "이하" } ? l.Value : double.MaxValue;

    /// <summary>
    /// 고른 목(<paramref name="chosen"/>)과 면적으로 용도를 정한다.
    /// <paramref name="area"/>는 이번에 쓰는 면적(나눠 쓰는 칸이면 그 칸 — 비고 제2호). <paramref name="elsewhere"/>는 대장의 다른 칸 중 같은 업종.
    /// </summary>
    public UseDecision Decide(UseItem chosen, double? area, string? keyword = null, IReadOnlyList<UseFloor>? elsewhere = null)
    {
        var notes = new List<string>();
        var others = (elsewhere ?? Array.Empty<UseFloor>()).ToList();
        var a = area;
        if (a is double ua && AlwaysSummed.Contains(chosen.Id) && others.Count > 0)
        {
            a = ua + others.Sum(o => o.Area);
            notes.Add($"비고 제2호가목 — {chosen.Label}은 나눠 써도 모두 합산: {ua:#,##0.##}㎡ + 다른 칸 {string.Join(" + ", others.Select(o => $"{o.Area:#,##0.##}㎡({o.Where})"))} = {a:#,##0.##}㎡");
        }

        var (result, switchedBy) = Pick(chosen, a, keyword);
        if (result is null)
            return new UseDecision(null, chosen, false, a, UseDecision.Pending,
                $"{a:#,##0.##}㎡ — {chosen.Label}의 기준(\"{chosen.Limit?.Phrase}\")을 넘는데, 원문에서 바뀌는 목을 하나로 정하지 못했습니다. 건축사 확인 필요",
                notes, Family(chosen, keyword).Select(f => f.Item).ToList());

        var switched = result.Id != chosen.Id;
        var message = Explain(chosen, result, a, switchedBy);

        // 같은 사람이 쓰거나(비고 제2호나목) 연계해 쓰면(다목) 합산한다 — 대장으로는 알 수 없어 결과가 바뀌는 경우만 알린다.
        if (a is double baseArea && others.Count > 0 && !AlwaysSummed.Contains(chosen.Id))
        {
            var sum = baseArea + others.Sum(o => o.Area);
            var (alt, _) = Pick(chosen, sum, keyword);
            if (alt is not null && alt.Id != result.Id)
                notes.Add($"이 건물의 다른 칸에 같은 업종이 있습니다({string.Join(", ", others.Select(o => $"{o.Where} {o.Area:#,##0.##}㎡"))}). " +
                          $"같은 사람이 쓰거나 연계해 쓰면(비고 제2호나목·다목) 합산 {sum:#,##0.##}㎡ → {alt.Label}");
        }
        var status = notes.Any(n => n.Contains("합산 ") && n.Contains("→")) ? UseDecision.Conditional
                   : switched ? UseDecision.Changed : UseDecision.Decided;
        if (result.Limit is { MoreConditions: true }) notes.Add($"{result.Label}은 면적 말고도 요건이 있습니다 — 원문 확인: {result.Text}");
        if (result.Limit is { AppliesTo: { } part }) notes.Add($"면적 기준은 \"{part}\"에만 걸립니다(원문 괄호).");
        return new UseDecision(result, chosen, switched, a, status, message, notes, Array.Empty<UseItem>());
    }

    /// <summary>면적으로 고른 결과와, 바뀌었다면 그 까닭(관계).</summary>
    private (UseItem? Item, string? Why) Pick(UseItem chosen, double? area, string? keyword)
    {
        if (area is not double a) return (chosen, null);
        var fam = Family(chosen, keyword);
        var chosenText = chosen.ClassHead + " " + chosen.Text;

        if (chosen.Limit is null || Met(chosen, a, keyword))
        {
            // 고른 목이 다른 호를 제외하는데 그 호의 목이 이 면적에 맞으면 그쪽이다
            // (업무시설 나목은 근린생활시설에 해당하는 것을 뺀다 → 100㎡ 사무소는 제2종 하목).
            var tighter = fam.Where(f => f.Item.Limit is not null && Met(f.Item, a, keyword) && Excludes(chosenText, f.Item.ClassName))
                .OrderBy(f => Upper(f.Item.Limit)).ThenBy(f => f.Rank).FirstOrDefault();
            return tighter.Item is null ? (chosen, null) : (tighter.Item, "제외");
        }

        var met = fam.Where(f => f.Item.Limit is not null && Met(f.Item, a, keyword))
            .OrderBy(f => Upper(f.Item.Limit)).ThenBy(f => f.Rank).FirstOrDefault();
        if (met.Item is not null) return (met.Item, "기준");

        var open = fam.Where(f => f.Item.Limit is null).ToList();
        if (open.Count == 0) return (null, null);
        var best = open.Min(f => f.Rank);
        var top = open.Where(f => f.Rank == best).ToList();
        return top.Count == 1 ? (top[0].Item, "기준") : (null, null);
    }

    private static bool Met(UseItem i, double area, string? keyword)
    {
        if (i.Limit is not { } l) return true;
        // 괄호 안 기준이 다른 낱말에만 걸리면(변전소 ≠ 통신용 시설) 이 업종에는 기준이 없다.
        if (l.AppliesTo is { } part && keyword is { Length: > 0 } k && !Squash(part).Contains(Squash(k))) return true;
        return l.IsMet(area);
    }

    private static string Explain(UseItem chosen, UseItem result, double? area, string? why)
    {
        if (area is not double a)
            return chosen.Limit is null ? $"{result.Label}" : $"{result.Label} — 면적을 넣으면 기준({chosen.Limit.Phrase})을 확인합니다";
        if (result.Id == chosen.Id)
            return chosen.Limit is null ? $"{result.Label} (면적 기준 없음)"
                : $"{result.Label} — {a:#,##0.##}㎡, 기준 \"{chosen.Limit.Phrase}\" 충족";
        return why == "제외"
            ? $"{chosen.Label}에서 {result.ClassName}에 해당하는 것은 빠집니다. {a:#,##0.##}㎡ — {result.Label}의 기준(\"{result.Limit?.Phrase}\") 충족 → {result.Label}"
            : $"{a:#,##0.##}㎡ — {chosen.Label}의 기준(\"{chosen.Limit?.Phrase}\")을 넘습니다 → {result.Label}";
    }

    /// <summary>목 하나의 면적 기준 요약 — "제3호 제1종 근린생활시설 나목(300㎡ 미만)".</summary>
    private static string Brief(UseItem i) =>
        i.Limit is { } l ? $"{i.Label}({l.Value:#,##0.##}㎡ {l.Relation})" : $"{i.Label}(면적 기준 없음)";

    /// <summary>
    /// 이름만 받았을 때 — 찾은 목이 하나면 그것으로, 여럿이면 각각 정해 본 결과가 **하나로 모이면** 그것으로 정한다
    /// (휴게음식점 350㎡: 제3호나목에서 출발해도 제4호아목에서 출발해도 제4호아목). 모이지 않으면 고르게 한다.
    /// </summary>
    public UseDecision Resolve(string? keyword, double? area, IReadOnlyList<UseFloor>? elsewhere = null)
    {
        // "제2종근린생활시설(사무소)"처럼 호 이름에 업종을 붙여 쓴 표기(건축물대장·건축사 입력) — 그 호 안에서 괄호 속 업종을 찾는다.
        if (SplitClassForm(keyword) is { } form)
        {
            var inClass = Search(form.Inner).Exact.Where(i => i.ClassNo == form.Class.No).ToList();
            if (inClass.Count == 1) return Decide(inClass[0], area, form.Inner, elsewhere);
            keyword = form.Inner;
        }
        var found = Search(keyword);
        if (found.Exact.Count == 0)
            return new UseDecision(null, null, false, area, found.Partial.Count > 0 ? UseDecision.Choose : UseDecision.NotFound,
                found.Partial.Count > 0
                    ? $"원문에 낱말 \"{keyword}\" 그대로 나오는 목은 없습니다. 이 낱말이 들어간 목에서 고르세요"
                    : $"건축법 시행령 [별표 1]에 낱말 \"{keyword}\"는 없습니다. 호·목 목록에서 고르세요",
                Array.Empty<string>(), found.Partial);
        if (found.Exact.Count == 1) return Decide(found.Exact[0], area, keyword, elsewhere);

        var decisions = found.Exact.Select(i => Decide(i, area, keyword, elsewhere)).ToList();
        var ends = decisions.Where(d => d.Result is not null).Select(d => d.Result!.Id).Distinct().ToList();
        if (ends.Count == 1 && decisions.All(d => d.Result is not null) && area is double a)
        {
            // 어느 목에서 출발해도 같은 목에 닿는다 — 원문의 목들과 면적으로 정해진 것이다.
            var pick = decisions.FirstOrDefault(d => d.Chosen?.Id == ends[0]) ?? decisions[0];
            var message = $"\"{keyword}\" — 원문의 {found.Exact.Count}개 목: {string.Join(" · ", found.Exact.Select(Brief))}. " +
                          $"{a:#,##0.##}㎡ → {pick.Result!.Label}";
            return pick with { Chosen = pick.Result, Switched = false, Message = message,
                Status = pick.Status == UseDecision.Changed ? UseDecision.Decided : pick.Status };
        }
        return new UseDecision(null, null, false, area, UseDecision.Choose,
            area is null ? $"\"{keyword}\" — 원문의 {found.Exact.Count}개 목에 나옵니다. 면적을 넣거나 원문을 보고 고르세요"
                         : $"\"{keyword}\" — 원문의 {found.Exact.Count}개 목에 나오고 면적으로도 하나로 모이지 않습니다. 원문을 보고 고르세요",
            Array.Empty<string>(), found.Exact);
    }
}

public sealed record UseClass(int No, string Name, string Head, IReadOnlyList<UseItem> Items);

/// <summary>별표 1의 목 하나. 목이 없는 호(제17호 공장)는 Mark가 빈 문자열이다.</summary>
public sealed record UseItem(int ClassNo, string ClassName, string Mark, string Text, UseAreaLimit? Limit, string ClassHead)
{
    public string Id => Mark.Length > 0 ? $"{ClassNo}-{Mark}" : $"{ClassNo}";
    /// <summary>"제4호 제2종 근린생활시설 아목".</summary>
    public string Label => $"제{ClassNo}호 {ClassName}" + (Mark.Length > 0 ? $" {Mark}목" : "");
    /// <summary>근거 표기 — "건축법 시행령 [별표 1] 제4호아목".</summary>
    public string Basis => $"건축법 시행령 [별표 1] 제{ClassNo}호" + (Mark.Length > 0 ? $"{Mark}목" : "");
    /// <summary>용도지역 판정에 넘기는 표기 — "제2종 근린생활시설(휴게음식점)".</summary>
    public string ZoneUse(string? keyword)
    {
        var k = (keyword ?? "").Trim();
        // "제2종근린생활시설(사무소)"로 받았으면 괄호 속 업종만 쓴다.
        var paren = System.Text.RegularExpressions.Regex.Match(k, @"\((.+)\)\s*$");
        if (paren.Success) k = paren.Groups[1].Value.Trim();
        return k.Length > 0 && !UseCatalog.Squash(k).Equals(UseCatalog.Squash(ClassName)) ? $"{ClassName}({k})" : ClassName;
    }
}

/// <summary>"같은 건축물에 해당 용도로 쓰는 바닥면적의 합계가 300제곱미터 미만인 것"에서 읽은 기준.</summary>
public sealed record UseAreaLimit(double Value, string Relation, string Phrase, string? AppliesTo, bool MoreConditions)
{
    public bool IsMet(double area) => Relation switch
    {
        "미만" => area < Value,
        "이하" => area <= Value,
        "이상" => area >= Value,
        "초과" => area > Value,
        _ => false,
    };
}

public sealed record UseSearch(IReadOnlyList<UseItem> Exact, IReadOnlyList<UseItem> Partial);

/// <summary>대장의 칸 하나(같은 업종 합산을 알리는 데 쓴다).</summary>
public sealed record UseFloor(string Where, string Use, double Area);

/// <summary>
/// 용도 분류 결과. Status: 분류 / 전환(면적 기준으로 바뀜) / 조건부(합산하면 바뀜) / 확인 필요(바뀌는 목을 못 정함) /
/// 선택(후보 중 고르기) / 없음(원문에 낱말 없음).
/// </summary>
public sealed record UseDecision(UseItem? Result, UseItem? Chosen, bool Switched, double? AreaUsed, string Status,
    string Message, IReadOnlyList<string> Notes, IReadOnlyList<UseItem> Candidates)
{
    public const string Decided = "분류";
    public const string Changed = "전환";
    public const string Conditional = "조건부";
    public const string Pending = "확인 필요";
    public const string Choose = "선택";
    public const string NotFound = "없음";
}

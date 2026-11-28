using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LawReview.Core.Review;

/// <summary>원문에서 찾은 기준 문구 하나.</summary>
/// <param name="Excerpt">원문 발췌 — 맞은 부분 그대로(표 선·줄바꿈만 정리). 검토서 "법적 기준" 칸에 이대로 나간다</param>
/// <param name="Number">(?&lt;n&gt;…) 그룹에서 읽은 숫자. 그룹이 없거나 못 읽으면 null</param>
/// <param name="Exclusive">"초과"·"미만"처럼 경계값을 포함하지 않는 기준이면 true ("이상"·"이하"는 false)</param>
public sealed record CriterionMatch(string Excerpt, double? Number, bool Exclusive)
{
    /// <summary>
    /// 요약표 "법적 기준" 칸에 싣는 핵심 구절 — 패턴의 (?&lt;s&gt;…) 그룹이 잡은 원문 부분(여럿이면 " · "로 잇는다).
    /// 그룹이 없으면 발췌 전체. 원문의 일부를 그대로 옮길 뿐 글자를 바꾸지 않는다(11-23 사용자: 요약표는 짧게).
    /// </summary>
    public string Short { get; init; } = Excerpt;
}

/// <summary>원문에서 찾은 문구 하나와 그 안의 이름 있는 그룹 값들(<see cref="CriterionReader.FindGroups"/>).</summary>
/// <param name="Excerpt">원문 발췌(표 선·줄바꿈만 정리)</param>
/// <param name="Start">원문에서 발췌가 시작하는 위치 — 그 앞의 항(①)·호(1.) 번호를 찾는 데 쓴다</param>
/// <param name="Groups">이름 있는 그룹 → 읽은 글자 그대로</param>
public sealed record CriterionGroups(string Excerpt, int Start, IReadOnlyDictionary<string, string> Groups);

/// <summary>
/// **현행 원문에서 기준값을 읽는다** — 숫자 기준을 코드·체크리스트에 박지 않기 위한 도구(대원칙 3).
///
/// 체크리스트에는 "어느 조문의 어떤 문구"만 적는다(예: <c>연면적이(?&lt;n&gt;…)제곱미터이상</c>).
/// 검토할 때마다 법제처 현행 원문에서 그 문구를 찾아 숫자를 읽고, 문구를 그대로 "법적 기준"으로 싣는다.
/// 법이 바뀌어 숫자가 달라지면 읽히는 숫자가 따라 바뀌고, 문구 자체가 사라지면 찾지 못했다고 알린다
/// (그때는 판정하지 않는다 — 대원칙 4).
///
/// 맞추는 방법: 원문과 패턴 모두에서 **공백·줄바꿈·표 선(┌│─ 등)을 지우고** 비교한다.
/// 별표는 표 칸 안에서 낱말이 줄을 넘어가므로("5백제곱미 │ … │터 이상") 이렇게 해야 맞는다.
/// </summary>
public static class CriterionReader
{
    /// <summary>원문에서 패턴을 찾는다. 없으면 null.</summary>
    public static CriterionMatch? Find(string text, string pattern)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(pattern)) return null;

        var (squeezed, map) = Squeeze(text);
        Regex rx;
        try { rx = new Regex(RemoveSkippable(pattern), RegexOptions.CultureInvariant); }
        catch (ArgumentException) { return null; }   // 체크리스트 패턴 오류 — 찾지 못한 것으로 본다

        var m = rx.Match(squeezed);
        if (!m.Success) return null;

        var start = map[m.Index];
        var end = map[m.Index + m.Length - 1] + 1;
        var excerpt = CleanExcerpt(text[start..end]);

        double? number = null;
        var g = m.Groups["n"];
        if (g.Success) number = ParseKoreanNumber(g.Value);

        var tail = squeezed[(m.Index + m.Length)..Math.Min(squeezed.Length, m.Index + m.Length + 4)];
        var exclusive = m.Value.Contains("초과") || m.Value.Contains("미만") || tail.StartsWith("초과") || tail.StartsWith("미만");

        // 핵심 구절: (?<s>…)가 잡은 원문 부분. 같은 이름 그룹을 여러 번 써도 되고(.NET), 잡힌 차례대로 잇는다.
        var parts = m.Groups["s"].Captures.Where(c => c.Length > 0)
            .Select(c => CleanExcerpt(text[map[c.Index]..(map[c.Index + c.Length - 1] + 1)]))
            .Where(s => s.Length > 0).ToList();
        return new CriterionMatch(excerpt, number, exclusive) { Short = parts.Count > 0 ? string.Join(" · ", parts) : excerpt };
    }

    /// <summary>
    /// 원문에서 패턴을 찾아 발췌·원문 위치·**이름 있는 그룹 값 전부**를 돌려준다. 없으면 null.
    /// 숫자가 둘 이상인 문구("2퍼센트부터 4퍼센트까지", "100분의 5")를 읽을 때 쓴다.
    /// <see cref="CriterionGroups.Start"/>는 원문(지우기 전) 기준 위치라 항·호 번호를 거슬러 찾을 수 있다.
    /// </summary>
    public static CriterionGroups? FindGroups(string text, string pattern)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(pattern)) return null;
        var (squeezed, map) = Squeeze(text);
        Regex rx;
        try { rx = new Regex(RemoveSkippable(pattern), RegexOptions.CultureInvariant); }
        catch (ArgumentException) { return null; }
        var m = rx.Match(squeezed);
        if (!m.Success || m.Length == 0) return null;

        var start = map[m.Index];
        var end = map[m.Index + m.Length - 1] + 1;
        var groups = new Dictionary<string, string>();
        foreach (var name in rx.GetGroupNames())
            if (!int.TryParse(name, out _) && m.Groups[name].Success) groups[name] = m.Groups[name].Value;
        return new CriterionGroups(CleanExcerpt(text[start..end]), start, groups);
    }

    /// <summary>
    /// 비율 그룹을 읽는다: <c>den</c>·<c>num</c>("100분의 3" → 0.03) 또는 <c>pct</c>("3퍼센트" → 0.03).
    /// 패턴은 <see cref="RatioPattern"/>을 끼워 쓴다.
    /// </summary>
    public static double? ReadRatio(IReadOnlyDictionary<string, string> g)
    {
        if (g.TryGetValue("pct", out var pct) && ParseKoreanNumber(pct) is double p) return p / 100.0;
        if (g.TryGetValue("den", out var den) && g.TryGetValue("num", out var num)
            && ParseKoreanNumber(den) is double d && d > 0 && ParseKoreanNumber(num) is double n) return n / d;
        return null;
    }

    /// <summary>법령의 비율 표기 두 가지("100분의 5" / "5퍼센트")에 맞는 패턴 조각. <see cref="ReadRatio"/>로 읽는다.</summary>
    public const string RatioPattern = @"(?:(?<den>[0-9]+)분의(?<num>[0-9.]+)|(?<pct>[0-9.]+)(?:퍼센트|%|％))";

    /// <summary>
    /// 원문에 문구가 들어 있는가 — 공백·줄바꿈·표 선, 따옴표 모양(“” "), 가운뎃점 모양(·ㆍ)의 차이는 무시한다.
    /// AI가 옮겨 쓴 근거 문구를 원문과 대조할 때 쓴다. 낱말이 하나라도 다르면 없는 것으로 본다.
    /// </summary>
    public static bool ContainsLoosely(string text, string phrase)
    {
        static string Norm(string s) => new string(Squeeze(s).Squeezed
            .Where(c => c is not ('"' or '“' or '”' or '\'' or '‘' or '’'))
            .Select(c => c is '·' or '・' or '•' ? 'ㆍ' : c).ToArray());
        var p = Norm(phrase);
        return p.Length > 0 && Norm(text).Contains(p, StringComparison.Ordinal);
    }

    /// <summary>
    /// "1천" → 1000, "5백" → 500, "3만" → 30000, "1,000" → 1000, "2천5백" → 2500, "31" → 31, "1.5" → 1.5.
    /// 법령은 숫자와 한글 단위를 섞어 쓴다(같은 법 안에서도 "1천제곱미터"와 "1,000제곱미터"가 섞인다).
    /// </summary>
    public static double? ParseKoreanNumber(string s)
    {
        s = (s ?? "").Replace(",", "").Replace(" ", "");
        if (s.Length == 0) return null;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var plain)) return plain;

        double total = 0, current = 0;
        var digits = new StringBuilder();
        foreach (var ch in s)
        {
            if (char.IsDigit(ch) || ch == '.') { digits.Append(ch); continue; }
            var unit = ch switch { '십' => 10, '백' => 100, '천' => 1000, '만' => 10000, _ => 0 };
            if (unit == 0) return null;
            var n = digits.Length > 0 ? double.Parse(digits.ToString(), CultureInfo.InvariantCulture) : 1;
            digits.Clear();
            if (unit == 10000) { total = (total + current + n) * 10000; current = 0; }
            else current += n * unit;
        }
        if (digits.Length > 0) current += double.Parse(digits.ToString(), CultureInfo.InvariantCulture);
        return total + current;
    }

    /// <summary>공백·표 선을 지운 문자열과, 지운 문자열의 각 글자가 원문 어디였는지.</summary>
    internal static (string Squeezed, int[] Map) Squeeze(string text)
    {
        var sb = new StringBuilder(text.Length);
        var map = new List<int>(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (IsSkippable(text[i])) continue;
            sb.Append(text[i]);
            map.Add(i);
        }
        return (sb.ToString(), map.ToArray());
    }

    private static bool IsSkippable(char c) =>
        char.IsWhiteSpace(c) || (c >= '─' && c <= '╿');   // 공백·줄바꿈 + 상자 그리기 문자(표 선)

    /// <summary>패턴에서도 공백을 지운다(체크리스트에 읽기 좋게 띄어 써도 된다). 정규식 이스케이프(\s 등)는 그대로.</summary>
    private static string RemoveSkippable(string pattern)
    {
        var sb = new StringBuilder(pattern.Length);
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '\\' && i + 1 < pattern.Length) { sb.Append(pattern, i, 2); i++; continue; }
            if (!IsSkippable(pattern[i])) sb.Append(pattern[i]);
        }
        return sb.ToString();
    }

    /// <summary>
    /// 발췌 정리: 표 선을 지우고 공백을 하나로 모은다. 줄이 바뀐 자리에서 한글이 이어지면 붙인다
    /// (별표 표 칸은 낱말 중간에서 줄을 넘긴다 — "5백제곱미" + "터 이상").
    /// </summary>
    internal static string CleanExcerpt(string raw)
    {
        // 원문에 섞인 그림 태그(<img …>)는 지운다. 표 선은 칸 사이 경계이므로 공백으로 바꾼다("길이│경형" → "길이 경형").
        // 줄을 이을 때: 표의 같은 행 안(행 구분선 ├──┼ 없이 이어진 줄)에서 한글끼리 만나면 칸 안에서 낱말이 넘어간 것이라 붙이고,
        // 행이 바뀌었거나 표가 아닌 조문의 줄(항·호)이면 띄운다.
        var sb = new StringBuilder();
        var rowBreak = true;          // 바로 앞에 행 구분선이 있었는가
        var prevWasTable = false;
        foreach (var rawLine in Regex.Replace(raw, @"</?img[^>]*>", " ", RegexOptions.IgnoreCase).Replace("\r", "").Split('\n'))
        {
            var isTable = rawLine.Any(c => c >= '─' && c <= '╿');
            var line = Regex.Replace(new string(rawLine.Select(c => c >= '─' && c <= '╿' ? ' ' : c).ToArray()), @"\s+", " ").Trim();
            if (line.Length == 0) { if (isTable) rowBreak = true; continue; }
            if (sb.Length > 0)
            {
                var sameCell = isTable && prevWasTable && !rowBreak && IsHangul(sb[^1]) && IsHangul(line[0]);
                if (!sameCell) sb.Append(' ');
            }
            sb.Append(line);
            rowBreak = false;
            prevWasTable = isTable;
        }
        return sb.ToString().Trim();
    }

    private static bool IsHangul(char c) => c >= '가' && c <= '힣';
}

/// <summary>
/// 현행 원문에서 읽은 거르기 기준값(<see cref="ItemScreen"/>). 값이 null이면 그 요건은 없거나 읽지 못한 것이다.
/// <see cref="Problem"/>이 있으면 거르기에 쓸 원문 문구를 찾지 못한 것이므로 그 항목은 판정하지 않는다.
/// </summary>
public sealed record ScreenValues(
    double? MinArea = null, bool AreaExclusive = false,
    double? MinFloors = null,
    double? MinHeight = null, bool HeightExclusive = false,
    string? Problem = null)
{
    /// <summary>원문에서 찾은 대상 요건 구절(요약표 "법적 기준"의 앞부분). 해당없음이면 이것만 싣는다.</summary>
    public string? Conditions { get; init; }

    /// <summary>
    /// 대상 행위 — 거르기 원문 구절(면적 기준·조건 문구)에 적힌 행위 낱말(“신축ㆍ증축 또는 개축”, “신축 또는 재축”). 원문 차례 그대로.
    /// 업무 유형 9종(6단계)에서 이 사업의 행위가 원문 대상 행위인지 가른다. 구절에 행위 낱말이 없으면 비어 있다.
    /// </summary>
    public IReadOnlyList<string> Actions { get; init; } = Array.Empty<string>();

    /// <summary>행위 낱말이 든 원문 구절(사유에 그대로 인용).</summary>
    public string? ActionPhrase { get; init; }
}

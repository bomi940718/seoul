using System.Text;
using System.Text.RegularExpressions;

namespace LawReview.Core.LawApi;

/// <summary>
/// **별표 원문의 상자 표(┏━┯━┓ / ┌─┬─┐)를 칸 단위로 읽는다.**
///
/// 법령 별표는 표가 글자로 그려져 온다. 표가 크면(편의증진법 시행령 별표 2의 대상시설 × 편의시설 행렬,
/// 도시교통정비 촉진법 시행령 별표 1의 용도별 규모표) 항목 단위 발췌(<see cref="AnnexText.ExcerptForUse"/>)로는
/// 표 전체가 한 덩어리라 통째로 빠지거나 엉뚱한 앞부분만 실린다(2026-11-22 둔곡 검토: 공장 행 대신 공원 항목).
/// 여기서는 표를 칸으로 나눠 **용도가 든 행만** "머리글: 값"으로 옮긴다 — 원문 칸을 그대로 옮길 뿐 판단을 더하지 않는다.
///
/// 칸 나누기: 글자 폭을 화면 표시 폭으로 센다(한글·표 선·가운뎃점 2칸, 그 밖의 반각 1칸). 칸 경계는 구분선 줄
/// (┠──┼──┨)에서 잡고, 글자 줄의 세로선은 가장 가까운 경계(±3칸)에 맞춘다 — 원문 자체가 1~2칸 어긋난 줄이 있다.
/// 머리글이 여러 칸에 걸치면(예: "매개시설" 아래 세 칸) 그 칸들의 앞머리로 붙는다. 세로쓰기 머리글은 줄별 글자를 이어 붙인다.
/// 본문에서 위아래 칸이 구분선으로 나뉘지 않은 칸(예: "제1종 근린생활시설" 묶음)은 다음 행에도 이어진다.
/// </summary>
public static class AnnexTable
{
    public sealed record Table(string Caption, IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string>> Rows);

    private const int Tolerance = 3;

    private static bool IsBox(char c) => c >= '─' && c <= '╿';
    private static bool IsHorizontal(char c) => c is '─' or '━' or '═' or '┄' or '┅' or '┈' or '┉' or '╌' or '╍';
    private static bool IsVertical(char c) => IsBox(c) && !IsHorizontal(c);
    private static int Width(char c) => IsBox(c) || c == '·' || c >= 'ᄀ' ? 2 : 1;

    private static bool IsSeparatorLine(string line) =>
        line.Any(IsHorizontal) && line.All(c => c == ' ' || IsBox(c));

    /// <summary>원문에서 표를 모두 읽는다.</summary>
    public static IReadOnlyList<Table> Parse(string content)
    {
        var lines = (content ?? "").Replace("\r", "").Split('\n');
        var tables = new List<Table>();
        for (var i = 0; i < lines.Length; i++)
        {
            var t = lines[i].TrimStart();
            if (t.Length == 0 || !"┏┌┍┎".Contains(t[0])) continue;
            var end = i + 1;
            while (end < lines.Length && !(lines[end].TrimStart() is { Length: > 0 } e && "┗└┕┖".Contains(e[0]))) end++;
            if (end >= lines.Length) break;
            var caption = "";
            for (var k = i - 1; k >= 0 && k >= i - 4; k--)
                if (lines[k].Trim() is { Length: > 0 } c && !c.Any(IsBox)) { caption = c; break; }
            if (ParseTable(lines[i..(end + 1)], caption) is { } table) tables.Add(table);
            i = end;
        }
        return tables;
    }

    /// <summary>
    /// 용도가 든 행을 "머리글: 값"으로 풀어 쓴다. 행 이름 칸(머리글에 "대상시설"·"용도"·"구분")에 용도가 든 행을 먼저 찾고,
    /// 어느 표에도 없을 때만 아무 칸에나 용도가 든 행을 쓴다. 없으면 빈 문자열.
    /// </summary>
    public static string DescribeRowsForUse(string content, string? use, int maxChars = 4000)
    {
        var u = Squeeze(use ?? "");
        if (u.Length < 2) return "";
        var paren = Regex.Match(u, @"^(?<base>[^(]+)\((?<sub>[^)]+)\)");
        var baseUse = paren.Success ? paren.Groups["base"].Value : u;
        var subUse = paren.Success ? paren.Groups["sub"].Value : "";

        var tables = Parse(content);
        var labelHits = new List<(Table T, IReadOnlyList<string> R, int[] Label)>();
        var anyHits = new List<(Table T, IReadOnlyList<string> R, int[] Label)>();
        foreach (var t in tables)
        {
            var labelCols = Enumerable.Range(0, t.Headers.Count)
                .Where(c => Regex.IsMatch(Squeeze(t.Headers[c]), "대상시설|용도|구분")).ToArray();
            if (labelCols.Length == 0) labelCols = new[] { 0 };
            foreach (var r in t.Rows)
            {
                var label = Squeeze(string.Concat(labelCols.Select(c => r[c])));
                if (label.Contains(baseUse) && (subUse.Length == 0 || label.Contains(subUse) || !RowsHave(t, labelCols, subUse)))
                    labelHits.Add((t, r, labelCols));
                else if (Squeeze(string.Concat(r)).Contains(u))
                    anyHits.Add((t, r, labelCols));
            }
        }
        var hits = labelHits.Count > 0 ? labelHits : anyHits.Take(5).ToList();
        if (hits.Count == 0) return "";

        var sb = new StringBuilder();
        foreach (var group in hits.GroupBy(h => h.T))
        {
            var t = group.Key;
            var head = $"▶ 표{(t.Caption.Length > 0 ? $" 「{t.Caption}」" : "")} — 행 칸을 머리글과 짝지어 옮김(빈칸은 원문에 표시 없음)";
            if (sb.Length + head.Length > maxChars) break;
            sb.AppendLine(head);
            foreach (var (_, r, labelCols) in group)
            {
                var label = string.Join(" ", labelCols.Select(c => r[c]).Where(s => s.Length > 0));
                var parts = new List<string> { $"  [{label}]" };
                for (var c = 0; c < t.Headers.Count; c++)
                {
                    if (labelCols.Contains(c)) continue;
                    var name = t.Headers[c].Length > 0 ? t.Headers[c] : $"{c + 1}번째 칸";
                    parts.Add($"   · {name}: {(r[c].Length > 0 ? r[c] : "빈칸")}");
                }
                var block = string.Join("\n", parts);
                if (sb.Length + block.Length > maxChars) { sb.AppendLine("  …(이하 생략 — 원문 링크 참조)"); break; }
                sb.AppendLine(block);
            }
        }
        return sb.ToString().TrimEnd();
    }

    private static bool RowsHave(Table t, int[] labelCols, string sub) =>
        t.Rows.Any(r => Squeeze(string.Concat(labelCols.Select(c => r[c]))).Contains(sub));

    // ── 표 하나 ───────────────────────────────────────────────────

    private sealed record Cell(int Left, int Right, string Text);

    private static Table? ParseTable(string[] lines, string caption)
    {
        // 칸 경계: 구분선 줄(위·아래 테두리 포함)의 세로 이음 글자 위치.
        var raw = new SortedSet<int>();
        foreach (var line in lines.Where(IsSeparatorLine))
            foreach (var (ch, pos) in Positions(line))
                if (IsVertical(ch)) raw.Add(pos);
        var bounds = Merge(raw);
        if (bounds.Count < 2) return null;
        var cols = bounds.Count - 1;

        // 머리글 끝: 모든 칸을 가로지르는 첫 구분선(위 테두리 다음).
        var headerEnd = -1;
        for (var i = 1; i < lines.Length - 1; i++)
            if (IsSeparatorLine(lines[i]) && Crossed(lines[i], bounds).All(x => x)) { headerEnd = i; break; }
        if (headerEnd < 0) return null;

        var names = Enumerable.Range(0, cols).Select(_ => new StringBuilder()).ToArray();
        var groups = Enumerable.Range(0, cols).Select(_ => new StringBuilder()).ToArray();
        for (var i = 1; i < headerEnd; i++)
        {
            if (IsSeparatorLine(lines[i])) continue;
            foreach (var cell in Cells(lines[i]))
            {
                var (l, r) = (Snap(bounds, cell.Left), Snap(bounds, cell.Right));
                if (l < 0 || r <= l || cell.Text.Length == 0) continue;
                if (r - l == 1) Append(names[l], cell.Text);
                else for (var c = l; c < r; c++) groups[c].Append(groups[c].Length > 0 ? " " : "").Append(cell.Text);
            }
        }
        var headers = Enumerable.Range(0, cols)
            .Select(c => Regex.Replace($"{groups[c]} {names[c]}", @"\s+", " ").Trim()).ToList();

        var rows = new List<List<string>>();
        var current = Enumerable.Range(0, cols).Select(_ => new StringBuilder()).ToArray();
        // 세로로 이어진 칸(구분선에 막히지 않은 칸 — 예: "문화 및 집회시설" 묶음)이 시작된 행. 칸이 끝나면 그 칸의 글자를 묶음 전체 행에 다시 쓴다
        // — 묶음 이름 글자가 여러 행에 걸쳐 나뉘어 있어도 모든 행이 온전한 이름을 갖게(11-25: 앞 행이 "문화및"만 갖던 것).
        var spanStart = new int[cols];
        string Clean(StringBuilder s) => Regex.Replace(s.ToString(), @"\s+", " ").Trim();
        void CloseSpan(int c)
        {
            var text = Clean(current[c]);
            for (var k = spanStart[c]; k < rows.Count; k++) rows[k][c] = text;
            spanStart[c] = rows.Count;
            current[c].Clear();
        }
        var hasText = false;
        for (var i = headerEnd + 1; i < lines.Length; i++)
        {
            var partial = IsPartialSeparator(lines[i]);
            if (IsSeparatorLine(lines[i]) || partial || i == lines.Length - 1)
            {
                // 일부 칸만 가로선인 줄 — 가로선이 없는 칸(이어지는 묶음 칸)에 글자가 걸쳐 있다(원문 "┃집회  ├────┼…").
                // 예전에는 글자 줄로 보아 위아래 두 행을 하나로 합쳤다(공연장·관람장 + 집회장, 주차장 + 운전학원).
                if (partial)
                    foreach (var cell in Cells(lines[i]))
                    {
                        var (l, r) = (Snap(bounds, cell.Left), Snap(bounds, cell.Right));
                        if (l >= 0 && r > l && cell.Text.Length > 0) Append(current[l], cell.Text);
                    }
                if (hasText) rows.Add(current.Select(Clean).ToList());
                hasText = false;
                var crossed = Crossed(lines[i], bounds);
                for (var c = 0; c < cols; c++) if (crossed[c] || i == lines.Length - 1) CloseSpan(c);
                continue;
            }
            foreach (var cell in Cells(lines[i]))
            {
                var (l, r) = (Snap(bounds, cell.Left), Snap(bounds, cell.Right));
                if (l < 0 || r <= l || cell.Text.Length == 0) continue;
                Append(current[l], cell.Text);
                hasText = true;
            }
        }
        return rows.Count == 0 ? null : new Table(caption, headers, rows.Select(r => (IReadOnlyList<string>)r).ToList());
    }

    /// <summary>
    /// 일부 칸은 가로선, 일부 칸은 글자인 줄(세로로 이어진 칸의 글자가 행 구분선 줄에 걸친 것).
    /// 가로선이 세 글자 이상 이어진 칸이 있고, 글자가 든 칸에는 가로선이 없어야 한다.
    /// </summary>
    private static bool IsPartialSeparator(string line)
    {
        if (IsSeparatorLine(line) || !Regex.IsMatch(line, "[─━═]{3,}")) return false;
        var segs = Regex.Split(line, "[│┃├┤┼┠┨╂┿┣┫╋┬┴┯┷]");
        var text = segs.Where(s => s.Any(ch => !IsBox(ch) && ch != ' ')).ToList();
        return text.Count > 0 && text.All(s => !s.Any(IsHorizontal));
    }

    /// <summary>글자마다 표시 위치.</summary>
    private static IEnumerable<(char Ch, int Pos)> Positions(string line)
    {
        var pos = 0;
        foreach (var ch in line)
        {
            yield return (ch, pos);
            pos += Width(ch);
        }
    }

    /// <summary>글자 줄을 세로선으로 나눈 칸들 — 칸의 왼쪽·오른쪽 세로선 위치와 글자(표 선 제외).</summary>
    private static List<Cell> Cells(string line)
    {
        var cells = new List<Cell>();
        int? left = null;
        var text = new StringBuilder();
        foreach (var (ch, pos) in Positions(line))
        {
            if (IsVertical(ch))
            {
                if (left is int l) cells.Add(new Cell(l, pos, text.ToString().Trim()));
                left = pos;
                text.Clear();
            }
            else if (!IsBox(ch)) text.Append(ch);
        }
        return cells;
    }

    /// <summary>구분선 줄이 칸마다 가로선으로 막혀 있는가(막혀 있으면 위 칸이 끝난다).</summary>
    private static bool[] Crossed(string line, IReadOnlyList<int> bounds)
    {
        var crossed = new bool[bounds.Count - 1];
        foreach (var (ch, pos) in Positions(line))
        {
            if (!IsHorizontal(ch)) continue;
            for (var c = 0; c < crossed.Length; c++)
                if (pos > bounds[c] && pos < bounds[c + 1]) { crossed[c] = true; break; }
        }
        return crossed;
    }

    /// <summary>가까운(±1) 위치를 하나로 모은다 — 원문 구분선끼리도 한 칸씩 어긋나는 일이 있다.</summary>
    private static List<int> Merge(SortedSet<int> raw)
    {
        var list = new List<int>();
        foreach (var p in raw)
            if (list.Count == 0 || p - list[^1] > 1) list.Add(p);
        return list;
    }

    private static int Snap(IReadOnlyList<int> bounds, int pos)
    {
        var best = -1;
        var bestDist = int.MaxValue;
        for (var i = 0; i < bounds.Count; i++)
        {
            var d = Math.Abs(bounds[i] - pos);
            if (d < bestDist) { best = i; bestDist = d; }
        }
        return bestDist <= Tolerance ? best : -1;
    }

    /// <summary>칸 안 줄바꿈을 잇는다 — 한글끼리 만나면 칸 안에서 낱말이 넘어간 것이라 붙이고, 아니면 띄운다.</summary>
    private static void Append(StringBuilder sb, string text)
    {
        if (text.Length == 0) return;
        var glue = sb.Length == 0 || (IsHangul(sb[^1]) && IsHangul(text[0]))
                   || sb[^1] is '(' or '「' or 'ㆍ' or '·' || text[0] is '(' or ')' or '」' or ',' or '.' or 'ㆍ' or '·';
        if (!glue) sb.Append(' ');
        sb.Append(text);
    }

    private static bool IsHangul(char c) => c >= '가' && c <= '힣';

    private static string Squeeze(string s) => Regex.Replace(s ?? "", @"\s", "");
}

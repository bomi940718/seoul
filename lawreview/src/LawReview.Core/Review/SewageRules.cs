using System.Globalization;
using System.Text.RegularExpressions;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>고시 별표의 값 한 줄 — 같은 용도 묶음에 값이 둘 이상이면(병원: 급식시설 있음/없음) 비고로 가른다.</summary>
/// <param name="Rate">1일 오수발생량 원문("35 L/㎡", "200 L/인").</param>
/// <param name="PerSqm">㎡당 리터(L/㎡일 때만). 인원·개소 단위면 null.</param>
/// <param name="Persons">정화조 처리대상인원 산정식 원문("N= 0.175A").</param>
/// <param name="PersonCoef">"N = 0.175A"의 0.175(연면적 비례식일 때만).</param>
public sealed record SewageValue(string Rate, double? PerSqm, string Bod, string Note, string Persons, double? PersonCoef);

/// <summary>고시 별표의 용도 묶음 — 분류(호·세부 분류)와 용도 이름 목록, 값 줄.</summary>
public sealed record SewageRow(string No, string Group, string Names, IReadOnlyList<SewageValue> Values);

/// <summary>
/// **오수발생량·정화조 처리대상인원(4-D)** — 「건축물의 용도별 오수발생량 및 정화조 처리대상인원 산정방법」(기후에너지환경부 고시) 별표를 읽는다.
///
/// <para>표는 용도 칸이 줄마다 여러 단으로 나뉘어 범용 표 해석기(<see cref="AnnexTable"/>)로 칸이 맞지 않는다. 그래서 줄마다 세로선으로 칸을 나눈 뒤
/// "1일 오수발생량" 칸(“35 L/㎡”)을 기준점으로 잡는다 — 그 바로 왼쪽 칸이 용도 이름이고, 기준점 줄에서 위아래로 칸 구조가 같고 그 칸에 가로선이 없는
/// 줄을 이어 용도 이름 묶음을 만든다. 처리대상인원 산정식은 굵은 세로선(┃) 뒤 첫 칸이다.</para>
/// <para>설치 시설은 하수도법 시행령 제24조②(하수처리구역 밖: 1일 오수발생량 기준 초과 → 오수처리시설 / 이하 → 정화조,
/// 하수처리구역 안 합류식하수관로 지역 → 정화조)와 법 제34조① 단서(분류식하수관로로 연결 → 설치하지 않음)로 정한다 — 숫자는 원문에서 읽는다.</para>
/// </summary>
public sealed class SewageRules
{
    public const string NoticeName = "건축물의 용도별 오수발생량 및 정화조 처리대상인원 산정방법";

    public IReadOnlyList<SewageRow> Rows { get; private init; } = Array.Empty<SewageRow>();
    public string EffectiveDate { get; init; } = "";

    private static readonly char[] Bars = "│┃├┤┼┠┨┬┴┯┷┿╂┣┫┝┥┌┐└┘┏┓┗┛┎┒┖┚┍┑┕┙╀╁╃╄╅╆╇╈╉╊".ToCharArray();
    private static bool IsRule(string s) => s.Trim().Length > 0 && s.Trim().All(c => c is '─' or '━' or '┄' or '┅' or '═');
    // 값 칸은 수량만 든 칸이다("35 L/㎡") — 비고의 "5L/㎡·일, BOD농도는 …"은 값이 아니다.
    private static readonly Regex RateRx = new(@"^\s*([\d.]+)\s*L/(㎡|인|개소|대|명|실|석|면|홀)\s*$", RegexOptions.Compiled);

    /// <summary>줄 하나를 칸으로 — (앞 세로선 글자, 칸 글).</summary>
    private static List<(char Sep, string Text)> Cells(string line)
    {
        var list = new List<(char, string)>();
        var sep = '\0';
        var start = 0;
        for (var i = 0; i < line.Length; i++)
        {
            if (Array.IndexOf(Bars, line[i]) < 0) continue;
            list.Add((sep, line[start..i]));
            sep = line[i];
            start = i + 1;
        }
        list.Add((sep, line[start..]));
        return list;
    }

    public static SewageRules? Parse(string annex, string effectiveDate = "")
    {
        var lines = (annex ?? "").Replace("\r", "").Split('\n');
        var cells = lines.Select(Cells).ToList();
        var rows = new List<SewageRow>();
        var seen = new Dictionary<string, List<SewageValue>>();

        for (var i = 0; i < lines.Length; i++)
        {
            var c = cells[i];
            var k = c.FindIndex(x => RateRx.IsMatch(x.Text));
            if (k < 2) continue;
            var n = c.Count;
            bool Same(int j) => j >= 0 && j < lines.Length && cells[j].Count == n && !lines[j].TrimStart().StartsWith("┏") && !lines[j].TrimStart().StartsWith("┣");

            // 용도 이름 묶음 — 기준점 줄에서 위아래로, 이름 칸(k-1)에 가로선이 나올 때까지.
            int top = i, bottom = i;
            while (Same(top - 1) && !IsRule(cells[top - 1][k - 1].Text)) top--;
            while (Same(bottom + 1) && !IsRule(cells[bottom + 1][k - 1].Text)) bottom++;
            var names = Join(Enumerable.Range(top, bottom - top + 1).Select(j => cells[j][k - 1].Text));
            if (names.Length == 0) continue;

            // 값 줄 — 기준점 줄에서 아래로, 기준점 칸에 가로선이 나올 때까지(비고·인원산정식이 이어진다).
            var end = i;
            while (Same(end + 1) && !IsRule(cells[end + 1][k].Text) && !RateRx.IsMatch(cells[end + 1][k].Text)) end++;
            var heavy = c.FindIndex(k + 1, x => x.Sep is '┃' or '╂' or '┠');
            string Col(int idx) => idx < 0 || idx >= n ? "" : Join(Enumerable.Range(i, end - i + 1).Select(j => cells[j][idx].Text));
            var rate = Join(Enumerable.Range(i, end - i + 1).Select(j => cells[j][k].Text));
            var note = string.Join(" ", Enumerable.Range(k + 2, Math.Max(0, (heavy < 0 ? n - 1 : heavy) - k - 2)).Select(Col).Where(s => s.Length > 0 && s != "-"));
            var persons = heavy < 0 ? "" : Col(heavy);
            var m = RateRx.Match(rate);
            double? perSqm = m.Groups[2].Value == "㎡" ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
            var pc = Regex.Match(persons.Replace(" ", ""), @"N=([\d.]+)A");
            double? coef = pc.Success ? double.Parse(pc.Groups[1].Value, CultureInfo.InvariantCulture) : null;
            var value = new SewageValue(rate, perSqm, Col(k + 1), note, persons, coef);

            // 분류 — 기준점 줄의 왼쪽 칸들(세로쓰기 호 이름 등)을 그 칸의 가로선 사이에서 모은다.
            var groups = new List<string>();
            // 오른쪽 칸(비고 등)이 갈라져 칸 수가 바뀌어도 왼쪽 분류 칸의 자리는 같다 — 표 테두리가 아니고 그 칸이 있으면 잇는다.
            bool Left(int j, int col) => j >= 0 && j < lines.Length && cells[j].Count > col
                                         && !"┏┣┗┖┠".Contains(lines[j].TrimStart().FirstOrDefault()) && !IsRule(cells[j][col].Text);
            for (var col = 1; col < k - 1; col++)
            {
                int a = i, b = i;
                while (Left(a - 1, col)) a--;
                while (Left(b + 1, col)) b++;
                var g = Join(Enumerable.Range(a, b - a + 1).Select(j => cells[j][col].Text));
                if (g.Length > 0) groups.Add(g);
            }
            var no = groups.FirstOrDefault(g => Regex.IsMatch(g, @"^\d+$")) ?? "";
            var group = string.Join(" > ", groups.Where(g => g != no));

            var key = no + "|" + names;
            if (seen.TryGetValue(key, out var vals)) { if (!vals.Any(v => v.Rate == value.Rate && v.Note == value.Note)) vals.Add(value); continue; }
            vals = new List<SewageValue> { value };
            seen[key] = vals;
            rows.Add(new SewageRow(no, group, names, vals));
        }
        return rows.Count == 0 ? null : new SewageRules { Rows = rows, EffectiveDate = effectiveDate };
    }

    /// <summary>칸 글 이어 붙이기 — 줄 끝 한글이 다음 줄 한글로 이어지면 띄우지 않는다(원문 칸 안 줄바꿈).</summary>
    private static string Join(IEnumerable<string> parts)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var raw in parts)
        {
            var p = raw.Trim();
            if (p.Length == 0 || IsRule(p)) continue;
            if (sb.Length > 0 && !(sb[^1] is ',' or '·' or '(' or 'ㆍ') && !(p[0] is ')' or ',')) sb.Append(IsHangul(sb[^1]) && IsHangul(p[0]) ? "" : " ");
            else if (sb.Length > 0 && sb[^1] == ',') sb.Append(' ');
            sb.Append(p);
        }
        return sb.ToString().Trim();
    }

    private static bool IsHangul(char c) => c >= '가' && c <= '힣';
    private static string Sq(string s) => Regex.Replace(s ?? "", @"\s|\d+\)", "");

    /// <summary>
    /// 업종 낱말(“휴게음식점”)이 용도 이름 목록에 든 줄. 목록은 쉼표로 나눈 이름 하나하나와 맞춰 보고(“휴게음식점 등” → 휴게음식점),
    /// 없으면 이름 글 전체에 든 것. 여럿이면 이름이 가장 짧은(가장 좁은) 줄. 없으면 null.
    /// </summary>
    public SewageRow? Find(string? word)
    {
        var w = Sq(word ?? "");
        if (w.Length < 2) return null;
        static IEnumerable<string> Items(string names) =>
            Regex.Split(Regex.Replace(names, @"\([^()]*\)", ""), @",|ㆍ|·|\s및\s").Select(x => Sq(Regex.Replace(x, @"\s*등\s*$", "")));
        var exact = Rows.Where(r => Items(r.Names).Any(x => x == w)).ToList();
        if (exact.Count > 0) return exact.OrderBy(r => r.Names.Length).First();
        var part = Rows.Where(r => Items(r.Names).Any(x => x.Length >= 2 && (x.Contains(w) || w.Contains(x))))
            .OrderBy(r => r.Names.Length).FirstOrDefault();
        // 대장 용도가 분류 이름이면("공공업무시설") 그 분류의 첫 줄.
        return part ?? Rows.FirstOrDefault(r => Sq(r.Group).Split('>').Any(g => g == w));
    }

    /// <summary>
    /// 하수도법 시행령 제24조② — "1일 오수 발생량이 2세제곱미터를 초과하는" 기준(세제곱미터)을 원문에서 읽는다. 못 읽으면 null.
    /// </summary>
    public static double? OutsideThreshold(string? decreeArticle24)
    {
        var m = Regex.Match(Regex.Replace(decreeArticle24 ?? "", @"\s", ""), @"1일오수발생량이(?<n>[\d.]+)세제곱미터를초과하는");
        return m.Success ? double.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture) : null;
    }
}

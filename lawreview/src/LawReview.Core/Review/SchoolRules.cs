using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LawReview.Core.Review;

/// <summary>별표의 학생 수 단 하나 — "241명이상 960명이하" 칸과 그 아래 산식 "720+4N".</summary>
/// <param name="Min">하한(이상). 없으면 null</param>
/// <param name="Max">상한(이하). 없으면 null</param>
/// <param name="Range">원문 칸 글 그대로("241명이상 960명이하")</param>
/// <param name="Formula">원문 산식 그대로("720+4N", "4,800")</param>
/// <param name="Base">산식의 더하는 수(720). "14N"이면 0</param>
/// <param name="PerStudent">N 앞의 수(4). 상수 칸("4,800")이면 0</param>
public sealed record SchoolTier(int? Min, int? Max, string Range, string Formula, double Base, double PerStudent)
{
    public bool Contains(int n) => (Min is null || n >= Min) && (Max is null || n <= Max);
    public double Value(int n) => Base + PerStudent * n;
}

/// <summary>별표의 학교 줄 — 학교 종류(원문 칸 글), 계열(고등학교 별표 1만), 학생 수 단들.</summary>
public sealed record SchoolRow(string School, string Track, IReadOnlyList<SchoolTier> Tiers)
{
    /// <summary>
    /// "고등학교·고등기술학교 등 — 전문계열". 칸 안 줄바꿈이 낱말 중간·사이를 가리지 않아(“이\n에”, “각종학\n교”) 띄어쓰기를 되살릴 수 없으므로
    /// 「및 이에 준하는 …」 앞까지만 보인다.
    /// </summary>
    public string Label
    {
        get
        {
            var sq = Regex.Replace(School, @"\s", "");
            var cut = sq.IndexOf("및", StringComparison.Ordinal);
            var name = cut > 0 ? sq[..cut] + " 등" : sq;
            return Track.Length > 0 ? $"{name} — {Track}" : name;
        }
    }
}

/// <summary>기준면적 셈 하나 — 어느 줄·단의 산식에 N을 넣어 얼마가 나왔나.</summary>
public sealed record SchoolArea(SchoolRow Row, SchoolTier Tier, int Students, double Area)
{
    /// <summary>"720+8N (121명이상 720명이하) = 720 + 8 × 600 = 5,520.00㎡".</summary>
    public string Expression
    {
        get
        {
            var head = $"{Tier.Formula} ({Tier.Range})";
            if (Tier.PerStudent == 0) return $"{head} = {SchoolRules.N(Area)}㎡";
            var mul = $"{SchoolRules.Num(Tier.PerStudent)} × {Students:N0}";
            return Tier.Base == 0
                ? $"{head} = {mul} = {SchoolRules.N(Area)}㎡"
                : $"{head} = {SchoolRules.Num(Tier.Base)} + {mul} = {SchoolRules.N(Area)}㎡";
        }
    }
}

/// <summary>
/// 「고등학교 이하 각급 학교 설립·운영 규정」 [별표 1] 교사의 기준면적 · [별표 2] 체육장의 기준면적 표.
///
/// <para>표는 학교 줄마다 "학생 수 단" 줄(“240명이하 │241명이상 960명이하 │961명이상”)과 그 아래 산식 줄(“7N │720+4N │1,680+3N”)로 되어 있다.
/// 줄 구분선(┠)으로 학교 줄을 나누고, 학생 수 단이 든 줄에서 단 칸 수(k)를 잡은 뒤 아래 줄 중 끝 k칸이 산식인 줄을 읽는다.
/// 고등학교(별표 1)는 산식 줄마다 계열 칸(인문·전문·예·체능)이 앞에 있고, 계열끼리 같은 “120명이하” 칸(14N)은 세로로 합쳐져 아래 줄이 비어 있다 —
/// 빈 칸은 바로 위 산식 줄의 같은 칸을 이어 쓴다. 숫자는 모두 원문에서 읽는다(대원칙 3).</para>
/// </summary>
public sealed class SchoolTable
{
    public IReadOnlyList<SchoolRow> Rows { get; private init; } = Array.Empty<SchoolRow>();
    /// <summary>표 아래 비고 원문(줄 잇기만 함).</summary>
    public string Notes { get; private init; } = "";

    private static readonly Regex RangeRx = new(@"^([\d,]+)\s*명\s*(이상|이하)(?:\s*([\d,]+)\s*명\s*(이상|이하))?$", RegexOptions.Compiled);
    private static readonly Regex FormulaRx = new(@"^(?:(?<b>[\d,]+(?:\.\d+)?)\s*\+\s*)?(?<p>\d+(?:\.\d+)?)?N$|^(?<c>[\d,]+(?:\.\d+)?)$", RegexOptions.Compiled);
    private const string Bars = "│┃├┤┼┬┴┠┨┏┓┗┛┯┷┿╂";

    public static SchoolTable? Parse(string? annex)
    {
        var lines = (annex ?? "").Replace("\r", "").Split('\n');
        var top = Array.FindIndex(lines, l => l.TrimStart().StartsWith('┏'));
        var bottom = Array.FindIndex(lines, Math.Max(0, top), l => l.TrimStart().StartsWith('┗'));
        if (top < 0 || bottom < 0) return null;

        // 학교 줄 묶음 — 줄 전체 구분선(┠)마다 끊는다.
        var blocks = new List<List<string>>();
        var cur = new List<string>();
        for (var i = top + 1; i < bottom; i++)
        {
            if (lines[i].TrimStart().StartsWith('┠')) { blocks.Add(cur); cur = new List<string>(); continue; }
            cur.Add(lines[i]);
        }
        blocks.Add(cur);

        var rows = new List<SchoolRow>();
        foreach (var block in blocks)
        {
            var school = JoinName(block.Select(FirstCell));
            List<(string Text, int? Min, int? Max)>? ranges = null;
            string[]? prev = null;
            foreach (var line in block.Where(l => !l.Contains('─') && !l.Contains('━')))
            {
                var cells = Cells(line);
                if (ranges is null)
                {
                    var found = cells.Select(c => (c, m: RangeRx.Match(c))).Where(x => x.m.Success).ToList();
                    if (found.Count > 0) ranges = found.Select(x => (x.c, Bound(x.m, "이상"), Bound(x.m, "이하"))).ToList();
                    continue;
                }
                var k = ranges.Count;
                if (cells.Count < k + 1) continue;
                var tail = cells.Skip(cells.Count - k).ToArray();
                if (!tail.Any(c => FormulaRx.IsMatch(c))) continue;
                // 빈 칸은 세로로 합쳐진 칸 — 위 산식 줄에서 잇는다. 산식도 빈 칸도 아니면 산식 줄이 아니다("교사 중 교실 총면적 2.2N").
                if (tail.Any(c => c.Length > 0 && !FormulaRx.IsMatch(c))) continue;
                for (var j = 0; j < k; j++) if (tail[j].Length == 0 && prev is not null) tail[j] = prev[j];
                if (tail.Any(c => c.Length == 0)) continue;
                prev = tail;
                var track = cells.Count - k - 1 >= 1 ? cells[cells.Count - k - 1] : "";
                var tiers = new List<SchoolTier>();
                for (var j = 0; j < k; j++)
                {
                    var m = FormulaRx.Match(tail[j]);
                    var constant = m.Groups["c"].Success;
                    var b = constant ? ToNumber(m.Groups["c"].Value) : m.Groups["b"].Success ? ToNumber(m.Groups["b"].Value) : 0;
                    var p = constant ? 0 : m.Groups["p"].Success ? ToNumber(m.Groups["p"].Value) : 1;
                    tiers.Add(new SchoolTier(ranges[j].Min, ranges[j].Max, ranges[j].Text, tail[j], b, p));
                }
                rows.Add(new SchoolRow(school, track, tiers));
            }
        }
        if (rows.Count == 0) return null;
        var notes = string.Join("\n", lines.Skip(bottom + 1).Select(l => l.Trim()).Where(l => l.Length > 0));
        return new SchoolTable { Rows = rows, Notes = notes };
    }

    /// <summary>
    /// 학교급("유치원"·"초등학교"·"중학교"·"고등학교")으로 시작하는 줄. 계열이 나뉜 줄이면 계열 이름에 든 말("전문")로 고른다.
    /// 계열이 나뉘었는데 계열을 안 줬거나 못 찾으면 null.
    /// </summary>
    public SchoolRow? Find(string level, string? track = null)
    {
        var lv = Sq(level);
        if (lv.Length == 0) return null;
        var rows = Rows.Where(r => Sq(r.School).StartsWith(lv)).ToList();
        if (rows.Count == 0) return null;
        if (rows.All(r => r.Track.Length == 0)) return rows[0];
        var t = Sq(track ?? "");
        return t.Length == 0 ? null : rows.FirstOrDefault(r => Sq(r.Track).Contains(t) || t.Contains(Sq(r.Track).Replace("계열", "")));
    }

    /// <summary>학교급·계열·학생 정원으로 기준면적을 셈한다. 줄이나 단을 못 찾으면 null.</summary>
    public SchoolArea? Compute(string level, string? track, int students)
    {
        var row = Find(level, track);
        var tier = row?.Tiers.FirstOrDefault(t => t.Contains(students));
        return row is null || tier is null ? null : new SchoolArea(row, tier, students, tier.Value(students));
    }

    /// <summary>계열 칸이 있는 줄의 계열 이름들(고등학교 별표 1: 인문계열·전문계열·예·체능계열).</summary>
    public IReadOnlyList<string> Tracks(string level) =>
        Rows.Where(r => Sq(r.School).StartsWith(Sq(level)) && r.Track.Length > 0).Select(r => r.Track).Distinct().ToList();

    private static int? Bound(Match m, string word)
    {
        if (m.Groups[2].Value == word) return (int)ToNumber(m.Groups[1].Value);
        if (m.Groups[4].Success && m.Groups[4].Value == word) return (int)ToNumber(m.Groups[3].Value);
        return null;
    }

    private static double ToNumber(string s) => double.Parse(s.Replace(",", ""), CultureInfo.InvariantCulture);

    /// <summary>글자 줄을 칸으로 — 맨 앞·뒤 테두리(┃)를 떼고 세로선(│)으로 나눈다.</summary>
    private static List<string> Cells(string line)
    {
        var t = line.Trim();
        if (t.StartsWith('┃')) t = t[1..];
        if (t.EndsWith('┃')) t = t[..^1];
        return t.Split('│').Select(c => c.Trim()).ToList();
    }

    /// <summary>줄의 첫 칸(학교 이름 칸) — 맨 앞 테두리 다음부터 첫 표 선 앞까지.</summary>
    private static string FirstCell(string line)
    {
        var t = line.TrimStart();
        if (t.StartsWith('┃')) t = t[1..];
        var end = t.IndexOfAny(Bars.ToCharArray());
        return (end < 0 ? t : t[..end]).Trim();
    }

    /// <summary>칸 안 줄바꿈을 잇는다 — 한글끼리 만나면 낱말이 넘어간 것이라 붙인다.</summary>
    private static string JoinName(IEnumerable<string> parts)
    {
        var sb = new StringBuilder();
        foreach (var p in parts.Where(p => p.Length > 0))
        {
            if (sb.Length > 0 && !(IsHangul(sb[^1]) && IsHangul(p[0]))) sb.Append(' ');
            sb.Append(p);
        }
        return sb.ToString();
    }

    private static bool IsHangul(char c) => c >= '가' && c <= '힣';
    internal static string Sq(string s) => Regex.Replace(s ?? "", @"[\s·ㆍ・]", "");
}

/// <summary>학교 시설 검토에 넣는 값. 면적·건폐율·용적률은 설계개요에서, 나머지는 공모 지침에서 온다.</summary>
/// <param name="Level">학교급 — "유치원"·"초등학교"·"중학교"·"고등학교"</param>
/// <param name="Track">고등학교 계열(별표 1) — "인문"·"전문"·"예·체능". 고등학교가 아니면 비운다</param>
/// <param name="Students">전학년 학생 정원 N(별표 비고 1)</param>
/// <param name="Vocational">특성화고·산업수요 맞춤형고(마이스터고)·전문계학과 설치 일반고 — 제9조 실험·실습시설, 제12조 완화 인가</param>
/// <param name="NewSchool">학교를 새로 세움(교육환경평가 — 교육환경법 제6조①1호). 증축·개축이면 false</param>
/// <param name="IndoorSportsArea">수영장·체육관·강당·무용실 등 실내체육시설 바닥면적(별표 2 비고 2)</param>
/// <param name="PlannedFieldArea">계획한 옥외 체육장 면적. 비우면 확보할 면적만 알린다</param>
/// <param name="GrossFloorArea">계획 연면적 — 교사 기준면적은 연면적이다(제3조③)</param>
/// <param name="MaxCoverage">법정 건폐율(%)</param>
/// <param name="MaxFar">법정 용적률(%)</param>
public sealed record SchoolInput(
    string Level, string? Track, int? Students, bool IsPublic, bool Vocational, bool NewSchool,
    double? IndoorSportsArea, double? PlannedFieldArea,
    double SiteArea, double BuildingArea, double GrossFloorArea, double? MaxCoverage, double? MaxFar);

/// <summary>학교 시설 검토 한 줄.</summary>
/// <param name="Status">충족 · 미달 · 조건부 · 적용 · 해당없음 · 확인필요</param>
/// <param name="Verdict">한 줄 결론</param>
/// <param name="Calc">셈과 근거(줄마다)</param>
/// <param name="Excerpt">원문 발췌</param>
public sealed record SchoolLine(string Id, string Title, string Law, string Status, string Verdict, string Calc, string Excerpt);

/// <summary>학교 시설 검토에 쓰는 원문들. 못 받은 것은 빈 글.</summary>
public sealed record SchoolSources(
    string Annex1, string Annex2, string Art3, string Art4, string Art5, string Art6, string Art9, string Art12,
    string EnvArt6, string FacilityArt4, string FacilityArt5_2, string SafetyArt13, string DecreeDate = "");

/// <summary>
/// **학교 시설 검토(11-30)** — 학교 제안공모를 처음 볼 때 학교 고유 기준을 원문으로 정한다.
///  · 교사 기준면적: 「고등학교 이하 각급 학교 설립·운영 규정」 제3조③ · 별표 1 (교사 기준면적 = 연면적)
///  · 체육장 기준면적: 제5조② · 별표 2 (비고 2: 실내체육시설 바닥면적의 몇 배를 뺄 수 있다)
///  · 교사용 대지: 제4조 (건폐율·용적률 규정으로 산출) · 교지: 제6조 (교사용 대지 + 체육장)
///  · 실험·실습시설: 제9조 (특성화고 등)
///  · 교육환경평가: 「교육환경 보호에 관한 법률」 제6조①1호 (학교를 설립하려는 자)
///  · 학교시설사업 시행계획·건축: 「학교시설사업 촉진법」 제4조 · 제5조의2 (건축허가·협의 의제)
///  · 교육시설안전인증: 「교육시설 등의 안전 및 유지관리 등에 관한 법률」 제11조 · 시행령 제13조
/// 숫자(산식·완화 비율·면적 하한·공제 배수)는 모두 원문에서 읽고, 못 읽으면 그 줄은 판정하지 않는다(대원칙 3·4).
/// </summary>
public static class SchoolRules
{
    public const string DecreeId = "002235";        // 고등학교 이하 각급 학교 설립ㆍ운영 규정
    public const string EnvActId = "012494";        // 교육환경 보호에 관한 법률
    public const string FacilityActId = "000895";   // 학교시설사업 촉진법
    public const string SafetyDecreeId = "013901";  // 교육시설 등의 안전 및 유지관리 등에 관한 법률 시행령

    public const string DecreeName = "고등학교 이하 각급 학교 설립·운영 규정";
    private const string D = "학교 설립·운영 규정";

    public static readonly string[] Levels = { "유치원", "초등학교", "중학교", "고등학교" };

    public static IReadOnlyList<SchoolLine> Evaluate(SchoolInput x, SchoolSources s)
    {
        var t1 = SchoolTable.Parse(s.Annex1);
        var t2 = SchoolTable.Parse(s.Annex2);
        var lines = new List<SchoolLine>();
        var n = x.Students is > 0 ? x.Students.Value : (int?)null;
        var high = SchoolTable.Sq(x.Level) == "고등학교";

        // ── 교사 기준면적(제3조③ · 별표 1) ──
        lines.Add(Building(x, s, t1, n, high));

        // ── 체육장 기준면적(제5조② · 별표 2) ──
        var (fieldLine, fieldNeed) = Field(x, s, t2, n);
        lines.Add(fieldLine);

        // ── 교사용 대지(제4조) · 교지(제6조) ──
        var (lotLine, lot) = Lot(x, s);
        lines.Add(lotLine);
        lines.Add(Site(x, s, lot, fieldNeed));

        // ── 실험·실습시설(제9조) ──
        lines.Add(Lab(x, s, high));

        // ── 교육환경평가(교육환경법 제6조) ──
        lines.Add(EnvAssessment(x, s));

        // ── 학교시설사업 시행계획 · 건축(학교시설사업 촉진법 제4조 · 제5조의2) ──
        lines.Add(Facility(x, s));

        // ── 교육시설안전인증(교육시설법 제11조 · 시행령 제13조) ──
        lines.Add(Safety(x, s));
        return lines;
    }

    private static SchoolLine Building(SchoolInput x, SchoolSources s, SchoolTable? t1, int? n, bool high)
    {
        const string id = "school_building", title = "교사 기준면적";
        var law = $"{D} 제3조③ · 별표 1";
        if (t1 is null) return Open(id, title, law, "별표 1 원문을 받지 못함");
        if (n is null) return Open(id, title, law, "학생 정원(N)을 넣으세요 — 전학년 학생 정원(별표 1 비고 1)");
        if (high && string.IsNullOrWhiteSpace(x.Track))
            return Open(id, title, law, $"고등학교 계열을 고르세요 — 별표 1은 계열별({string.Join(" · ", t1.Tracks(x.Level))}) 산식");
        var a = t1.Compute(x.Level, x.Track, n.Value);
        if (a is null) return Open(id, title, law, $"별표 1에서 {x.Level}{(high ? " " + x.Track : "")} 줄을 찾지 못함");

        var excerpt = Join(Clause(s.Art3, "③"), $"[별표 1] {a.Row.Label}: {string.Join(" / ", a.Row.Tiers.Select(t => $"{t.Range} {t.Formula}"))}");
        var calc = new List<string>
        {
            $"별표 1 「{a.Row.Label}」",
            $"N = {n:N0}명 (전학년 학생 정원)",
            $"교사 기준면적 = {a.Expression}",
        };
        if (x.GrossFloorArea <= 0)
            return new(id, title, law, "적용", $"교사(연면적) {N(a.Area)}㎡ 이상", string.Join("\n", calc), excerpt);
        calc.Add($"계획 연면적 {N(x.GrossFloorArea)}㎡ {(x.GrossFloorArea + Eps >= a.Area ? "≥" : "<")} 기준 {N(a.Area)}㎡");
        if (x.GrossFloorArea + Eps >= a.Area)
            return new(id, title, law, "충족", $"계획 연면적 {N(x.GrossFloorArea)}㎡ ≥ 기준 {N(a.Area)}㎡", string.Join("\n", calc), excerpt);

        // 미달 — 제3조③ 단서: 시·도 조례로 기준면적의 ○분의 ○ 범위에서 완화할 수 있다(비율은 원문에서 읽는다).
        var relax = Fraction(s.Art3, @"(\d+)분의(\d+)의범위안에서완화");
        var why = new List<string>();
        if (relax is { } f)
        {
            var floor = a.Area * (1 - f.Value);
            calc.Add($"제3조③ 단서 — 시·도 조례로 {f.Text} 범위 완화 시 하한 {N(a.Area)} × (1 − {f.Text}) = {N(floor)}㎡");
            if (x.GrossFloorArea + Eps >= floor) why.Add($"시·도 조례 완화({f.Text}) 시 충족");
        }
        if (x.Vocational && Has(s.Art12, "특성화고등학교") && Has(s.Art12, "완화하여인가"))
        {
            calc.Add("제12조 — 특성화고등학교 등은 교육감이 제3조 기준면적을 완화하여 인가할 수 있음");
            why.Add("특성화고 완화 인가(제12조)");
        }
        return why.Count > 0
            ? new(id, title, law, "조건부", $"기준 {N(a.Area)}㎡ 미달 — {string.Join(" 또는 ", why)}", string.Join("\n", calc), excerpt)
            : new(id, title, law, "미달", $"계획 연면적 {N(x.GrossFloorArea)}㎡ < 기준 {N(a.Area)}㎡", string.Join("\n", calc), excerpt);
    }

    private static (SchoolLine Line, double? Need) Field(SchoolInput x, SchoolSources s, SchoolTable? t2, int? n)
    {
        const string id = "school_field", title = "체육장 기준면적";
        var law = $"{D} 제5조② · 별표 2";
        if (t2 is null) return (Open(id, title, law, "별표 2 원문을 받지 못함"), null);
        if (n is null) return (Open(id, title, law, "학생 정원(N)을 넣으세요 — 전학년 학생 정원(별표 2 비고 1)"), null);
        var a = t2.Compute(x.Level, null, n.Value);
        if (a is null) return (Open(id, title, law, $"별표 2에서 {x.Level} 줄을 찾지 못함"), null);

        var calc = new List<string> { $"별표 2 「{a.Row.Label}」", $"N = {n:N0}명", $"체육장 기준면적 = {a.Expression}" };
        var need = a.Area;
        // 비고 2 — 실내체육시설 바닥면적의 ○배를 뺄 수 있다(배수는 원문에서 읽는다).
        var times = CriterionReader.Find(t2.Notes, @"실내체육시설바닥면적의(?<n>[0-9]+)배면적을제외할수있다")?.Number;
        var note2 = times is null ? "" : CriterionReader.Find(t2.Notes, @"교내에수영장.{0,80}?제외할수있다")?.Excerpt ?? "";
        if (x.IndoorSportsArea is > 0 && times is double m)
        {
            need = Math.Max(0, a.Area - m * x.IndoorSportsArea.Value);
            calc.Add($"비고 2 — 실내체육시설 {N(x.IndoorSportsArea.Value)}㎡ × {Num(m)} = {N(m * x.IndoorSportsArea.Value)}㎡ 제외 가능 → {N(need)}㎡");
        }
        var relaxable = Has(s.Art5, "기준면적을완화하여인가할수있다");
        if (relaxable) calc.Add("제5조③ — 인접 학교 체육장·공공체육시설과 공동사용이 쉽거나, 도심지 등 확보가 곤란하면 교육감이 완화 인가 가능");
        var excerpt = Join(Clause(s.Art5, "②"), relaxable ? Clause(s.Art5, "③") : "",
            $"[별표 2] {a.Row.Label}: {string.Join(" / ", a.Row.Tiers.Select(t => $"{t.Range} {t.Formula}"))}", note2);

        if (x.PlannedFieldArea is not > 0)
            return (new(id, title, law, "적용", $"옥외 체육장 {N(need)}㎡ 이상 확보", string.Join("\n", calc), excerpt), need);
        calc.Add($"계획 체육장 {N(x.PlannedFieldArea.Value)}㎡ {(x.PlannedFieldArea.Value + Eps >= need ? "≥" : "<")} {N(need)}㎡");
        if (x.PlannedFieldArea.Value + Eps >= need)
            return (new(id, title, law, "충족", $"계획 체육장 {N(x.PlannedFieldArea.Value)}㎡ ≥ {N(need)}㎡", string.Join("\n", calc), excerpt), need);
        return (new(id, title, law, relaxable ? "조건부" : "미달",
            $"계획 체육장 {N(x.PlannedFieldArea.Value)}㎡ < {N(need)}㎡{(relaxable ? " — 교육감 완화 인가 필요(제5조③)" : "")}",
            string.Join("\n", calc), excerpt), need);
    }

    private static (SchoolLine Line, double? Lot) Lot(SchoolInput x, SchoolSources s)
    {
        const string id = "school_lot", title = "교사용 대지";
        var law = $"{D} 제4조";
        if (!Has(s.Art4, "건폐율및용적률에관한규정에따라산출한면적")) return (Open(id, title, law, "제4조 원문을 받지 못함"), null);
        var missing = new List<string>();
        if (x.BuildingArea <= 0) missing.Add("건축면적");
        if (x.GrossFloorArea <= 0) missing.Add("연면적(면적표)");
        if (x.MaxCoverage is not > 0) missing.Add("법정 건폐율");
        if (x.MaxFar is not > 0) missing.Add("법정 용적률");
        if (missing.Count > 0) return (Open(id, title, law, $"{string.Join(" · ", missing)}을(를) 넣으세요 — 건폐율·용적률로 교사용 대지를 셈함", s.Art4), null);

        var byCov = x.BuildingArea / (x.MaxCoverage!.Value / 100);
        var byFar = x.GrossFloorArea / (x.MaxFar!.Value / 100);
        var lot = Math.Max(byCov, byFar);
        var calc = string.Join("\n",
            $"건폐율 기준: 건축면적 {N(x.BuildingArea)}㎡ ÷ {Num(x.MaxCoverage.Value)}% = {N(byCov)}㎡",
            $"용적률 기준: 연면적 {N(x.GrossFloorArea)}㎡ ÷ {Num(x.MaxFar.Value)}% = {N(byFar)}㎡",
            $"교사용 대지 = 둘 중 큰 값 {N(lot)}㎡ (두 규정을 모두 지키는 면적)");
        return (new(id, title, law, "적용", $"교사용 대지 {N(lot)}㎡ ({(byCov >= byFar ? "건폐율" : "용적률")} 기준)", calc, s.Art4), lot);
    }

    private static SchoolLine Site(SchoolInput x, SchoolSources s, double? lot, double? field)
    {
        const string id = "school_site", title = "교지 면적";
        var law = $"{D} 제6조";
        if (!Has(s.Art6, "교사용대지와") || !Has(s.Art6, "체육장의면적을합한용지")) return Open(id, title, law, "제6조 원문을 받지 못함");
        if (lot is null || field is null) return Open(id, title, law, "교사용 대지·체육장 면적을 먼저 셈해야 함(위 두 줄)", s.Art6);
        if (x.SiteArea <= 0) return Open(id, title, law, "대지면적을 넣으세요", s.Art6);
        var need = lot.Value + field.Value;
        var calc = $"교지 = 교사용 대지 {N(lot.Value)}㎡ + 체육장 {N(field.Value)}㎡ = {N(need)}㎡\n" +
                   $"대지면적 {N(x.SiteArea)}㎡ {(x.SiteArea + Eps >= need ? "≥" : "<")} {N(need)}㎡";
        if (x.SiteArea + Eps >= need)
            return new(id, title, law, "충족", $"대지 {N(x.SiteArea)}㎡ ≥ 교지 기준 {N(need)}㎡ (여유 {N(x.SiteArea - need)}㎡)", calc, s.Art6);
        // 교사용 대지만으로도 넘치면 건폐율·용적률 문제다. 체육장 몫에서 모자라면 체육장 완화 인가(제5조③)로 풀 수 있다.
        return x.SiteArea + Eps >= lot.Value && Has(s.Art5, "기준면적을완화하여인가할수있다")
            ? new(id, title, law, "조건부", $"교지 기준 {N(need)}㎡보다 {N(need - x.SiteArea)}㎡ 부족 — 체육장 완화 인가 필요(제5조③)", calc, s.Art6)
            : new(id, title, law, "미달", $"교지 기준 {N(need)}㎡보다 {N(need - x.SiteArea)}㎡ 부족", calc, s.Art6);
    }

    private static SchoolLine Lab(SchoolInput x, SchoolSources s, bool high)
    {
        const string id = "school_lab", title = "실험 · 실습시설";
        var law = $"{D} 제9조";
        if (!Has(s.Art9, "특성화고등학교") || !Has(s.Art9, "실험ㆍ실습시설및설비를갖추어야한다")) return Open(id, title, law, "제9조 원문을 받지 못함");
        var target = high && (x.Vocational || SchoolTable.Sq(x.Track ?? "").Contains("전문"));
        return target
            ? new(id, title, law, "적용", "교육과정에 필요한 실험·실습시설 및 설비를 갖춤", "특성화고 · 산업수요 맞춤형고 · 전문계학과 설치 일반고 → 제9조 대상", s.Art9)
            : new(id, title, law, "해당없음", high ? "일반(인문·예체능) 고등학교 — 제9조 대상 아님" : $"{x.Level} — 제9조는 고등학교(특성화고 등) 기준", "", s.Art9);
    }

    private static SchoolLine EnvAssessment(SchoolInput x, SchoolSources s)
    {
        const string id = "school_env", title = "교육환경평가";
        var law = "교육환경법 제6조";
        if (!Has(s.EnvArt6, "학교를설립하려는자")) return Open(id, title, law, "교육환경법 제6조 원문을 받지 못함");
        var excerpt = Join(Clause(s.EnvArt6, "①", 2), Clause(s.EnvArt6, "③"));
        if (!x.NewSchool)
            return new(id, title, law, "해당없음", "학교 설립이 아님(기존 학교 증축 등) — 제6조①1호 대상 아님",
                "교육환경보호구역 안에서 건축법 제11조① 단서 규모(21층·10만㎡ 이상)로 짓는 경우는 제6조①5호 대상", excerpt);
        var kinder = SchoolTable.Sq(x.Level) == "유치원" && Has(s.EnvArt6, "유치원만을설립");
        return new(id, title, law, "적용", "학교 설립 — 교육환경평가서를 교육감에게 내고 승인",
            kinder ? "제6조①1호 · 유치원만 설립하면 지역위원회 심의(제6조④1호)"
                   : "제6조①1호 · 시·도 교육환경보호위원회 심의(제6조③) — 학교용지 단계에서 교육청이 받았는지 공모 지침 확인", excerpt);
    }

    private static SchoolLine Facility(SchoolInput x, SchoolSources s)
    {
        const string id = "school_facility", title = "학교시설사업 승인 · 건축허가 의제";
        var law = "학교시설사업 촉진법 제4조 · 제5조의2";
        if (!Has(s.FacilityArt5_2, "건축허가또는건축신고가있거나")) return Open(id, title, law, "학교시설사업 촉진법 원문을 받지 못함");
        var excerpt = x.IsPublic
            ? Join(Clause(s.FacilityArt4, "④"), Clause(s.FacilityArt5_2, "④"), Clause(s.FacilityArt5_2, "⑤"))
            : Join(Clause(s.FacilityArt4, "①"), Clause(s.FacilityArt5_2, "①"), Clause(s.FacilityArt5_2, "⑤"));
        return x.IsPublic
            ? new(id, title, law, "적용", "공립 — 시행계획 협의 후 시장·군수·구청장 통보로 건축 협의 의제",
                "국가·지방자치단체: 시행계획을 작성해 관계 기관과 미리 협의(제4조④)\n" +
                "학교시설 건축등은 시장·군수·구청장에게 통보(제5조의2④) → 건축법 제29조 협의를 한 것으로 봄(제5조의2⑤)\n" +
                "사용승인 등은 감독청이 함(제5조의2⑥)", excerpt)
            : new(id, title, law, "적용", "사립 — 시행계획 감독청 승인 후 건축 승인·신고로 건축허가 의제",
                "시행계획 감독청 승인(제4조①) → 학교시설 건축등 감독청 승인·신고(제5조의2①) → 시장·군수·구청장 통보(③)\n" +
                "→ 건축법 제11조·제14조 건축허가·신고가 있은 것으로 봄(제5조의2⑤)", excerpt);
    }

    private static SchoolLine Safety(SchoolInput x, SchoolSources s)
    {
        const string id = "school_safety", title = "교육시설안전인증";
        var law = "교육시설법 제11조 · 시행령 제13조";
        var m = CriterionReader.Find(s.SafetyArt13, @"유치원및학교의경우:연면적(?<n>[0-9][0-9,.천백만]*)제곱미터");
        if (m?.Number is not double min) return Open(id, title, law, "교육시설법 시행령 제13조 원문을 받지 못함");
        var excerpt = Join(Clause(s.SafetyArt13, "", 0), m.Excerpt);
        if (x.GrossFloorArea <= 0) return Open(id, title, law, $"연면적을 넣으세요 — 유치원·학교 연면적 {N(min)}㎡ 이상이 대상", excerpt);
        return x.GrossFloorArea + Eps >= min
            ? new(id, title, law, "적용", $"연면적 {N(x.GrossFloorArea)}㎡ ≥ {N(min)}㎡ — 교육시설안전인증 대상",
                "시설안전 · 실내환경안전 · 외부환경안전 기준(시행령 제14조②) — 설계에 반영", excerpt)
            : new(id, title, law, "해당없음", $"연면적 {N(x.GrossFloorArea)}㎡ < {N(min)}㎡", "", excerpt);
    }

    // ── 도구 ──

    private const double Eps = 0.005;

    private static SchoolLine Open(string id, string title, string law, string why, string excerpt = "") =>
        new(id, title, law, "확인필요", why, "", excerpt);

    /// <summary>공백·가운뎃점 차이를 무시하고 원문에 문구가 있나.</summary>
    private static bool Has(string text, string phrase) =>
        Regex.Replace(text ?? "", @"\s", "").Contains(Regex.Replace(phrase, @"\s", ""));

    /// <summary>"3분의 1" 같은 비율 — 원문에서 읽는다.</summary>
    private static (double Value, string Text)? Fraction(string text, string pattern)
    {
        var m = Regex.Match(Regex.Replace(text ?? "", @"\s", ""), pattern);
        if (!m.Success) return null;
        var den = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        var num = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        return den > 0 ? (num / den, $"{m.Groups[1].Value}분의 {m.Groups[2].Value}") : null;
    }

    /// <summary>
    /// 조문에서 항 하나(①…)와 그 아래 호. <paramref name="items"/>를 주면 호를 그만큼만(1호, 2호 …). 항 기호가 빈 글이면 조문 첫 줄(조 제목 줄).
    /// </summary>
    private static string Clause(string body, string mark, int items = int.MaxValue)
    {
        var lines = (body ?? "").Replace("\r", "").Split('\n');
        if (mark.Length == 0) return lines.FirstOrDefault()?.Trim() ?? "";
        var start = Array.FindIndex(lines, l => l.TrimStart().StartsWith(mark));
        if (start < 0) return "";
        var take = new List<string> { lines[start].Trim() };
        var count = 0;
        for (var i = start + 1; i < lines.Length; i++)
        {
            var l = lines[i].Trim();
            if (Regex.IsMatch(l, @"^[①-⑳]")) break;
            if (Regex.IsMatch(l, @"^\d+\.")) { if (++count > items) break; }
            else if (count > items) break;
            take.Add(l);
        }
        return string.Join("\n", take);
    }

    private static string Join(params string[] parts) => string.Join("\n", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    internal static string N(double v) => v.ToString("#,##0.00", CultureInfo.InvariantCulture);
    internal static string Num(double v) => v.ToString("#,##0.##", CultureInfo.InvariantCulture);
}

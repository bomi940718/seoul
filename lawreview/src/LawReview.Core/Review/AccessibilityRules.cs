using System.Text;
using System.Text.RegularExpressions;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>별표 1의 대상시설 한 줄(제2호 공공건물·공중이용시설의 목·번호, 제3호 공동주택의 목).</summary>
/// <param name="Mark">"제2호나목(2)" — 근거 표기.</param>
/// <param name="Category">목 이름("제2종 근린생활시설", 공동주택이면 "공동주택").</param>
/// <param name="Lead">줄 첫 낱말("휴게음식점") — 별표 2 행을 찾는 데 쓴다.</param>
/// <param name="Other">면적 말고 원문에 붙은 조건("객실 수가 30실 이상" 등) — 화면에서는 정하지 않고 건축사에게 넘긴다.</param>
public sealed record BfTarget(int Ho, string Mok, int No, string Mark, string Category, string Text, string Lead,
    double? MinArea, double? MaxArea, string? Other, bool Similar);

/// <summary>편의시설 하나와 의무·권장(별표 2 표의 칸).</summary>
public sealed record BfFacility(string Group, string Name, string Level);

public enum BfKind { 대상, 대상아님, 확인필요 }

public sealed record BfResult(BfKind Kind, string Verdict, BfTarget? Target, IReadOnlyList<BfFacility> Required,
    IReadOnlyList<BfFacility> Recommended, IReadOnlyList<string> Lines, string Basis, string Excerpt, string RowLabel = "");

/// <summary>
/// 장애인 편의시설(4-C) — 장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률 시행령(법령ID 004627) 현행 원문으로만 정한다.
///
/// <list type="bullet">
/// <item>대상 여부: [별표 1] 편의시설 설치 대상시설(제3조) — 목·번호의 면적 기준("50제곱미터 이상 300제곱미터 미만")은 원문 숫자.</item>
/// <item>증축·대수선·용도변경: 제5조제3호 — 별표 1의 공공건물·공중이용시설과 공동주택을 증축·개축·재축·이전·대수선·용도변경할 때.
///   단서: 별표 1 비고의 공중이용시설은 별개 건축물 증축·전부 개축·재축일 때만.</item>
/// <item>무엇을: [별표 2] 제3호나목(공동주택은 제4호) 대상시설 × 편의시설 표의 "의무"·"권장" 칸.</item>
/// </list>
/// 용도와 별표 1 줄은 낱말로만 잇는다 — 별표 1의 목 이름이 건축법 별표 1의 호 이름과 같고, 줄에 업종 낱말이 들어 있을 때.
/// "그 밖에 이와 유사한 용도"에 드는지는 정하지 않는다(건축사 확인).
/// </summary>
public sealed class AccessibilityRules
{
    public const string DecreeId = "004627";
    public const string DecreeName = "장애인ㆍ노인ㆍ임산부 등의 편의증진 보장에 관한 법률 시행령";
    private const string Short = "편의증진법 시행령";

    public IReadOnlyList<BfTarget> Targets { get; private init; } = Array.Empty<BfTarget>();
    /// <summary>별표 1 비고 — 제5조제3호 단서의 공중이용시설: (호, 목, 번호) 와 "N제곱미터 미만".</summary>
    public IReadOnlyList<(int Ho, string Mok, int No, double Below)> Proviso { get; private init; } = Array.Empty<(int, string, int, double)>();
    public string ProvisoText { get; private init; } = "";
    /// <summary>별표 2의 대상시설 × 편의시설 표들(공공건물·공중이용시설, 공동주택).</summary>
    public IReadOnlyList<AnnexTable.Table> Matrices { get; private init; } = Array.Empty<AnnexTable.Table>();
    /// <summary>제5조 원문(제3호가 든 줄). 없으면 증축·용도변경은 정하지 않는다.</summary>
    public string Art5Item3 { get; private init; } = "";
    /// <summary>별표 2 제3호가목 「일반사항」 표(편의시설의 종류 → 설치기준) — 건축사 탭에 참고로 보인다.</summary>
    public AnnexTable.Table? General { get; private init; }

    public static AccessibilityRules? FromLaw(LawText? decree)
    {
        if (decree?.Annexes is null) return null;
        var a1 = decree.Annexes.FirstOrDefault(a => a.Number == "1" && a.Content.Length > 0);
        var a2 = decree.Annexes.FirstOrDefault(a => a.Number == "2" && a.Content.Length > 0 && a.Title.Contains("대상시설별"));
        var art5 = decree.Articles?.FirstOrDefault(a => a.Number.TrimStart('0') == "5" && a.Body.Contains("용도변경"))?.Body;
        return a1 is null || a2 is null ? null : Parse(a1.Content, a2.Content, art5);
    }

    public static AccessibilityRules? Parse(string annex1, string annex2, string? art5)
    {
        var (targets, proviso, provisoText) = ParseAnnex1(annex1);
        if (targets.Count == 0) return null;
        var tables = AnnexTable.Parse(annex2);
        var matrices = tables.Where(t => ValueColumns(t).Count >= 5).ToList();
        var item3 = (art5 ?? "").Replace("\r", "").Split('\n').Select(l => l.Trim())
            .FirstOrDefault(l => Regex.IsMatch(l, @"^3\.\s") && l.Contains("용도변경")) ?? "";
        return new AccessibilityRules
        {
            Targets = targets, Proviso = proviso, ProvisoText = provisoText, Matrices = matrices, Art5Item3 = item3,
            General = tables.FirstOrDefault(t => t.Caption.Contains("일반사항")),
        };
    }

    // ── 별표 1 ────────────────────────────────────────────────────────

    private static readonly Regex HoHead = new(@"^\s{1,3}(\d+)\.\s+(\S.*)$");
    private static readonly Regex MokHead = new(@"^\s{2,5}([가-힣])\.\s+(\S.*)$");
    private static readonly Regex NoHead = new(@"^\s{3,8}\((\d+)\)\s+(\S.*)$");

    private static (List<BfTarget>, List<(int, string, int, double)>, string) ParseAnnex1(string text)
    {
        var lines = (text ?? "").Replace("\r", "").Split('\n');
        var targets = new List<BfTarget>();
        int ho = 0;
        string mok = "", mokName = "";
        var pending = new List<(int No, StringBuilder Sb)>();
        var mokBody = new StringBuilder();
        var notes = new StringBuilder();
        var inNotes = false;

        void FlushMok()
        {
            if (mok.Length == 0) return;
            // 목 머리의 괄호가 다음 줄로 넘어가면(차. 운동시설(… 500제곱 / 미터 이상인 시설에 한한다)) 그 줄도 머리 글이다.
            var (catName, catRest) = SplitHead(mokName);
            var catText = Join(catRest, mokBody.ToString());
            if (ho == 3)
            {
                // 공동주택 — 목이 곧 대상(아파트·연립주택·다세대주택·기숙사).
                targets.Add(Make(ho, mok, 0, "공동주택", catName + (catText.Length > 0 ? " " + catText : ""), catName, ""));
            }
            else if (pending.Count == 0)
                targets.Add(Make(ho, mok, 0, catName, catText, catName, catText));
            else
                foreach (var (no, sb) in pending)
                {
                    var t = sb.ToString().Trim();
                    targets.Add(Make(ho, mok, no, catName, t, Lead(t), catText));
                }
            mok = ""; mokName = ""; pending.Clear(); mokBody.Clear();
        }

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            if (line.Trim().StartsWith("비고")) { FlushMok(); inNotes = true; notes.AppendLine(line.Trim()); continue; }
            if (inNotes) { notes.AppendLine(line.Trim()); continue; }
            Match m;
            if ((m = HoHead.Match(line)).Success && !NoHead.IsMatch(line)) { FlushMok(); ho = int.Parse(m.Groups[1].Value); continue; }
            if (ho is not (2 or 3)) continue;
            if ((m = MokHead.Match(line)).Success) { FlushMok(); mok = m.Groups[1].Value; mokName = m.Groups[2].Value.Trim(); continue; }
            if (mok.Length == 0) continue;
            if ((m = NoHead.Match(line)).Success) { pending.Add((int.Parse(m.Groups[1].Value), new StringBuilder(m.Groups[2].Value.Trim()))); continue; }
            if (line.Trim().Length == 0) continue;
            if (pending.Count > 0) AppendWrapped(pending[^1].Sb, line.Trim());
            else AppendWrapped(mokBody, line.Trim());
        }
        FlushMok();

        // 비고 — "제2호가목(1)ㆍ(2)ㆍ(3) 및 같은 호 나목(1)의 시설 중 … 50제곱미터 미만인 시설"
        var provisoText = Regex.Replace(notes.ToString(), @"\s*\n\s*", "\n").Trim();
        var proviso = new List<(int, string, int, double)>();
        foreach (var item in Regex.Split(Squash(provisoText), @"(?=\d+\.제\d+호)"))
        {
            var below = Regex.Match(item, @"(\d[\d,천백]*)제곱미터미만");
            if (!below.Success || CriterionReader.ParseKoreanNumber(below.Groups[1].Value) is not double b) continue;
            var refs = Regex.Match(item, @"제(\d+)호(.+?)의시설");
            if (!refs.Success) continue;
            var hoNo = int.Parse(refs.Groups[1].Value);
            foreach (Match part in Regex.Matches(refs.Groups[2].Value, @"([가-힣])목((?:\(\d+\)ㆍ?·?)+)"))
                foreach (Match n in Regex.Matches(part.Groups[2].Value, @"\((\d+)\)"))
                    proviso.Add((hoNo, part.Groups[1].Value, int.Parse(n.Groups[1].Value), b));
        }
        return (targets, proviso, provisoText);
    }

    /// <summary>목 머리 "교육연구시설(제2종 근린생활시설에 해당하는 것을 제외한다)" → 이름 "교육연구시설", 덧붙인 글.</summary>
    private static (string Name, string Text) SplitHead(string head)
    {
        var m = Regex.Match(head, @"^(?<n>[^(\[]+?)(?<rest>[(\[].*|으로서.*)?$");
        var name = m.Success ? m.Groups["n"].Value.Trim() : head.Trim();
        var rest = m.Success ? m.Groups["rest"].Value.Trim() : "";
        return (name, rest);
    }

    private static BfTarget Make(int ho, string mok, int no, string category, string text, string lead, string catText)
    {
        // 면적 기준은 줄 글에서, 없으면 목 머리 괄호(차. 운동시설(… 500제곱미터 이상인 시설에 한한다))에서.
        var (min, max) = Area(text);
        if (min is null && max is null) (min, max) = Area(catText);
        var other = Regex.Match(text, @"(객실\s*수가\s*\d+실\s*이상|세대수가\s*\d+세대\s*이상|\d+인\s*이상이?\s*기숙|장애인고용의무가\s*있는\s*사업주)");
        var mark = $"제{ho}호{mok}목" + (no > 0 ? $"({no})" : "");
        return new BfTarget(ho, mok, no, mark, category, text, lead, min, max,
            other.Success ? other.Value : null, Regex.IsMatch(text, "그\\s*밖에\\s*이와\\s*(유사|비슷)|기타\\s*이와\\s*유사"));
    }

    /// <summary>"바닥면적의 합계가 50제곱미터 이상 1천제곱미터 미만" → (50, 1000).</summary>
    internal static (double? Min, double? Max) Area(string text)
    {
        var s = Squash(text);
        double? Num(string pattern) =>
            Regex.Match(s, pattern) is { Success: true } m ? CriterionReader.ParseKoreanNumber(m.Groups[1].Value) : null;
        return (Num(@"(\d[\d,]*천?|\d천)제곱미터이상"), Num(@"(\d[\d,]*천?|\d천)제곱미터미만"));
    }

    /// <summary>줄 첫 낱말 — "휴게음식점ㆍ제과점 등…" → "휴게음식점", "(1) 병원(종합병원…)" → "병원".</summary>
    private static string Lead(string text)
    {
        var m = Regex.Match(text.Trim(), @"^[^ㆍ·,(\[\s]+");
        var lead = m.Success ? m.Value : text;
        return Regex.Replace(lead, "(으로서|로서)$", "");
    }

    private static void AppendWrapped(StringBuilder sb, string next)
    {
        if (sb.Length > 0 && !(IsHangul(sb[^1]) && IsHangul(next[0])) && sb[^1] is not ('(' or 'ㆍ' or '·') && next[0] is not (')' or ',' or 'ㆍ' or '·'))
            sb.Append(' ');
        sb.Append(next);
    }

    private static string Join(string a, string b) => string.Join(" ", new[] { a.Trim(), b.Trim() }.Where(x => x.Length > 0));

    // ── 판정 ──────────────────────────────────────────────────────────

    public enum Work { 신축, 증축, 대수선, 용도변경 }

    /// <param name="className">건축법 시행령 별표 1의 호 이름(분류 결과).</param>
    /// <param name="itemText">그 목의 원문(첫 낱말을 업종 낱말로 쓴다). 없으면 빈 문자열.</param>
    /// <param name="keyword">입력한 업종 낱말("휴게음식점"). 없으면 빈 문자열.</param>
    /// <param name="area">같은 건축물 안에서 해당 용도로 쓰는 바닥면적 합계(입력값). 없으면 면적 기준은 정하지 않는다.</param>
    public BfResult Decide(string className, string itemText, string keyword, double? area, Work work)
    {
        var lines = new List<string>();
        var cls = Squash(StripParen(className));
        var words = Keywords(keyword, itemText);

        var inCategory = Targets.Where(t => Squash(t.Category) == cls || (t.Ho == 3 && cls == "공동주택")
                                            || words.Any(w => Squash(t.Category) == w)).ToList();
        if (inCategory.Count == 0)
            return new BfResult(BfKind.대상아님, $"대상 아님 — 별표 1에 {StripParen(className)} 없음", null, Empty, Empty,
                new[] { $"{Short} [별표 1] 편의시설 설치 대상시설에 「{StripParen(className)}」이 없습니다." }, $"{Short} 제3조 · [별표 1]", "");

        var hits = inCategory.Where(t => t.No == 0 && t.Ho == 2 || words.Any(w => Squash(t.Text).Contains(w))).ToList();
        if (hits.Count == 0)
        {
            var similar = inCategory.Where(t => t.Similar).ToList();
            if (similar.Count > 0)
                return Pending($"별표 1 {StripParen(className)} 줄에 이 업종 낱말이 없음 — \"그 밖에 이와 유사한 용도\"({string.Join(", ", similar.Select(t => t.Mark))})에 드는지 건축사 확인",
                    similar[0], lines);
            return new BfResult(BfKind.대상아님, $"대상 아님 — 별표 1 {inCategory[0].Category} 줄에 없음", null, Empty, Empty,
                new[] { $"[별표 1] {inCategory[0].Category}의 대상 줄({string.Join(", ", inCategory.Select(t => t.Mark))})에 이 업종이 없습니다." },
                $"{Short} 제3조 · [별표 1] 제{inCategory[0].Ho}호{inCategory[0].Mok}목", string.Join("\n", inCategory.Select(t => $"{t.Mark} {t.Text}")));
        }
        if (hits.Count > 1)
            return Pending($"별표 1의 여러 줄에 걸림({string.Join(", ", hits.Select(h => h.Mark))}) — 건축사 확인", hits[0], lines);

        var target = hits[0];
        var basis = $"{Short} [별표 1] {target.Mark}";
        lines.Add($"[별표 1] {target.Mark}: {Trim(target.Text, 120)}");

        // 면적 기준
        if (target.MinArea is not null || target.MaxArea is not null)
        {
            var range = Range(target);
            if (area is not double a)
                return Pending($"면적을 넣으면 정합니다 — 기준 {range}", target, lines);
            var inRange = (target.MinArea is not double lo || a >= lo) && (target.MaxArea is not double hi || a < hi);
            lines.Add($"바닥면적 합계 {Fmt(a)}㎡ — 기준 {range} → {(inRange ? "해당" : "해당 안 됨")}");
            if (!inRange)
                return new BfResult(BfKind.대상아님, $"대상 아님 — {target.Mark} 기준 {range}", target, Empty, Empty, lines, basis, target.Text);
        }
        if (target.Other is { } other)
            return Pending($"원문 조건 \"{other}\" — 건축사 확인", target, lines);

        // 증축·대수선·용도변경 — 제5조제3호(단서 포함)
        var trigger = $"{Short} 제3조";
        if (work != Work.신축)
        {
            if (Art5Item3.Length == 0) return Pending("제5조 원문을 받지 못해 증축·용도변경 대상 여부를 정하지 않습니다", target, lines);
            trigger = $"{Short} 제5조제3호";
            var p = Proviso.FirstOrDefault(x => x.Ho == target.Ho && x.Mok == target.Mok && x.No == target.No);
            if (p.Below > 0 && area is double a2 && a2 < p.Below)
            {
                lines.Add($"[별표 1] 비고: {target.Mark}의 {Fmt(p.Below)}㎡ 미만 → 제5조제3호 단서(별개 건축물 증축·전부 개축·재축일 때만)");
                if (work == Work.증축)
                    return Pending("제5조제3호 단서 — 별개 건축물로 증축하는지 건축사 확인", target, lines);
                return new BfResult(BfKind.대상아님, $"해당 없음 — 제5조제3호 단서({Fmt(p.Below)}㎡ 미만, {work})", target, Empty, Empty, lines,
                    $"{Short} 제5조제3호 단서 · [별표 1] 비고", Art5Item3 + "\n" + ProvisoText);
            }
            lines.Add($"{work} — 제5조제3호: 별표 1의 시설을 {work}할 때 편의시설 설치");
        }

        // 별표 2 — 의무·권장
        var row = FindRow(target, words, area);
        if (row is null)
            return new BfResult(BfKind.대상, $"대상 — {target.Mark} (설치할 시설은 별표 2에서 건축사 확인)", target, Empty, Empty, lines,
                $"{trigger} · [별표 1] {target.Mark}", Excerpt(target, work));
        var (table, cells, label) = row.Value;
        var req = new List<BfFacility>();
        var rec = new List<BfFacility>();
        foreach (var c in ValueColumns(table))
        {
            var (group, name) = Header(table.Headers[c]);
            var v = Squash(cells[c]);
            if (v == "의무") req.Add(new BfFacility(group, name, "의무"));
            else if (v == "권장") rec.Add(new BfFacility(group, name, "권장"));
        }
        lines.Add($"[별표 2] 「{label}」 행 — 의무 {req.Count}가지, 권장 {rec.Count}가지");
        var verdict = $"대상 — 의무 {req.Count}가지" + (rec.Count > 0 ? $" · 권장 {rec.Count}가지" : "");
        return new BfResult(BfKind.대상, verdict, target, req, rec, lines,
            $"{trigger} · [별표 1] {target.Mark} · [별표 2]", Excerpt(target, work), label);

        BfResult Pending(string why, BfTarget? t, List<string> ls) =>
            new(BfKind.확인필요, why, t, Empty, Empty, ls, $"{Short} 제3조 · [별표 1]" + (t is null ? "" : $" {t.Mark}"), t?.Text ?? "");
    }

    private string Excerpt(BfTarget t, Work work) =>
        $"[별표 1] {t.Mark} {t.Text}" + (work != Work.신축 && Art5Item3.Length > 0 ? $"\n제5조 {Art5Item3}" : "");

    private static readonly IReadOnlyList<BfFacility> Empty = Array.Empty<BfFacility>();

    /// <summary>
    /// 별표 2 표에서 대상시설 행을 찾는다 — 행 이름 칸에 목 이름(제2종근린생활시설)과 업종 낱말이 함께 든 행.
    /// "(유치원은 제외한다)"처럼 제외한다고 적힌 낱말은 빼고 본다. 여럿이면 행 이름의 면적("300제곱미터 이상만 해당한다")으로 고른다.
    /// </summary>
    private (AnnexTable.Table Table, IReadOnlyList<string> Cells, string Label)? FindRow(BfTarget target, IReadOnlyList<string> words, double? area)
    {
        var cat = Squash(target.Category);
        var lead = Squash(target.Lead);
        // 낱말 순서 = 입력한 업종 → 건축법 목의 낱말 → 별표 1 줄 첫 낱말. 앞 낱말로 행이 잡히면 그것만 본다
        // (유치원: "유치원" 행 — 줄 첫 낱말 "학교"로 넓히면 "학교(…)" 행까지 걸린다).
        var keys = words.Append(lead).Where(w => w.Length >= 2).Distinct().ToList();
        var all = new List<(AnnexTable.Table T, IReadOnlyList<string> R, string Label, string Key)>();
        foreach (var t in Matrices)
        {
            var labelCols = Enumerable.Range(0, t.Headers.Count).Except(ValueColumns(t)).ToList();
            foreach (var r in t.Rows)
            {
                var label = string.Join(" ", labelCols.Select(c => r[c]).Where(s => s.Length > 0));
                var key = Squash(Regex.Replace(label, @"[^(),]*?[은는]\s*제외한다", ""));
                all.Add((t, r, label, key));
            }
        }
        var withCat = all.Where(x => x.Key.Contains(cat)).ToList();
        var both = keys.Select(k => withCat.Where(x => x.Key.Contains(k)).ToList()).FirstOrDefault(l => l.Count > 0) ?? new();
        var pick = both.Count > 0 ? both
            : all.Where(x => keys.Any(k => x.Key.Contains(k))).ToList() is { Count: > 0 } kw && target.Ho == 3 ? kw
            : withCat.Count == 1 ? withCat : new();
        if (pick.Count > 1 && area is double a)
        {
            var fit = pick.Where(x => RowAreaFits(x.Key, a)).ToList();
            if (fit.Count > 0) pick = fit;
        }
        if (pick.Count != 1) return null;
        return (pick[0].T, pick[0].R, pick[0].Label);
    }

    /// <summary>행 이름의 "(300제곱미터 이상만 해당한다)" · "(50제곱미터 이상 300제곱미터 미만만 해당한다)".</summary>
    private static bool RowAreaFits(string key, double a)
    {
        var lo = Regex.Match(key, @"(\d[\d,]*)제곱미터이상");
        var hi = Regex.Match(key, @"(\d[\d,]*)제곱미터미만");
        if (!lo.Success && !hi.Success) return true;
        return (!lo.Success || a >= CriterionReader.ParseKoreanNumber(lo.Groups[1].Value)) &&
               (!hi.Success || a < CriterionReader.ParseKoreanNumber(hi.Groups[1].Value));
    }

    /// <summary>값 칸 = 칸 안 글자가 모두 "의무"·"권장"·빈칸인 칸.</summary>
    internal static IReadOnlyList<int> ValueColumns(AnnexTable.Table t) =>
        Enumerable.Range(0, t.Headers.Count)
            .Where(c => t.Rows.Count > 2 && t.Rows.All(r => Squash(r[c]) is "" or "의무" or "권장") && t.Rows.Any(r => Squash(r[c]).Length > 0))
            .ToList();

    /// <summary>머리글 "매개시설 주출입구접근로" → ("매개시설", "주출입구접근로").</summary>
    private static (string Group, string Name) Header(string h)
    {
        // 묶음 이름에 띄어쓰기가 든 것("그 밖의 시설 관람석ㆍ열람석")도 있어 첫 "시설"까지를 묶음으로 본다.
        var m = Regex.Match(h.Trim(), @"^(?<g>.*?시설)\s+(?<n>\S.*)$");
        return m.Success ? (m.Groups["g"].Value, m.Groups["n"].Value) : ("", h.Trim());
    }

    /// <summary>업종 낱말 — 입력 낱말과 건축법 목 원문의 첫 낱말들("휴게음식점, 제과점 등 …" → 휴게음식점·제과점).</summary>
    private static IReadOnlyList<string> Keywords(string keyword, string itemText)
    {
        var list = new List<string>();
        var k = Squash(StripParen(keyword ?? ""));
        var paren = Regex.Match(keyword ?? "", @"\(([^)]+)\)\s*$");
        if (paren.Success) list.Add(Squash(paren.Groups[1].Value));
        if (k.Length >= 2) list.Add(k);
        var head = Regex.Split(itemText ?? "", @"\s등\s|으로서|\(|에\s해당")[0];
        foreach (var w in Regex.Split(head, @"[,ㆍ·]"))
            if (Squash(w) is { Length: >= 2 } s && !s.Contains("제곱미터")) list.Add(s);
        return list.Distinct().ToList();
    }

    private static string Range(BfTarget t) =>
        (t.MinArea, t.MaxArea) switch
        {
            (double lo, double hi) => $"{Fmt(lo)}㎡ 이상 {Fmt(hi)}㎡ 미만",
            (double lo, null) => $"{Fmt(lo)}㎡ 이상",
            (null, double hi) => $"{Fmt(hi)}㎡ 미만",
            _ => "",
        };

    private static string StripParen(string s) => Regex.Replace(s ?? "", @"\(.*\)\s*$", "").Trim();
    private static string Trim(string s, int n) => s.Length <= n ? s : s[..n] + "…";
    private static string Fmt(double v) => v.ToString("#,0.##");
    private static bool IsHangul(char c) => c >= '가' && c <= '힣';
    internal static string Squash(string s) => Regex.Replace(s ?? "", @"\s", "");
}

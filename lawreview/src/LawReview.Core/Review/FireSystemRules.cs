using System.Text;
using System.Text.RegularExpressions;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>별표 4의 설치 조건 한 줄("1) 연면적 33㎡ 이상인 것")과 그 아래 세부 조건("가) …").</summary>
public sealed record FireCond(string Mark, string Text, IReadOnlyList<FireCond> Children);

/// <summary>별표 4의 소방시설 하나("1. 소화설비 / 가. 소화기구").</summary>
public sealed record FireFacility(string Category, string Mark, string Name, string Intro, IReadOnlyList<FireCond> Conds);

public enum FireMark { 충족, 미충족, 모름, 해당없음 }

public sealed record FireCondResult(string Mark, string Text, FireMark State, string Why, IReadOnlyList<FireCondResult> Children);

/// <summary>
/// 대상 = 원문 조건 충족, 해당없음 = 모든 조건이 미충족·다른 용도, 조건부 = 남은 조건이 설계 때 정해지는 것(수용인원·무창층·건물 안 주차장·
/// 전기실 등)뿐이라 원문 조건을 그대로 보인다, 확인필요 = 원문을 풀지 못함(별표 구조가 바뀐 경우 등).
/// </summary>
public enum FireKind { 대상, 해당없음, 확인필요, 조건부 }

public sealed record FireResult(FireFacility Facility, FireKind Kind, string Verdict, IReadOnlyList<FireCondResult> Conds);

/// <summary>
/// 판정에 넘기는 건축물(동) 하나. 층별 바닥면적을 모르면 <see cref="Floors"/>를 비운다(그 조건은 정하지 않는다).
/// </summary>
/// <param name="Category">별표 2의 특정소방대상물 분류 이름("근린생활시설").</param>
/// <param name="Words">용도 낱말(분류 이름·업종 낱말) — "근린생활시설 중 조산원 및 산후조리원"처럼 세부 용도가 적힌 조건을 볼 때.</param>
/// <param name="UseArea">그 용도로 쓰는 바닥면적 합계.</param>
/// <param name="BelowKnown">지하층 수를 아는지(신축 입력엔 지하층이 없다 — 지하층 조건은 조건부로 둔다).</param>
/// <param name="MaxFloorArea">층별 면적을 모를 때 지상 한 층 바닥면적의 상한(건축면적). "N층 이상인 층 중 바닥면적 M㎡ 이상인 층"을 못 미침으로 정할 때만 쓴다.</param>
/// <param name="Fireproof">주요구조부가 내화구조(대장 주구조, 또는 건축법 시행령 제56조①5호의 3층 이상 건축물).</param>
public sealed record FireBuilding(string Category, IReadOnlyList<string> Words, double TotalArea, double UseArea,
    int FloorsAbove, int FloorsBelow, IReadOnlyList<(int No, bool Below, double Area)> Floors, bool UseChange = false,
    bool BelowKnown = true, double? MaxFloorArea = null, bool Fireproof = false);

/// <summary>
/// **소방시설 설치 대상(4-E)** — 소방시설 설치 및 관리에 관한 법률 시행령(법령ID 009694) [별표 4] 「특정소방대상물의 관계인이 설치ㆍ관리해야 하는
/// 소방시설의 종류」 현행 원문으로만 본다. 용도 이름은 [별표 2] 특정소방대상물의 호 이름.
///
/// <para>조건 한 줄은 원문 숫자를 이 건물 값과 견줄 수 있을 때만 충족·미충족으로 정한다 — 연면적, 지상 층수, 층별 바닥면적("4층 이상인 층 중에서
/// 바닥면적이 600㎡ 이상인 층"), 용도의 바닥면적 합계. 수용인원·무창층·특수가연물·무대부처럼 설계 전에는 알 수 없는 조건은 "모름"(건축사 확인).
/// 조건에 용도가 적혀 있으면(근린생활시설, 판매시설 …) 이 건물 용도가 거기 있을 때만 본다. 단서("다만, 다음의 … 제외한다")는 제외 경우라 충족해도 확인을 붙인다.</para>
/// </summary>
public sealed class FireSystemRules
{
    public const string DecreeId = "009694";
    public const string DecreeName = "소방시설 설치 및 관리에 관한 법률 시행령";

    public IReadOnlyList<FireFacility> Facilities { get; private init; } = Array.Empty<FireFacility>();
    /// <summary>별표 2 특정소방대상물 호 이름(1. 공동주택 … 27의2. 터널 … 30. 복합건축물).</summary>
    public IReadOnlyList<string> Categories { get; private init; } = Array.Empty<string>();
    /// <summary>
    /// 별표 2 각 목의 용도 이름("병원: 종합병원, 병원, …" → 병원·종합병원 …) → 그 호 이름. 두 호에 다 나오는 이름은 뺀다(어느 쪽인지 원문만으로 못 가린다).
    /// 별표 4 안에서 정의한 말("이하 “노유자 생활시설”이라 한다")은 그 조건이 든 호로 붙인다.
    /// </summary>
    public IReadOnlyDictionary<string, string> SubUses { get; private init; } = new Dictionary<string, string>();

    public static FireSystemRules? FromLaw(LawText? decree)
    {
        var a4 = decree?.Annexes?.FirstOrDefault(a => a.Number == "4" && a.Content.Length > 0);
        var a2 = decree?.Annexes?.FirstOrDefault(a => a.Number == "2" && a.Content.Length > 0);
        var a5 = decree?.Annexes?.FirstOrDefault(a => a.Number == "5" && a.Content.Length > 0);
        return a4 is null || a2 is null ? null : Parse(a4.Content, a2.Content, a5?.Content);
    }

    public static FireSystemRules? Parse(string annex4, string annex2, string? annex5 = null)
    {
        // 호 번호는 "27의2."처럼 가지 번호가 붙기도 한다(터널).
        var cats = Lines(annex2).TakeWhile(l => !l.Trim().StartsWith("비고"))
            .Select(l => Regex.Match(l, @"^\s{1,3}\d+(?:의\d+)?\.\s+([^(:\s][^(:]*)"))
            .Where(m => m.Success).Select(m => m.Groups[1].Value.Trim()).Where(n => n.Length >= 2 && n.Length <= 20)
            .Distinct().ToList();
        var facilities = ParseAnnex4(annex4);
        if (facilities.Count == 0 || cats.Count == 0) return null;
        var subs = SubUseNames(annex2, cats);
        foreach (var (term, cat) in DefinedTerms(facilities, cats))
            if (!subs.ContainsKey(term)) subs[term] = cat;
        return new FireSystemRules { Facilities = facilities, Categories = cats, SubUses = subs, Exemptions = ParseExemptions(annex5) };
    }

    /// <summary>
    /// 별표 2 목 줄("    가. 아파트등: 주택으로 쓰는 …", "    나. 차고, 주차용 건축물, … 및 기계장치에 의한 주차시설")에서 용도 이름을 모은다.
    /// 「법률」 인용·괄호는 떼고, 쌍점(:) 앞 이름과 뒤의 쉼표 목록, 쌍점이 없으면 쉼표 목록을 쓴다("그 밖에 이와 비슷한 것"은 뺀다).
    /// </summary>
    private static Dictionary<string, string> SubUseNames(string annex2, IReadOnlyList<string> cats)
    {
        var seen = new Dictionary<string, HashSet<string>>();
        string? cat = null;
        var buf = new StringBuilder();
        void Flush()
        {
            if (cat is null || buf.Length == 0) { buf.Clear(); return; }
            var t = buf.ToString();
            buf.Clear();
            t = Regex.Replace(t, @"「[^」]*」\s*(?:제\d+조(?:의\d+)?(?:제\d+항)?(?:제\d+호)?(?:[가-힣]목)?)?\s*에\s*따른\s*", "");
            for (var k = 0; k < 3; k++) t = Regex.Replace(t, @"\([^()]*\)|\[[^\[\]]*\]", "");
            var colon = t.IndexOf(':');
            var names = new List<string>();
            if (colon is > 0 and < 25) { names.Add(t[..colon]); t = t[(colon + 1)..]; }
            names.AddRange(t.Split(',', '，').SelectMany(x => Regex.Split(x, @"\s및\s|\s또는\s")));
            foreach (var raw in names)
            {
                // 이름 목록이 아닌 풀이 글("차량 등의 통행을 목적으로 …")은 길거나 "등의·목적"이 남아 걸러진다.
                var n = Regex.Split(raw, @"그\s*밖|로서|으로서|\s중\s|에\s*해당")[0].Trim();
                var sq = Squash(n);
                if (sq.Length < 2 || sq.Length > 12 || Regex.IsMatch(sq, @"\d|것$|이상|미만|이하|등의|목적")) continue;
                if (!seen.TryGetValue(sq, out var set)) seen[sq] = set = new HashSet<string>();
                set.Add(cat);
            }
        }
        foreach (var raw in Lines(annex2))
        {
            if (raw.Trim().StartsWith("비고")) break;
            Match m;
            if ((m = Regex.Match(raw, @"^\s{1,3}\d+(?:의\d+)?\.\s+([^(:\s][^(:]*)")).Success)
            { Flush(); var name = m.Groups[1].Value.Trim(); cat = cats.Contains(name) ? name : null; continue; }
            if ((m = Regex.Match(raw, @"^\s{4}[가-힣]\.\s+(.*)$")).Success) { Flush(); buf.Append(m.Groups[1].Value.Trim()); continue; }
            if (Regex.IsMatch(raw, @"^\s{6,}\d+\)")) { Flush(); continue; }          // 목 아래 세부 번호는 이름 목록이 아니다
            if (buf.Length > 0 && raw.Trim().Length > 0) buf.Append(raw.Trim());
        }
        Flush();
        var catSq = cats.Select(Squash).ToHashSet();
        return seen.Where(kv => kv.Value.Count == 1 && !catSq.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value.First());
    }

    /// <summary>별표 4 조건 글 안의 정의("…[…, 이하 “노유자 생활시설”이라 한다]") — 그 조건(또는 윗 조건)이 든 호로 붙인다.</summary>
    private static IEnumerable<(string Term, string Category)> DefinedTerms(IReadOnlyList<FireFacility> facilities, IReadOnlyList<string> cats)
    {
        IEnumerable<(FireCond Cond, FireCond? Parent)> All(IEnumerable<FireCond> cs, FireCond? parent) =>
            cs.SelectMany(c => new[] { (c, parent) }.Concat(All(c.Children, c)));
        foreach (var f in facilities)
            foreach (var (c, parent) in All(f.Conds, null))
                foreach (Match m in Regex.Matches(Squash(c.Text), @"이하[“""]([^”""]+)[”""]이?라한다"))
                {
                    var scope = Squash(parent?.Text ?? c.Text);
                    var cat = cats.Where(n => scope.Contains(Squash(n))).OrderBy(n => scope.IndexOf(Squash(n), StringComparison.Ordinal)).FirstOrDefault();
                    if (cat is not null && m.Groups[1].Value.EndsWith("시설")) yield return (m.Groups[1].Value, cat);
                }
    }

    private static IEnumerable<string> Lines(string s) => (s ?? "").Replace("\r", "").Split('\n').Select(l => l.TrimEnd());

    // ── 별표 4 읽기 — 들여쓰기로 단계를 가른다 ─────────────────────────
    private sealed class Node { public string Mark = ""; public StringBuilder Text = new(); public List<Node> Kids = new(); }

    private static List<FireFacility> ParseAnnex4(string text)
    {
        var list = new List<FireFacility>();
        string category = "";
        Node? fac = null, cond = null, sub = null, last = null;
        // 대분류 바로 아래에 시설 설명이 오는 경우(4. 소화용수설비 — "상수도소화용수설비를 설치해야 하는 특정소방대상물은 다음 각 목의 …")
        // 가·나·다는 시설이 아니라 그 시설의 조건이다.
        Node? catFac = null;
        var catIntro = new StringBuilder();
        string facMark = "";
        void Flush()
        {
            if (fac is null) return;
            var intro = fac.Text.ToString().Trim();
            list.Add(new FireFacility(category, facMark, NameOf(intro), intro, fac.Kids.Select(ToCond).ToList()));
            fac = null; cond = null; sub = null;
        }
        void FlushCat()
        {
            Flush();
            if (catFac is not null)
            {
                var intro = catIntro.ToString().Trim();
                list.Add(new FireFacility(category, "", NameOf(intro), intro, catFac.Kids.Select(ToCond).ToList()));
            }
            catFac = null; catIntro.Clear();
        }
        static FireCond ToCond(Node n) => new(n.Mark, n.Text.ToString().Trim(), n.Kids.Select(ToCond).ToList());

        foreach (var raw in Lines(text))
        {
            if (raw.Trim().StartsWith("비고")) break;
            Match m;
            if ((m = Regex.Match(raw, @"^\s{2}(\d+)\.\s+(\S.*)$")).Success && !Regex.IsMatch(raw, @"^\s{3}"))
            { FlushCat(); category = m.Groups[2].Value.Trim(); last = null; continue; }
            if ((m = Regex.Match(raw, @"^\s{4}([가-힣])\.\s+(\S.*)$")).Success)
            {
                Flush();
                if (catFac is null && Regex.IsMatch(Squash(catIntro.ToString()), "설치해야하는특정소방대상물은다음각목"))
                    catFac = new Node();
                if (catFac is not null)
                {
                    cond = new Node { Mark = m.Groups[1].Value + "." };
                    cond.Text.Append(m.Groups[2].Value.Trim());
                    catFac.Kids.Add(cond); sub = null; last = cond;
                    continue;
                }
                fac = new Node { Mark = m.Groups[1].Value }; facMark = m.Groups[1].Value; fac.Text.Append(m.Groups[2].Value.Trim()); last = fac; continue;
            }
            if (last is null && fac is null && catFac is null && raw.Trim().Length > 0 && category.Length > 0)
            { Append(catIntro, raw.Trim()); continue; }
            if (fac is not null && (m = Regex.Match(raw, @"^\s{6}(\d+)\)\s+(\S.*)$")).Success)
            { cond = new Node { Mark = m.Groups[1].Value + ")" }; cond.Text.Append(m.Groups[2].Value.Trim()); fac.Kids.Add(cond); sub = null; last = cond; continue; }
            if (cond is not null && (m = Regex.Match(raw, @"^\s{8}([가-힣])\)\s+(\S.*)$")).Success)
            { sub = new Node { Mark = m.Groups[1].Value + ")" }; sub.Text.Append(m.Groups[2].Value.Trim()); cond.Kids.Add(sub); last = sub; continue; }
            if (last is not null && raw.Trim().Length > 0) Append(last.Text, raw.Trim());
        }
        FlushCat();
        return list.Where(f => f.Conds.Count > 0 || f.Intro.Length > 0).ToList();
    }

    private static void Append(StringBuilder sb, string next)
    {
        if (sb.Length > 0 && !(IsHangul(sb[^1]) && IsHangul(next[0])) && sb[^1] is not ('(' or 'ㆍ' or '·') && next[0] is not (')' or ',' or 'ㆍ' or '·' or '.'))
            sb.Append(' ');
        sb.Append(next);
    }

    // ── 분류 ────────────────────────────────────────────────────────

    /// <summary>건축법 별표 1의 호 이름 → 별표 2의 호 이름. 이름이 같거나 한쪽이 다른 쪽을 품을 때(제2종 근린생활시설 → 근린생활시설). 가장 긴 것.</summary>
    public string? CategoryOf(string buildingClassName)
    {
        var c = Squash(buildingClassName);
        return Categories.Where(n => Squash(n) is var s && (c == s || c.Contains(s) || s.Contains(c) && c.Length >= 2))
            .OrderByDescending(n => n.Length).FirstOrDefault();
    }

    // ── 판정 ────────────────────────────────────────────────────────

    /// <summary>
    /// 판정 뒤 별표 5(면제 기준)를 붙인다 — 설치 대상 시설의 면제 줄에 같은 건물의 다른 설치 대상 시설이 적혀 있으면
    /// (간이스프링클러 ← 스프링클러설비) "면제 기준 있음"과 원문 번호를 판정 줄에 적는다. 결론(대상)은 바꾸지 않는다 — 면제는 그 설비의 유효범위에서다.
    /// </summary>
    public IReadOnlyList<FireResult> Evaluate(FireBuilding b)
    {
        var rs = Facilities.Select(f => Evaluate(f, b)).ToList();
        var due = rs.Where(r => r.Kind == FireKind.대상).Select(r => r.Facility.Name).ToList();
        return rs.Select(r =>
        {
            if (r.Kind is not (FireKind.대상 or FireKind.조건부)) return r;
            var row = Exemptions.FirstOrDefault(e => e.Names.Any(n => n == Squash(r.Facility.Name)));
            if (row.Text is null) return r;
            var by = due.Where(n => n != r.Facility.Name && SubMentionAt(Squash(row.Text), Squash(n)) >= 0).ToList();
            return by.Count == 0 ? r : r with { Verdict = $"{r.Verdict} · 별표 5 제{row.No}호: {string.Join("·", by)} 설치 시 면제 기준 있음" };
        }).ToList();
    }

    /// <summary>별표 5 면제 기준 — (번호, 시설 이름들("비상경보설비 또는 단독경보형 감지기"), 기준 글).</summary>
    public IReadOnlyList<(string No, IReadOnlyList<string> Names, string Text)> Exemptions { get; private init; } = Array.Empty<(string, IReadOnlyList<string>, string)>();

    private static IReadOnlyList<(string No, IReadOnlyList<string> Names, string Text)> ParseExemptions(string? annex5)
    {
        if (string.IsNullOrWhiteSpace(annex5)) return Array.Empty<(string, IReadOnlyList<string>, string)>();
        var list = new List<(string, IReadOnlyList<string>, string)>();
        foreach (var t in AnnexTable.Parse(annex5))
            foreach (var row in t.Rows)
            {
                if (row.Count < 2 || Regex.Match(Squash(row[0]), @"^(\d+)\.(.+)$") is not { Success: true } m) continue;
                var names = Regex.Split(m.Groups[2].Value, "또는").Where(n => n.Length >= 2).ToList();
                list.Add((m.Groups[1].Value, names, row[1]));
            }
        return list;
    }

    private FireResult Evaluate(FireFacility f, FireBuilding b)
    {
        // 시설 머리의 단서 제외("다만, 위험물 … 지하구 … 는 제외한다") — 이 건물 분류가 거기 있으면 해당 없음.
        if (Regex.Match(f.Intro, @"다만,?(.+?)(?:는|은)\s*제외한다") is { Success: true } ex && Mentions(ex.Groups[1].Value, b.Category))
            return new FireResult(f, FireKind.해당없음, $"{b.Category} — 머리 단서로 제외", Array.Empty<FireCondResult>());

        if (f.Conds.Count == 0) return EvaluateIntro(f, b);

        var results = f.Conds.Select(c => EvalCond(c, b)).ToList();
        // "1)부터 13)까지의 특정소방대상물에 부속된 보일러실 …", "1) 및 2)의 특정소방대상물에 부속된 연결통로" — 가리킨 조건이 모두 아니면 해당 없음.
        for (var i = 0; i < results.Count; i++)
        {
            if (results[i].State != FireMark.모름) continue;
            var m = Regex.Match(Squash(results[i].Text), @"^(\d+)\)(부터|및)(\d+)\)(?:까지)?의특정소방대상물에부속된");
            if (!m.Success) continue;
            int from = int.Parse(m.Groups[1].Value), to = int.Parse(m.Groups[3].Value);
            var marks = m.Groups[2].Value == "부터" ? Enumerable.Range(from, to - from + 1).Select(n => $"{n})") : new[] { $"{from})", $"{to})" };
            var refs = results.Where(r => marks.Contains(r.Mark)).ToList();
            if (refs.Count > 0 && refs.All(r => r.State is FireMark.미충족 or FireMark.해당없음))
                results[i] = results[i] with { State = FireMark.해당없음, Why = $"{string.Join("·", marks.Take(2))}{(marks.Count() > 2 ? "…" : "")}에 해당하지 않음" };
        }
        if (results.FirstOrDefault(r => r.State == FireMark.충족) is { } hit)
        {
            var proviso = hit.Why.Contains("단서");
            if (proviso && b.UseChange)
                return new FireResult(f, FireKind.조건부, $"{hit.Mark} {Short(hit.Text)} — 단서(제외 경우)에 해당하면 제외", results);
            return new FireResult(f, FireKind.대상, $"{hit.Mark} {Short(hit.Text)}" + (proviso ? " — 단서(제외 경우) 있음" : ""), results);
        }
        if (results.Count > 0 && results.All(r => r.State is FireMark.미충족 or FireMark.해당없음))
            return new FireResult(f, FireKind.해당없음, "조건에 해당하지 않음", results);
        // 남은 조건(모름)은 원문 조건 그대로 — 설계 때 정해지는 사실(수용인원·무창층·건물 안 주차장·전기실 …)이다.
        var open = results.Where(r => r.State == FireMark.모름).ToList();
        return new FireResult(f, FireKind.조건부, "조건: " + string.Join(" / ", open.Select(r => $"{r.Mark} {Short(OpenText(r), 50)}")), results);
    }

    /// <summary>조건부 줄에 보일 원문 — 세부 조건만 남았으면 그 세부 조건 글.</summary>
    private static string OpenText(FireCondResult r)
    {
        var kids = r.Children.Where(k => k.State == FireMark.모름).ToList();
        return kids.Count > 0 && kids.Count < r.Children.Count ? string.Join(", ", kids.Select(k => k.Text)) : r.Text;
    }

    /// <summary>
    /// 조건 목록 없이 머리 글만 있는 시설(화재알림설비 "… 판매시설 중 전통시장으로 한다", 누전경보기, 피난기구 "모든 층에 …").
    /// 머리 글의 용도 조건으로 거르고, "모든 층에"는 단서가 뺀 층(피난층·지상 1·2층·11층 이상 …)을 빼고 설치 층을 센다.
    /// </summary>
    private FireResult EvaluateIntro(FireFacility f, FireBuilding b)
    {
        var head = Regex.Split(f.Intro, @"\s다만,?\s")[0];
        var gate = UseGate(head, b, out var why, out var specific, out _);
        if (gate == false) return new FireResult(f, FireKind.해당없음, why, Array.Empty<FireCondResult>());
        var sq = Squash(f.Intro);
        if (sq.Contains("내화구조가아닌건축물") && b.Fireproof)
            return new FireResult(f, FireKind.해당없음, "주요구조부 내화구조 — 내화구조가 아닌 건축물만 해당", Array.Empty<FireCondResult>());
        if (Squash(head).Contains("특정소방대상물의모든층에"))
        {
            var excluded = Regex.Matches(sq, @"지상(\d+)층").Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
            if (Regex.IsMatch(sq, Regex.Escape(Squash(b.Category)) + @"중피난층이아닌지상\d+층")) excluded.Clear();   // 노유자 시설은 1·2층도 설치
            var upFrom = Regex.Match(sq, @"층수가(\d+)층이상인층") is { Success: true } u ? int.Parse(u.Groups[1].Value) : int.MaxValue;
            if (b.FloorsAbove <= 0) return new FireResult(f, FireKind.조건부, $"조건: 모든 층(단서로 뺀 층 제외) — 지상 층수 모름", Array.Empty<FireCondResult>());
            var above = Enumerable.Range(1, b.FloorsAbove).Where(n => !excluded.Contains(n) && n < upFrom).ToList();
            var below = b.BelowKnown ? b.FloorsBelow : 0;
            var place = new List<string>();
            if (below > 0) place.Add(below == 1 ? "지하 1층" : $"지하 1~{below}층");
            if (above.Count > 0) place.Add(above.Count == 1 ? $"{above[0]}층" : $"{above.First()}~{above.Last()}층");
            if (place.Count > 0)
                return new FireResult(f, FireKind.대상, $"설치 층: {string.Join(", ", place)} (피난층 제외)" + (b.BelowKnown ? "" : " · 지하층을 두면 그 층도"), Array.Empty<FireCondResult>());
            if (!b.BelowKnown) return new FireResult(f, FireKind.조건부, "조건: 지하층을 두면 그 층에 설치 (지상 1·2층은 제외)", Array.Empty<FireCondResult>());
            return new FireResult(f, FireKind.해당없음, $"지상 {b.FloorsAbove}층 — 단서로 뺀 층(피난층·지상 1·2층)뿐", Array.Empty<FireCondResult>());
        }
        if (specific && gate == true) return new FireResult(f, FireKind.대상, Short(f.Intro), Array.Empty<FireCondResult>());
        return new FireResult(f, FireKind.조건부, "조건: " + Short(head, 80), Array.Empty<FireCondResult>());
    }

    private FireCondResult EvalCond(FireCond c, FireBuilding b)
    {
        var text = c.Text;
        var exceptKids = Regex.IsMatch(text, @"다만,?\s*다음의\s*어느\s*하나에\s*해당하는\s*경우(?:는|에는)?\s*제외");
        var head = Regex.Split(text, @"\s다만,?\s")[0];

        // 용도 조건 — 조건 글에 별표 2 분류 이름이 있으면 이 건물 분류가 거기 있어야 한다.
        var gate = UseGate(head, b, out var gateWhy, out var specific, out var rest);
        if (gate == false)
            return new(c.Mark, text, FireMark.해당없음, gateWhy,
                c.Children.Select(k => new FireCondResult(k.Mark, k.Text, FireMark.해당없음, "", Array.Empty<FireCondResult>())).ToList());

        var e = Explain(rest, b, specific, out var why);
        var whyAll = string.Join(" / ", new[] { gateWhy, why }.Where(x => x.Length > 0));

        if (c.Children.Count > 0 && !exceptKids)
        {
            // "다음의 어느 하나에 해당하는 경우" — 세부 조건 중 하나라도(이 줄 자체의 조건이 있으면 그것과 함께).
            var kids = c.Children.Select(k => EvalCond(k, b)).ToList();
            var anyKid = kids.Any(k => k.State == FireMark.충족);
            var allNo = kids.All(k => k.State is FireMark.미충족 or FireMark.해당없음);
            var state = e.Mark == FireMark.미충족 ? FireMark.미충족
                : !e.Explained ? (allNo ? FireMark.미충족 : FireMark.모름)
                : anyKid ? (gate == null || e.Mark == FireMark.모름 ? FireMark.모름 : FireMark.충족)
                : allNo ? FireMark.미충족 : FireMark.모름;
            return new(c.Mark, text, state, whyAll, kids);
        }

        var mark = e.Mark;
        // "피난구유도등, 통로유도등 및 유도표지는 특정소방대상물에 설치한다" — 용도·규모 조건 없이 모든 특정소방대상물.
        var everyone = !specific && gate == true && Regex.IsMatch(Squash(head), @"특정소방대상물에설치한다\.?$");
        if (everyone) { mark = FireMark.충족; whyAll = "모든 특정소방대상물"; }
        else
        {
            if (!e.Explained && mark != FireMark.미충족) { mark = FireMark.모름; whyAll = Join(whyAll, "설계 때 정해지는 조건"); }
            if (e.Explained && !e.HasCriteria) mark = specific && gate == true ? FireMark.충족 : FireMark.모름;   // 용도만 정한 줄
            if (mark == FireMark.충족 && gate == null) mark = FireMark.모름;                                       // 세부 용도를 못 가렸다
        }
        // 괄호 제외("지하층(피난층으로 주된 출입구가 도로와 접한 경우는 제외한다)") — 충족이어도 사람이 볼 수 있게 적는다.
        if (mark == FireMark.충족)
            foreach (Match px in Regex.Matches(head, @"\(([^()]*제외[^()]*)\)"))
                if (!px.Groups[1].Value.Contains(b.Category)) whyAll = Join(whyAll, "괄호 제외: " + px.Groups[1].Value.Trim());
        var sub = new List<FireCondResult>();
        if (exceptKids)
        {
            // 단서의 제외 경우 — 다른 용도("축사", "터널")거나 용도변경이 아닌데 "용도변경하는 경우"면 이 건물은 제외 경우가 아니다.
            foreach (var k in c.Children)
            {
                var kg = UseGate(k.Text, b, out var kw, out var ks, out _);
                var notMine = kg == false || !b.UseChange && Regex.IsMatch(Squash(k.Text), "용도변경하는경우");
                sub.Add(new FireCondResult(k.Mark, k.Text, notMine ? FireMark.해당없음 : FireMark.모름,
                    notMine ? (kg == false ? kw : "용도변경 아님") : "제외 경우", Array.Empty<FireCondResult>()));
            }
            if (mark == FireMark.충족 && sub.Any(k => k.State == FireMark.모름)) whyAll = Join(whyAll, "단서(제외 경우) 있음");
        }
        return new(c.Mark, text, mark, whyAll, sub);
    }

    private static string Join(string a, string b) => a.Length == 0 ? b : $"{a} / {b}";

    /// <summary>
    /// true = 이 건물 용도가 조건에 있음(또는 용도 조건 없음), false = 다른 용도만, null = 세부 용도라 못 가림.
    /// <paramref name="rest"/> = 용도 이름 목록·괄호를 뗀 나머지 글(띄어쓰기 없앰) — 숫자 조건 풀이에 넘긴다.
    /// </summary>
    private bool? UseGate(string text, FireBuilding b, out string why, out bool specific, out string rest)
    {
        why = "";
        var body = Squash(text);
        // 괄호는 정의·제외라 조건이 아니다. 다만 "…만 해당한다"·"…에 한정한다" 괄호는 조건이다 — 풀지 못한 표시(§)를 남긴다.
        var limit = Regex.Matches(body, @"\([^()]*\)").Any(m => Regex.IsMatch(m.Value, "만해당|에한정|으로한정|로한정"));
        body = Regex.Replace(body, @"\([^()]*\)", "");
        body = Regex.Replace(body, @"\([^()]*\)", "");
        body = Regex.Replace(body, @"(?:[가-힣]목)?\d+\)(?:및\d+\))?에해당하지않는", "");

        // "… 중 관광호텔 용도로 사용하는 층" — 그 용도가 이 건물에 없으면 해당 없음.
        if (Regex.Match(body, @"중(?<u>[가-힣]{2,10}?)용도로사용하는") is { Success: true } only
            && !b.Words.Any(w => Squash(w).Contains(only.Groups["u"].Value) || only.Groups["u"].Value.Contains(Squash(w)) && Squash(w).Length >= 2))
        {
            why = $"{only.Groups["u"].Value} 용도 없음";
            specific = true; rest = "";
            return false;
        }

        var mentioned = Categories.Select(n => (Name: n, Pos: MentionAt(body, n), Len: Squash(n).Length)).Where(x => x.Pos >= 0).ToList();
        // 별표 2 목의 용도 이름(병원·가스시설·차고·오피스텔 …) — "건축물의 내부에 설치된 차고"처럼 건물 안 시설을 말하면 용도가 아니다.
        var subs = SubUses.Select(kv => (Word: kv.Key, Cat: kv.Value, Pos: SubMentionAt(body, kv.Key)))
            .Where(x => x.Pos >= 0 && !mentioned.Any(m => x.Pos >= m.Pos && x.Pos < m.Pos + m.Len)).ToList();
        // 글머리 "문화유산 중 …" — 목 이름("지정문화유산")의 끝말이면 그 호로 본다(하나의 호로만 이어질 때).
        if (mentioned.Count == 0 && subs.Count == 0 && Regex.Match(body, @"^(?<x>[가-힣]{2,8})중") is { Success: true } hx)
        {
            var cand = SubUses.Where(kv => kv.Key.EndsWith(hx.Groups["x"].Value, StringComparison.Ordinal)).Select(kv => kv.Value).Distinct().ToList();
            if (cand.Count == 1) subs.Add((hx.Groups["x"].Value, cand[0], 0));
        }
        specific = mentioned.Count > 0 || subs.Count > 0;
        if (!specific) { rest = body + (limit ? "§" : ""); return true; }

        // 용도 목록 앞 글(예: "수용인원100명이상인")과 뒤 글(로서·의 경우 다음)만 숫자 조건으로 본다.
        var spans = mentioned.Select(x => (x.Pos, End: x.Pos + x.Len)).Concat(subs.Select(x => (x.Pos, End: x.Pos + x.Word.Length))).ToList();
        var first = spans.Min(x => x.Pos);
        var lastEnd = spans.Max(x => x.End);
        var tail = Regex.Replace(body[lastEnd..], @"^(?:중[^,]*?(?=로서|으로서|의경우|인경우|$))?(?:로서|으로서|의경우에는|의경우|인경우에는)?", "");
        rest = body[..first] + tail + (limit ? "§" : "");

        var ours = mentioned.FirstOrDefault(x => x.Name == b.Category).Name;
        if (ours is null)
        {
            // 호 이름이 따로 적혔으면("판매시설 중 대규모점포에 입점해 있는 일반음식점") 그 호의 조건이다 — 목 이름이 우리 호여도 아니다.
            var mine = mentioned.Count > 0 ? new() : subs.Where(x => x.Cat == b.Category).ToList();
            if (mine.Count == 0)
            {
                var names = mentioned.Select(x => x.Name).Concat(subs.Select(x => $"{x.Word}({x.Cat})")).Distinct().ToList();
                why = $"용도 조건({string.Join(", ", names.Take(4))}{(names.Count > 4 ? " …" : "")})에 {b.Category} 없음";
                return false;
            }
            // 이 호의 세부 용도 이름만 적힌 조건("의원, 치과의원 및 한의원으로서 …") — 이 건물 업종이 그중에 있어야 한다.
            if (b.Words.Any(w => mine.Any(x => Squash(w).Contains(x.Word) || x.Word.Contains(Squash(w)) && Squash(w).Length >= 2)))
            { why = $"{b.Category} 중 {string.Join("·", mine.Select(x => x.Word))}"; return true; }
            why = $"{b.Category} 중 {string.Join("·", mine.Select(x => x.Word))}만";
            return false;
        }
        // "근린생활시설 중 조산원 및 산후조리원"처럼 세부 용도가 붙었으면 그 낱말이 이 건물 용도에 있어야 한다.
        // "근린생활시설 중 다음의 어느 하나에 해당하는 것"은 세부 용도가 아니라 아래 세부 조건을 가리킨다.
        var sub = Regex.Match(body, Regex.Escape(Squash(ours)) + @"중([^,，]+?)(?:,|$|로서|으로서|인경우|의경우)");
        if (sub.Success && !sub.Groups[1].Value.StartsWith("다음"))
        {
            var subNames = Regex.Split(sub.Groups[1].Value, "및|ㆍ|·");
            if (b.Words.Any(w => subNames.Any(s => s.Length >= 2 && (Squash(w).Contains(s) || s.Contains(Squash(w)) && Squash(w).Length >= 2))))
            { why = $"{ours} 중 {sub.Groups[1].Value}"; return true; }
            why = $"{ours} 중 {sub.Groups[1].Value}만"; return false;
        }
        why = $"용도 조건에 {ours} 있음";
        return true;
    }

    private readonly record struct Explanation(FireMark Mark, bool HasCriteria, bool Explained);

    /// <summary>
    /// 조건 글을 아는 형태로 풀어 이 건물 값과 견준다. 아는 형태: 연면적 N㎡ 이상, (지하층을 포함하는) 층수가 N층 이상, 지하층의 층수·바닥면적 합계,
    /// 바닥면적의 합계, "N층 이상인 층 중에서(으로서) 바닥면적이 M㎡ 이상인 층", "지하층(ㆍ무창층)으로서 바닥면적이 M㎡ 이상인 층",
    /// "지상 1층 및 2층의 바닥면적의 합계". 아는 형태와 이음말("인 것", "경우에는 모든 층" …)을 걷어 낸 뒤 글이 남으면 Explained = false —
    /// 그 줄은 결론 내지 않는다(한 줄에 붙은 다른 조건을 빼먹고 충족이라 하지 않게).
    /// "또는·이거나"로 이은 줄은 토막마다 따로 풀어(토막 안은 모두 충족해야) 하나라도 충족이면 충족, 모두 미충족이면 미충족이다.
    /// </summary>
    private static Explanation Explain(string rest, FireBuilding b, bool useSpecific, out string why)
    {
        // "(지하층ㆍ무창층 또는 4층 이상인 층)으로서 바닥면적이 N㎡ 이상인 층" — 숫자 요건이 층 바닥면적뿐이고 이 건물의 어느 층도 N㎡에 못 미치면
        // 무창층 여부와 관계없이 미충족이다(층별 면적, 또는 지하층 없음 + 지상 층 바닥면적 ≤ 건축면적).
        const string FloorArea = @"바닥면적이([\d,]+(?:\.\d+)?천?[\d]*백?|\d+천\d*백?)㎡이상";
        var per = Regex.Matches(rest, FloorArea).Select(m => CriterionReader.ParseKoreanNumber(m.Groups[1].Value)).OfType<double>().ToList();
        if (per.Count > 0 && !Regex.IsMatch(Regex.Replace(Regex.Replace(rest, FloorArea, ""), @"\d+층이상인층", ""), @"\d"))
        {
            double? maxAny = b.Floors.Count > 0 ? b.Floors.Max(x => x.Area)
                : b.BelowKnown && b.FloorsBelow == 0 && b.MaxFloorArea is double mx ? mx : null;
            if (maxAny is double top && top < per.Min())
            {
                why = $"가장 넓은 층 {(b.Floors.Count > 0 ? "" : "≤ ")}{top:#,0.##}㎡ < {per.Min():#,0}㎡";
                return new(FireMark.미충족, true, true);
            }
        }
        // "건축물의 지하에 차고ㆍ주차장이 설치된 경우로서 …" — 줄 전체의 전제다. 지하층이 없으면 그 경우가 없다("차고 또는 주차장"의 "또는"으로 나누기 전에 본다).
        if (rest.StartsWith("건축물의지하에") && (b.Floors.Count > 0 ? !b.Floors.Any(x => x.Below) : b.BelowKnown && b.FloorsBelow == 0))
        {
            why = "지하층 없음";
            return new(FireMark.미충족, true, true);
        }
        if (!Regex.IsMatch(rest, "이거나|또는")) return ExplainAnd(rest, b, useSpecific, out why);
        var parts = Regex.Split(rest, "이거나|또는").Select(seg => (E: ExplainAnd(seg, b, useSpecific, out var w), W: w)).ToList();
        why = string.Join(" / ", parts.Select(p => p.W).Where(w => w.Length > 0));
        var marks = parts.Select(p => !p.E.Explained && p.E.Mark != FireMark.미충족 ? FireMark.모름 : p.E.HasCriteria ? p.E.Mark : FireMark.모름).ToList();
        var mark = marks.Any(m => m == FireMark.충족) ? FireMark.충족 : marks.All(m => m == FireMark.미충족) ? FireMark.미충족 : FireMark.모름;
        var explained = parts.All(p => p.E.Explained) || mark != FireMark.모름;
        return new(mark, parts.Any(p => p.E.HasCriteria), explained);
    }

    private static Explanation ExplainAnd(string rest, FireBuilding b, bool useSpecific, out string why)
    {
        var s = rest;
        var checks = new List<(bool? Ok, string Why)>();
        var floorsKnown = b.Floors.Count > 0;
        var belowKnown = floorsKnown || b.BelowKnown;
        double? N(string v) => CriterionReader.ParseKoreanNumber(v);
        const string Num = @"([\d,]+(?:\.\d+)?천?[\d]*백?|\d+천\d*백?|\d+천)";
        string Cmp(double a, double v) => a >= v ? "≥" : "<";
        // 지상 한 층 바닥면적의 상한 — 층별 면적을 알면 그 값, 모르면 건축면적.
        double? MaxAbove(int from) => floorsKnown ? b.Floors.Where(x => !x.Below && x.No >= from).Select(x => x.Area).DefaultIfEmpty(0).Max() : b.MaxFloorArea;

        string Take(string pattern, Func<Match, (bool? Ok, string Why)?> eval)
        {
            foreach (Match m in Regex.Matches(s, pattern))
                if (eval(m) is { } r) checks.Add(r);
            return Regex.Replace(s, pattern, " ");
        }

        s = Take(@"지하층을포함하는층수가(\d+)층이상", m =>
        {
            var n = int.Parse(m.Groups[1].Value);
            if (b.FloorsAbove <= 0) return (null, "층수 모름");
            if (!belowKnown) return b.FloorsAbove >= n ? (true, $"지상 {b.FloorsAbove}층 ≥ {n}층") : (null, "지하층 수 모름");
            var t = b.FloorsAbove + b.FloorsBelow;
            return (t >= n, $"지하 포함 {t}층 {Cmp(t, n)} {n}층");
        });
        s = Take(@"지하층의층수가(\d+)층이상", m => !belowKnown ? (null, "지하층 수 모름")
            : (b.FloorsBelow >= int.Parse(m.Groups[1].Value), $"지하 {b.FloorsBelow}층 {Cmp(b.FloorsBelow, int.Parse(m.Groups[1].Value))} {m.Groups[1].Value}층"));
        s = Take(@"지하층(?:의|으로서)바닥면적의합계가" + Num + "㎡이상", m =>
        {
            if (N(m.Groups[1].Value) is not double v) return null;
            if (floorsKnown) { var sum = b.Floors.Where(x => x.Below).Sum(x => x.Area); return (sum >= v, $"지하층 합계 {sum:#,0.##}㎡ {Cmp(sum, v)} {v:#,0}㎡"); }
            if (belowKnown && b.FloorsBelow == 0) return (false, "지하층 없음");
            return (null, "지하층 면적 모름");
        });
        s = Take(@"지상1층및2층의바닥면적의합계가" + Num + "㎡이상", m =>
        {
            if (N(m.Groups[1].Value) is not double v) return null;
            double? sum = floorsKnown ? b.Floors.Where(x => !x.Below && x.No is 1 or 2).Sum(x => x.Area)
                : b.MaxFloorArea is double mx ? mx * Math.Min(2, Math.Max(1, b.FloorsAbove)) : (double?)Math.Min(b.TotalArea, double.MaxValue);
            if (sum is double s12 && s12 < v) return (false, $"지상 1·2층 합계 {(floorsKnown ? "" : "≤ ")}{s12:#,0.##}㎡ < {v:#,0}㎡");
            return floorsKnown ? (true, $"지상 1·2층 합계 {sum:#,0.##}㎡ ≥ {v:#,0}㎡") : (null, "1·2층 바닥면적 모름");
        });
        s = Take(@"(\d+)층이상인층(?:중에서|으로서)바닥면적이" + Num + "㎡이상인층", m =>
        {
            if (N(m.Groups[2].Value) is not double v) return null;
            var fl = int.Parse(m.Groups[1].Value);
            if (b.FloorsAbove > 0 && b.FloorsAbove < fl) return (false, $"지상 {b.FloorsAbove}층 < {fl}층");
            if (MaxAbove(fl) is double mx && (floorsKnown || mx < v))
                return (mx >= v, $"{fl}층 이상 층 중 {v:#,0}㎡ 이상인 층 {(mx >= v ? "있음" : "없음")}{(floorsKnown ? "" : $"(층 바닥면적 ≤ 건축면적 {mx:#,0.##}㎡)")}");
            return (null, "층별 바닥면적 모름");
        });
        s = Take(@"지하층(ㆍ무창층|또는무창층)?으로서바닥면적이" + Num + "㎡이상인층", m =>
        {
            if (N(m.Groups[2].Value) is not double v) return null;
            if (floorsKnown && b.Floors.Any(x => x.Below && x.Area >= v)) return (true, $"지하층 중 {v:#,0}㎡ 이상인 층 있음");
            if (m.Groups[1].Success) return (null, "무창층 여부 모름");
            if (floorsKnown) return (false, $"지하층 중 {v:#,0}㎡ 이상인 층 없음");
            return belowKnown && b.FloorsBelow == 0 ? (false, "지하층 없음") : (null, "지하층 면적 모름");
        });
        s = Take(@"층수가(\d+)층이상", m => b.FloorsAbove <= 0 ? (null, "층수 모름")
            : (b.FloorsAbove >= int.Parse(m.Groups[1].Value), $"지상 {b.FloorsAbove}층 {Cmp(b.FloorsAbove, int.Parse(m.Groups[1].Value))} {m.Groups[1].Value}층"));
        s = Take(@"연면적" + Num + "㎡이상", m => N(m.Groups[1].Value) is double v
            ? (b.TotalArea >= v, $"연면적 {b.TotalArea:#,0.##}㎡ {Cmp(b.TotalArea, v)} {v:#,0}㎡") : null);
        s = Take(@"바닥면적의?합계가" + Num + "㎡이상", m =>
        {
            if (N(m.Groups[1].Value) is not double v) return null;
            var a = useSpecific ? b.UseArea : b.TotalArea;
            return (a >= v, $"바닥면적 합계 {a:#,0.##}㎡ {Cmp(a, v)} {v:#,0}㎡");
        });

        // 이음말을 걷어 낸다 — 남는 글이 있으면 풀지 못한 조건이 있다. 마지막에 홑 조사(은·는·의 …)도 걷는다.
        // "근린생활시설로 사용하는 부분의 바닥면적 합계" — 용도로 쓰는 부분을 가리키는 말도 이음말이다(면적은 위에서 용도 면적으로 견줬다).
        var left = Regex.Replace(s, @"다음의어느하나에해당하는(?:경우에는|것으로한다|것)?|(?:지하층의)?모든층|해당층|해당부분|해당용도로(?:사용되는|쓰는)|(?:으로|로)?사용(?:하는|되는)(?:부분의?)?|이있는경우에는|이있는경우|이있는것|인경우에는|인경우|의경우에는|경우에는|인것|이고|이며|특정소방대상물|건축물|로서|으로서|에는|것|및|[.,:ㆍ·\s]", "");
        left = Regex.Replace(left, @"[은는의인이가을를에로]", "");
        why = string.Join(" · ", checks.Select(c => c.Why));
        var explained = left.Length == 0;
        if (checks.Count == 0) return new(FireMark.해당없음, false, explained);
        var mark = checks.Any(c => c.Ok == false) ? FireMark.미충족 : checks.All(c => c.Ok == true) ? FireMark.충족 : FireMark.모름;
        return new(mark, true, explained);
    }

    /// <summary>분류 이름이 글에 나오는 자리(앞 글자가 한글 낱말의 일부면 다른 낱말). 없으면 -1.</summary>
    private static int MentionAt(string squashed, string category)
    {
        var c = Squash(category);
        var i = squashed.IndexOf(c, StringComparison.Ordinal);
        while (i >= 0)
        {
            if (i == 0 || !IsHangul(squashed[i - 1]) || squashed[i - 1] is '및' or '는' or '은' or '의' or '중' or '나' or '인' or '서' or '른' or '된' or '한' or '와' or '과' or '고' or '며' or '로' or '등') return i;
            i = squashed.IndexOf(c, i + 1, StringComparison.Ordinal);
        }
        return -1;
    }

    /// <summary>
    /// 목 용도 이름이 글에 나오는 자리 — 낱말 경계는 <see cref="MentionAt"/>와 같다. 건물 안 시설을 말하는 경우("내부에 설치된 차고",
    /// "지하에 차고ㆍ주차장이 설치된", "기계장치에 의한 주차시설을 이용하여")는 용도가 아니므로 빼고 다음 자리를 본다.
    /// </summary>
    private static int SubMentionAt(string squashed, string word)
    {
        // 한 곳이라도 건물 안 시설로 쓰였으면("내부에 설치된 차고ㆍ주차장으로서 차고 또는 주차의 용도로 …") 그 글의 같은 낱말은 모두 시설이다.
        int first = -1;
        var i = squashed.IndexOf(word, StringComparison.Ordinal);
        while (i >= 0)
        {
            var before = squashed[..i];
            var after = squashed[(i + word.Length)..];
            var boundary = i == 0 || !IsHangul(squashed[i - 1]) || squashed[i - 1] is '및' or '는' or '은' or '의' or '중' or '나' or '인' or '서' or '른' or '된' or '한' or '와' or '과' or '고' or '며' or '로' or '등' or '에';
            var inside = Regex.IsMatch(before, @"(설치된|부설된|내부에|지하에|에있는)$")
                         || Regex.IsMatch(after, @"^(?:ㆍ[가-힣]+)*(이설치된|가설치된|을이용하여|를이용하여|이있는|가있는|에설치)");
            if (inside) return -1;
            if (boundary && first < 0) first = i;
            i = squashed.IndexOf(word, i + 1, StringComparison.Ordinal);
        }
        return first;
    }

    /// <summary>시설 이름 — "화재안전기준에 따라 소화기구를 설치해야 하는 …" → 소화기구, "누전경보기는 …" → 누전경보기.</summary>
    private static string NameOf(string intro)
    {
        if (Regex.Match(intro, @"^(?:화재안전기준에\s*따라\s*)?(.+?)[을를]\s*설치해야\s*하는") is { Success: true } m) return m.Groups[1].Value.Trim();
        if (Regex.Match(intro, @"^(\S+?)(?:은|는)\s") is { Success: true } n) return n.Groups[1].Value.Trim();
        return intro.Length > 20 ? intro[..20] + "…" : intro;
    }

    private static bool Mentions(string text, string category)
    {
        var t = Squash(text);
        var c = Squash(category);
        var i = t.IndexOf(c, StringComparison.Ordinal);
        // "업무시설"이 "일반업무시설"의 일부로 든 경우 등 앞 글자가 한글이면 다른 낱말이다(근린생활시설 ⊂ 제1종근린생활시설은 예외 — 별표 4엔 없다).
        while (i >= 0)
        {
            if (i == 0 || !IsHangul(t[i - 1]) || t[i - 1] is '및' or '는' or '은' or '의' or '중' or '나' or '된' or '한' or '와' or '과') return true;
            i = t.IndexOf(c, i + 1, StringComparison.Ordinal);
        }
        return false;
    }

    private static string Short(string s, int n = 70) => s.Length <= n ? s : s[..n] + "…";
    private static bool IsHangul(char c) => c >= '가' && c <= '힣';
    internal static string Squash(string s) => Regex.Replace(s ?? "", @"\s", "");
}

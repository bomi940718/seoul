using System.Text.RegularExpressions;
using LawReview.Core.Ai;
using LawReview.Core.LawApi;
using LawReview.Core.Models;

namespace LawReview.Core.Review;

/// <summary>
/// **건축위원회 심의 대상(11-26)** — 건축 조례가 정한 심의사항(서울 제7조①, 안양 제5조②, 대전 제9조①②처럼 조례마다 위치·짜임이 다르다)을
/// 항·호·목·세목 그대로 나무로 읽고, 호·목마다 원문 요건을 이 건물 사실과 견준다.
///
/// <para>요건 읽기(띄어쓰기를 없앤 원문에 건다 — 숫자는 모두 원문에서 읽는다):
/// 용도 이름(별표 1 호 이름·오피스텔 등) · 연면적 "N제곱미터 이상" · "N층 이상" · "N세대(실) 이상" · 그 용도 "바닥면적의 합계가 N제곱미터 이상" ·
/// 굴착·옹벽(지하 N층 이상) · 해체 · 신축·증축 · 공공 시행 · 특별건축구역 · 범주(다중이용 건축물 = 시행령 제2조제17호, 특수구조 건축물 = 제18호,
/// 시가지·특화경관지구, 분양 목적). 건축선 지정·조례 개정·적용 완화 신청·자문·다른 법령·허가권자 인정처럼 건물 사실로 정하지 않는 호는 "신청·지정 사항"으로 따로 적는다.</para>
/// <para>한 호 안의 요건은 모두 맞아야 하고(그리고), 수량 요건끼리("연면적 5,000제곱미터 이상이거나 10층 이상")와 호·목끼리는 하나만 맞으면 된다(또는).
/// 읽지 못한 호가 하나라도 있으면 결론을 내지 않는다(건축사 확인으로 남긴다). 설계 때 정해지는 요건(굴착 깊이·특수구조·세대수·분양 여부)만 남으면 조건부.</para>
/// <para>시행령 제5조의5①4호(다중이용·특수구조 건축물의 구조안전)는 조례와 관계없이 지방건축위원회 심의사항이다 — 조례 판정에 더해 본다.</para>
/// </summary>
public sealed partial class RuleJudge
{
    private enum DK { Skip, Miss, Other, Cond, Unknown, Hit }

    /// <summary>해당·조건 한 건 — 꼬리표(짧은 이름), 원문 요건, 위원회, 근거 문구.</summary>
    private sealed record DItem(string Tag, string Text, string Committee, string Quote);

    private sealed class DR
    {
        public DK Kind;
        public List<DItem> Hits { get; } = new();
        public List<DItem> Conds { get; } = new();
        public List<string> Misses { get; } = new();
        public List<string> Others { get; } = new();

        public static DR Of(DK k) => new() { Kind = k };
        public static DR Hit(string tag, string text, string quote) { var r = Of(DK.Hit); r.Hits.Add(new(tag, text, "", quote)); return r; }
        public static DR Cond(string tag, string text, string quote) { var r = Of(DK.Cond); r.Conds.Add(new(tag, text, "", quote)); return r; }
        public static DR Miss(string why) { var r = Of(DK.Miss); r.Misses.Add(why); return r; }
        public static DR Other(string label) { var r = Of(DK.Other); r.Others.Add(label); return r; }

        public DR Merge(DR o) { Hits.AddRange(o.Hits); Conds.AddRange(o.Conds); Misses.AddRange(o.Misses); Others.AddRange(o.Others); return this; }

        /// <summary>위원회 이름이 비어 있는 항목에 위원회를 붙인다(호 머리 "구 위원회 심의사항").</summary>
        public DR Stamp(string committee)
        {
            for (var i = 0; i < Hits.Count; i++) if (Hits[i].Committee.Length == 0) Hits[i] = Hits[i] with { Committee = committee };
            for (var i = 0; i < Conds.Count; i++) if (Conds[i].Committee.Length == 0) Conds[i] = Conds[i] with { Committee = committee };
            return this;
        }
    }

    /// <summary>모두 맞아야 한다. 하나라도 아니면 아님 — 그 사유만 남긴다.</summary>
    private static DR And(IEnumerable<DR> parts)
    {
        var list = parts.Where(x => x.Kind != DK.Skip).ToList();
        if (list.Count == 0) return DR.Of(DK.Skip);
        var miss = list.Where(x => x.Kind == DK.Miss).ToList();
        if (miss.Count > 0)
        {
            var r = DR.Of(DK.Miss);
            foreach (var m in miss) r.Misses.AddRange(m.Misses);
            foreach (var x in list) r.Others.AddRange(x.Others);   // 호 머리 아래 신청·지정 사항은 남긴다
            return r;
        }
        if (list.Any(x => x.Kind == DK.Unknown)) return DR.Of(DK.Unknown);
        var facts = list.Where(x => x.Kind != DK.Other).ToList();
        if (facts.Count == 0) { var o = DR.Of(DK.Other); foreach (var x in list) o.Others.AddRange(x.Others); return o; }
        var res = DR.Of(facts.All(x => x.Kind == DK.Hit) ? DK.Hit : DK.Cond);
        foreach (var x in list) res.Merge(x);
        // 조건부면 이미 맞은 요건은 조건 설명 안에 있다 — 해당 목록에는 남기지 않는다.
        if (res.Kind == DK.Cond) res.Hits.Clear();
        return res;
    }

    /// <summary>하나만 맞으면 된다. 해당 &gt; 모름 &gt; 조건부 &gt; 신청·지정 사항 &gt; 아님. 아님 사유·신청 사항은 늘 모아 둔다(화면 설명용).</summary>
    private static DR Or(IEnumerable<DR> parts)
    {
        var list = parts.Where(x => x.Kind != DK.Skip).ToList();
        if (list.Count == 0) return DR.Of(DK.Skip);
        var kind = list.Any(x => x.Kind == DK.Hit) ? DK.Hit
            : list.Any(x => x.Kind == DK.Unknown) ? DK.Unknown
            : list.Any(x => x.Kind == DK.Cond) ? DK.Cond
            : list.All(x => x.Kind == DK.Other) ? DK.Other : DK.Miss;
        var r = DR.Of(kind);
        foreach (var x in list)
        {
            if (x.Kind == kind || kind is DK.Miss or DK.Other) { r.Hits.AddRange(x.Hits); r.Conds.AddRange(x.Conds); }
            r.Misses.AddRange(x.Misses);
            r.Others.AddRange(x.Others);
        }
        if (kind == DK.Hit) r.Conds.Clear();
        return r;
    }

    // ── 조문 나무 ─────────────────────────────────────────────────

    private sealed class Node
    {
        public int Level;            // 0 항, 1 호, 2 목, 3 세목, 4 세세목 (머리글은 -1)
        public string Head = "";     // "①", "1.", "가.", "1)", "가)"
        public string Text = "";
        public Node? Parent;
        public List<Node> Kids { get; } = new();
        public string Key => Regex.Replace(Head, @"[.)]", "");
    }

    /// <summary>자치법규 평문 → 항·호·목 나무(<see cref="ArticleText.ForDisplay"/>의 들여쓰기로 단계를 안다).</summary>
    private static Node ClauseTree(string body)
    {
        var root = new Node { Level = -1 };
        var stack = new List<Node> { root };
        foreach (var raw in ArticleText.ForDisplay(ArticleText.StripTags(body)).Split('\n'))
        {
            if (raw.Trim().Length == 0) continue;
            var indent = (raw.Length - raw.TrimStart().Length) / 2;
            var line = raw.Trim();
            var m = Regex.Match(line, @"^(?<h>[①-⑳]|\d+\.|[가-하]\.|\d+\)|[가-하]\))\s*(?<t>.*)$");
            if (!m.Success)
            {
                var last = stack[^1];
                last.Text = (last.Text + " " + line).Trim();
                continue;
            }
            var level = m.Groups["h"].Value[0] is >= '①' and <= '⑳' ? 0 : Math.Min(indent, 4);
            if (level == 0) level = m.Groups["h"].Value[0] is >= '①' and <= '⑳' ? 0 : 1;
            while (stack.Count > 1 && stack[^1].Level >= level) stack.RemoveAt(stack.Count - 1);
            var node = new Node { Level = level, Head = m.Groups["h"].Value, Text = m.Groups["t"].Value.Trim(), Parent = stack[^1] };
            stack[^1].Kids.Add(node);
            stack.Add(node);
        }
        return root;
    }

    /// <summary>괄호 밖 첫 낱말 위치(괄호 안 "다만"은 단서가 아니다).</summary>
    private static int OutsideParens(string s, string word)
    {
        var depth = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] is '(' or '（') depth++;
            else if (s[i] is ')' or '）') depth = Math.Max(0, depth - 1);
            else if (depth == 0 && string.CompareOrdinal(s, i, word, 0, word.Length) == 0) return i;
        }
        return -1;
    }

    private static string StripParens(string s)
    {
        var t = s;
        for (var i = 0; i < 4; i++) t = Regex.Replace(t, @"[(（][^()（）]*[)）]", "");
        return t;
    }

    // ── 건물 사실과 견주기 ─────────────────────────────────────────

    // 건물 사실로 정하지 않는 호(신청·지정·허가권자 인정) — 꼬리표.
    private static readonly (Regex Rx, string Label)[] OtherRx =
    {
        (new(@"조례(」)?의제정|제정ㆍ개정|제정·개정|조례의개정"), "조례 제정·개정"),
        (new(@"건축선의지정"), "건축선 지정(법 제46조②)"),
        (new(@"적용(의)?완화"), "건축법령 적용 완화 신청(법 제5조)"),
        (new(@"리모델링활성화구역"), "리모델링 활성화 구역 지정 자문"),
        (new(@"도시및주거환경정비법|정비사업"), "정비사업(도시 및 주거환경정비법)"),
        (new(@"필요하다고(인정|판단)"), "허가권자가 필요하다고 인정·판단하는 사항"),
        (new(@"다른법령|그밖의법령"), "다른 법령이 정한 심의"),
        (new(@"민원"), "건축 민원"),
    };

    // 별표 1 호 이름보다 좁은 용도 낱말 — 요건에 이 낱말이 있으면 건물 업종에 그 낱말이 있어야 한다.
    private static readonly string[] Terms = { "생활숙박시설", "오피스텔", "지식산업센터", "도시형생활주택", "다중생활시설", "고시원", "아파트" };

    private sealed class DCtx
    {
        public required Node Para;
        public required ProjectInput P;
        public required (bool? Is, string Why, string Quote)? Multi;
        public required string Special;     // 특수구조 건축물 요건(시행령 제2조제18호 원문 요약)
        public Dictionary<Node, DR> Memo { get; } = new();
    }

    private DR Eval(Node n, DCtx c)
    {
        if (c.Memo.TryGetValue(n, out var done)) return done;
        var r = EvalCore(n, c);
        // 호 머리 "시 위원회 심의사항" / "구 위원회 심의사항" — 그 아래 항목은 그 위원회가 심의한다.
        var committee = Regex.Match(n.Text, @"^\s*(?<c>(?:시|구|군|도)\s?위원회)\s*(의)?\s*심의사항");
        if (committee.Success && n.Level >= 0) r.Stamp(committee.Groups["c"].Value);
        c.Memo[n] = r;
        return r;
    }

    private DR EvalCore(Node n, DCtx c)
    {
        var own = n.Text.Trim();
        if (own.StartsWith("삭제")) return DR.Of(DK.Skip);
        var cut = OutsideParens(own, "다만");
        var main = cut > 0 ? own[..cut] : own;
        var proviso = cut > 0 ? own[cut..] : "";
        var full = Sq(main);              // 괄호 포함 — "업무시설(오피스텔)", 범주 괄호
        var bare = Sq(StripParens(main)); // 괄호 뺀 — 수량·신청 사항
        var quote = Quote(own);

        foreach (var (rx, label) in OtherRx)
            if (rx.IsMatch(bare)) return DR.Other(label);

        // 굴착·옹벽은 그 호가 요건 전부다(설계 때 정해지는 굴착 깊이·옹벽 높이).
        if (Regex.IsMatch(bare, "굴착|옹벽|석축|굴토") && n.Kids.Count == 0)
        {
            var below = Regex.Match(bare, @"지하(?<n>\d+)층이상");
            if (below.Success && _f.FloorsBelow >= int.Parse(below.Groups["n"].Value))
                return DR.Hit("지하 굴착", $"지하 {_f.FloorsBelow}층 — {Clip(own)}", quote);
            return DR.Cond("굴착·옹벽 공사", Clip(own), quote);
        }

        var parts = new List<DR>();
        var cats = new List<DR>();

        // 범주 — "심의대상건축물(다중이용건축물, 시가지ㆍ특화경관지구 내의 건축물, 분양을 목적으로 하는 건축물을 말한다)"
        if (full.Contains("다중이용건축물")) cats.Add(MultiDR(c));
        if (full.Contains("특수구조건축물")) cats.Add(DR.Cond("특수구조 건축물", c.Special, quote));
        if (full.Contains("경관지구")) cats.Add(LandscapeDR(full, proviso, c.P, quote));
        var sale = full.Contains("분양");
        var saleKids = sale && Sq(proviso).Contains("분양을목적으로하는건축물의경우에는다음과같은");
        if (sale && !saleKids) cats.Add(DR.Cond("분양 목적", "분양을 목적으로 하는 건축물이면 — " + Clip(own), quote));

        // 용도 — 요건에 용도 이름이 있으면 이 건물이 그 용도여야 한다.
        if (UseGate(full) is { } gate) parts.Add(gate);

        // 수량 — 하나만 맞으면 된다.
        var qty = new List<DR>();
        foreach (Match m in Regex.Matches(bare, @"(?<pre>바닥면적의합계가)?(?<n>[0-9][0-9,.]*[천백만]?)제곱미터이상"))
        {
            if (Num(m.Groups["n"].Value) is not double v) continue;
            var useArea = m.Groups["pre"].Success;
            var have = useArea ? _f.UseArea : _f.TotalArea;
            var label = useArea ? $"{Use} 바닥면적" : "연면적";
            qty.Add(have <= 0 ? DR.Of(DK.Unknown)
                : have >= v ? DR.Hit($"{label} {A(v)}㎡ 이상", $"{label} {A(have)}㎡ ≥ {A(v)}㎡ — {Clip(own)}", quote)
                : DR.Miss($"{label} {A(have)}㎡ < {A(v)}㎡"));
        }
        foreach (Match m in Regex.Matches(bare, @"(?<!지하)(?<!\d)(?<f>\d+)층이상"))
        {
            var f = int.Parse(m.Groups["f"].Value);
            qty.Add(_f.FloorsAbove is int a
                ? a >= f ? DR.Hit($"{f}층 이상", $"지상 {a}층 ≥ {f}층 — {Clip(own)}", quote) : DR.Miss($"지상 {a}층 < {f}층")
                : DR.Cond($"{f}층 이상", $"지상 {f}층 이상이면 — {Clip(own)}", quote));
        }
        foreach (Match m in Regex.Matches(bare, @"(?<!제)(?<n>\d[\d,]*)(?<u>세대|실|호)이상"))
            qty.Add(DR.Cond($"{m.Groups["n"].Value}{m.Groups["u"].Value} 이상", $"{m.Groups["n"].Value}{m.Groups["u"].Value} 이상이면 — {Clip(own)}", quote));
        if (qty.Count > 0) parts.Add(bare.Contains("이고") ? And(qty) : Or(qty));

        // 사업 — 공공 시행 · 해체 · 신축·증축 · 특별건축구역
        if (Regex.IsMatch(bare, @"시또는시가설립한공사|국가,시|지방공사|한국토지주택공사|공공기관|국가또는지방자치단체"))
            parts.Add(c.P.IsPublic ? DR.Cond("공공 시행", Clip(own), quote) : DR.Miss("민간 건축주 — 국가·지방자치단체·공사 시행 아님"));
        if (bare.Contains("해체"))
            parts.Add(c.P.Mode == ProjectMode.용도변경 ? DR.Miss("용도변경 — 건축물 해체 없음")
                : _f.HasExisting == false ? DR.Miss("대지에 기존 건축물 없음(건축물대장) — 해체 없음")
                : DR.Cond("기존 건축물 해체", Clip(own), quote));
        if (Regex.IsMatch(bare, "신축또는증축|신축ㆍ증축|신축·증축"))
            parts.Add(c.P.Mode == ProjectMode.용도변경 ? DR.Miss("용도변경 — 신축·증축 아님") : DR.Of(DK.Hit));
        if (bare.Contains("특별건축구역"))
            parts.Add(c.P.UseZones.Any(z => Sq(z).Contains("특별건축구역"))
                ? DR.Cond("특별건축구역 특례", Clip(own), quote) : DR.Miss("특별건축구역 아님(토지이용계획)"));

        // 다른 목·세목을 가리키는 요건 — "다목에 따른 건축물 중", "제1항제1호사목 1)부터 4)까지"
        if (Regex.Match(bare, @"(?<m>[가-하])목에따른건축물중") is { Success: true } sib
            && n.Parent?.Kids.FirstOrDefault(k => k.Key == sib.Groups["m"].Value) is { } sibling)
            parts.Add(Eval(sibling, c));
        if (Regex.Match(bare, @"제1항제(?<h>\d+)호(?<m>[가-하])목(?<a>\d+)\)부터(?<b>\d+)\)까지") is { Success: true } refm)
        {
            var target = c.Para.Kids.FirstOrDefault(k => k.Key == refm.Groups["h"].Value)?.Kids.FirstOrDefault(k => k.Key == refm.Groups["m"].Value);
            int a = int.Parse(refm.Groups["a"].Value), b = int.Parse(refm.Groups["b"].Value);
            var picked = target?.Kids.Where(k => int.TryParse(k.Key, out var no) && no >= a && no <= b).ToList();
            parts.Add(picked is { Count: > 0 } ? Or(picked.Select(k => Eval(k, c))) : DR.Of(DK.Unknown));
        }

        if (n.Kids.Count > 0)
        {
            var kids = Or(n.Kids.Select(k => Eval(k, c)));
            if (saleKids) cats.Add(And(new[] { DR.Cond("분양 목적", "분양을 목적으로 하는 건축물이면", quote), kids }));
            else parts.Add(kids);
        }
        if (cats.Count > 0) parts.Add(Or(cats));
        return parts.Count == 0 ? DR.Of(DK.Unknown) : And(parts);
    }

    /// <summary>요건 글에 든 용도 이름(별표 1 호 이름 · 좁은 용도 낱말) — 이 건물이 그중 하나인가. 용도 이름이 없으면 null.</summary>
    private DR? UseGate(string full)
    {
        // 법률 이름(「산업집적활성화 및 공장설립에 관한 법률」) 안의 낱말은 용도가 아니다.
        var text = Regex.Replace(full, @"「[^」]*」", "");
        // "업무시설(오피스텔)"은 오피스텔만 — 호 이름 뒤 괄호가 제외가 아니면 그 괄호 낱말로 좁힌다.
        foreach (var cls in _f.ClassNames.Select(Sq).Where(x => x.Length >= 2))
            text = Regex.Replace(text, Regex.Escape(cls) + @"\((?<t>[^()]*)\)", m => m.Groups["t"].Value.Contains("제외") ? m.Value : m.Groups["t"].Value);
        var terms = Terms.Where(t => text.Contains(t)).ToList();
        var rest = terms.Aggregate(text, (s, t) => s.Replace(t, " "));
        var classes = _f.ClassNames.Where(x => Sq(x).Length >= 2 && Regex.IsMatch(rest, $"(?<!종){Regex.Escape(Sq(x))}")).ToList();
        if (terms.Count == 0 && classes.Count == 0) return null;
        var words = _f.Words.Select(Sq).Append(Sq(_f.ClassName)).ToList();
        var ok = terms.Any(t => words.Any(w => w.Contains(t))) || (classes.Count > 0 && Listed(rest));
        var named = string.Join("·", classes.Concat(terms).Distinct());
        return ok ? DR.Of(DK.Hit) : DR.Miss($"{Use} — {named} 아님");
    }

    private static DR MultiDR(DCtx c) => c.Multi switch
    {
        null => DR.Of(DK.Unknown),
        { Is: true } m => DR.Hit("다중이용 건축물", m.Why, m.Quote),
        { Is: false } m => DR.Miss(m.Why),
        var m => DR.Cond("다중이용 건축물", m.Value.Why, m.Value.Quote),
    };

    /// <summary>"시가지ㆍ특화경관지구 내의 건축물" — 토지이용계획에 그 경관지구가 있나. 단서(이면도로·허가권자 판단으로 제외)가 있으면 조건부.</summary>
    private static DR LandscapeDR(string full, string proviso, ProjectInput p, string quote)
    {
        var m = Regex.Match(full, @"(?<n>[가-힣ㆍ·]+?)경관지구");
        var names = m.Success ? m.Groups["n"].Value.Split('ㆍ', '·').Where(x => x.Length > 0).Select(x => x + "경관지구").ToList() : new List<string>();
        var zones = p.UseZones.Select(Sq).ToList();
        var hit = names.FirstOrDefault(nm => zones.Any(z => z.Contains(nm))) ?? (names.Count == 0 ? zones.FirstOrDefault(z => z.Contains("경관지구")) : null);
        if (hit is null) return DR.Miss($"{string.Join("·", names.DefaultIfEmpty("경관지구"))} 아님(토지이용계획)");
        return Sq(proviso).Contains("이면도로")
            ? DR.Cond($"{hit} 단서", $"{hit} 안 — 이면도로에 접하고 허가권자가 미관에 영향이 없다고 판단하면 제외 ({Clip(proviso)})", quote)
            : DR.Hit(hit, $"{hit} 안 건축물(토지이용계획)", quote);
    }

    /// <summary>원문 요건을 화면에 싣는 길이로 — 괄호 단서는 남긴다.</summary>
    private static string Clip(string s)
    {
        var t = Regex.Replace(s.Trim(), @"\s+", " ");
        t = Regex.Replace(t, @"(의\s*설계)?에\s*관한\s*사항\.?$", "");
        return t.Length <= 160 ? t : t[..160] + "…";
    }

    /// <summary>근거 문구 — 호·목 글의 앞부분(원문 그대로, 괄호 앞까지 30자 안팎).</summary>
    private static string Quote(string own)
    {
        var t = Regex.Replace(own.Trim(), @"\s+", " ");
        var p = t.IndexOfAny(new[] { '(', '（', '<' });
        if (p >= 12) t = t[..p];
        return t.Length <= 34 ? t.TrimEnd() : t[..34].TrimEnd();
    }

    /// <summary>
    /// 심의 대상 판정. 조례 조문(법제처 연계로 찾은 심의사항 조문)의 심의사항 항(“…심의사항은 다음 각 호”, “건축조례로 정하는 … 다음 각 호”)을 읽고,
    /// 시행령 제5조의5①4호(다중이용·특수구조 건축물의 구조안전)를 더한다.
    /// </summary>
    private Judgment? Deliberation(Law law, IReadOnlyList<CitedArticle> articles, ProjectInput p)
    {
        var dec = law.Body("건축법 시행령", "5의5");
        const string national = "다중이용 건축물 및 특수구조 건축물의 구조안전에 관한 사항";
        if (!Law.Has(dec, Sq(national))) return null;
        if (p.Mode == ProjectMode.용도변경) return ChangeOfUse(law);
        var ord = articles.FirstOrDefault(a => a.LawName.Contains("조례") && Sq(a.Body).Contains("심의"));
        if (ord is null) return null;

        var root = ClauseTree(ord.Body);
        var paras = root.Kids.Where(k => k.Level == 0).ToList();
        var targets = (paras.Count > 0 ? paras : new List<Node> { root })
            .Where(k => Regex.IsMatch(Sq(k.Text), "다음각호") && Regex.IsMatch(Sq(k.Text), "심의사항|건축조례로정하는|심의대상") && !Sq(k.Text).Contains("생략"))
            .ToList();
        if (targets.Count == 0 || targets.All(t => t.Kids.Count == 0)) return null;

        var ctx = (Node para) => new DCtx { Para = para, P = p, Multi = MultiUse(law, p), Special = SpecialText(law) };
        var results = new List<DR>();
        foreach (var t in targets)
        {
            var c = ctx(t);
            var r = Or(t.Kids.Select(k => Eval(k, c)));
            // 항 머리 "시위원회 심의사항은 …" / "구위원회의 심의사항은 …"(대전).
            var cm = Regex.Match(t.Text, @"(?<c>(?:시|구|군|도)\s?위원회)\s*(의)?\s*심의사항");
            if (cm.Success) r.Stamp(cm.Groups["c"].Value);
            results.Add(r);
        }
        // 시행령 제5조의5①4호 — 다중이용·특수구조 건축물의 구조안전(조례가 범주를 적지 않았어도 지방건축위원회 심의사항).
        var natCtx = ctx(targets[0]);
        var nat = Or(new[] { MultiDR(natCtx), DR.Cond("특수구조 건축물", natCtx.Special, national) });
        var all = Or(results.Append(nat));
        if (all.Kind is DK.Unknown or DK.Skip) return null;
        // 조례가 같은 범주를 위원회와 함께 적었으면(대전 구위원회 제3호 특수구조) 시행령 쪽 같은 항목은 뺀다.
        var namedTags = all.Hits.Concat(all.Conds).Where(x => x.Committee.Length > 0).Select(x => x.Tag).ToHashSet();
        all.Hits.RemoveAll(x => x.Committee.Length == 0 && namedTags.Contains(x.Tag));
        all.Conds.RemoveAll(x => x.Committee.Length == 0 && namedTags.Contains(x.Tag));

        // 위원회가 하나로 정해지면 그 이름("구 위원회"), 여럿이거나 조례가 적지 않았으면 "건축위원회".
        string Committees(IEnumerable<DItem> items)
        {
            var names = items.Select(i => i.Committee.Length > 0 ? i.Committee : "건축위원회").Distinct().ToList();
            return names.Count == 1 ? names[0] : "건축위원회";
        }
        var others = all.Others.Distinct().ToList();
        var othersLine = others.Count > 0 ? $"신청·지정이 있을 때만 심의: {string.Join(" · ", others)}" : "";
        var misses = all.Misses.Distinct().ToList();
        var paraQuote = Quote(targets[0].Text);

        switch (all.Kind)
        {
            case DK.Hit:
            {
                var hits = all.Hits.DistinctBy(h => h.Tag + h.Committee).ToList();
                var lines = hits.Select(h => $"{h.Committee}: {h.Text}").Append(othersLine).Where(s => s.Length > 0);
                return Yes($"{Committees(hits)} 심의 대상", string.Join("\n", lines), hits[0].Quote);
            }
            case DK.Cond:
            {
                // 같은 꼬리표(“굴착·옹벽 공사”)가 여러 호에 있으면 한 줄로 — 원문 요건은 모두 싣는다.
                var conds = all.Conds.GroupBy(x => x.Tag).Select(g => (Tag: g.Key, Items: g.DistinctBy(x => x.Text).ToList())).ToList();
                var tags = string.Join(" · ", conds.Select(g => g.Tag));
                var lines = new List<string>();
                foreach (var g in conds)
                    foreach (var it in g.Items) lines.Add($"조건 — {g.Tag} ({(it.Committee.Length > 0 ? it.Committee : "건축위원회")}): {it.Text}");
                if (misses.Count > 0) lines.Add($"해당 없음: {string.Join(" · ", misses)}");
                if (othersLine.Length > 0) lines.Add(othersLine);
                return Cond($"{tags}에 해당하면 {Committees(all.Conds)} 심의", string.Join("\n", lines), all.Conds[0].Quote);
            }
            default:
            {
                var lines = new List<string> { string.Join(" · ", misses.DefaultIfEmpty("조례 심의사항 요건에 해당 없음")) };
                if (othersLine.Length > 0) lines.Add(othersLine);
                return No(string.Join("\n", lines), paraQuote);
            }
        }
    }

    /// <summary>
    /// 용도변경 — 법 제19조⑦이 용도변경에 준용하는 조문(“제3조, 제5조, … 제14조부터 제16조까지 …”)에 제4조(건축위원회)가 없으면 심의 대상이 아니다.
    /// 제5조(적용의 완화 — 건축위원회 심의)가 들어 있으면 완화를 신청할 때만 심의한다. 원문을 못 읽으면 null.
    /// </summary>
    private static Judgment? ChangeOfUse(Law law)
    {
        var m = Law.Find(law.Body("건축법", "19"), @"용도변경에관하여는(?<list>.+?)의규정과");
        if (!m.Success) return null;
        var list = m.Groups["list"].Value;
        bool Covers(int no) =>
            Regex.Matches(list, @"제(?<a>\d+)조(?!의)(?:제\d+항)?(?:부터제(?<b>\d+)조(?:제\d+항)?까지)?")
                .Any(x => x.Groups["b"].Success
                    ? no >= int.Parse(x.Groups["a"].Value) && no <= int.Parse(x.Groups["b"].Value)
                    : no == int.Parse(x.Groups["a"].Value));
        if (Covers(4)) return null;
        var why = "용도변경 — 건축법 제19조⑦이 용도변경에 준용하는 조문에 제4조(건축위원회) 없음";
        if (Covers(5)) why += "\n신청·지정이 있을 때만 심의: 건축법령 적용 완화 신청(법 제5조)";
        return No(why, "건축물의 용도변경에 관하여는 제3조, 제5조");
    }

    /// <summary>시행령 제2조제18호 특수구조 건축물 — 가목(돌출 N미터)·나목(기둥 간격 N미터)·다목(무량판) 요건을 원문에서 읽어 짧게.</summary>
    private static string SpecialText(Law law)
    {
        var item = Items(law.Body("건축법 시행령", "2")).GetValueOrDefault("18");
        if (item is null) return "특수구조 건축물(시행령 제2조제18호)이면 구조안전 심의";
        var sq = Sq(item);
        var parts = new List<string>();
        if (Regex.Match(sq, @"중심선으로부터(?<n>[0-9.]+)미터이상돌출") is { Success: true } a) parts.Add($"보·차양 등이 외벽 중심선에서 {a.Groups["n"].Value}m 이상 돌출");
        if (Regex.Match(sq, @"기둥과기둥사이의거리.*?가(?<n>[0-9.]+)미터이상인건축물") is { Success: true } b) parts.Add($"기둥 간격 {b.Groups["n"].Value}m 이상");
        if (sq.Contains("무량판구조")) parts.Add("무량판 구조(기준 비율 이상)");
        if (sq.Contains("국토교통부장관이정하여고시하는구조")) parts.Add("국토교통부 고시 구조");
        return $"특수구조 건축물(시행령 제2조제18호 — {string.Join(" · ", parts)})이면 구조안전 심의";
    }
}

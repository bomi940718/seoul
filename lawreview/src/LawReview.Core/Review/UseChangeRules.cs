using System.Globalization;
using System.Text.RegularExpressions;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>시설군 하나 — 건축법 시행령 제14조제5항 각 호. <see cref="Uses"/>는 그 호에 적힌 용도 원문(목).</summary>
public sealed record FacilityGroup(int No, string Name, IReadOnlyList<string> Uses);

/// <summary>
/// 시행령 제14조제4항 단서 — "…에 해당하는 용도로 변경하는 경우는 제외한다". 별표 1의 호·목, 소목("2)"), 괄호 한정("목욕장만 해당한다").
/// </summary>
public sealed record ProcedureExclusion(int ClassNo, string Mark, string? Sub, string? Only)
{
    public string Label => $"별표 1 제{ClassNo}호{Mark}목{Sub}" + (Only is null ? "" : $"({Only}만)");
}

public enum UseChangeKind { 허가, 신고, 기재변경, 기재변경없음, 확인필요 }

/// <summary>
/// 용도변경 절차 판정. <see cref="Verdict"/>는 한 줄(체크리스트 "이 건물" 칸), <see cref="Lines"/>는 펼쳐 보는 산정 과정,
/// <see cref="Excerpt"/>는 판정을 가른 원문 문장.
/// </summary>
public sealed record UseChangeResult(UseChangeKind Kind, string Verdict, IReadOnlyList<string> Lines, string Basis, string Excerpt);

/// <summary>지금 용도(건축물대장 표기)를 별표 1의 호로 읽은 것. 호를 하나로 못 정하면 후보가 여럿이다.</summary>
public sealed record BeforeUse(string RegisterUse, IReadOnlyList<UseClass> Classes);

/// <summary>
/// 용도변경 절차 — 건축법 제19조(허가·신고·기재변경, 사용승인·설계 준용 면적)와 시행령 제14조(시설군·기재변경 면제·제외)
/// 현행 원문을 읽어 판정한다. 시설군 목록·면제 목·면적 기준은 코드에 없다(원문이 바뀌면 따라 바뀐다).
/// </summary>
public sealed class UseChangeRules
{
    /// <summary>건축법 법령ID(시행령은 <see cref="UseCatalog.DecreeId"/>).</summary>
    public const string ActId = "001823";

    public IReadOnlyList<FacilityGroup> Groups { get; init; } = Array.Empty<FacilityGroup>();
    public IReadOnlyList<ProcedureExclusion> Exclusions { get; init; } = Array.Empty<ProcedureExclusion>();
    /// <summary>제14조제4항제1호 "별표 1의 같은 호에 속하는 건축물 상호 간의 용도변경"이 있는가.</summary>
    public bool SameClassExempt { get; init; }
    /// <summary>제14조제4항제2호의 두 호 이름("제1종 근린생활시설", "제2종 근린생활시설"). 없으면 null.</summary>
    public (string A, string B)? NeighborPair { get; init; }
    public bool NeighborPairNeedsZone { get; init; }

    // 법 제19조 원문에서 읽는 것 — 법 조문이 없으면 시설군 비교까지만 한다.
    public bool HasAct { get; init; }
    public double? ApprovalMinArea { get; init; }
    public double? ApprovalExemptBelow { get; init; }
    public double? DesignMinArea { get; init; }

    internal string PermitText { get; init; } = "";
    internal string ReportText { get; init; } = "";
    internal string RegisterText { get; init; } = "";
    internal string SameClassText { get; init; } = "";
    internal string NeighborText { get; init; } = "";
    internal string ExclusionText { get; init; } = "";
    internal string StandardText { get; init; } = "";

    /// <summary>법령 본문(시행령·법)에서 만든다. 시행령 제14조에서 시설군을 못 읽으면 null.</summary>
    public static UseChangeRules? FromLaws(LawText decree, LawText? act) =>
        decree.FindArticle("14") is { } a14 ? Parse(a14.Body, act?.FindArticle("19")?.Body) : null;

    private static readonly Regex GroupLine = new(@"^(\d{1,2})\.\s*(.*?시설군)\s*(.*)$", RegexOptions.Compiled);
    private static readonly Regex ItemLine = new(@"^([가-힣])\.\s*(.+)$", RegexOptions.Compiled);
    private static readonly Regex Amend = new(@"\s*<[^>]*>\s*$", RegexOptions.Compiled);

    public static UseChangeRules? Parse(string decreeArt14, string? actArt19)
    {
        var lines = Lines(decreeArt14);

        // ⑤ 시설군 — "1. 자동차 관련 시설군자동차 관련 시설"처럼 목 없이 호 글에 용도가 붙어 오는 줄도 있다.
        var groups = new List<(int No, string Name, List<string> Uses)>();
        foreach (var l in Paragraph(lines, '⑤'))
        {
            if (GroupLine.Match(l) is { Success: true } g)
            {
                var rest = g.Groups[3].Value.Trim();
                groups.Add((int.Parse(g.Groups[1].Value), g.Groups[2].Value.Trim(), rest.Length > 0 ? new List<string> { rest } : new List<string>()));
            }
            else if (groups.Count > 0 && ItemLine.Match(l) is { Success: true } i && !i.Groups[2].Value.StartsWith("삭제"))
                groups[^1].Uses.Add(i.Groups[2].Value.Trim());
        }
        if (groups.Count == 0) return null;

        // ④ 기재변경 신청을 하지 않는 변경(각 호)과 그 단서(제외되는 변경 후 용도).
        var p4 = Paragraph(lines, '④').ToList();
        var head4 = p4.FirstOrDefault() ?? "";
        var exclusionText = Regex.Match(head4, @"다만,(.+?제외한다)") is { Success: true } ex ? ex.Groups[1].Value.Trim() : "";
        var sameClass = p4.FirstOrDefault(l => l.Contains("같은 호에 속하는 건축물 상호 간")) ?? "";
        var neighbor = p4.FirstOrDefault(l => Regex.IsMatch(l, @"제\d종\s*근린생활시설과\s*제\d종\s*근린생활시설\s*상호 간")) ?? "";
        var pair = Regex.Match(neighbor, @"(제\d종\s*근린생활시설)과\s*(제\d종\s*근린생활시설)\s*상호 간");

        var rules = new UseChangeRules
        {
            Groups = groups.Select(g => new FacilityGroup(g.No, g.Name, g.Uses)).ToList(),
            Exclusions = ParseExclusions(exclusionText),
            SameClassExempt = sameClass.Length > 0,
            SameClassText = sameClass,
            NeighborPair = pair.Success ? (pair.Groups[1].Value, pair.Groups[2].Value) : null,
            NeighborPairNeedsZone = neighbor.Contains("용도제한에 적합한 범위에서"),
            NeighborText = neighbor,
            ExclusionText = exclusionText.Length > 0 ? "다만, " + exclusionText + "." : "",
        };
        if (string.IsNullOrWhiteSpace(actArt19)) return rules;

        // 법 제19조 — ②1호 허가(상위군: 번호가 작은 군) · ②2호 신고(하위군: 번호가 큰 군) · ③ 같은 군은 기재변경 신청 · ⑤⑥ 면적.
        var act = Lines(actArt19);
        var permit = act.FirstOrDefault(l => l.Contains("허가 대상") && l.Contains("상위군") && l.Contains("작은 시설군")) ?? "";
        var report = act.FirstOrDefault(l => l.Contains("신고 대상") && l.Contains("하위군") && l.Contains("큰 시설군")) ?? "";
        var register = Paragraph(act, '③').FirstOrDefault(l => l.Contains("같은 시설군 안에서") && l.Contains("기재내용의 변경을 신청")) ?? "";
        var approval = Paragraph(act, '⑤').FirstOrDefault() ?? "";
        var design = Paragraph(act, '⑥').FirstOrDefault() ?? "";
        return new UseChangeRules
        {
            Groups = rules.Groups, Exclusions = rules.Exclusions, SameClassExempt = rules.SameClassExempt, SameClassText = rules.SameClassText,
            NeighborPair = rules.NeighborPair, NeighborPairNeedsZone = rules.NeighborPairNeedsZone, NeighborText = rules.NeighborText,
            ExclusionText = rules.ExclusionText,
            HasAct = permit.Length > 0 && report.Length > 0 && register.Length > 0,
            PermitText = permit, ReportText = report, RegisterText = register,
            StandardText = Paragraph(act, '①').FirstOrDefault() ?? "",
            ApprovalMinArea = Number(approval, @"바닥면적의 합계가\s*([0-9,.]+)\s*제곱미터 이상인 경우의 사용승인"),
            ApprovalExemptBelow = Number(approval, @"([0-9,.]+)\s*제곱미터 미만으로서 대수선"),
            DesignMinArea = Number(design, @"허가 대상인 경우로서 용도변경하려는 부분의 바닥면적의 합계가\s*([0-9,.]+)\s*제곱미터 이상"),
        };
    }

    private static List<string> Lines(string body) =>
        (body ?? "").Replace("\r", "").Split('\n').Select(l => Amend.Replace(l.Trim(), "")).Where(l => l.Length > 0).ToList();

    /// <summary>"⑤"로 시작하는 줄부터 다음 항 머리(①~⑳) 전까지.</summary>
    private static IEnumerable<string> Paragraph(List<string> lines, char mark)
    {
        var on = false;
        foreach (var l in lines)
        {
            var head = l[0];
            var isPara = head is >= '①' and <= '⑳';
            if (isPara) { if (on) yield break; on = head == mark; }
            if (on) yield return l;
        }
    }

    private static double? Number(string text, string pattern) =>
        Regex.Match(text, pattern) is { Success: true } m
        && double.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>"별표 1 제3호다목(목욕장만 해당한다)ㆍ라목, 같은 표 제4호가목ㆍ…, 같은 표 제7호다목2), …" → 호·목 목록.</summary>
    internal static IReadOnlyList<ProcedureExclusion> ParseExclusions(string text)
    {
        var list = new List<ProcedureExclusion>();
        var cls = 0;
        foreach (Match m in Regex.Matches(text, @"제(\d{1,2})호|([가-힣])목(\d+\))?(?:\(([^)]*?)만\s*해당한다\))?"))
        {
            if (m.Groups[1].Success) { cls = int.Parse(m.Groups[1].Value); continue; }
            if (cls == 0) continue;
            var only = m.Groups[4].Success ? m.Groups[4].Value.Trim() : null;
            list.Add(new ProcedureExclusion(cls, m.Groups[2].Value, m.Groups[3].Success ? m.Groups[3].Value : null, only));
        }
        return list;
    }

    // ── 시설군 찾기 ─────────────────────────────────────────────

    /// <summary>
    /// 별표 1의 호(와 목 글·업종 낱말)가 속하는 시설군. 원문 표기 세 가지를 읽는다:
    /// "제2종 근린생활시설 중 다중생활시설"(그 목만) · "제2종 근린생활시설(다중생활시설은 제외한다)"(그 목 빼고) · "노유자시설(老幼者施設)"(괄호는 이름 아님).
    /// </summary>
    public FacilityGroup? GroupOf(string className, string hint)
    {
        var key = Sq(className);
        var h = Sq(hint);
        foreach (var g in Groups)
            foreach (var u in g.Uses)
            {
                var (cls, only, except) = SplitUse(u);
                if (Sq(cls) != key) continue;
                if (only is not null && !h.Contains(Sq(only))) continue;
                if (except is not null && h.Contains(Sq(except))) continue;
                return g;
            }
        return null;
    }

    internal static (string Class, string? Only, string? Except) SplitUse(string u)
    {
        if (Regex.Match(u, @"^(.+?)\s+중\s+(.+)$") is { Success: true } a) return (a.Groups[1].Value, a.Groups[2].Value, null);
        if (Regex.Match(u, @"^(.+?)\((.+?)(?:은|는)\s*제외한다\)$") is { Success: true } b) return (b.Groups[1].Value, null, b.Groups[2].Value);
        return (Regex.Replace(u, @"\([^)]*\)\s*$", ""), null, null);
    }

    private static string Sq(string s) => Regex.Replace(s ?? "", @"[\s·ㆍ]", "");

    /// <summary>
    /// 대장의 용도 표기를 별표 1의 호로 읽는다. "제2종근린생활시설(사무소)"는 호 이름이 들어 있어 그 호,
    /// "근린생활시설"처럼 호 이름의 일부면 그 낱말이 든 호 모두(제1종·제2종), 업종 낱말이면 원문에 그 낱말이 나오는 목의 호.
    /// </summary>
    public static BeforeUse ReadRegisterUse(UseCatalog catalog, string registerUse)
    {
        var s = Sq(registerUse);
        var contained = catalog.Classes.Where(c => s.Contains(Sq(c.Name))).ToList();
        if (contained.Count > 0)
        {
            var longest = contained.Max(c => Sq(c.Name).Length);
            return new BeforeUse(registerUse, contained.Where(c => Sq(c.Name).Length == longest).ToList());
        }
        var bare = Regex.Replace(s, @"\(.*$", "");
        var partOf = bare.Length >= 2 ? catalog.Classes.Where(c => Sq(c.Name).Contains(bare)).ToList() : new List<UseClass>();
        if (partOf.Count > 0) return new BeforeUse(registerUse, partOf);
        var found = catalog.Search(registerUse);
        var items = found.Exact.Count > 0 ? found.Exact : found.Partial;
        return new BeforeUse(registerUse, items.Select(i => i.ClassNo).Distinct()
            .Select(no => catalog.Classes.First(c => c.No == no)).ToList());
    }

    // ── 판정 ───────────────────────────────────────────────────

    /// <summary>
    /// 지금 용도(대장) → 바꿀 용도(별표 1 목). zoneAllowed는 용도지역 판정(허용이면 true) — 제14조제4항제2호 "용도제한에 적합한 범위에서"에 쓴다.
    /// </summary>
    public UseChangeResult Decide(IReadOnlyList<BeforeUse> before, UseItem after, string? afterKeyword, double? area, bool? zoneAllowed)
    {
        const string basis = "건축법 제19조 · 시행령 제14조";
        var hintAfter = $"{after.Text} {afterKeyword}";
        var ga = GroupOf(after.ClassName, hintAfter);
        var lines = new List<string>();
        if (ga is null)
            return Pending($"바꿀 용도({after.Label})가 시설군 목록(시행령 제14조⑤)에 없음", lines);
        if (before.Count == 0)
            return Pending("지금 용도를 건축물대장에서 찾지 못함 — 동·층을 넣으세요", lines);

        // 지금 용도 — 칸이 여럿이면 모두 같은 군이어야 정한다.
        var gbs = new List<FacilityGroup>();
        foreach (var b in before)
        {
            var gs = b.Classes.Select(c => GroupOf(c.Name, b.RegisterUse)).Distinct().ToList();
            if (b.Classes.Count == 0 || gs.Any(g => g is null) || gs.Count != 1)
                return Pending($"지금 용도 '{b.RegisterUse}'의 시설군을 원문으로 정하지 못함", lines);
            lines.Add($"지금 용도: {b.RegisterUse} → {gs[0]!.Name}(제{gs[0]!.No}호)");
            gbs.Add(gs[0]!);
        }
        if (gbs.Distinct().Count() != 1)
            return Pending("해당 층 칸들의 시설군이 서로 다름 — 칸별로 확인", lines);
        var gb = gbs[0];
        lines.Add($"바꿀 용도: {after.Label} → {ga.Name}(제{ga.No}호)");

        if (!HasAct)
            return new UseChangeResult(UseChangeKind.확인필요, $"{gb.Name} → {ga.Name}", lines, basis,
                "건축법 제19조 원문을 받지 못해 허가·신고 구분을 하지 않음");

        if (ga.No != gb.No)
        {
            var permit = ga.No < gb.No;
            lines.Add(permit
                ? $"시설군 번호 {gb.No} → {ga.No}: 작은 번호(상위군) → 허가 (법 제19조②1호)"
                : $"시설군 번호 {gb.No} → {ga.No}: 큰 번호(하위군) → 신고 (법 제19조②2호)");
            AddAreaLines(lines, permit, area);
            lines.Add("변경하려는 용도의 건축기준에 맞아야 함 (법 제19조①)");
            return new UseChangeResult(permit ? UseChangeKind.허가 : UseChangeKind.신고,
                $"{(permit ? "허가" : "신고")} — {gb.Name} → {ga.Name}", lines, basis, permit ? PermitText : ReportText);
        }

        // 같은 시설군 — 기재변경 신청(법 제19조③). 단, 시행령 제14조④ 각 호면 신청하지 않고, 그 단서의 용도로 바꾸면 다시 신청.
        lines.Add($"같은 시설군({ga.Name}) → 건축물대장 기재내용 변경 신청 (법 제19조③)");
        var excl = Exclusions.FirstOrDefault(e => e.ClassNo == after.ClassNo && e.Mark == after.Mark);
        if (excl is not null)
        {
            if (excl.Sub is not null)
            {
                lines.Add($"바꿀 용도가 {excl.Label}이면 기재변경 신청 대상 (시행령 제14조④ 단서) — 소목은 원문으로 정하지 못함");
                return new UseChangeResult(UseChangeKind.확인필요, $"기재변경 신청 여부 확인 — {excl.Label} 해당 여부", lines, basis, ExclusionText);
            }
            var applies = excl.Only is null || excl.Only.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Any(w => Sq(hintAfter).Contains(Sq(w)));
            if (applies)
            {
                lines.Add($"바꿀 용도가 {excl.Label} → 면제하지 않음 (시행령 제14조④ 단서)");
                return new UseChangeResult(UseChangeKind.기재변경, $"대장 기재변경 신청 — 같은 {ga.Name}", lines, basis, ExclusionText);
            }
        }

        // 대장 표기가 "근린생활시설"처럼 호가 갈려도(제1종·제2종) 결론이 같으면 정한다.
        var outcomes = before.SelectMany(b => b.Classes).Select(c => ExemptBy(c, after, zoneAllowed)).Distinct().ToList();
        if (outcomes.Select(o => o.Kind).Distinct().Count() != 1)
            return Pending($"지금 용도가 별표 1의 어느 호인지 갈림 — 호에 따라 기재변경 신청 여부가 다름", lines, UseChangeKind.확인필요, ga.Name);
        var (kind, _, text) = outcomes[0];
        lines.AddRange(outcomes.Select(o => o.Why).Where(w => w.Length > 0));
        var how = outcomes.Count > 1 ? "제1종·제2종 근린생활시설 어느 쪽이든"
            : text == SameClassText ? $"같은 호(제{after.ClassNo}호)" : "제1종·제2종 근린생활시설 상호 간";
        return kind switch
        {
            UseChangeKind.기재변경없음 => new UseChangeResult(kind, $"기재변경 신청 없음 — {how}", lines, basis, text),
            UseChangeKind.확인필요 => new UseChangeResult(kind, "기재변경 신청 여부 확인 — 용도제한 적합 여부", lines, basis, text),
            _ => new UseChangeResult(UseChangeKind.기재변경, $"대장 기재변경 신청 — 같은 {ga.Name}", lines, basis, RegisterText),
        };
    }

    private (UseChangeKind Kind, string Why, string Text) ExemptBy(UseClass before, UseItem after, bool? zoneAllowed)
    {
        if (SameClassExempt && before.No == after.ClassNo)
            return (UseChangeKind.기재변경없음, $"별표 1의 같은 호(제{after.ClassNo}호) 상호 간 → 신청 없음 (시행령 제14조④1호)", SameClassText);
        if (NeighborPair is { } p
            && ((Sq(before.Name) == Sq(p.A) && Sq(after.ClassName) == Sq(p.B)) || (Sq(before.Name) == Sq(p.B) && Sq(after.ClassName) == Sq(p.A))))
        {
            if (!NeighborPairNeedsZone || zoneAllowed == true)
                return (UseChangeKind.기재변경없음, "제1종·제2종 근린생활시설 상호 간, 용도지역 허용 → 신청 없음 (시행령 제14조④2호)", NeighborText);
            return (UseChangeKind.확인필요, "제1종·제2종 근린생활시설 상호 간 — 용도제한에 적합해야 신청 없음 (시행령 제14조④2호)", NeighborText);
        }
        return (UseChangeKind.기재변경, "", RegisterText);
    }

    private void AddAreaLines(List<string> lines, bool permit, double? area)
    {
        if (area is not double a)
        {
            lines.Add("바꾸는 면적을 넣으면 사용승인·설계 준용 여부를 봅니다 (법 제19조⑤⑥)");
            return;
        }
        if (ApprovalMinArea is double min)
        {
            if (a >= min)
            {
                var exempt = ApprovalExemptBelow is double below && a < below
                    ? $" — 단, {below:#,0.##}㎡ 미만이고 대수선 공사가 없으면 제외" : "";
                lines.Add($"바닥면적 {a:#,0.##}㎡ ≥ {min:#,0.##}㎡ → 사용승인 (법 제19조⑤, 제22조 준용){exempt}");
            }
            else lines.Add($"바닥면적 {a:#,0.##}㎡ < {min:#,0.##}㎡ → 사용승인 준용 대상 아님 (법 제19조⑤)");
        }
        if (permit && DesignMinArea is double d && a >= d)
            lines.Add($"바닥면적 {a:#,0.##}㎡ ≥ {d:#,0.##}㎡ → 설계에 제23조(건축물의 설계) 준용 (법 제19조⑥)");
    }

    private static UseChangeResult Pending(string why, List<string> lines, UseChangeKind kind = UseChangeKind.확인필요, string? group = null) =>
        new(kind, group is null ? why : $"{group} 안 — {why}", lines, "건축법 제19조 · 시행령 제14조", "");
}

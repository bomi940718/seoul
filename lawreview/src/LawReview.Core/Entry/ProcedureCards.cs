using System.Text.RegularExpressions;
using LawReview.Core.LandUse;
using LawReview.Core.LawApi;
using LawReview.Core.Review;

namespace LawReview.Core.Entry;

/// <summary>절차 줄에 쓰는 현행 원문 조문 본문. 못 받은 것은 null — 그 줄은 정하지 않는다.</summary>
public sealed record ProcedureTexts(string? Design23 = null, string? Forms12_2 = null, string? Demolish30 = null, string? Demolish31 = null,
    string? Violation79 = null)
{
    public const string ActId = "001823";        // 건축법
    public const string RuleId = "006191";       // 건축법 시행규칙
    public const string ManageActId = "013478";  // 건축물관리법

    public static ProcedureTexts From(LawText? act, LawText? rule, LawText? manage) => new(
        act?.FindArticle("23")?.Body, rule?.FindArticle("12의2")?.Body,
        manage?.FindArticle("30")?.Body, manage?.FindArticle("31")?.Body, act?.FindArticle("79")?.Body);
}

/// <summary>
/// 건축주·중개사가 묻는 절차(11-25 사용자 목록 2·4·5·6) — 모두 현행 원문에서 읽은 숫자·문구로만 정한다.
/// <list type="bullet">
/// <item>지금 용도 → 바꿀 용도 (대장 층별 개요 → 건축법 시행령 별표 1, 시설군은 제14조⑤)</item>
/// <item>허가·신고 때 낼 서류 (건축법 시행규칙 제12조의2①②)</item>
/// <item>건축사 설계가 필요한가 — 직접 할 수 있나 (용도변경: 법 제19조⑥, 신축·증축: 법 제23조①과 단서)</item>
/// <item>기존 건물 해체 — 허가·신고, 해체계획서, 해체공사감리 (건축물관리법 제30조·제31조)</item>
/// </list>
/// </summary>
public static class ProcedureCards
{
    private const string G = EntryCards.G절차;

    // ── 지금 용도 → 바꿀 용도 ─────────────────────────────────────
    public static JudgmentCard ChangeFromTo(EntryFacts f)
    {
        const string id = "change";
        const string title = "지금 용도 → 바꿀 용도";
        const string law = "건축물대장 · 건축법 시행령 별표 1 · 제14조";
        var after = f.Classification?.Result;
        var before = f.Before ?? Array.Empty<BeforeUse>();
        if (after is null)
            return new(id, title, CardStatus.확인필요, "바꿀 용도를 별표 1의 목으로 분류해야 정함", Group: G, Law: law);
        if (before.Count == 0)
            return new(id, title, CardStatus.확인필요, $"대장에서 해당 동·층 용도를 찾지 못함 → {after.ClassName}", Group: G, Law: law);

        var regUses = string.Join(", ", before.Select(b => b.RegisterUse).Distinct());
        var classes = before.SelectMany(b => b.Classes).Select(c => c.Name).Distinct().ToList();
        var lines = new List<string> { $"대장 층별 개요(지금 용도): {regUses}" };
        if (classes.Count > 0) lines.Add($"별표 1의 호: {string.Join(" 또는 ", classes)}");
        lines.Add($"바꿀 용도: {after.Label}");
        string? fromGroup = null, toGroup = null;
        if (f.ChangeRules is { } rules)
        {
            var bg = classes.Select(c => rules.GroupOf(c, regUses)).Where(g => g is not null).Select(g => g!).DistinctBy(g => g.No).ToList();
            var ag = rules.GroupOf(after.ClassName, f.Use);
            if (bg.Count == 1) fromGroup = $"{bg[0].Name}({bg[0].No})";
            if (ag is not null) toGroup = $"{ag.Name}({ag.No})";
            if (fromGroup is not null && toGroup is not null) lines.Add($"시설군(시행령 제14조⑤): {fromGroup} → {toGroup}");
        }
        var known = classes.Count == 1;
        return new(id, title, known ? CardStatus.분류 : CardStatus.확인필요,
            $"{regUses} → {after.ClassName}" + (f.Use.Trim().Length > 0 && !after.ClassName.Contains(f.Use.Trim()) ? $"({f.Use.Trim()})" : ""),
            string.Join("\n", lines), "건축물대장 층별 개요 · 건축법 시행령 [별표 1] · 제14조제5항",
            NeedsArchitect: !known, Group: G, Law: law,
            Result: known ? $"{classes[0]} → {after.ClassName}" : "");
    }

    // ── 허가·신고 때 낼 서류 ───────────────────────────────────────
    /// <param name="procedureStatus">절차 줄의 결론(허가·신고·기재변경·신청 없음·확인 필요).</param>
    public static JudgmentCard Documents(ProcedureTexts? t, string procedureStatus)
    {
        const string id = "documents";
        const string title = "허가·신고 때 낼 서류";
        const string law = "건축법 시행규칙 제12조의2";
        if (procedureStatus is CardStatus.기재변경 or CardStatus.신청없음)
            return new(id, title, CardStatus.해당없음, "용도변경 허가·신고 대상이 아님", Group: G, Law: law, NeedsArchitect: false,
                Result: procedureStatus == CardStatus.기재변경 ? "허가·신고 서류 없음(대장 기재변경 신청)" : "허가·신고 서류 없음");
        if (procedureStatus is not (CardStatus.허가 or CardStatus.신고))
            return new(id, title, CardStatus.확인필요, "허가·신고가 정해지면 원문 서류를 보입니다", Group: G, Law: law);
        if (t?.Forms12_2 is not { } body)
            return new(id, title, CardStatus.확인필요, "건축법 시행규칙 제12조의2 원문을 받지 못함", Group: G, Law: law);

        var p1 = Paragraph(body, '①');
        var joined = string.Join(" ", p1);
        var permit = procedureStatus == CardStatus.허가;
        var form = Regex.Match(joined, permit ? @"허가를 받으려는 자는 (별지 \S+서식의 .+?신청서)" : @"신고를 하려는 자는 (별지 \S+서식의 .+?신고서)");
        var items = p1.Where(l => Regex.IsMatch(l, @"^\d+\.\s")).ToList();
        if (!form.Success || items.Count == 0)
            return new(id, title, CardStatus.확인필요, "제12조의2제1항에서 서식·첨부 서류를 읽지 못함", Group: G, Law: law, Excerpt: string.Join("\n", p1));
        var lines = new List<string> { $"{(permit ? "허가 신청서" : "신고서")}: {form.Groups[1].Value}" };
        lines.AddRange(items.Select(i => "첨부 " + i));
        if (Paragraph(body, '②').FirstOrDefault() is { } p2 && p2.Contains("변경 전의 평면도"))
            lines.Add("변경 전 평면도는 허가권자가 건축물대장·전산자료로 확인 — 확인할 수 없으면 제출 (제2항)");
        return new(id, title, CardStatus.적용, $"{(permit ? "허가 신청서" : "신고서")} + 첨부 {items.Count}가지 (변경 후 평면도 등)",
            string.Join("\n", lines), $"{law}제1항·제2항", string.Join("\n", p1), NeedsArchitect: false, Group: G, Law: law,
            Result: $"{(permit ? "허가 신청서" : "신고서")} + 도서 {items.Count}가지");
    }

    // ── 건축사 설계 — 직접 할 수 있나 ────────────────────────────────
    public static JudgmentCard Designer(EntryFacts f, ProcedureTexts? t, string? procedureStatus)
    {
        const string id = "designer";
        const string title = "건축사 설계가 필요한가";
        if (f.Work == EntryWork.용도변경)
        {
            const string law = "건축법 제19조제6항 · 제23조";
            if (procedureStatus == CardStatus.신고)
                return new(id, title, CardStatus.해당없음, "신고 — 설계(제23조) 준용은 허가 대상만(제19조⑥)",
                    "평면도·도서는 갖춰야 합니다(시행규칙 제12조의2)", law, NeedsArchitect: false, Group: G, Law: law,
                    Result: "건축사 설계 의무 없음");
            if (procedureStatus is CardStatus.기재변경 or CardStatus.신청없음)
                return new(id, title, CardStatus.해당없음, "허가·신고 대상 아님", Group: G, Law: law, NeedsArchitect: false, Result: "건축사 설계 의무 없음");
            if (procedureStatus != CardStatus.허가 || f.ChangeRules?.DesignMinArea is not double min)
                return new(id, title, CardStatus.확인필요, "허가·신고와 제19조⑥ 면적 기준이 정해져야 정함", Group: G, Law: law);
            if (f.Area is not double a)
                return new(id, title, CardStatus.확인필요, $"허가 — 바꾸는 면적이 {min:#,0.##}㎡ 이상이면 건축사 설계(제19조⑥)", Group: G, Law: law);
            var need = a >= min;
            return new(id, title, need ? CardStatus.적용 : CardStatus.해당없음,
                $"허가 · {a:#,0.##}㎡ {(need ? "≥" : "<")} {min:#,0.##}㎡ → {(need ? "제23조 준용: 건축사가 설계" : "제23조 준용 안 함")}",
                need ? "설계는 건축사가 하고 설계도서에 서명날인합니다(제23조①③)" : "평면도·도서는 갖춰야 합니다(시행규칙 제12조의2)",
                law, NeedsArchitect: false, Group: G, Law: law, Result: need ? "건축사 설계 필요" : "건축사 설계 의무 없음");
        }

        const string law2 = "건축법 제23조";
        if (t?.Design23 is not { } body)
            return new(id, title, CardStatus.확인필요, "건축법 제23조 원문을 받지 못함", Group: G, Law: law2);
        var p1 = Paragraph(body, '①');
        var main = p1.FirstOrDefault() ?? "";
        if (!main.Contains("건축사가 아니면 할 수 없다"))
            return new(id, title, CardStatus.확인필요, "제23조제1항 문구가 바뀜 — 건축사 확인", Group: G, Law: law2, Excerpt: string.Join("\n", p1));
        var small = Regex.Match(string.Join(" ", p1), @"바닥면적의 합계가 (\d[\d,]*)제곱미터 미만인 증축");
        if (f.Work == EntryWork.증축 && small.Success && f.Area is double add
            && CriterionReader.ParseKoreanNumber(small.Groups[1].Value) is double lim && add < lim)
            return new(id, title, CardStatus.해당없음, $"증축 {add:#,0.##}㎡ < {lim:#,0.##}㎡ → 제23조① 단서 제1호", string.Join("\n", p1.Skip(1)),
                $"{law2}제1항 단서 제1호", string.Join("\n", p1), NeedsArchitect: false, Group: G, Law: law2, Result: "건축사 설계 의무 없음");
        return new(id, title, CardStatus.적용,
            $"{f.Work} — 허가·신고 대상 건축물의 설계는 건축사가 함(제23조①)",
            "단서(85㎡ 미만 증축·개축·재축, 200㎡ 미만·3층 미만 대수선, 대통령령으로 정하는 건축물)에 드는지는 건축사 확인\n" + string.Join("\n", p1.Skip(1)),
            $"{law2}제1항", string.Join("\n", p1), NeedsArchitect: false, Group: G, Law: law2, Result: "건축사 설계 필요");
    }

    // ── 기존 건물 해체 (신축) ───────────────────────────────────────
    public static JudgmentCard? Demolition(EntryFacts f, ProcedureTexts? t)
    {
        if (f.Work != EntryWork.신축 || f.Register is not { HasBuildings: true } reg) return null;
        const string id = "demolition";
        const string title = "기존 건물 해체";
        const string law = "건축물관리법 제30조 · 제31조";
        if (t?.Demolish30 is not { } body)
            return new(id, title, CardStatus.확인필요, "대장에 건물이 있음 — 건축물관리법 제30조 원문을 받지 못함", Group: G, Law: law);

        var p1 = Paragraph(body, '①');
        var j = string.Join(" ", p1);
        double? Num(string pattern) => Regex.Match(j, pattern) is { Success: true } m ? CriterionReader.ParseKoreanNumber(m.Groups[1].Value) : null;
        var maxArea = Num(@"연면적 (\d[\d,]*)제곱미터 미만");
        var maxHeight = Num(@"높이가 (\d[\d,.]*)미터 미만");
        var maxFloors = Num(@"(\d+)개 층 이하");
        if (maxArea is null || maxHeight is null || maxFloors is null)
            return new(id, title, CardStatus.확인필요, "제30조①제2호 신고 요건을 원문에서 읽지 못함", Group: G, Law: law, Excerpt: string.Join("\n", p1));

        var lines = new List<string>();
        bool? allSmall = true;
        foreach (var b in reg.Buildings)
        {
            var name = b.DongName is { Length: > 0 } d ? d : b.MainUse;
            var floors = b.FloorsAbove + b.FloorsBelow;
            var aOk = b.GrossFloorArea is double ga ? ga < maxArea : (bool?)null;
            var hOk = b.Height is double h && h > 0 ? h < maxHeight : (bool?)null;
            var fOk = floors > 0 ? floors <= maxFloors : (bool?)null;
            lines.Add($"{name}: 연면적 {b.GrossFloorArea?.ToString("#,0.##") ?? "?"}㎡ {(aOk == false ? "≥" : "<")} {maxArea:#,0}㎡ · " +
                      $"높이 {(b.Height is double hh && hh > 0 ? hh.ToString("0.##") : "?")}m {(hOk == false ? "≥" : "<")} {maxHeight:0.##}m · " +
                      $"지상 {b.FloorsAbove}+지하 {b.FloorsBelow} = {floors}개 층 {(fOk == false ? ">" : "≤")} {maxFloors:0}개 층");
            if (aOk == false || hOk == false || fOk == false) allSmall = false;
            else if (aOk is null || hOk is null || fOk is null) allSmall = allSmall == false ? false : null;
        }

        var plan4 = Regex.IsMatch(body, @"④[^⑤]*건축사사무소개설신고");
        var plan5 = Regex.IsMatch(body, @"⑤[^⑥]*건축사사무소개설신고");
        var supervise = t.Demolish31 is { } s31 && s31.Contains("해체공사감리자");
        var cond2 = Paragraph(body, '②').Count > 0;
        if (allSmall == false)
        {
            lines.Add("→ 제30조①제2호 신고 요건(연면적·높이·층수 모두)에 들지 않음 → 해체 허가");
            if (plan4) lines.Add("해체계획서: 건축사사무소 또는 건축구조 등 기술사사무소가 작성·서명날인 (제30조④)");
            if (supervise) lines.Add("해체공사감리자: 허가권자가 지정해 감리 (제31조①)");
            return new(id, title, CardStatus.허가, $"대장에 건물 {reg.Buildings.Count}동 — 해체 허가 대상", string.Join("\n", lines),
                $"{law}", string.Join("\n", p1), NeedsArchitect: false, Group: G, Law: law,
                Result: supervise ? "해체 허가 + 해체공사감리" : "해체 허가");
        }
        if (allSmall == true)
        {
            lines.Add("→ 제30조①제2호 신고 요건 모두 충족 → 해체 신고(신고하면 허가 받은 것으로 봄)");
            if (plan5) lines.Add("해체계획서: 건축사·기술사가 검토·서명날인 (제30조⑤)");
            if (cond2) lines.Add("다만 주변에 조례로 정한 시설(버스 정류장·도시철도 출입구·횡단보도 등)·도로가 있으면 허가 (제30조②) — 건축사 확인");
            return new(id, title, CardStatus.신고, $"대장에 건물 {reg.Buildings.Count}동 — 해체 신고 대상(조례 조건 확인)", string.Join("\n", lines),
                $"{law}", string.Join("\n", p1), NeedsArchitect: cond2, Group: G, Law: law, Result: "해체 신고");
        }
        lines.Add("대장에 높이·층수가 비어 있어 신고 요건을 다 견주지 못함");
        return new(id, title, CardStatus.확인필요, $"대장에 건물 {reg.Buildings.Count}동 — 해체 허가·신고 건축사 확인", string.Join("\n", lines),
            law, string.Join("\n", p1), Group: G, Law: law);
    }

    /// <summary>조문 본문에서 한 항(①…)의 줄들 — 그 항 첫 줄부터 다음 항 앞까지(호 줄 포함).</summary>
    internal static IReadOnlyList<string> Paragraph(string body, char mark)
    {
        var lines = body.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var start = lines.FindIndex(l => l.StartsWith(mark));
        if (start < 0) return Array.Empty<string>();
        var list = new List<string> { lines[start].TrimStart(mark).Trim() };
        for (var i = start + 1; i < lines.Count && !(lines[i][0] >= '①' && lines[i][0] <= '⑳'); i++) list.Add(lines[i]);
        return list;
    }
}

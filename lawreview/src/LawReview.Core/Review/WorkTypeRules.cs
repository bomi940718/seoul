using System.Globalization;
using System.Text.RegularExpressions;
using LawReview.Core.LawApi;
using LawReview.Core.Models;

namespace LawReview.Core.Review;

/// <summary>업무 유형 판정 한 줄. <paramref name="Result"/> = 허가 · 신고 · 조건부 · 건축사 설계 · 설계 의무 없음 · 확인 필요 · 해당 없음.</summary>
/// <param name="Why">이 사업 값과 원문 요건을 견준 한 줄</param>
/// <param name="Where">근거 위치 “건축법 제14조제1항제1호”</param>
/// <param name="Quote">근거 원문(그 호 그대로)</param>
public sealed record WorkLine(string Result, string Why, string Where, string Quote);

/// <summary>업무 유형 카드: 정의(원문) · 허가/신고 · 건축사 설계 · 덧붙일 원문.</summary>
public sealed record WorkTypeView(string Mode, IReadOnlyList<(string Where, string Text)> Definition, WorkLine Procedure,
    WorkLine Design, IReadOnlyList<(string Where, string Text)> Notes);

/// <summary>
/// 업무 유형 9종(6단계 6-A) — 신축·증축·개축·재축·이전(건축법 제2조제1항제8호 "건축"), 대수선(제9호), 리모델링(제10호),
/// 용도변경(제19조), 실내건축(제52조의2). 정의·허가/신고(법 제11조①·제14조①, 영 제11조)·건축사 설계(법 제23조①, 영 제18조)를
/// 모두 현행 원문에서 읽는다. 숫자(85㎡ · 200㎡ · 3층 · 10분의 1 · 100㎡ · 3m · 500㎡)는 코드에 없다.
/// 이 사업 값으로 갈리지 않으면(개축 부분 면적·수선 내용처럼 설계 때 정해지는 것) 조건부로 원문 요건을 적는다.
/// </summary>
public static class WorkTypeRules
{
    public const string ActId = "001823";      // 건축법
    public const string DecreeId = "002118";   // 건축법 시행령

    /// <summary>법 제2조제1항제8호 "건축"에 드는 행위 — 제14조①1·2·5호(건축 신고)가 받는다.</summary>
    private static readonly ProjectMode[] Building = { ProjectMode.신축, ProjectMode.증축, ProjectMode.개축, ProjectMode.재축, ProjectMode.이전 };

    public static WorkTypeView Evaluate(LawText act, LawText decree, ProjectInput p)
    {
        var defs = Definition(act, decree, p.Mode);
        var a14 = Lines(act.FindArticle("14")?.Body);
        var d11 = Lines(decree.FindArticle("11")?.Body);
        var a23 = Lines(act.FindArticle("23")?.Body);
        var d18 = Lines(decree.FindArticle("18")?.Body);
        var f = Facts.Of(p);
        var notes = new List<(string, string)>();
        var procedure = Procedure(p, f, a14, d11, notes);
        var design = Design(p, f, procedure, a23, d18, notes);
        if (p.Mode == ProjectMode.실내건축) notes.AddRange(InteriorNotes(act, decree));
        return new WorkTypeView(p.Mode.ToString(), defs, procedure, design, notes);
    }

    // ── 정의 ─────────────────────────────────────────────────────

    private static IReadOnlyList<(string, string)> Definition(LawText act, LawText decree, ProjectMode mode)
    {
        var list = new List<(string, string)>();
        var a2 = Lines(act.FindArticle("2")?.Body);
        var d2 = Lines(decree.FindArticle("2")?.Body);
        switch (mode)
        {
            case ProjectMode.신축 or ProjectMode.증축 or ProjectMode.개축 or ProjectMode.재축 or ProjectMode.이전:
                if (Item(a2, "\"건축\"이란") is { } b) list.Add(("건축법 제2조제1항제8호", b.Text));
                if (Item(d2, $"\"{mode}\"이란", withSub: true) is { } d) list.Add(($"건축법 시행령 제2조제{d.No}호", d.Text));
                break;
            case ProjectMode.대수선:
                if (Item(a2, "\"대수선\"이란") is { } m) list.Add(("건축법 제2조제1항제9호", m.Text));
                if (decree.FindArticle("3의2") is { } r) list.Add(("건축법 시행령 제3조의2", string.Join("\n", Lines(r.Body))));
                break;
            case ProjectMode.리모델링:
                if (Item(a2, "\"리모델링\"이란") is { } rm) list.Add(("건축법 제2조제1항제10호", rm.Text));
                break;
            case ProjectMode.용도변경:
                if (act.FindArticle("19") is { } u) list.Add(("건축법 제19조제1항", Lines(u.Body).FirstOrDefault(l => l.StartsWith('①')) ?? ""));
                break;
            case ProjectMode.실내건축:
                if (Item(a2, "\"실내건축\"이란") is { } ia) list.Add(($"건축법 제2조제1항제{ia.No}호", ia.Text));
                if (act.FindArticle("52의2") is { } ib) list.Add(("건축법 제52조의2제1항", Lines(ib.Body).FirstOrDefault(l => l.StartsWith('①')) ?? ""));
                break;
        }
        return list;
    }

    // ── 허가·신고 ─────────────────────────────────────────────────

    private static WorkLine Procedure(ProjectInput p, Facts f, List<string> a14, List<string> d11, List<(string, string)> notes)
    {
        const string permitWhere = "건축법 제11조제1항";
        if (p.Mode == ProjectMode.용도변경)
            return new("해당 없음", "용도변경은 법 제19조(시설군)로 허가·신고·기재변경을 정한다 — 「용도변경」 절차 줄", "건축법 제19조", "");
        if (p.Mode == ProjectMode.실내건축)
            return new("해당 없음", "실내건축은 법 제11조·제14조의 행위(건축·대수선)가 아니다 — 공사에 대수선(영 제3조의2)이 있으면 대수선 절차",
                "건축법 제2조제1항제8호·제9호", "");
        if (a14.Count == 0) return new("확인 필요", "건축법 제14조 원문을 받지 못함", "건축법 제14조", "");

        var h1 = Ho(a14, 1); var h2 = Ho(a14, 2); var h3 = Ho(a14, 3); var h4 = Ho(a14, 4);
        var p2 = Paragraph(d11, '②'); var p3 = Paragraph(d11, '③');
        var conds = new List<WorkLine>();

        // 리모델링(법 제2조①10호) = 대수선 또는 일부 증축·개축 — 행위마다 신고 요건이 다르다(제1호 증축·개축, 제3·4호 대수선).
        if (p.Mode == ProjectMode.리모델링)
            return new("조건부",
                $"리모델링은 대수선·일부 증축·개축 행위마다 신고 요건을 본다 — 증축 바닥면적 합계 {f.WorkArea:#,##0.##}㎡(제1호 기준 {Rx(h1, @"(?<a>[\d,]+)제곱미터 이내")?.Groups["a"].Value}㎡), " +
                $"대수선은 연면적 {Math.Max(f.GrossBefore, f.GrossAfter):#,##0.##}㎡·지상 {Math.Max(f.FloorsBefore ?? 0, f.FloorsAfter ?? 0)}층으로 제3호, 수선만이면 제4호",
                "건축법 제14조제1항제1호·제3호·제4호", string.Join("\n", new[] { h1, h3, h4 }.Where(x => x is not null)));

        if (Building.Contains(p.Mode))
        {
            // 1호: 바닥면적 합계 N㎡ 이내의 증축·개축·재축(3층 이상 건축물은 연면적의 10분의 1 이내)
            if (p.Mode is ProjectMode.증축 or ProjectMode.개축 or ProjectMode.재축 or ProjectMode.리모델링
                && Rx(h1, @"바닥면적의 합계가 (?<a>[\d,]+)제곱미터 이내의 증축ㆍ개축 또는 재축") is { } m1)
            {
                var limit = Num(m1.Groups["a"].Value);
                var floorRule = Rx(h1, @"(?<f>\d+)층 이상 건축물인 경우에는 .*?연면적의 (?<den>\d+)분의 (?<num>\d+) 이내");
                // 개축·재축은 다시 짓는 부분의 바닥면적 — 이 사업 입력엔 공사 뒤 전체만 있다(그 값이 위 한도).
                var exact = p.Mode is ProjectMode.증축 or ProjectMode.리모델링;
                var area = exact ? f.WorkArea : f.TotalAfter;
                var areaText = exact ? $"증축 바닥면적 합계 {area:#,##0.##}㎡" : $"{p.Mode} 부분 바닥면적 합계 ≤ 공사 뒤 {area:#,##0.##}㎡";
                if (area <= limit)
                {
                    // 3층 이상이면 연면적의 몇 분의 몇 이내까지
                    if (floorRule is { } fr && Math.Max(f.FloorsBefore ?? 0, f.FloorsAfter ?? 0) >= int.Parse(fr.Groups["f"].Value))
                    {
                        var ratio = double.Parse(fr.Groups["num"].Value) / double.Parse(fr.Groups["den"].Value);
                        var caps = new[] { f.GrossBefore, f.GrossAfter }.Where(x => x > 0).Select(x => x * ratio).ToList();
                        if (exact && caps.Count > 0 && caps.All(c => area <= c))
                            return new("신고", $"{areaText} ≤ {limit:#,##0.##}㎡ · {fr.Groups["f"].Value}층 이상 — 연면적의 {fr.Groups["den"].Value}분의 {fr.Groups["num"].Value}({caps.Min():#,##0.##}㎡) 이내",
                                "건축법 제14조제1항제1호", h1!);
                        if (exact && caps.Count > 0 && caps.All(c => area > c))
                            conds.Add(new("허가", $"{areaText} > 연면적의 {fr.Groups["den"].Value}분의 {fr.Groups["num"].Value}({caps.Max():#,##0.##}㎡) — 제1호 단서", "건축법 제14조제1항제1호", h1!));
                        else
                            conds.Add(new("조건부", $"{areaText} ≤ {limit:#,##0.##}㎡ — {fr.Groups["f"].Value}층 이상 건축물이라 연면적의 {fr.Groups["den"].Value}분의 {fr.Groups["num"].Value} 이내면 신고", "건축법 제14조제1항제1호", h1!));
                    }
                    else if (exact)
                        return new("신고", $"{areaText} ≤ {limit:#,##0.##}㎡", "건축법 제14조제1항제1호", h1!);
                    else
                        return new("신고", $"{areaText} ≤ {limit:#,##0.##}㎡", "건축법 제14조제1항제1호", h1!);
                }
                else if (!exact)
                    conds.Add(new("조건부", $"{p.Mode}하는 부분의 바닥면적 합계가 {limit:#,##0.##}㎡ 이내면 신고(공사 뒤 전체 {area:#,##0.##}㎡)", "건축법 제14조제1항제1호", h1!));
            }

            // 2호: 관리·농림·자연환경보전지역에서 연면적 N㎡ 미만·M층 미만 건축(지구단위계획구역·영 제11조① 구역 제외)
            if (Rx(h2, @"(?<z>관리지역, 농림지역 또는\s*자연환경보전지역)에서 연면적이 (?<a>[\d,]+)제곱미터 미만이고 (?<f>\d+)층 미만인 건축물의 건축") is { } m2)
            {
                var inZone = f.Zones.Any(z => z.Contains("관리지역") || z.Contains("농림지역") || z.Contains("자연환경보전지역"));
                // 제외 구역: 가목 지구단위계획구역 · 나목 → 영 제11조① 각 호("…에 따라 지정된 방재지구", "붕괴위험지역")
                var outZones = Paragraph(d11, '①').Skip(1).Select(l => Regex.Match(l, @"따라 지정된 (?<z>[가-힣]+)").Groups["z"].Value)
                    .Where(z => z.Length > 0).Append("지구단위계획구역").ToList();
                var excluded = f.Zones.Any(z => outZones.Any(o => z.Contains(o)));
                if (inZone && !excluded && f.GrossAfter < Num(m2.Groups["a"].Value) && (f.FloorsAfter ?? 99) < int.Parse(m2.Groups["f"].Value))
                    return new("신고", $"{m2.Groups["z"].Value} · 연면적 {f.GrossAfter:#,##0.##}㎡ < {m2.Groups["a"].Value}㎡ · 지상 {f.FloorsAfter}층 < {m2.Groups["f"].Value}층",
                        "건축법 제14조제1항제2호", h2!);
            }

            // 5호 → 영 제11조③: 1호 연면적 합계 N㎡ 이하 · 2호 높이 Nm 이하 범위 증축 · 4호 공업지역 등 공장
            if (Rx(Ho(p3, 1), @"연면적의 합계가 (?<a>[\d,]+)제곱미터 이하인 건축물") is { } r1 && f.GrossAfter > 0 && f.GrossAfter <= Num(r1.Groups["a"].Value))
                return new("신고", $"연면적 합계 {f.GrossAfter:#,##0.##}㎡ ≤ {r1.Groups["a"].Value}㎡", "건축법 제14조제1항제5호 · 시행령 제11조제3항제1호", Ho(p3, 1)!);
            if (p.Mode == ProjectMode.증축 && Rx(Ho(p3, 2), @"높이를 (?<h>[\d.]+)미터 이하의 범위에서 증축") is { } r2
                && f.HeightBefore is double hb && f.HeightAfter is double ha && ha - hb > 0 && ha - hb <= Num(r2.Groups["h"].Value)
                && f.WorkArea <= 0)
                conds.Add(new("조건부", $"높이 {ha - hb:0.##}m 증축(≤ {r2.Groups["h"].Value}m) — 면적이 늘지 않는 높이 증축이면 신고", "건축법 제14조제1항제5호 · 시행령 제11조제3항제2호", Ho(p3, 2)!));
            if (Rx(Ho(p3, 4), @"(?<fl>\d+)층 이하인 건축물로서 연면적 합계 (?<a>[\d,]+)제곱미터 이하인 공장") is { } r4
                && f.Uses.Any(u => u.Contains("공장")) && f.Zones.Any(z => z.Contains("공업지역") || z.Contains("산업단지"))
                && (f.FloorsAfter ?? 99) <= int.Parse(r4.Groups["fl"].Value) && f.GrossAfter <= Num(r4.Groups["a"].Value))
                return new("신고", $"공업지역·산업단지 공장 · 지상 {f.FloorsAfter}층 ≤ {r4.Groups["fl"].Value}층 · 연면적 {f.GrossAfter:#,##0.##}㎡ ≤ {r4.Groups["a"].Value}㎡",
                    "건축법 제14조제1항제5호 · 시행령 제11조제3항제4호", Ho(p3, 4)!);
        }

        if (p.Mode is ProjectMode.대수선 or ProjectMode.리모델링)
        {
            // 3호: 연면적 N㎡ 미만·M층 미만 건축물의 대수선
            if (Rx(h3, @"연면적이 (?<a>[\d,]+)제곱미터 미만이고 (?<f>\d+)층 미만인 건축물의 대수선") is { } m3)
            {
                var gross = Math.Max(f.GrossBefore, f.GrossAfter);
                var floors = Math.Max(f.FloorsBefore ?? 0, f.FloorsAfter ?? 0);
                if (gross > 0 && floors > 0 && gross < Num(m3.Groups["a"].Value) && floors < int.Parse(m3.Groups["f"].Value) && p.Mode == ProjectMode.대수선)
                    return new("신고", $"연면적 {gross:#,##0.##}㎡ < {m3.Groups["a"].Value}㎡ · 지상 {floors}층 < {m3.Groups["f"].Value}층", "건축법 제14조제1항제3호", h3!);
            }
            // 4호 → 영 제11조②: 증설·해체 없이 각 호의 수선만이면 신고 — 수선 내용은 설계로 정해진다
            if (h4 is not null && p2.Count > 1)
                conds.Add(new("조건부", "증설·해체 없이 시행령 제11조제2항 각 호의 수선만이면 신고, 아니면 허가(법 제11조①)",
                    "건축법 제14조제1항제4호 · 시행령 제11조제2항", string.Join("\n", p2)));
        }

        if (Ho(p3, 3) is { } r3 && Building.Contains(p.Mode))
            notes.Add(("시행령 제11조제3항제3호", r3));   // 표준설계도서 — 건축조례로 정함

        var cond = conds.FirstOrDefault(c => c.Result == "조건부");
        if (cond is not null) return cond;
        var permit = conds.FirstOrDefault(c => c.Result == "허가");
        if (permit is not null) return permit;
        return new("허가", $"{p.Mode} — 제14조제1항 각 호(신고) 요건에 들지 않음", permitWhere, "");
    }

    // ── 건축사 설계 ───────────────────────────────────────────────

    private static WorkLine Design(ProjectInput p, Facts f, WorkLine procedure, List<string> a23, List<string> d18, List<(string, string)> notes)
    {
        if (a23.Count == 0) return new("확인 필요", "건축법 제23조 원문을 받지 못함", "건축법 제23조", "");
        var head = a23.FirstOrDefault(l => l.StartsWith('①')) ?? "";
        if (procedure.Result is "해당 없음")
            return new("해당 없음", p.Mode == ProjectMode.용도변경 ? "용도변경은 법 제19조제6항(허가 대상 · 면적)으로 — 「건축사 설계」 줄" : "허가·신고 대상 행위가 아니면 제23조제1항 대상 아님",
                "건축법 제23조제1항", head);
        var d1 = Ho(a23, 1); var d2 = Ho(a23, 2);
        if (p.Mode is ProjectMode.증축 or ProjectMode.개축 or ProjectMode.재축
            && Rx(d1, @"바닥면적의 합계가 (?<a>[\d,]+)제곱미터 미만인 증축ㆍ개축 또는 재축") is { } m1)
        {
            var limit = Num(m1.Groups["a"].Value);
            if (p.Mode == ProjectMode.증축)
                return f.WorkArea < limit
                    ? new("설계 의무 없음", $"증축 바닥면적 합계 {f.WorkArea:#,##0.##}㎡ < {limit:#,##0.##}㎡ — 단서 제1호", "건축법 제23조제1항제1호", d1!)
                    : new("건축사 설계", $"증축 바닥면적 합계 {f.WorkArea:#,##0.##}㎡ ≥ {limit:#,##0.##}㎡", "건축법 제23조제1항", head);
            if (f.TotalAfter < limit)
                return new("설계 의무 없음", $"{p.Mode} 부분 ≤ 공사 뒤 {f.TotalAfter:#,##0.##}㎡ < {limit:#,##0.##}㎡ — 단서 제1호", "건축법 제23조제1항제1호", d1!);
            return new("조건부", $"{p.Mode}하는 부분의 바닥면적 합계가 {limit:#,##0.##}㎡ 미만이면 설계 의무 없음(단서 제1호), 아니면 건축사 설계", "건축법 제23조제1항제1호", d1!);
        }
        if (p.Mode == ProjectMode.대수선 && Rx(d2, @"연면적이 (?<a>[\d,]+)제곱미터 미만이고 층수가 (?<f>\d+)층 미만인 건축물의 대수선") is { } m2)
        {
            var gross = Math.Max(f.GrossBefore, f.GrossAfter);
            var floors = Math.Max(f.FloorsBefore ?? 0, f.FloorsAfter ?? 0);
            double aLim = Num(m2.Groups["a"].Value); int fLim = int.Parse(m2.Groups["f"].Value);
            // 단서 제2호는 두 요건 모두(미만·미만) — 하나라도 넘으면 그것만으로 건축사 설계
            if (gross >= aLim && gross > 0)
                return new("건축사 설계", $"연면적 {gross:#,##0.##}㎡ ≥ {m2.Groups["a"].Value}㎡ — 단서 제2호 아님", "건축법 제23조제1항", head);
            if (floors >= fLim)
                return new("건축사 설계", $"지상 {floors}층 ≥ {fLim}층 — 단서 제2호 아님", "건축법 제23조제1항", head);
            if (gross > 0 && floors > 0)
                return new("설계 의무 없음", $"연면적 {gross:#,##0.##}㎡ < {m2.Groups["a"].Value}㎡ · 지상 {floors}층 < {fLim}층 — 단서 제2호", "건축법 제23조제1항제2호", d2!);
            return new("조건부", $"연면적 {m2.Groups["a"].Value}㎡ 미만이고 {fLim}층 미만이면 설계 의무 없음(단서 제2호) — 층수 입력 필요", "건축법 제23조제1항제2호", d2!);
        }
        // 단서 제3호 → 영 제18조(읍·면 창고·농막·축사 등, 가설건축물) — 용도가 그 낱말이면 안내
        if (d18.Count > 0 && f.Uses.Any(u => Regex.IsMatch(u, "창고|농막|축사|작물재배사|종묘배양|온실")))
            notes.Add(("시행령 제18조", string.Join("\n", d18)));
        var what = procedure.Result switch { "신고" => "건축신고", "허가" => "건축허가", _ => "건축허가·신고" };
        return new("건축사 설계", $"{what} 대상 — 단서(제1호·제2호)에 들지 않음", "건축법 제23조제1항", head);
    }

    // ── 실내건축 대상(영 제61조의2) ─────────────────────────────────

    private static IEnumerable<(string, string)> InteriorNotes(LawText act, LawText decree)
    {
        if (decree.FindArticle("61의2") is { } d) yield return ("건축법 시행령 제61조의2(실내건축 대상)", string.Join("\n", Lines(d.Body)));
        if (act.FindArticle("52의2") is { } a) yield return ("건축법 제52조의2", string.Join("\n", Lines(a.Body)));
    }

    // ── 원문 줄 다루기 ────────────────────────────────────────────

    private static List<string> Lines(string? body) => ArticleText.ForDisplay(body ?? "").Replace("\r", "").Split('\n')
        .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    /// <summary>항(①…) 하나의 줄들(항 머리 줄 + 그 아래 호·목).</summary>
    internal static List<string> Paragraph(List<string> lines, char mark)
    {
        var i = lines.FindIndex(l => l.Length > 0 && l[0] == mark);
        if (i < 0) return new();
        var end = lines.FindIndex(i + 1, l => l.Length > 0 && l[0] is >= '①' and <= '⑳');
        return lines.GetRange(i, (end < 0 ? lines.Count : end) - i);
    }

    /// <summary>첫 항(또는 주어진 줄들)의 N호 한 줄.</summary>
    internal static string? Ho(List<string> lines, int no)
    {
        var scope = lines.Count > 0 && lines[0].Length > 0 && lines[0][0] is >= '①' and <= '⑳' ? lines : Paragraph(lines, '①') is { Count: > 0 } p1 ? p1 : lines;
        return scope.FirstOrDefault(l => Regex.IsMatch(l, $@"^{no}\.\s"));
    }

    /// <summary>정의 조문의 호(“8. "건축"이란 …”) — withSub면 아래 목(가. 나.)까지.</summary>
    private static (string No, string Text)? Item(List<string> lines, string key, bool withSub = false)
    {
        var i = lines.FindIndex(l => l.Contains(key, StringComparison.Ordinal) && Regex.IsMatch(l, @"^\d+\."));
        if (i < 0) return null;
        var no = Regex.Match(lines[i], @"^(\d+)\.").Groups[1].Value;
        var text = new List<string> { lines[i] };
        if (withSub)
            for (var j = i + 1; j < lines.Count && Regex.IsMatch(lines[j], @"^[가-하]\.|^\d+\)"); j++) text.Add(lines[j]);
        return (no, string.Join("\n", text));
    }

    private static Match? Rx(string? text, string pattern) =>
        text is null ? null : Regex.Match(text, pattern) is { Success: true } m ? m : null;

    private static double Num(string s) => double.Parse(s.Replace(",", ""), CultureInfo.InvariantCulture);

    /// <summary>이 사업 값 — 면적은 바닥면적 합계(연면적 제외 층 포함)와 연면적을 따로.</summary>
    private sealed record Facts(double WorkArea, double TotalBefore, double TotalAfter, double GrossBefore, double GrossAfter,
        int? FloorsBefore, int? FloorsAfter, double? HeightBefore, double? HeightAfter, IReadOnlyList<string> Zones, IReadOnlyList<string> Uses)
    {
        public static Facts Of(ProjectInput p)
        {
            var totalAfter = p.TotalFloorArea;
            var totalBefore = p.Buildings.Sum(b => b.Floors.Sum(x => x.ExistingTotalArea));
            int? Floors(string? scale) => scale is not null && Regex.Match(scale, @"지상\s*(\d+)\s*층") is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;
            double? H(string? s) => s is not null && Regex.Match(s, @"[\d.]+") is { Success: true } m
                && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;
            var floorsAfter = p.PlannedFloorsAbove > 0 ? p.PlannedFloorsAbove : Floors(p.PlannedScale);
            var uses = p.Buildings.SelectMany(b => b.Floors.Select(x => x.Use)).Append(p.PrimaryUse).Where(u => u.Length > 0).Distinct().ToList();
            return new Facts(Math.Max(0, totalAfter - totalBefore), totalBefore, totalAfter, p.ExistingGrossFloorArea, p.GrossFloorArea,
                Floors(p.ExistingScale), floorsAfter, H(p.ExistingHeight), H(p.PlannedHeight), p.UseZones, uses);
        }
    }
}

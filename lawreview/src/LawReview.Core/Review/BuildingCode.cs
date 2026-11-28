using System.Text.RegularExpressions;

namespace LawReview.Core.Review;

/// <summary>
/// 한국건축규정 별표 1의 조항 한 줄. 「법령 이름 제N조(제목)」 또는 법령 이름만(개별용도 시설기준).
/// </summary>
/// <param name="Part">Ⅰ·Ⅱ·Ⅲ 대분류 이름(원문 그대로, 개수 괄호는 뺌)</param>
/// <param name="Group">□ 묶음 이름(원문 그대로). 묶음이 없는 대분류(Ⅱ)는 빈 문자열</param>
/// <param name="Use">개별용도 시설기준의 용도 이름(“근린생활시설”). 그 밖에는 null</param>
/// <param name="No">원문 번호 “1-1”</param>
/// <param name="LawName">법령 이름(원문 표기)</param>
/// <param name="Article">조문 번호 “12”, “6의2”. 조문이 없는 줄이면 null</param>
/// <param name="ArticleTitle">조문 제목(괄호 안). 줄이 접힌 곳은 붙여 쓴다 — 원문 파일로는 띄어쓰기인지 알 수 없다</param>
public sealed record CodeProvision(string Part, string Group, string? Use, string No, string LawName,
    string? Article, string? ArticleTitle)
{
    /// <summary>별표 2 체크항목(원문 그대로, 항목마다 한 덩어리). 별표 2가 다루지 않는 조항(Ⅲ)은 비어 있다.</summary>
    public IReadOnlyList<string> Checks { get; init; } = Array.Empty<string>();

    /// <summary>체크항목마다 첫 줄(무엇을 보는지). 지역·지구 이름은 이 줄과 조문 제목에서만 찾는다.</summary>
    public IReadOnlyList<string> CheckHeads { get; init; } = Array.Empty<string>();

    /// <summary>대분류 안에서의 차례(0부터). 별표 1·2를 잇는 열쇠다.</summary>
    public int Index { get; init; }

    /// <summary>화면·검토서 표기: “건축법 제55조(건축물의 건폐율)”, 조문이 없으면 법령 이름만.</summary>
    public string Label => Article is null
        ? LawName
        : $"{LawName} 제{Article.Replace("의", "조의")}{(Article.Contains('의') ? "" : "조")}" +
          (ArticleTitle is { Length: > 0 } t ? $"({t})" : "");
}

/// <summary>
/// 한국건축규정(국토교통부 고시) — 별표 1 「한국건축규정」 조항 목록과 별표 2 「한국건축규정 체크리스트」.
///
/// 고시 제2조: ① 한국건축규정은 별표 1과 같다. ② 민원인 및 허가권자는 준수여부를 확인하기 위하여 별표 2를 활용할 수 있다.
/// 숫자(조항 개수)와 이름은 모두 원문에서 읽는다 — 코드에 목록이 없다.
///
/// 원문 파일(HWP) 글자 순서의 특징(2026-07-08 시행판 실측):
///  · Ⅰ의 □ 묶음 머리글 둘(입지관련 68 · 건축물 관련 72)이 첫 묶음 조항 **뒤에** 나온다.
///  · Ⅲ의 「□ 개별용도 시설기준 (26개 시설, 146개)」 머리글도 그 조항들 뒤에 나온다.
///  → 머리글이 나오는 자리 대신 머리글에 적힌 **개수**로 조항을 차례대로 나눈다. 개수 합이 대분류 개수와 다르면 묶음을 비운다.
/// </summary>
public sealed class BuildingCode
{
    /// <summary>법제처 행정규칙 이름(이름으로 찾는다 — 행정규칙은 법령ID가 없다).</summary>
    public const string NoticeName = "한국건축규정";

    public required string EffectiveDate { get; init; }
    public required IReadOnlyList<CodeProvision> Provisions { get; init; }

    /// <summary>대분류마다 원문 개수(“(140개)”)와 읽은 조항 수.</summary>
    public required IReadOnlyList<(string Part, int Stated, int Read)> Parts { get; init; }

    /// <summary>별표 2 체크항목을 이은 조항 수(번호가 맞을 때만 잇는다).</summary>
    public int CheckedCount => Provisions.Count(p => p.Checks.Count > 0);

    private static readonly Regex PartRx = new(@"^\s*(?<mark>[ⅠⅡⅢⅣⅤ])\.\s*(?<name>.+?)\s*\((?<n>\d+)개\)\s*$", RegexOptions.Compiled);
    private static readonly Regex GroupRx = new(@"^\s*□\s*(?<name>[^(]+?)\s*\((?:(?<k>\d+)개\s*시설\s*,\s*)?(?<n>\d+)개\)\s*$", RegexOptions.Compiled);
    private static readonly Regex ItemRx = new(@"^\s+(?<no>\d+-\d+)\s+(?<rest>\S.*?)\s*$", RegexOptions.Compiled);
    private static readonly Regex UseRx = new(@"^\s{1,4}[^\s\d□ⅠⅡⅢ\-]\s+(?<use>[가-힣][가-힣 ·ㆍ]*?)\s*$", RegexOptions.Compiled);
    private static readonly Regex ContRx = new(@"^\s{6,}(?<t>\S.*?)\s*$", RegexOptions.Compiled);
    private static readonly Regex ArticleRx = new(
        @"^(?<law>.+?)\s*제\s*0*(?<a>\d+)조(?:의\s*(?<b>\d+))?\s*(?:\((?<t>.*?)\)?)?\s*$", RegexOptions.Compiled);

    /// <summary>별표 1(조항 목록)과 별표 2(체크리스트) 글자를 읽는다. 별표 1에서 조항을 하나도 못 읽으면 null.</summary>
    public static BuildingCode? Parse(string? annex1, string? annex2, string effectiveDate)
    {
        if (string.IsNullOrWhiteSpace(annex1)) return null;
        var lines = annex1.Replace("\r", "").Split('\n');

        // 1) 대분류·묶음 머리글과 조항 줄을 원문 차례대로 모은다.
        var parts = new List<(string Name, int Stated, List<(string Name, int Count)> Groups, List<Raw> Items)>();
        Raw? last = null;
        foreach (var line in lines)
        {
            if (PartRx.Match(line) is { Success: true } pm)
            {
                parts.Add(($"{pm.Groups["mark"].Value}. {pm.Groups["name"].Value}", int.Parse(pm.Groups["n"].Value), new(), new()));
                last = null;
                continue;
            }
            if (parts.Count == 0) continue;
            var part = parts[^1];
            if (GroupRx.Match(line) is { Success: true } gm)
            {
                part.Groups.Add((gm.Groups["name"].Value.Trim(), int.Parse(gm.Groups["n"].Value)));
                last = null;
                continue;
            }
            if (ItemRx.Match(line) is { Success: true } im)
            {
                last = new Raw(im.Groups["no"].Value, im.Groups["rest"].Value, null);
                part.Items.Add(last);
                continue;
            }
            if (UseRx.Match(line) is { Success: true } um && !line.Contains('제'))
            {
                part.Items.Add(new Raw("", "", Norm(um.Groups["use"].Value)) { IsUseHead = true });
                last = null;
                continue;
            }
            if (last is not null && ContRx.Match(line) is { Success: true } cm)
                last.Rest += cm.Groups["t"].Value;   // 접힌 줄은 붙여 쓴다(칸 안 줄바꿈 — 띄어쓰기 여부는 원문 파일로 알 수 없다)
        }

        // 2) 머리글 개수로 조항을 묶음에 나눈다.
        var result = new List<CodeProvision>();
        var summary = new List<(string, int, int)>();
        foreach (var (name, stated, groups, raws) in parts)
        {
            var items = raws.Where(r => !r.IsUseHead).ToList();
            var useOf = new Dictionary<Raw, string?>();
            string? use = null;
            foreach (var r in raws)
                if (r.IsUseHead) use = r.Use;
                else useOf[r] = use;
            var sizes = groups.Sum(g => g.Count) == items.Count ? groups : new List<(string Name, int Count)>();
            int gi = 0, inGroup = 0;
            for (var i = 0; i < items.Count; i++)
            {
                while (gi < sizes.Count && inGroup >= sizes[gi].Count) { gi++; inGroup = 0; }
                var group = gi < sizes.Count ? sizes[gi].Name : "";
                inGroup++;
                var isUseGroup = group.Contains("개별용도", StringComparison.Ordinal);
                result.Add(Provision(name, group, isUseGroup ? useOf[items[i]] : null, items[i], i));
            }
            summary.Add((name, stated, items.Count));
        }
        if (result.Count == 0) return null;

        // 3) 별표 2 체크항목을 같은 대분류·같은 차례·같은 번호인 조항에 잇는다.
        var checks = ParseChecklist(annex2);
        for (var i = 0; i < result.Count; i++)
        {
            var p = result[i];
            if (checks.TryGetValue((PartMark(p.Part), p.Index), out var c) && c.No == p.No)
                result[i] = p with { Checks = c.Items.Select(x => x.Text).ToList(), CheckHeads = c.Items.Select(x => x.Head).ToList() };
        }
        return new BuildingCode { EffectiveDate = effectiveDate, Provisions = result, Parts = summary };
    }

    private sealed class Raw(string no, string rest, string? use)
    {
        public string No { get; } = no;
        public string Rest { get; set; } = rest;
        public string? Use { get; } = use;
        public bool IsUseHead { get; init; }
    }

    private static CodeProvision Provision(string part, string group, string? use, Raw r, int index)
    {
        var rest = Regex.Replace(r.Rest, @"\s{2,}", " ").Trim();
        if (ArticleRx.Match(rest) is { Success: true } m)
        {
            var article = m.Groups["a"].Value + (m.Groups["b"].Success ? "의" + m.Groups["b"].Value : "");
            var title = m.Groups["t"].Success ? m.Groups["t"].Value.Trim().TrimEnd(')') : null;
            return new CodeProvision(part, group, use, r.No, m.Groups["law"].Value.Trim(), article, title) { Index = index };
        }
        return new CodeProvision(part, group, use, r.No, rest, null, null) { Index = index };
    }

    private static string PartMark(string part) => part.Length > 0 ? part[..1] : "";

    /// <summary>공백을 하나로, 가운뎃점 표기를 하나로.</summary>
    public static string Norm(string s) => Regex.Replace(s.Replace('ㆍ', '·').Replace('・', '·'), @"\s+", " ").Trim();

    /// <summary>비교용 — 공백·가운뎃점·낫표를 모두 뺀다.</summary>
    public static string Squeeze(string s) => Regex.Replace(s, @"[\s·ㆍ・「」『』]", "");

    // ── 별표 2 체크리스트 ─────────────────────────────────────────────

    private sealed record CheckBlock(string No, List<(string Head, string Text)> Items);

    /// <summary>
    /// 별표 2 상자 표를 조항(굵은 가로선 ┝━ 사이)별로 읽는다. 열쇠 = (대분류 표시, 대분류 안 차례).
    /// 칸: │번호│법령│[소제목]│체크항목│체크│비고│ — 체크항목 칸이 소제목으로 갈라진 조항은 가는 가로선(├─)으로 항목이 나뉜다.
    /// </summary>
    private static Dictionary<(string, int), CheckBlock> ParseChecklist(string? annex2)
    {
        var map = new Dictionary<(string, int), CheckBlock>();
        if (string.IsNullOrWhiteSpace(annex2)) return map;
        var part = "";
        var index = -1;
        CheckBlock? block = null;
        List<string>? item = null;

        void CloseItem()
        {
            if (block is null || item is null) return;
            var ls = item.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (ls.Count > 0) block.Items.Add((Norm(ls[0]), string.Join("\n", ls.Select(Norm))));
            item = null;
        }

        foreach (var raw in annex2.Replace("\r", "").Split('\n'))
        {
            if (PartRx.Match(raw) is { Success: true } pm)
            {
                CloseItem();
                part = pm.Groups["mark"].Value;
                index = -1;
                block = null;
                continue;
            }
            var line = raw.TrimEnd();
            if (line.Length == 0 || part.Length == 0) continue;
            var c0 = line[0];
            if (c0 is '┝' or '┕' or '└' or '┗' or '┌' or '┏' or '┎' or '┖') { CloseItem(); if (c0 is not '┝') block = null; continue; }
            if (c0 is not ('│' or '┃')) continue;
            // 소제목·항목 칸 사이 가는 가로선: "│    │            ├──┼────" — 한 조항 안에서 체크항목이 바뀐다.
            if (line.Contains('├')) { CloseItem(); continue; }
            var cells = line.Split('│', '┃');
            if (cells.Length < 5) continue;
            var no = cells[1].Trim();
            if (no == "번호") continue;
            if (Regex.IsMatch(no, @"^\d+-\d+$"))
            {
                CloseItem();
                index++;
                block = new CheckBlock(no, new());
                map[(part, index)] = block;
            }
            if (block is null) continue;
            // 셋째 칸부터 끝 두 칸(체크·비고)과 맨 끝 빈 칸 앞까지 = [소제목] + 체크항목
            var middle = cells.Skip(3).Take(Math.Max(0, cells.Length - 3 - 3)).ToList();
            if (middle.Count == 0) continue;
            var content = middle.Count >= 2 ? string.Join(" ", middle.Skip(1)) : middle[0];
            item ??= new List<string>();
            item.Add(content);
        }
        CloseItem();
        return map;
    }
}

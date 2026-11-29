using System.Text.RegularExpressions;
using LawReview.Core.LawApi;
using LawReview.Core.Review;

namespace LawReview.Core.Entry;

/// <summary>
/// 땅·규모·업종으로 정해지는 여섯 줄(11-29 사용자 지시)에 쓰는 현행 원문 조문 본문. 못 받은 것은 null — 그 줄은 정하지 않는다.
/// </summary>
public sealed record SiteTexts(
    string? Jimok58 = null, string? Farm34 = null, string? Forest14 = null, string? Develop56 = null,
    string? School8 = null, string? School9 = null, string? MultiUse2 = null, string? MultiUseRule2 = null,
    string? Military13 = null, string? MilitaryDecree13 = null,
    string? Road44 = null, string? Road28 = null, string? Elevator64 = null, string? Elevator89 = null)
{
    public const string JimokDecreeId = "011113";     // 공간정보의 구축 및 관리 등에 관한 법률 시행령 — 제58조 지목의 구분
    public const string FarmActId = "000479";         // 농지법 — 제34조 농지의 전용허가
    public const string ForestActId = "009412";       // 산지관리법 — 제14조 산지전용허가
    public const string PlanActId = "009294";         // 국토의 계획 및 이용에 관한 법률 — 제56조 개발행위의 허가
    public const string SchoolActId = "012494";       // 교육환경 보호에 관한 법률 — 제8조 · 제9조
    public const string MultiUseDecreeId = "010409";  // 다중이용업소의 안전관리에 관한 특별법 시행령 — 제2조 다중이용업
    public const string MultiUseRuleId = "010407";    // 같은 법 시행규칙 — 제2조(영 제2조제8호의 영업)
    public const string MilitaryActId = "010596";     // 군사기지 및 군사시설 보호법 — 제13조
    public const string MilitaryDecreeId = "010843";  // 같은 법 시행령 — 제13조
    public const string BuildingActId = "001823";     // 건축법 — 제44조 · 제64조
    public const string BuildingDecreeId = "002118";  // 건축법 시행령 — 제28조 · 제89조

    public static readonly string[] LawIds =
    {
        JimokDecreeId, FarmActId, ForestActId, PlanActId, SchoolActId, MultiUseDecreeId, MultiUseRuleId,
        MilitaryActId, MilitaryDecreeId, BuildingActId, BuildingDecreeId,
    };

    /// <summary>법령ID → 본문(못 받은 것은 없음)에서 조문을 고른다.</summary>
    public static SiteTexts From(IReadOnlyDictionary<string, LawText?> laws)
    {
        string? A(string id, string no) => laws.TryGetValue(id, out var t) ? t?.FindArticle(no)?.Body : null;
        return new(A(JimokDecreeId, "58"), A(FarmActId, "34"), A(ForestActId, "14"), A(PlanActId, "56"),
            A(SchoolActId, "8"), A(SchoolActId, "9"), A(MultiUseDecreeId, "2"), A(MultiUseRuleId, "2"),
            A(MilitaryActId, "13"), A(MilitaryDecreeId, "13"),
            A(BuildingActId, "44"), A(BuildingDecreeId, "28"), A(BuildingActId, "64"), A(BuildingDecreeId, "89"));
    }
}

/// <summary>
/// 체크리스트 여섯 줄(11-29 사용자 지시 — "지목 · 교육환경보호구역 · 다중이용업소 … 6가지 다 넣고 분류만 제대로").
/// <list type="bullet">
/// <item>기본사항: 지목(공간정보관리법 시행령 제58조 · 농지법 제34조 · 산지관리법 제14조 · 국토계획법 제56조) ·
/// 도로 접면(건축법 제44조 · 시행령 제28조, 토지특성의 도로접면) · 교육환경보호구역(교육환경법 제8조 · 제9조)</item>
/// <item>규모: 군사 관련 구역 협의(군사기지법 제13조 · 시행령 제13조④) — 높이로 정해지는 협의라 규모 묶음</item>
/// <item>추가 필요사항: 승강기(건축법 제64조 · 시행령 제89조) · 다중이용업소 안전시설(다중이용업소법 시행령 제2조 · 시행규칙 제2조)</item>
/// </list>
/// 숫자(2미터 · 2천㎡ · 6층 · 100㎡ · 66㎡ · 호 번호)는 모두 받은 원문에서 읽는다. 원문을 못 받으면 그 줄은 정하지 않는다.
/// </summary>
public static class SiteCards
{
    public const string IdJimok = "jimok", IdRoad = "road", IdSchool = "school", IdMilitary = "military",
        IdElevator = "elevator", IdMultiUse = "multiuse";

    private const string O = EntryLayout.O, X = EntryLayout.X, T = EntryLayout.T;

    // ── 조문 조각 ───────────────────────────────────────────────

    private static readonly string Circled = "①②③④⑤⑥⑦⑧⑨⑩⑪⑫⑬⑭⑮";

    /// <summary>조문 본문에서 한 항(①…)만 — 다음 항 앞까지. 항이 없으면 null.</summary>
    internal static string? Para(string? body, int no)
    {
        if (body is null || no < 1 || no > Circled.Length) return null;
        var start = body.IndexOf(Circled[no - 1]);
        if (start < 0) return null;
        var end = no < Circled.Length ? body.IndexOf(Circled[no], start + 1) : -1;
        return (end < 0 ? body[start..] : body[start..end]).Trim();
    }

    private static readonly Regex ItemLine = new(@"^\s*(\d+(?:의\d+)?)\.\s*(.+)$", RegexOptions.Multiline);

    /// <summary>호 목록(번호 → 글). "1의2"처럼 가지 번호도 그대로 둔다. 같은 번호가 다시 나오면(다음 항의 호) 처음 것만.</summary>
    internal static IReadOnlyList<(string No, string Text)> Items(string? text)
    {
        var list = new List<(string, string)>();
        if (text is null) return list;
        foreach (Match m in ItemLine.Matches(text))
            if (!list.Any(x => x.Item1 == m.Groups[1].Value)) list.Add((m.Groups[1].Value, m.Groups[2].Value.Trim()));
        return list;
    }

    /// <summary>호 하나와 그 아래 목(가. 나. 1) 2) …)까지 — 다음 호 앞까지.</summary>
    internal static string? ItemBlock(string? text, string no)
    {
        if (text is null) return null;
        var lines = text.Split('\n');
        var i = Array.FindIndex(lines, l => Regex.IsMatch(l, $@"^\s*{Regex.Escape(no)}\.\s"));
        if (i < 0) return null;
        var block = new List<string> { lines[i].Trim() };
        for (var j = i + 1; j < lines.Length && !Regex.IsMatch(lines[j], @"^\s*\d+(?:의\d+)?\.\s"); j++)
            if (lines[j].Trim().Length > 0) block.Add(lines[j].Trim());
        return string.Join("\n", block);
    }

    private static double? Num(string s) => CriterionReader.ParseKoreanNumber(s);

    private static string First(string? text, int max = 240)
    {
        var t = (text ?? "").Trim();
        return t.Length <= max ? t : t[..max] + " …";
    }

    // ── 지목 ───────────────────────────────────────────────────

    /// <summary>
    /// 지목 — 토지대장(없으면 토지특성)의 지목을 시행령 제58조의 구분으로 읽는다. 건축물 부지 지목(대 · 공장용지 · 창고용지 …)이면 그대로,
    /// 농지(전 · 답 · 과수원)는 농지전용(농지법 제34조①), 임야는 산지전용허가(산지관리법 제14조①), 그 밖의 지목은 토지의 형질 변경(국토계획법 제56조①2호).
    /// 신축 · 증축만(용도변경은 땅을 바꾸지 않는다).
    /// </summary>
    public static JudgmentCard? Jimok(EntryFacts f)
    {
        if (f.Work == EntryWork.용도변경) return null;
        const string title = "지목";
        var cat = (f.SiteCategory ?? "").Trim();
        var t = f.Site;
        var law = "공간정보관리법 시행령 제58조";
        if (cat.Length == 0)
            return new(IdJimok, title, CardStatus.확인필요, "토지대장 지목을 받지 못함 — 토지대장(토지이음)에서 지목 확인",
                Group: EntryLayout.G기본, Law: law, Result: "지목 확인", Mark: T);
        var items = Items(t?.Jimok58);
        var def = items.FirstOrDefault(i => i.Text.StartsWith(cat + "　") || i.Text.StartsWith(cat + " ") || i.Text == cat);
        // "8. 대"처럼 지목 이름만 있고 정의가 목(가. 나.)으로 이어지면 그 목까지 보인다.
        var defText = def.No is null ? "" : ItemBlock(t?.Jimok58, def.No) ?? "";
        var calc = new List<string> { $"토지대장 지목: {cat}" + (f.SiteUseSituation is { Length: > 0 } us ? $" · 토지특성 이용상황: {us}" : "") };
        if (defText.Length > 0) calc.Add($"제58조 제{def.No}호: {First(defText.Replace("\n", " "), 200)}");
        var excerpt = defText;

        var farm = cat is "전" or "답" or "과수원";
        var forest = cat == "임야";
        if (cat == "대")
            return new(IdJimok, title, CardStatus.가능, "대 — 건축물 부지 지목", string.Join("\n", calc), $"{law} 제{def.No ?? "8"}호", excerpt,
                NeedsArchitect: false, Group: EntryLayout.G기본, Law: law, Result: "가능 (대)", Mark: O);
        if (farm)
        {
            var p = Para(t?.Farm34, 1);
            calc.Add("농지에 건축하려면 농지전용 — 농지법 제34조①: " + First(p?.Split('\n')[0], 160));
            calc.Add("도시지역 · 계획관리지역에서 협의를 거친 농지는 허가 대신 그 절차(제34조①2호) — 지목은 준공 뒤 대 등으로 바뀜");
            return new(IdJimok, title, CardStatus.조건부, $"{cat} — 농지전용 필요", string.Join("\n", calc), "농지법 제34조① · " + law,
                string.Join("\n\n", new[] { excerpt, p ?? "" }.Where(x => x.Length > 0)), NeedsArchitect: false,
                Group: EntryLayout.G기본, Law: "농지법 제34조 · " + law, Result: "농지전용 필요", Mark: O);
        }
        if (forest)
        {
            var p = Para(t?.Forest14, 1);
            calc.Add("산지에 건축하려면 산지전용허가 — 산지관리법 제14조①: " + First(p?.Split('\n')[0], 160));
            return new(IdJimok, title, CardStatus.조건부, "임야 — 산지전용허가 필요", string.Join("\n", calc), "산지관리법 제14조① · " + law,
                string.Join("\n\n", new[] { excerpt, p ?? "" }.Where(x => x.Length > 0)), NeedsArchitect: false,
                Group: EntryLayout.G기본, Law: "산지관리법 제14조 · " + law, Result: "산지전용허가 필요", Mark: O);
        }
        var dev = Para(t?.Develop56, 1);
        var shape = Items(dev).FirstOrDefault(i => i.Text.StartsWith("토지의 형질 변경"));
        if (PublicJimok.Contains(cat))
        {
            calc.Add($"{cat}은 공공용 지목 — 그대로는 건축하기 어렵고 용도 폐지 · 지목 변경이 먼저인지 확인");
            return new(IdJimok, title, CardStatus.확인필요, $"{cat} — 공공용 지목, 건축 가능 여부 확인", string.Join("\n", calc), $"{law} 제{def.No}호",
                excerpt, Group: EntryLayout.G기본, Law: law, Result: "건축 가능 여부 확인", Mark: T);
        }
        if (FacilityJimok.Contains(cat))
        {
            calc.Add($"{cat}은 제58조가 정한 시설의 부지 — 그 시설과 다른 용도로 지으면 준공 뒤 지목 변경");
            return new(IdJimok, title, CardStatus.가능, $"{cat} — 건축물 부지 지목(정한 시설의 부지)", string.Join("\n", calc), $"{law} 제{def.No}호",
                excerpt, NeedsArchitect: false, Group: EntryLayout.G기본, Law: law, Result: $"가능 ({cat})", Mark: O);
        }
        calc.Add($"{cat}은 건축물 부지 지목이 아님 — 건축하려면 토지의 형질 변경(개발행위허가" +
                 (shape.No is null ? "" : $", 국토계획법 제56조①{shape.No}호") + ") 뒤 지목 변경");
        return new(IdJimok, title, CardStatus.조건부, $"{cat} — 형질 변경 · 지목 변경 필요", string.Join("\n", calc),
            "국토계획법 제56조① · " + law, string.Join("\n\n", new[] { excerpt, dev ?? "" }.Where(x => x.Length > 0)), NeedsArchitect: false,
            Group: EntryLayout.G기본, Law: "국토계획법 제56조 · " + law, Result: "형질 변경 필요", Mark: O);
    }

    /// <summary>제58조의 시설 부지 지목 — 그 시설(공장 · 학교 · 창고 …)을 짓는 땅. 다른 용도로 지으면 준공 뒤 지목 변경.</summary>
    internal static readonly HashSet<string> FacilityJimok = new() { "공장용지", "학교용지", "주차장", "주유소용지", "창고용지", "종교용지", "체육용지", "유원지" };

    /// <summary>제58조의 공공용 지목 — 도로 · 하천 · 공원처럼 건축물을 두지 않는 땅.</summary>
    internal static readonly HashSet<string> PublicJimok = new() { "도로", "철도용지", "제방", "하천", "구거", "유지", "수도용지", "공원", "사적지", "묘지" };

    // ── 도로 접면 ───────────────────────────────────────────────

    /// <summary>
    /// 도로 접면 — 토지특성의 도로접면(국토교통부 개별공시지가 조사 항목)으로 건축법 제44조①(접도 길이)과 시행령 제28조②(큰 건물)를 본다.
    /// 맹지는 도로에 접하지 않은 땅이라 안 됨(제44조① 단서의 예외는 허가권자가 인정할 때만), 세로(불)는 자동차가 다니기 어려운 길이라 도로 인정 확인.
    /// 신축 · 증축만.
    /// </summary>
    public static JudgmentCard? Road(EntryFacts f)
    {
        if (f.Work == EntryWork.용도변경) return null;
        const string title = "도로 접면";
        var law = "건축법 제44조 · 시행령 제28조";
        var t = f.Site;
        var p1 = Para(t?.Road44, 1);
        var p2 = Para(t?.Road28, 2);
        if (p1 is null)
            return new(IdRoad, title, CardStatus.확인필요, "건축법 제44조 원문을 받지 못함", Group: EntryLayout.G기본, Law: law, Mark: T);
        // 제44조①: "대지는 2미터 이상이 도로 … 에 접하여야"
        var len = Regex.Match(p1, @"대지는\s*(\S+?)미터 이상이 도로");
        var need = len.Success ? $"대지가 도로에 {len.Groups[1].Value}m 이상 접해야 함(제44조①)" : "대지가 도로에 접해야 함(제44조①)";
        // 영 제28조②: "연면적의 합계가 2천 제곱미터(공장인 경우에는 3천 제곱미터) 이상인 … 너비 6미터 이상의 도로에 4미터 이상 접하여야"
        var big = p2 is null ? Match.Empty : Regex.Match(p2, @"연면적의 합계가\s*(\S+?)\s*제곱미터\(공장인 경우에는\s*(\S+?)\s*제곱미터\)\s*이상.*?너비\s*(\S+?)미터 이상의 도로에\s*(\S+?)미터 이상 접하여야");
        var factory = Regex.IsMatch(f.ZoneUse + " " + f.Use, "공장");
        double? limit = big.Success ? Num(big.Groups[factory ? 2 : 1].Value) : null;
        var gross = GrossAfter(f);
        var excerpt = string.Join("\n\n", new[] { p1, p2 ?? "" }.Where(x => x.Length > 0));
        var side = (f.RoadSide ?? "").Trim();
        var calc = new List<string> { need };
        if (big.Success)
            calc.Add($"연면적 합계 {big.Groups[factory ? 2 : 1].Value}㎡{(factory ? "(공장)" : "")} 이상이면 너비 {big.Groups[3].Value}m 이상 도로에 {big.Groups[4].Value}m 이상 접해야 함(영 제28조②)" +
                     (gross is double g ? $" — 이 건물 연면적 {g:#,0.##}㎡" : " — 연면적을 넣으면 봅니다"));
        if (side.Length == 0 || side.Contains("지정되지"))
        {
            calc.Insert(0, "토지특성 도로접면: 자료 없음");
            return new(IdRoad, title, CardStatus.확인필요, "도로접면 자료 없음 — 지적도에서 도로와 맞닿은 길이 확인", string.Join("\n", calc), law, excerpt,
                Group: EntryLayout.G기본, Law: law, Result: "도로 확인", Mark: T);
        }
        calc.Insert(0, $"토지특성 도로접면: {side}" + (f.SiteYear is { Length: > 0 } y ? $" ({y}년 조사)" : ""));
        if (side.Contains("맹지"))
        {
            var ex = Items(p1).Select(i => $"{i.No}호 {i.Text}");
            calc.Add("예외(제44조① 단서): " + string.Join(" / ", ex));
            return new(IdRoad, title, CardStatus.불가, "맹지 — 도로에 접하지 않음, 진입도로 확보 필요", string.Join("\n", calc), "건축법 제44조①", excerpt,
                NeedsArchitect: false, Group: EntryLayout.G기본, Law: law, Result: "맹지 — 도로 확보 필요", Mark: X);
        }
        if (side.Contains("(불)"))
        {
            calc.Add("세로(불): 자동차 통행이 어려운 좁은 길 — 건축법상 도로로 인정되는지(지정 · 공고 여부, 너비) 확인");
            return new(IdRoad, title, CardStatus.확인필요, $"{side} — 건축법상 도로 인정 확인", string.Join("\n", calc), "건축법 제44조①", excerpt,
                Group: EntryLayout.G기본, Law: law, Result: "도로 인정 확인", Mark: T);
        }
        var narrow = side.StartsWith("세");   // 세로(가) · 세각(가) — 가장 좁은 구분(자동차 통행 가능)
        if (narrow && limit is double lim && gross is double gg && gg >= lim)
        {
            calc.Add($"세로(가)는 가장 좁은 구분이라 너비 {big.Groups[3].Value}m 이상인지 도로 너비 확인");
            return new(IdRoad, title, CardStatus.확인필요, $"{side} — 연면적 {gg:#,0.##}㎡라 도로 너비 {big.Groups[3].Value}m 이상 · 접하는 길이 {big.Groups[4].Value}m 이상 확인",
                string.Join("\n", calc), "건축법 시행령 제28조②", excerpt, Group: EntryLayout.G기본, Law: law, Result: "도로 너비 확인", Mark: T);
        }
        return new(IdRoad, title, CardStatus.가능, $"{side} — 도로에 접함", string.Join("\n", calc), "건축법 제44조①", excerpt,
            NeedsArchitect: false, Group: EntryLayout.G기본, Law: law, Result: $"가능 ({side})", Mark: O);
    }

    /// <summary>공사 뒤 연면적 합계 — 신축은 넣은 연면적, 증축은 대장 연면적 + 증축 면적.</summary>
    internal static double? GrossAfter(EntryFacts f) => f.Work switch
    {
        EntryWork.신축 => f.Area,
        EntryWork.증축 => f.Area is double a ? (f.Register?.TotalGrossFloorArea ?? 0) + a : null,
        _ => f.Register?.TotalGrossFloorArea,
    };

    // ── 교육환경보호구역 ─────────────────────────────────────────

    /// <summary>
    /// 업종 낱말 → 교육환경법 제9조 호 글에 들어 있는 말. 호 번호는 원문에서 이 말로 찾는다(번호를 박아 두지 않는다).
    /// </summary>
    internal static readonly (string Pattern, string LawWord)[] SchoolAliases =
    {
        ("PC방|피시방|인터넷컴퓨터게임|인터넷게임", "인터넷컴퓨터게임시설제공업"),
        ("게임|오락실|아케이드", "게임제공업"),
        ("노래방|노래연습장|코인노래", "노래연습장업"),
        ("단란주점", "단란주점영업"),
        ("유흥주점|룸살롱|나이트|클럽|카바레", "유흥주점영업"),
        ("숙박|모텔|여관|호텔|게스트하우스|여인숙|생활숙박", "숙박업"),
        ("무도장|무도학원|콜라텍|댄스홀", "무도학원 및 무도장"),
        ("비디오방|DVD방|비디오물감상", "비디오물감상실업"),
        ("복합영상물", "복합영상물제공업"),
        ("담배", "담배"),
        ("카지노", "카지노업"),
        ("경마|장외발매|경륜|경정", "장외발매소"),
        ("사행", "사행행위영업"),
        ("화장장|화장시설|봉안|납골|자연장", "화장시설"),
        ("도축", "도축업"),
        ("가축시장", "가축시장"),
        ("제한상영관", "제한상영관"),
        ("레미콘", "레미콘"),
        ("가스충전|LPG|엘피지|충전소|가스저장", "충전"),
        ("폐기물", "폐기물"),
        ("총포|화약", "화약류"),
        ("중독자재활|알코올|약물중독", "중독자재활시설"),
    };

    /// <summary>
    /// 교육환경보호구역 — 토지이용계획확인원의 절대보호구역 · 상대보호구역과 업종을 교육환경법 제9조의 금지 시설(호)로 본다.
    /// 절대보호구역 = 금지, 상대보호구역 = 단서의 호 범위(예: 제14호~제27호 · 제29호~제32호)면 지역위원회 심의로 풀릴 수 있음.
    /// </summary>
    public static JudgmentCard School(EntryFacts f)
    {
        const string title = "교육환경보호구역";
        var law = "교육환경법 제8조 · 제9조";
        var zones = f.Zones ?? Array.Empty<string>();
        var abs = zones.Any(z => z.Contains("절대보호구역"));
        var rel = zones.Any(z => z.Contains("상대보호구역"));
        var any = abs || rel || zones.Any(z => z.Contains("교육환경보호구역"));
        var t = f.Site;
        if (!any)
            return new(IdSchool, title, CardStatus.해당없음, "토지이용계획확인원에 교육환경보호구역 없음", "", law,
                NeedsArchitect: false, Group: EntryLayout.G기본, Law: law, Result: "해당 없음", Mark: O);
        var zoneName = abs ? "절대보호구역" : rel ? "상대보호구역" : "교육환경보호구역";
        if (t?.School9 is not { } body)
            return new(IdSchool, title, CardStatus.확인필요, $"{zoneName} 안 — 교육환경법 제9조 원문을 받지 못함", Group: EntryLayout.G기본, Law: law,
                Result: "건축사 확인", Mark: T);

        var hit = SchoolItem(f, body);
        var dist = Items(Para(t.School8, 1)).FirstOrDefault(i => i.Text.StartsWith(zoneName));
        var calc = new List<string> { $"토지이용계획확인원: {string.Join(" · ", zones.Where(z => z.Contains("보호구역")))}" };
        if (dist.No is not null) calc.Add($"제8조①{dist.No}호 {dist.Text}");
        if (hit is null)
        {
            calc.Add($"「{f.Use.Trim()}」은 제9조 금지 행위 · 시설 목록에 없음");
            return new(IdSchool, title, CardStatus.가능, $"{zoneName} 안 — 금지 시설 아님", string.Join("\n", calc), "교육환경법 제9조",
                First(body, 400), NeedsArchitect: false, Group: EntryLayout.G기본, Law: law, Result: "금지 시설 아님", Mark: O);
        }
        var (no, text) = hit.Value;
        calc.Add($"제9조 제{no}호: {First(text, 160)}");
        // 단서: "상대보호구역에서는 제14호부터 제27호까지 및 제29호부터 제32호까지에 규정된 행위 및 시설 중 … 심의 … 인정하는 행위 및 시설은 제외"
        var proviso = Regex.Match(body, @"다만, 상대보호구역에서는(.+?)제외한다");
        var ranges = proviso.Success
            ? Regex.Matches(proviso.Groups[1].Value, @"제(\d+)호부터 제(\d+)호까지").Select(m => (A: int.Parse(m.Groups[1].Value), B: int.Parse(m.Groups[2].Value))).ToList()
            : new();
        var n = int.TryParse(no, out var v) ? v : -1;
        var eased = ranges.Any(r => n >= r.A && n <= r.B);
        // 호 괄호의 학교 종류 제외(예: 「유치원 … 및 고등교육법 … 학교의 교육환경보호구역은 제외한다」) — 가까운 학교 종류에 따라 금지가 아닐 수 있다.
        var bySchool = Regex.IsMatch(text, @"학교의 교육환경보호구역은 제외");
        if (bySchool) calc.Add("이 호는 괄호에 적힌 학교(유치원 · 대학 등)의 보호구역이면 제외 — 가까운 학교 종류 확인");
        var excerpt = $"제9조(교육환경보호구역에서의 금지행위 등) … {(proviso.Success ? proviso.Value : "")}\n{no}. {text}";
        if (abs || !eased)
        {
            if (!abs && !rel)
            {
                calc.Add("절대 · 상대 구분이 확인원에 없음 — 구분 확인");
                return new(IdSchool, title, CardStatus.확인필요, $"교육환경보호구역 안 — 제9조 제{no}호 금지 시설", string.Join("\n", calc), "교육환경법 제9조",
                    excerpt, Group: EntryLayout.G기본, Law: law, Result: "보호구역 구분 확인", Mark: T);
            }
            return new(IdSchool, title, bySchool ? CardStatus.조건부 : CardStatus.불가, $"{zoneName} 안 — 제9조 제{no}호 금지 시설", string.Join("\n", calc),
                "교육환경법 제9조", excerpt, NeedsArchitect: bySchool, Group: EntryLayout.G기본, Law: law,
                Result: bySchool ? "금지 시설 — 학교 종류 확인" : $"{zoneName} 금지 시설", Mark: bySchool ? T : X);
        }
        calc.Add($"상대보호구역의 제{no}호는 교육감이 지역위원회 심의로 인정하면 할 수 있음(제9조 단서)");
        return new(IdSchool, title, CardStatus.조건부, $"상대보호구역 안 — 제9조 제{no}호, 교육환경 심의 필요", string.Join("\n", calc),
            "교육환경법 제9조 단서", excerpt, Group: EntryLayout.G기본, Law: law, Result: "교육환경 심의 필요", Mark: T);
    }

    /// <summary>업종(입력 · 별표 1 분류 이름)을 제9조 호로 — 가장 먼저 맞는 낱말의 호. 없으면 null.</summary>
    internal static (string No, string Text)? SchoolItem(EntryFacts f, string body)
    {
        var words = $"{f.Use} {f.Classification?.Result?.Label} {f.Classification?.Result?.ClassName}";
        var items = Items(body);
        foreach (var (pattern, lawWord) in SchoolAliases)
        {
            if (!Regex.IsMatch(words, pattern, RegexOptions.IgnoreCase)) continue;
            var hit = items.FirstOrDefault(i => i.Text.Contains(lawWord));
            if (hit.No is not null) return hit;
        }
        return null;
    }

    // ── 군사 관련 구역 ───────────────────────────────────────────

    /// <summary>
    /// 군사기지 · 군사시설 보호구역(통제 · 제한보호구역)은 신축 · 증축 · 용도변경 모두 관할부대 협의(법 제13조①1호),
    /// 대공방어협조구역은 일정 높이 이상 건축(②2호 · 영 제13조④ — 대공화기 수평조준선 높이, 공개 자료 없음),
    /// 비행안전구역은 높이 제한 저촉 우려가 있는 건축(②1호)이 협의 대상.
    /// </summary>
    public static JudgmentCard Military(EntryFacts f)
    {
        const string title = "군사 관련 구역 (높이 협의)";
        var law = "군사기지법 제13조 · 시행령 제13조";
        var zones = f.Zones ?? Array.Empty<string>();
        var guard = zones.Where(z => Regex.IsMatch(z, "통제보호구역|제한보호구역|군사기지및군사시설보호구역|군사시설보호구역")).ToList();
        var air = zones.Where(z => z.Contains("대공방어협조구역")).ToList();
        var fly = zones.Where(z => z.Contains("비행안전")).ToList();
        if (guard.Count + air.Count + fly.Count == 0)
            return new(IdMilitary, title, CardStatus.해당없음, "토지이용계획확인원에 군사 관련 구역 없음", "", law,
                NeedsArchitect: false, Group: EntryLayout.G규모, Law: law, Result: "해당 없음", Mark: O);
        var t = f.Site;
        var p1 = Para(t?.Military13, 1);
        var p2 = Para(t?.Military13, 2);
        var d4 = Para(t?.MilitaryDecree13, 4);
        var calc = new List<string> { $"토지이용계획확인원: {string.Join(" · ", guard.Concat(air).Concat(fly))}" };
        var change = f.Work == EntryWork.용도변경;
        var reasons = new List<string>();
        if (guard.Count > 0)
        {
            var i1 = Items(p1).FirstOrDefault(i => i.No == "1");
            var covers = i1.Text is { } tx && (!change || tx.Contains("용도변경"));
            if (covers) reasons.Add("보호구역 — 관할부대 협의");
            calc.Add($"보호구역 안의 허가는 관할부대와 협의(법 제13조①" + (i1.Text is null ? ")" : $"1호 {i1.Text})"));
        }
        var items2 = Items(p2);
        if (air.Count > 0 && !change)
        {
            var i = items2.FirstOrDefault(x => x.Text.Contains("대공방어협조구역"));
            reasons.Add("대공방어협조구역 — 일정 높이 이상이면 협의");
            calc.Add($"법 제13조②{i.No ?? "2"}호: {i.Text ?? "대공방어협조구역 안 일정 높이 이상 건축"}");
            if (d4 is not null) calc.Add($"그 높이(영 제13조④): {First(d4[1..].Trim(), 160)} — 공개 자료가 없어 관할부대에 확인");
        }
        if (fly.Count > 0 && !change)
        {
            var i = items2.FirstOrDefault(x => x.Text.Contains("비행안전구역"));
            reasons.Add("비행안전구역 — 높이 제한 저촉 우려 시 협의");
            calc.Add($"법 제13조②{i.No ?? "1"}호: {i.Text ?? "비행안전구역 안 높이 제한 저촉 우려 건축"}");
        }
        var excerpt = string.Join("\n\n", new[] { p1 is null ? "" : First(p1, 500), p2 ?? "", d4 ?? "" }.Where(x => x.Length > 0));
        if (reasons.Count == 0)
            return new(IdMilitary, title, CardStatus.해당없음, "용도만 바꿈 — 높이 협의 대상 아님", string.Join("\n", calc), law, excerpt,
                NeedsArchitect: false, Group: EntryLayout.G규모, Law: law, Result: "협의 대상 아님", Mark: O);
        return new(IdMilitary, title, CardStatus.확인필요, string.Join(" · ", reasons), string.Join("\n", calc), law, excerpt,
            Group: EntryLayout.G규모, Law: law, Result: "관할부대 협의 확인", Mark: T);
    }

    // ── 승강기 ─────────────────────────────────────────────────

    /// <summary>승강기 — 건축법 제64조①(층수 · 연면적 기준)과 시행령 제89조(6층 예외). 신축 · 증축만.</summary>
    public static JudgmentCard? Elevator(EntryFacts f)
    {
        if (f.Work == EntryWork.용도변경) return null;
        const string title = "승강기";
        var law = "건축법 제64조 · 시행령 제89조";
        var p1 = Para(f.Site?.Elevator64, 1);
        var m = p1 is null ? Match.Empty : Regex.Match(p1, @"(\d+)층 이상으로서 연면적이\s*(\S+?)\s*제곱미터 이상");
        if (!m.Success)
            return new(IdElevator, title, CardStatus.확인필요, "건축법 제64조 원문을 받지 못함", Group: EntryLayout.G추가, Law: law, Mark: T);
        var floorsNeed = int.Parse(m.Groups[1].Value);
        var areaNeed = Num(m.Groups[2].Value) ?? double.MaxValue;
        var gross = GrossAfter(f);
        var excerpt = string.Join("\n\n", new[] { p1!, Para(f.Site?.Elevator64, 2) ?? "", f.Site?.Elevator89 ?? "" }.Where(x => x.Length > 0));
        var calc = new List<string> { $"기준(제64조①): {floorsNeed}층 이상이면서 연면적 {m.Groups[2].Value}㎡ 이상 → 승강기 설치" };
        if (f.Floors is not int floors)
            return new(IdElevator, title, CardStatus.확인필요, "층수 누락으로 승강기 판단 불가", string.Join("\n", calc), "건축법 제64조①", excerpt,
                Group: EntryLayout.G추가, Law: law, Result: "층수 누락", Mark: T);
        calc.Add($"이 건물: 지상 {floors}층" + (gross is double g ? $" · 연면적 {g:#,0.##}㎡" + (f.Work == EntryWork.증축 ? "(대장 + 증축)" : "") : ""));
        if (floors < floorsNeed)
            return new(IdElevator, title, CardStatus.해당없음, $"지상 {floors}층 — {floorsNeed}층 미만", string.Join("\n", calc), "건축법 제64조①", excerpt,
                NeedsArchitect: false, Group: EntryLayout.G추가, Law: law, Result: "설치 의무 없음", Mark: O);
        if (gross is not double gg)
            return new(IdElevator, title, CardStatus.확인필요, "면적 누락으로 승강기 판단 불가", string.Join("\n", calc), "건축법 제64조①", excerpt,
                Group: EntryLayout.G추가, Law: law, Result: "면적 누락", Mark: T);
        if (gg < areaNeed)
            return new(IdElevator, title, CardStatus.해당없음, $"연면적 {gg:#,0.##}㎡ — {m.Groups[2].Value}㎡ 미만", string.Join("\n", calc), "건축법 제64조①",
                excerpt, NeedsArchitect: false, Group: EntryLayout.G추가, Law: law, Result: "설치 의무 없음", Mark: O);
        // 영 제89조: "층수가 6층인 건축물로서 각 층 거실의 바닥면적 300제곱미터 이내마다 1개소 이상의 직통계단을 설치한 건축물"
        var ex = Regex.Match(f.Site?.Elevator89 ?? "", @"층수가\s*(\d+)층인 건축물로서(.+?)을 말한다");
        if (ex.Success && int.Parse(ex.Groups[1].Value) == floors)
            calc.Add($"예외(영 제89조): {floors}층 건축물로서{ex.Groups[2].Value.TrimEnd()}이면 제외");
        var h = Regex.Match(Para(f.Site?.Elevator64, 2) ?? "", @"높이\s*(\d+)미터를 초과");
        if (h.Success) calc.Add($"높이 {h.Groups[1].Value}m를 넘으면 비상용승강기 추가(제64조②)");
        return new(IdElevator, title, CardStatus.대상, $"지상 {floors}층 · 연면적 {gg:#,0.##}㎡ — 승강기 설치", string.Join("\n", calc), "건축법 제64조①",
            excerpt, NeedsArchitect: false, Group: EntryLayout.G추가, Law: law,
            Result: ex.Success && int.Parse(ex.Groups[1].Value) == floors ? "승강기 설치 (직통계단 예외 있음)" : "승강기 설치", Mark: O);
    }

    // ── 다중이용업소 ─────────────────────────────────────────────

    /// <summary>
    /// 업종 낱말 → 다중이용업소법 시행령 제2조(또는 시행규칙 제2조) 호 글에 들어 있는 말. 호 번호는 원문에서 이 말로 찾는다.
    /// Rule = 시행규칙(영 제2조제8호 "행정안전부령으로 정하는 영업").
    /// </summary>
    internal static readonly (string Pattern, string LawWord, bool Rule)[] MultiAliases =
    {
        ("키즈카페", "키즈카페업", true),
        ("방탈출", "방탈출카페업", true),
        ("만화카페|만화방", "만화카페업", true),
        ("콜라텍", "콜라텍업", true),
        ("수면방", "수면방업", true),
        ("전화방|화상대화방", "전화방업", true),
        ("단란주점|유흥주점|룸살롱|나이트|클럽", "단란주점영업과 유흥주점영업", false),
        ("휴게음식점|일반음식점|제과점|음식점|식당|카페|커피|베이커리|빵집|분식|치킨|호프|주점|술집|레스토랑", "휴게음식점영업ㆍ제과점영업 또는 일반음식점영업", false),
        ("영화관|영화상영|비디오방|DVD방|비디오물|복합영상", "영화상영관", false),
        ("학원", "학원", false),
        ("찜질|사우나|목욕|불가마|한증", "목욕장업", false),
        ("PC방|피시방|게임|오락실", "게임제공업", false),
        ("노래방|노래연습장|코인노래", "노래연습장업", false),
        ("산후조리", "산후조리업", false),
        ("고시원|고시텔", "고시원업", false),
        ("사격장", "권총사격장", false),
        ("스크린골프|골프연습장|실내골프|가상체험", "가상체험 체육시설업", false),
        ("안마", "안마시술소", false),
    };

    /// <summary>
    /// 다중이용업소 안전시설 — 업종이 시행령 제2조(또는 시행규칙 제2조)의 영업이면 대상. 음식점은 영업장 바닥면적 기준(원문의 100㎡ · 지하 66㎡)과
    /// 1층 · 지상과 직접 접하는 층 예외를, 게임제공업은 같은 층 예외를 본다. 학원 · 목욕장은 수용인원 기준이라 수용인원으로 정한다.
    /// </summary>
    public static JudgmentCard MultiUse(EntryFacts f)
    {
        const string title = "다중이용업소 안전시설";
        var law = "다중이용업소법 시행령 제2조";
        var t = f.Site;
        if (t?.MultiUse2 is not { } body)
            return new(IdMultiUse, title, CardStatus.확인필요, "다중이용업소법 시행령 제2조 원문을 받지 못함", Group: EntryLayout.G추가, Law: law, Mark: T);
        var words = $"{f.Use} {f.Classification?.Result?.Label}";
        var items = Items(body);
        var ruleItems = Items(t.MultiUseRule2);
        foreach (var (pattern, lawWord, rule) in MultiAliases)
        {
            if (!Regex.IsMatch(words, pattern, RegexOptions.IgnoreCase)) continue;
            if (rule)
            {
                var r = ruleItems.FirstOrDefault(i => i.Text.Contains(lawWord));
                if (r.No is null) continue;
                var block = ItemBlock(t.MultiUseRule2, r.No) ?? r.Text;
                var small = Regex.Match(block, @"바닥면적의 합계가\s*(\S+?)제곱미터 미만인 경우는 제외");
                var calc = $"시행규칙 제2조 제{r.No}호(영 제2조제8호의 영업): {First(r.Text, 160)}" +
                           (small.Success ? $"\n영업장 바닥면적 합계 {small.Groups[1].Value}㎡ 미만은 제외" + (f.Area is double a ? $" — 이 면적 {a:#,0.##}㎡" : "") : "");
                if (small.Success && f.Area is double a2 && a2 < (Num(small.Groups[1].Value) ?? 0))
                    return new(IdMultiUse, title, CardStatus.해당없음, $"영업장 {a2:#,0.##}㎡ — {small.Groups[1].Value}㎡ 미만 제외", calc, "다중이용업소법 시행규칙 제2조",
                        block, NeedsArchitect: false, Group: EntryLayout.G추가, Law: law + " · 시행규칙 제2조", Result: "다중이용업 아님", Mark: O);
                return Target(calc, block, "다중이용업소법 시행규칙 제2조", law + " · 시행규칙 제2조");
            }
            // 1호 가목(음식점) · 나목(단란 · 유흥)은 제1호의 목 — 같은 말이 든 제1의2호(공유주방)보다 먼저 제1호 안에서 찾는다.
            (string No, string Text) hit = ItemBlock(body, "1") is { } one && one.Contains(lawWord) ? ("1", one)
                : lawWord == "학원" ? items.FirstOrDefault(i => i.Text.Contains("에 따른 학원"))
                : items.FirstOrDefault(i => i.Text.Contains(lawWord));
            if (hit.No is null) continue;
            var blk = ItemBlock(body, hit.No) ?? hit.Text;
            return Judge(f, hit.No, blk, lawWord, law);
        }
        return new(IdMultiUse, title, CardStatus.해당없음, $"「{f.Use.Trim()}」은 시행령 제2조 · 시행규칙 제2조의 영업이 아님", "", law,
            NeedsArchitect: false, Group: EntryLayout.G추가, Law: law, Result: "다중이용업 아님", Mark: O);

        JudgmentCard Target(string calc, string excerpt, string basis, string lawName) =>
            new(IdMultiUse, title, CardStatus.대상, "다중이용업 — 안전시설등 설치 · 완비증명", calc + "\n영업 전에 안전시설등(소방 · 피난 · 영업장 구획)을 갖추고 소방서 완비증명",
                basis, excerpt, NeedsArchitect: false, Group: EntryLayout.G추가, Law: lawName, Result: "안전시설 설치 대상", Mark: O);
    }

    private static JudgmentCard Judge(EntryFacts f, string no, string block, string lawWord, string law)
    {
        const string title = "다중이용업소 안전시설";
        var head = $"시행령 제2조 제{no}호: {First(block.Split('\n')[0], 160)}";
        var floor = FloorOf(f);
        // 1호 가목(음식점) — "바닥면적 … 합계가 100제곱미터(영업장이 지하층에 설치된 경우에는 … 66제곱미터) 이상"
        if (lawWord.StartsWith("휴게음식점"))
        {
            var ga = block.Split('\n').FirstOrDefault(l => l.Contains(lawWord)) ?? block;
            var th = Regex.Match(ga, @"합계가\s*(\S+?)제곱미터\(영업장이 지하층에 설치된 경우에는[^)]*?(\S+?)제곱미터\)\s*이상");
            var calc = new List<string> { $"시행령 제2조 제{no}호 {First(ga, 160)}" };
            if (!th.Success)
                return new(IdMultiUse, title, CardStatus.확인필요, "음식점 면적 기준을 원문에서 읽지 못함", string.Join("\n", calc), "다중이용업소법 시행령 제2조",
                    block, Group: EntryLayout.G추가, Law: law, Result: "건축사 확인", Mark: T);
            var under = floor?.Below == true;
            var need = Num(th.Groups[under ? 2 : 1].Value) ?? double.MaxValue;
            calc.Add($"기준: 영업장 바닥면적 합계 {th.Groups[1].Value}㎡ 이상(지하층은 {th.Groups[2].Value}㎡ 이상)");
            if (f.Area is not double a)
                return new(IdMultiUse, title, CardStatus.확인필요, "면적 누락으로 다중이용업 판단 불가", string.Join("\n", calc), "다중이용업소법 시행령 제2조",
                    block, Group: EntryLayout.G추가, Law: law, Result: "면적 누락", Mark: T);
            calc.Add((f.Work == EntryWork.용도변경 ? "이 영업장: " : "넣은 면적(영업장으로 봄): ") + $"{(floor?.Label is { } fl ? fl + " · " : "")}{a:#,0.##}㎡");
            if (a < need)
                return new(IdMultiUse, title, CardStatus.해당없음, $"영업장 {a:#,0.##}㎡ — {th.Groups[under ? 2 : 1].Value}㎡ 미만", string.Join("\n", calc),
                    "다중이용업소법 시행령 제2조", block, NeedsArchitect: false, Group: EntryLayout.G추가, Law: law, Result: "다중이용업 아님", Mark: O);
            if (floor?.Ground == true)
            {
                calc.Add("지상 1층 · 지상과 직접 접하는 층에서 주된 출입구가 바로 밖(지면)으로 나면 제외(제1호가목 단서)");
                return new(IdMultiUse, title, CardStatus.조건부, $"{floor.Label} 영업장 — 출입구가 바로 밖으로 나면 제외", string.Join("\n", calc),
                    "다중이용업소법 시행령 제2조", block, NeedsArchitect: false, Group: EntryLayout.G추가, Law: law,
                    Result: "1층 출입구면 제외 — 아니면 설치 대상", Mark: O);
            }
            if (floor is null) calc.Add("영업장이 지상 1층(또는 지상과 직접 접하는 층)이고 주된 출입구가 바로 밖으로 나면 제외(제1호가목 단서)");
            return Target(calc);
        }
        // 5호(게임제공업 · 인터넷컴퓨터게임시설제공업) — 1층 예외
        var calc2 = new List<string> { head };
        if (Regex.IsMatch(block, "지상 1층") && floor?.Ground == true)
        {
            calc2.Add("영업장이 지상 1층 · 지상과 직접 접하는 층이고 주된 출입구가 바로 밖으로 나면 제외(단서)");
            return new(IdMultiUse, title, CardStatus.조건부, $"{floor.Label} 영업장 — 출입구가 바로 밖으로 나면 제외", string.Join("\n", calc2),
                "다중이용업소법 시행령 제2조", block, NeedsArchitect: false, Group: EntryLayout.G추가, Law: law,
                Result: "1층 출입구면 제외 — 아니면 설치 대상", Mark: O);
        }
        // 3호(학원) · 4호(목욕장) — 수용인원 기준(소방시설법 시행령 별표 7로 셈)
        var people = Regex.Match(block, @"수용인원[^0-9]{0,40}?(\d+)명 이상");
        if (people.Success)
        {
            calc2.Add($"수용인원(소방시설법 시행령 별표 7로 셈) {people.Groups[1].Value}명 이상 등 원문 조건에 맞으면 대상");
            return new(IdMultiUse, title, CardStatus.확인필요, $"수용인원 {people.Groups[1].Value}명 이상이면 대상", string.Join("\n", calc2),
                "다중이용업소법 시행령 제2조", block, Group: EntryLayout.G추가, Law: law, Result: "수용인원으로 정함", Mark: T);
        }
        return Target(calc2);

        JudgmentCard Target(List<string> calc)
        {
            calc.Add("영업 전에 안전시설등(소방 · 피난 · 영업장 구획)을 갖추고 소방서 완비증명");
            return new(IdMultiUse, title, CardStatus.대상, "다중이용업 — 안전시설등 설치 · 완비증명", string.Join("\n", calc), "다중이용업소법 시행령 제2조",
                block, NeedsArchitect: false, Group: EntryLayout.G추가, Law: law, Result: "안전시설 설치 대상", Mark: O);
        }
    }

    /// <summary>영업장 층 — 용도변경은 고른 층(대장 칸), 신축 · 증축은 모름(null).</summary>
    internal sealed record FloorFact(string Label, bool Below, bool Ground);

    internal static FloorFact? FloorOf(EntryFacts f)
    {
        // 읽는 법은 EntryCards.UnitFloors와 같다 — "지하" 또는 B로 시작하면 지하층, 숫자가 층 번호.
        var s = (f.UnitFloorLabel ?? "").Trim();
        var digits = Regex.Match(s, "[0-9]+");
        if (s.Length == 0 || !digits.Success) return null;
        var below = s.Contains("지하") || s.StartsWith("B", StringComparison.OrdinalIgnoreCase);
        var no = int.Parse(digits.Value);
        return new FloorFact(below ? $"지하 {no}층" : $"{no}층", below, !below && no == 1);
    }

    /// <summary>체크리스트에 넣을 여섯 줄 — 묶음(기본사항 · 규모 · 추가 필요사항)은 카드의 Group 그대로.</summary>
    public static IReadOnlyList<JudgmentCard> Build(EntryFacts f) =>
        new[] { Jimok(f), Road(f), School(f), Military(f), Elevator(f), MultiUse(f) }.Where(c => c is not null).Select(c => c!).ToList();
}

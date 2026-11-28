using System.Text.RegularExpressions;
using LawReview.Core.Ai;
using LawReview.Core.Models;

namespace LawReview.Core.Review;

/// <summary>
/// 규칙 판정에 쓰는 이 건물의 사실 — 입구 입력과 건축물대장에서 온다. 모르는 값은 null(그 요건은 정하지 않는다).
/// </summary>
public sealed record RuleFacts
{
    /// <summary>건축법 시행령 별표 1의 호 이름("제2종 근린생활시설").</summary>
    public string ClassName { get; init; } = "";
    /// <summary>업종 낱말("휴게음식점") — "제2종 근린생활시설 중 공연장ㆍ종교집회장"처럼 세부 용도가 붙은 요건을 볼 때.</summary>
    public IReadOnlyList<string> Words { get; init; } = Array.Empty<string>();
    /// <summary>건축법 시행령 별표 1의 호 번호(제4호 → 4). 모르면 0.</summary>
    public int ClassNo { get; init; }
    /// <summary>이번 공사의 그 용도 바닥면적 — 신축·증축은 입력 면적, 용도변경은 바꾸는 면적.</summary>
    public double UseArea { get; init; }
    /// <summary>별표 1의 호 이름 전부 — 요건 글에서 용도 목록을 나눌 때 쓴다.</summary>
    public IReadOnlyList<string> ClassNames { get; init; } = Array.Empty<string>();
    public int? FloorsAbove { get; init; }
    public int? FloorsBelow { get; init; }
    public double? Height { get; init; }
    /// <summary>연면적(공사 뒤 전체).</summary>
    public double TotalArea { get; init; }
    /// <summary>
    /// 지상 한 층 바닥면적의 상한 — 건축면적(외벽 중심선으로 둘러싸인 부분의 수평투영면적)보다 큰 지상층 바닥면적은 없다.
    /// 층별 면적(<see cref="Floors"/>)을 모를 때 "그 층 바닥면적이 N㎡ 이상" 요건을 못 미침으로 정하는 데만 쓴다.
    /// </summary>
    public double? MaxFloorArea { get; init; }
    /// <summary>층별 바닥면적(대장·면적표) — 모르면 비운다.</summary>
    public IReadOnlyList<(int No, bool Below, double Area)> Floors { get; init; } = Array.Empty<(int, bool, double)>();
    /// <summary>대장 주구조("철근콘크리트구조") — 모르면 빈 값.</summary>
    public string Structure { get; init; } = "";
    /// <summary>대지에 기존 건축물이 있나(건축물대장) — 대장을 못 받았으면 null.</summary>
    public bool? HasExisting { get; init; }
}

/// <summary>
/// **건축법령 원문 규칙 판정(11-26)** — 건축주·중개사 체크리스트에서 AI 판정 자리를 대신한다.
///
/// 원문의 요건(용도지역·대지면적·연면적·층수·층 바닥면적·용도 목록)을 이 건물 사실과 견줘 결론을 낸다. 숫자 기준은 늘
/// 인용 조문 원문에서 읽는다(코드에 박힌 숫자 없음). 결론마다 판정을 가른 원문 문구를 근거로 붙이고, 엔진이 그 문구가
/// 실제 원문에 있는지 대조한다(<see cref="ReviewEngine.CheckEvidence"/>) — 원문이 바뀌어 문구가 사라지면 판정은 버려진다.
///
/// 사유 첫 줄은 <c>결론: …</c>(체크리스트 결과 칸), 둘째 줄부터 가른 사실이다. 설계 때 정해지는 사실(높이·지하층·용도별 면적)만
/// 남으면 <c>결론: 조건부 · …</c>로 원문 요건을 그대로 보인다(판정은 확인필요로 남는다). 규칙이 없는 항목은 <paramref name="fallback"/>에 맡긴다.
/// </summary>
public sealed partial class RuleJudge : IJudgmentProvider
{
    public const string ConclusionMark = "결론: ";
    public const string ConditionalMark = "조건부 · ";

    private readonly RuleFacts _f;
    private readonly IJudgmentProvider _fallback;

    public RuleJudge(RuleFacts facts, IJudgmentProvider? fallback = null)
    {
        _f = facts;
        _fallback = fallback ?? new OfflineJudgmentProvider();
    }

    public Task<Judgment> JudgeAsync(ChecklistItem item, IReadOnlyList<CitedArticle> articles, ProjectInput project,
        CancellationToken ct = default)
    {
        var law = new Law(articles);
        Judgment? j = item.Id switch
        {
            "sunlight_height" => Sunlight(law, project),
            "street_height_limit" => StreetHeight(law, project),
            "building_line" => BuildingLine(law, project),
            "setback" => Setback(law, articles, project),
            "landscaping" => Landscaping(law, project),
            "open_space" => OpenSpace(law, project),
            "firefighter_window" => FirefighterWindow(law),
            "direct_stairs" => DirectStairs(law),
            "escape_stairs" => EscapeStairs(law),
            "fire_compartment" => FireCompartment(law),
            "fire_resistance" => FireResistance(law),
            "finishing_materials" => Finishing(law, project),
            "smoke_vent" => SmokeVent(law),
            "emergency_elevator" => EmergencyElevator(law),
            "bf_cert" => BfCert(law, project),
            "energy_plan" => EnergyPlan(law, project),
            "traffic_impact" => Traffic(law),
            "deliberation" => Deliberation(law, articles, project),
            _ => null,
        };
        return j is not null ? Task.FromResult(j) : _fallback.JudgeAsync(item, articles, project, ct);
    }

    // ── 결과 만들기 ────────────────────────────────────────────────

    private static Judgment Yes(string conclusion, string why, string quote) =>
        new(Applicability.적용, $"{ConclusionMark}{conclusion}\n{why}".TrimEnd(), quote);

    private static Judgment No(string why, string quote) =>
        new(Applicability.해당없음, $"{ConclusionMark}해당 없음\n{why}".TrimEnd(), quote);

    private static Judgment Cond(string condition, string why, string quote) =>
        new(Applicability.확인필요, $"{ConclusionMark}{ConditionalMark}{condition}\n{why}".TrimEnd(), quote);

    // ── 원문 읽기 ─────────────────────────────────────────────────

    /// <summary>인용 조문 원문. 패턴은 띄어쓰기를 없앤 글에 건다(원문 줄바꿈·띄어쓰기가 판마다 다르다).</summary>
    private sealed class Law
    {
        private readonly IReadOnlyList<CitedArticle> _a;
        public Law(IReadOnlyList<CitedArticle> a) => _a = a;

        /// <summary>법령 이름(포함)·조문 번호로 본문. 없으면 빈 값.</summary>
        public string Body(string lawName, string article) =>
            _a.FirstOrDefault(c => c.ArticleNo == article && Sq(c.LawName) == Sq(lawName))?.Body ?? "";

        public string All => string.Join("\n", _a.Select(c => c.Body));
        public string AllOf(string lawPart) => string.Join("\n", _a.Where(c => c.LawName.Contains(lawPart)).Select(c => c.Body));

        public static Match Find(string text, string pattern) => Regex.Match(Sq(text), pattern);
        public static bool Has(string text, string squashed) => Sq(text).Contains(squashed, StringComparison.Ordinal);
    }

    private static string Sq(string? s) => Regex.Replace(s ?? "", @"\s", "");
    private static double? Num(string s) => CriterionReader.ParseKoreanNumber(s);
    private static string A(double v) => v.ToString("#,##0.##");

    /// <summary>항 하나의 글(①~⑳ 다음 항 앞까지).</summary>
    private static string Paragraph(string body, char mark)
    {
        var i = body.IndexOf(mark);
        if (i < 0) return "";
        var j = body.IndexOfAny("①②③④⑤⑥⑦⑧⑨⑩⑪⑫⑬⑭⑮".Where(c => c > mark).ToArray(), i + 1);
        return j < 0 ? body[i..] : body[i..j];
    }

    /// <summary>항 안의 호("1. …" 줄과 그 아래 목) — 호 번호("1", "1의2") → 글.</summary>
    private static Dictionary<string, string> Items(string paragraph)
    {
        var d = new Dictionary<string, string>();
        string? key = null;
        foreach (var raw in paragraph.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            var m = Regex.Match(line, @"^(\d+(?:의\d+)?)\.\s*(.*)$");
            if (m.Success) { key = m.Groups[1].Value; d[key] = m.Groups[2].Value; continue; }
            if (key is not null && line.Length > 0) d[key] += "\n" + line;
        }
        return d;
    }

    // ── 용도 목록 ─────────────────────────────────────────────────

    /// <summary>
    /// 요건 글(호·목)에 이 건물 용도가 들었나. 호 이름이 있어야 하고, "호 이름 중 …"처럼 세부 용도가 붙었으면 업종 낱말이 그 목록에 있어야 한다.
    /// 호 이름 바로 뒤 괄호가 제외("…은 제외한다")이고 업종 낱말이 그 안에 있으면 빠진다. 세부 목록은 다음 호 이름이 나오는 데까지.
    /// </summary>
    internal bool Listed(string clause)
    {
        var t = Sq(clause);
        var c = Sq(_f.ClassName);
        if (c.Length == 0) return false;
        var i = t.IndexOf(c, StringComparison.Ordinal);
        while (i >= 0)
        {
            // "제2종근린생활시설" 안의 "근린생활시설"처럼 다른 호 이름의 일부면 넘어간다.
            if (i > 0 && t[i - 1] is '종') { i = t.IndexOf(c, i + 1, StringComparison.Ordinal); continue; }
            var after = t[(i + c.Length)..];
            if (Regex.Match(after, @"^\(([^()]*)\)") is { Success: true } paren && paren.Value.Contains("제외")
                && _f.Words.Any(w => Sq(w).Length >= 2 && paren.Value.Contains(Sq(w))))
                return false;
            after = Regex.Replace(after, @"^\([^()]*\)", "");
            if (!after.StartsWith("중")) return true;
            var sub = after[1..];
            var cut = _f.ClassNames.Select(n => Sq(n)).Where(n => n.Length >= 3 && n != c)
                .Select(n => sub.IndexOf(n, StringComparison.Ordinal)).Where(k => k > 0).DefaultIfEmpty(sub.Length).Min();
            sub = Regex.Replace(sub[..cut], @"\([^()]*\)", "");
            var parts = Regex.Split(sub, "ㆍ|·|,|및|또는|의용도로|으로서|로서").Select(p => p.Trim()).Where(p => p.Length >= 2).ToList();
            return _f.Words.Select(Sq).Where(w => w.Length >= 2).Any(w => parts.Any(p => p.Contains(w) || w.Contains(p)));
        }
        return false;
    }

    private string Use => _f.Words.Count > 0 ? $"{_f.ClassName}({_f.Words[0]})" : _f.ClassName;

    private static string ZoneName(IReadOnlyList<string> zones) =>
        ZoneUseResolver.PickUseZone(zones) ?? zones.FirstOrDefault(z => z.EndsWith("지역")) ?? "용도지역";

    private bool Fireproof => Regex.IsMatch(Sq(_f.Structure), "철근콘크리트|철골철근콘크리트|철골조|강구조|철골구조");

    /// <summary>N층 이상 지상층 바닥면적 중 가장 큰 값(층별 면적을 알면 그 값, 모르면 건축면적 상한). 모르면 null.</summary>
    private double? MaxAbove(int fromFloor)
    {
        var known = _f.Floors.Where(x => !x.Below && x.No >= fromFloor).Select(x => x.Area).ToList();
        if (_f.Floors.Count > 0) return known.Count > 0 ? known.Max() : 0;
        return _f.MaxFloorArea;
    }

    /// <summary>N층 이상 지상층 바닥면적 합계(모르면 층수 × 건축면적 상한). 모르면 null.</summary>
    private double? SumAbove(int fromFloor)
    {
        if (_f.Floors.Count > 0) return _f.Floors.Where(x => !x.Below && x.No >= fromFloor).Sum(x => x.Area);
        if (_f.FloorsAbove is int a && _f.MaxFloorArea is double m) return Math.Max(0, a - fromFloor + 1) * m;
        return null;
    }

    private string AreaBasis => _f.Floors.Count > 0 ? "층별 바닥면적" : $"층 바닥면적 ≤ 건축면적 {A(_f.MaxFloorArea ?? 0)}㎡";

    // ── 항목별 규칙 ────────────────────────────────────────────────

    /// <summary>건축법 제61조① 대상 지역(전용·일반주거지역), ② 공동주택(일반·중심상업지역 제외).</summary>
    private Judgment? Sunlight(Law law, ProjectInput p)
    {
        var art = law.Body("건축법", "61");
        if (!Law.Has(art, "전용주거지역과일반주거지역안에서건축하는건축물은") || p.UseZones.Count == 0) return null;
        var zone = ZoneName(p.UseZones);
        if (p.UseZones.Any(z => Regex.IsMatch(Sq(z), "전용주거지역|일반주거지역")))
            return Yes("정북방향 인접 대지경계선에서 띄어 건축", $"{zone} — 전용·일반주거지역",
                "전용주거지역과 일반주거지역 안에서 건축하는 건축물은 일조 등의 확보를 위하여");
        if (Sq(_f.ClassName) == "공동주택" && Law.Has(art, "일반상업지역과중심상업지역에건축하는것은제외한다")
            && !p.UseZones.Any(z => Regex.IsMatch(Sq(z), "일반상업지역|중심상업지역")))
            return Yes("채광 등의 확보를 위한 높이 이하", $"{zone} · 공동주택 (제61조②)", "일반상업지역과 중심상업지역에 건축하는 것은 제외한다");
        return No($"{zone} — 전용·일반주거지역 아님", "전용주거지역과 일반주거지역 안에서 건축하는 건축물은");
    }

    /// <summary>건축법 제60조 — 토지이용계획에 가로구역별 최고높이 지정이 있으면 적용(토지이용계획 목록에 없는 구역은 지정되지 않은 것).</summary>
    private Judgment? StreetHeight(Law law, ProjectInput p)
    {
        var art = law.Body("건축법", "60");
        if (!Law.Has(art, "가로구역") || p.UseZones.Count == 0) return null;
        // 원문은 "가로구역[(街路區域): …]을 단위로 하여" — 괄호 뒤 구절만 근거로 옮긴다.
        const string quote = "을 단위로 하여 대통령령으로 정하는 기준과 절차에 따라 건축물의 높이를 지정ㆍ공고할 수 있다";
        if (p.UseZones.FirstOrDefault(z => Sq(z).Contains("가로구역")) is { } z)
            return Yes("지정·공고된 가로구역 높이 이하", $"{z} (토지이용계획)", quote);
        return No("토지이용계획에 가로구역별 최고높이 지정 없음", quote);
    }

    /// <summary>건축법 제46조① — 건축선은 대지와 도로의 경계선(소요 너비 미달 도로는 물러난 선).</summary>
    private Judgment? BuildingLine(Law law, ProjectInput p)
    {
        var art = law.Body("건축법", "46");
        if (!Law.Has(art, "대지와도로의경계선으로한다")) return null;
        var why = "도로 너비가 소요 너비에 못 미치면 중심선에서 소요 너비의 2분의 1 물러난 선";
        if (p.UseZones.Any(z => Sq(z).Contains("지구단위계획구역"))) why += " · 지구단위계획구역 — 지침의 건축한계선·지정선";
        return Yes("대지와 도로의 경계선", why, "대지와 도로의 경계선으로 한다");
    }

    /// <summary>
    /// 건축법 제58조 — 띄울 거리는 조례 별표가 정한다. 엔진이 조례 별표를 읽었는데 이 용도 행도 "그 밖의 건축물" 행도 없으면
    /// (<c>— 이 용도 행 없음</c> 인용) 띄울 거리가 없다. 다만 용도와 관계없이 지역으로 정한 행(전용주거지역)이 있으면 그 지역은 정하지 않는다.
    /// </summary>
    private Judgment? Setback(Law law, IReadOnlyList<CitedArticle> articles, ProjectInput p)
    {
        var act = law.Body("건축법", "58");
        if (!Law.Has(act, "조례로정하는거리이상을띄워야한다") || p.UseZones.Count == 0) return null;
        var table = articles.FirstOrDefault(c => c.Title.Contains("대지 안의 공지 기준") && c.Title.Contains("이 용도 행 없음"));
        if (table is null)
            return articles.FirstOrDefault(c => c.Title.Contains("대지 안의 공지 기준") && c.LawName.Contains("조례")) is { } rows
                ? SetbackTiers(law, rows, p) : null;
        // 지역으로 정한 행("가. 전용주거지역에 건축하는 건축물") — 행 머리만 본다(다른 행 단서의 "상업지역에 건축하는 공동주택"은 아니다).
        var zoneRows = Regex.Matches(table.Body, @"^\S+\s[가-힣]\.\s*(\S*지역)에\s*건축하는", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).Distinct().ToList();
        if (zoneRows.Any(z => p.UseZones.Any(u => Sq(u).Contains(z)))) return null;
        var label = Regex.Match(table.Title, @"^\[([^\]]+)\]").Groups[1].Value;
        return No($"{table.LawName} [{label}]에 {_f.ClassName} 행 없음", "해당 지방자치단체의 조례로 정하는 거리 이상을 띄워야 한다");
    }

    /// <summary>
    /// 조례 별표에서 이 용도가 "그 밖의 건축물" 행으로 간 경우 — 그 행의 칸(“건축물의 바닥면적의 합계가 2,000제곱미터 이상인 건축물 · 모든 지역: 1.5미터 이상”
    /// / “그 밖의 모든 건축물 · 모든 지역: 1미터 이상”)을 연면적(각 층 바닥면적의 합계)과 용도지역으로 고른다.
    /// 용도 이름이 든 행(단서가 붙는다)은 정하지 않는다. 별표의 "다중이 이용하는 건축물" 행이 있을 수 있으므로 시행령 제2조제17호
    /// 다중이용 건축물이 아님이 원문으로 정해질 때만 결론을 낸다.
    /// </summary>
    private Judgment? SetbackTiers(Law law, CitedArticle table, ProjectInput p)
    {
        if (_f.TotalArea <= 0) return null;
        var rows = table.Body.Replace("\r", "").Split('\n')
            .Select(l => Regex.Match(l.Trim(), @"^(?<side>건축선|인접대지경계선)\s+(?<label>[가-힣])\.\s*(?<target>.+?)\s*→\s*(?<d>.+)$"))
            .Where(m => m.Success).ToList();
        if (rows.Count == 0 || rows.Any(m => !SetbackRule.CatchAllTarget(m.Groups["target"].Value))) return null;
        if (MultiUse(law, p) is not { Is: false } multi) return null;

        var label = Regex.Match(table.Title, @"^\[([^\]]+)\]").Groups[1].Value;
        var picks = new List<string>();
        var facts = new List<string>();
        string? quote = null;
        foreach (var side in new[] { "건축선", "인접대지경계선" })
        {
            var mine = rows.Where(m => m.Groups["side"].Value == side).ToList();
            if (mine.Count == 0) continue;
            if (mine.Count > 1) return null;
            var pick = PickTier(mine[0].Groups["d"].Value, p);
            if (pick is null) return null;
            var name = side == "건축선" ? "건축선" : "인접 대지경계선";
            // 결과 칸은 짧게("건축선 1m·인접 0.5m 이상") — 원문 거리는 이 건물 칸·펼친 칸에 그대로 있다.
            picks.Add($"{(side == "건축선" ? "건축선" : "인접")} {Regex.Match(pick.Value.Value, @"[0-9.]+").Value}m");
            facts.Add($"{name}: {table.LawName} [{label}] {mine[0].Groups["label"].Value}. {Regex.Replace(mine[0].Groups["target"].Value, @"\s+", " ")} — {pick.Value.Why}");
            quote ??= pick.Value.Text;
        }
        if (picks.Count == 0 || quote is null) return null;
        facts.Add(multi.Why);
        return Yes(string.Join("·", picks) + " 이상", string.Join("\n", facts), quote);
    }

    /// <summary>
    /// 별표 행의 거리 칸들(" / "로 이음)에서 이 건물에 맞는 칸 하나 — (거리 값, 고른 사실, 칸 원문). 면적 구간("…합계가 N제곱미터 이상/미만인 건축물")은
    /// 연면적으로, 지역("모든 지역" · "준공업지역" · "그 밖의 지역")은 용도지역으로 고른다. 하나로 정해지지 않으면 null.
    /// </summary>
    private (string Value, string Why, string Text)? PickTier(string distances, ProjectInput p)
    {
        // "3미터 이상 / (4미터 이상)"처럼 괄호로 시작하는 조각은 앞 칸에 딸린 단서다 — 이런 칸은 정하지 않는다.
        var cells = Regex.Split(distances, @"\s/\s").Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        if (cells.Any(c => c.StartsWith("("))) return null;
        var parsed = new List<(string Text, string Zone, string Value, bool? AreaOk, bool Otherwise, string Why)>();
        foreach (var c in cells)
        {
            var segs = c.Split(" · ").Select(s => s.Trim()).ToList();
            var zv = Regex.Match(segs[^1], @"^(?<z>[^:]+?):\s*(?<v>.+)$");
            if (!zv.Success) return null;
            var cond = Sq(string.Join("", segs.Take(segs.Count - 1)));
            bool? ok = null;
            var why = "";
            var rest = cond.Contains("그밖의모든건축물");
            if (Regex.Match(cond, @"바닥면적의합계가(?<n>[0-9][0-9,.천백만]*)제곱미터(?<k>이상|미만)") is { Success: true } am
                && Num(am.Groups["n"].Value) is double n)
            {
                ok = am.Groups["k"].Value == "이상" ? _f.TotalArea >= n : _f.TotalArea < n;
                why = $"바닥면적 합계(연면적) {A(_f.TotalArea)}㎡ {(_f.TotalArea >= n ? "≥" : "<")} {A(n)}㎡";
            }
            else if (!rest && cond.Length > 0) return null;   // 읽지 못한 조건
            parsed.Add((c, Sq(zv.Groups["z"].Value), zv.Groups["v"].Value.Trim(), ok, rest, why));
        }
        // 면적 구간이 맞는 칸 → 없으면 "그 밖의 모든 건축물" 칸 → 구간이 없는 칸.
        var cand = parsed.Where(x => x.AreaOk == true).ToList();
        if (cand.Count == 0) cand = parsed.Where(x => x.Otherwise).Select(x => x with { Why = parsed.FirstOrDefault(y => y.AreaOk == false).Why ?? "" }).ToList();
        if (cand.Count == 0) cand = parsed.Where(x => x.AreaOk is null && !x.Otherwise).ToList();
        var zones = p.UseZones.Select(Sq).ToList();
        var byZone = cand.Where(x => x.Zone == "모든지역" || zones.Any(z => z.Contains(x.Zone))).ToList();
        if (byZone.Count == 0) byZone = cand.Where(x => x.Zone.StartsWith("그밖의")).ToList();
        if (byZone.Count != 1 || !Regex.IsMatch(byZone[0].Value, @"^[0-9.]+\s*미터\s*이상$")) return null;
        var hit = byZone[0];
        var zoneWhy = hit.Zone == "모든지역" ? "모든 지역" : $"{ZoneName(p.UseZones)}";
        return (hit.Value, string.Join(" · ", new[] { hit.Why, zoneWhy }.Where(s => s.Length > 0)) + $" → {hit.Value}", hit.Text);
    }

    /// <summary>
    /// 시행령 제2조제17호 "다중이용 건축물" — 가목(제17호 용도 목록의 바닥면적 합계 N제곱미터 이상), 나목(N층 이상). 숫자는 원문에서 읽는다.
    /// (Is: 참·거짓·모름, Why: 가른 사실, Quote: 근거 문구). 원문(시행령 제2조 인용)이 없으면 null.
    /// </summary>
    private (bool? Is, string Why, string Quote)? MultiUse(Law law, ProjectInput p)
    {
        var item = Items(law.Body("건축법 시행령", "2")).GetValueOrDefault("17");
        if (item is null) return null;
        var sq = Sq(item);
        var area = Regex.Match(sq, @"용도로쓰는바닥면적의합계가(?<n>[0-9][0-9,.천백만]*)제곱미터이상인건축물");
        var floors = Regex.Match(sq, @"나\.(?<f>\d+)층이상인건축물");
        if (!area.Success || !floors.Success || Num(area.Groups["n"].Value) is not double an) return null;
        var fl = int.Parse(floors.Groups["f"].Value);
        var quote = $"{fl}층 이상인 건축물";
        var listed = item.Split('\n').Select(l => l.Trim()).Where(l => Regex.IsMatch(l, @"^\d+\)"))
            .Any(l => Listed(Regex.Replace(l, @"^\d+\)\s*", "")));
        if (_f.FloorsAbove >= fl) return (true, $"다중이용 건축물 — 지상 {_f.FloorsAbove}층 ≥ {fl}층 (시행령 제2조제17호나목)", quote);
        if (listed && _f.UseArea >= an) return (true, $"다중이용 건축물 — {Use} {A(_f.UseArea)}㎡ ≥ {A(an)}㎡ (시행령 제2조제17호가목)", quote);
        if (_f.FloorsAbove is not int a) return (null, $"{fl}층 이상이면 다중이용 건축물 (시행령 제2조제17호나목) — 지상 층수 모름", quote);
        // 가목은 건물 전체에서 그 용도들의 바닥면적 합계 — 신축은 입력 용도 하나뿐이고, 연면적이 기준에 못 미치면 어느 용도든 못 미친다.
        var useOk = _f.TotalArea > 0 && _f.TotalArea < an ? $"연면적 {A(_f.TotalArea)}㎡ < {A(an)}㎡"
            : p.Mode == ProjectMode.신축 && !listed ? $"{Use} — 제17호가목 용도 아님"
            : null;
        if (useOk is null) return (null, $"제17호가목 용도의 바닥면적 합계 {A(an)}㎡ 이상이면 다중이용 건축물", quote);
        return (false, $"다중이용 건축물(시행령 제2조제17호) 아님 — {useOk} · 지상 {a}층 < {fl}층", quote);
    }

    /// <summary>건축법 제42조① 대지면적 기준, 시행령 제27조① 제외 대상(녹지지역·공장 규모·관리지역 등).</summary>
    private Judgment? Landscaping(Law law, ProjectInput p)
    {
        var art = law.Body("건축법", "42");
        var m = Law.Find(art, @"면적이(?<n>[0-9][0-9,.천백만]*)제곱미터이상인대지에건축을하는건축주");
        if (!m.Success || Num(m.Groups["n"].Value) is not double min || p.SiteArea <= 0) return null;
        var quote = $"면적이 {m.Groups["n"].Value}제곱미터 이상인 대지에 건축을 하는 건축주";
        if (p.SiteArea < min) return No($"대지면적 {A(p.SiteArea)}㎡ < {A(min)}㎡", quote);

        var dec = law.Body("건축법 시행령", "27");
        var zones = p.UseZones.Select(Sq).ToList();
        if (zones.Any(z => z.Contains("녹지지역")) && Law.Has(dec, "녹지지역에건축하는건축물"))
            return No($"{ZoneName(p.UseZones)} — 조경 등의 조치 제외(시행령 제27조①)", "녹지지역에 건축하는 건축물");
        if (zones.Any(z => Regex.IsMatch(z, "자연환경보전지역|농림지역|관리지역")) && !zones.Any(z => z.Contains("지구단위계획구역"))
            && Law.Has(dec, "자연환경보전지역ㆍ농림지역또는관리지역"))
            return No($"{ZoneName(p.UseZones)} — 조경 등의 조치 제외(시행령 제27조①)", "자연환경보전지역ㆍ농림지역 또는 관리지역");
        if (Sq(_f.ClassName) == "공장")
        {
            var site = Law.Find(dec, @"면적(?<n>[0-9][0-9,.천백만]*)제곱미터미만인대지에건축하는공장");
            if (site.Success && Num(site.Groups["n"].Value) is double s && p.SiteArea < s)
                return No($"대지면적 {A(p.SiteArea)}㎡ < {A(s)}㎡인 공장", $"면적 {site.Groups["n"].Value} 제곱미터 미만인 대지에 건축하는 공장");
            var gross = Law.Find(dec, @"연면적의합계가(?<n>[0-9][0-9,.천백만]*)제곱미터미만인공장");
            if (gross.Success && Num(gross.Groups["n"].Value) is double g && _f.TotalArea > 0 && _f.TotalArea < g)
                return No($"연면적 {A(_f.TotalArea)}㎡ < {A(g)}㎡인 공장", $"연면적의 합계가 {gross.Groups["n"].Value}제곱미터 미만인 공장");
        }
        return Yes("조례 기준 조경 면적 확보", $"대지면적 {A(p.SiteArea)}㎡ ≥ {A(min)}㎡", quote);
    }

    /// <summary>
    /// 건축법 제43조① 대상 지역, 시행령 제27조의2① 대상 용도·규모, 조례가 정한 대상(같은 조례 조문의 "N제곱미터 이상").
    /// 연면적이 원문·조례의 가장 작은 규모 기준에도 못 미치면 해당 없음 — 용도로 쓰는 바닥면적 합계는 연면적을 넘지 못한다.
    /// </summary>
    private Judgment? OpenSpace(Law law, ProjectInput p)
    {
        var act = law.Body("건축법", "43");
        if (!Law.Has(act, "일반주거지역,준주거지역") || p.UseZones.Count == 0) return null;
        var zones = p.UseZones.Select(Sq).ToList();
        if (!zones.Any(z => Regex.IsMatch(z, "일반주거지역|준주거지역|상업지역|준공업지역")))
            return No($"{ZoneName(p.UseZones)} — 대상 지역(일반·준주거, 상업, 준공업) 아님", "일반주거지역, 준주거지역");

        var dec = law.Body("건축법 시행령", "27의2");
        var m = Law.Find(dec, @"해당용도로쓰는바닥면적의합계가(?<n>[0-9][0-9,.천백만]*)제곱미터이상인건축물");
        if (!m.Success || Num(m.Groups["n"].Value) is not double min || _f.TotalArea <= 0) return null;
        // 시행령 제2호 "그 밖에 다중이 이용하는 시설로서 건축조례로 정하는 건축물" — 조례 조문 ①항의 규모 기준.
        var ord = string.Join("\n", law.AllOf("조례").Split('\n'));
        var ordFirst = Paragraph(ord, '①') is { Length: > 0 } o ? o : ord;
        var ordMins = Regex.Matches(Sq(ordFirst), @"(?<n>[0-9][0-9,.천백만]*)제곱미터이상")
            .Select(x => Num(x.Groups["n"].Value)).OfType<double>().ToList();
        if (ord.Length == 0 || ordMins.Count == 0) return null;   // 조례 대상을 숫자로 못 읽으면 정하지 않는다
        var floor = Math.Min(min, ordMins.Min());
        var quote = $"해당 용도로 쓰는 바닥면적의 합계가 {m.Groups["n"].Value} 제곱미터 이상인 건축물";
        // 용도변경은 이번에 바꾸는 용도의 바닥면적으로 본다 — 건물의 다른 용도는 이번 신청 대상이 아니다.
        if (p.Mode == ProjectMode.용도변경 && _f.UseArea > 0 && _f.UseArea < floor)
            return No($"변경 용도 {Use} {A(_f.UseArea)}㎡ < {A(floor)}㎡ (시행령·조례 대상 규모)", quote);
        if (_f.TotalArea < floor)
            return No($"연면적 {A(_f.TotalArea)}㎡ < {A(floor)}㎡ (시행령·조례 대상 규모)", quote);
        var listed = Listed(Items(Paragraph(dec, '①')).GetValueOrDefault("1") ?? "") || Listed(ordFirst);
        if (listed && _f.TotalArea >= min)
            return Cond($"{Use} 바닥면적 합계 {A(min)}㎡ 이상이면 설치", $"연면적 {A(_f.TotalArea)}㎡ — 해당 용도 바닥면적 합계로 판정", quote);
        return null;
    }

    /// <summary>시행령 제51조④(11층 이하의 층), 피난·방화규칙 제18조의2 제1호(2층 이상 11층 이하인 층에 각각 1개소 이상).</summary>
    private Judgment? FirefighterWindow(Law law)
    {
        var dec = law.Body("건축법 시행령", "51");
        var rule = law.AllOf("피난ㆍ방화구조");
        var m = Law.Find(rule, @"(?<lo>\d+)층이상(?<hi>\d+)층이하인층에각각1개소이상");
        if (!Law.Has(dec, "소방관이진입할수있는창을설치") || !m.Success) return null;
        int lo = int.Parse(m.Groups["lo"].Value), hi = int.Parse(m.Groups["hi"].Value);
        var quote = $"{lo}층 이상 {hi}층 이하인 층에 각각 1개소 이상 설치할 것";
        if (Sq(_f.ClassName) == "공동주택" && _f.Words.Any(w => w.Contains("아파트")))
            return Cond("대피공간 등이나 비상용승강기를 설치한 아파트는 제외", $"{lo}층 이상 {hi}층 이하인 층마다 1개소 이상", "다음 각 호의 어느 하나에 해당하는 아파트는 제외한다");
        if (_f.FloorsAbove is not int a)
            return Cond($"{lo}층 이상 {hi}층 이하인 층마다 1개소 이상", "지상 층수 모름", quote);
        if (a < lo) return No($"지상 {a}층 — {lo}층 이상 {hi}층 이하인 층 없음", quote);
        var top = Math.Min(a, hi);
        return Yes($"{lo}~{top}층 각 1개소 이상", $"지상 {a}층 · 직접 지상으로 통하는 출입구가 있는 층은 제외할 수 있음", quote);
    }

    /// <summary>
    /// 시행령 제34조① 보행거리(늘 적용), ② 직통계단 2개소 — 호마다 용도 목록·층·바닥면적 요건을 원문에서 읽어 본다.
    /// 거실 바닥면적은 층 바닥면적을 넘지 못하므로 층 바닥면적 상한이 기준에 못 미치면 그 호는 해당 없음.
    /// </summary>
    private Judgment? DirectStairs(Law law)
    {
        var art = law.Body("건축법 시행령", "34");
        var walk = Law.Find(art, @"보행거리가(?<n>\d+)미터이하가되도록설치해야한다");
        if (!walk.Success) walk = Law.Find(art, @"보행거리가(?<n>\d+)미터이하가되도록설치하여야한다");
        if (!walk.Success) return null;
        var items = Items(Paragraph(art, '②'));
        if (items.Count < 5) return null;

        var notes = new List<string>();
        bool? two = false;
        void Check(bool? hit, string label)
        {
            if (hit == true) { two = true; notes.Add(label); }
            else if (hit is null && two != true) { two = null; notes.Add(label); }
        }
        // 호 1~3: 용도가 목록에 있을 때. 호 4: 1~3호 용도가 아닐 때. 호 5: 지하층.
        var listedIn = new[] { "1", "2", "3" }.FirstOrDefault(k => Listed(items[k]));
        var key = listedIn ?? "4";
        var clause = Sq(items[key]);
        var need = Regex.Match(clause, @"바닥면적의합계가(?<n>[0-9][0-9,.천백만]*)제곱미터");
        var fromFloor = Regex.Match(clause, @"(?<f>\d+)층이상의층") is { Success: true } ff ? int.Parse(ff.Groups["f"].Value) : 1;
        if (need.Success && Num(need.Groups["n"].Value) is double n)
        {
            var label = $"{(fromFloor > 1 ? $"{fromFloor}층 이상 " : "")}층의 {(key == "4" ? "" : "해당 용도 ")}거실 {A(n)}㎡ 이상이면 2개소";
            if (_f.FloorsAbove is int a && a < fromFloor) Check(false, "");
            else if (MaxAbove(fromFloor) is double mx && mx < n) Check(false, "");
            else Check(null, label);
        }
        var basement = Regex.Match(Sq(items["5"]), @"지하층으로서그층거실의바닥면적의합계가(?<n>[0-9][0-9,.천백만]*)제곱미터");
        if (basement.Success && Num(basement.Groups["n"].Value) is double bn)
        {
            if (_f.FloorsBelow == 0) Check(false, "");
            else if (_f.Floors.Count > 0 && _f.FloorsBelow is > 0 && _f.Floors.Where(x => x.Below).All(x => x.Area < bn)) Check(false, "");
            else Check(null, $"지하층 거실 {A(bn)}㎡ 이상이면 2개소");
        }
        var walkText = $"보행거리 {walk.Groups["n"].Value}m 이하(주요구조부 내화구조·불연재료는 완화)";
        var quote = $"보행거리가 {walk.Groups["n"].Value}미터 이하가 되도록";
        var facts = string.Join(" · ", new[] { _f.FloorsAbove is int fa ? $"지상 {fa}층" : "", _f.MaxFloorArea is not null || _f.Floors.Count > 0 ? AreaBasis : "" }.Where(s => s.Length > 0));
        return two switch
        {
            true => Yes("2개소 이상", $"{string.Join(" · ", notes.Where(s => s.Length > 0))} · {walkText}", quote),
            false => Yes("1개소 이상 (2개소 대상 아님)", $"{facts} · {walkText}".Trim(' ', '·'), quote),
            _ => Cond($"1개소 이상 · {string.Join(" / ", notes.Where(s => s.Length > 0))}", $"{facts} · {walkText}".Trim(' ', '·'), quote),
        };
    }

    /// <summary>시행령 제35조① 5층 이상·지하 2층 이하(단서: 5층 이상 층 바닥면적 합계 200㎡ 이하), ② 특별피난계단.</summary>
    private Judgment? EscapeStairs(Law law)
    {
        var art = law.Body("건축법 시행령", "35");
        var m = Law.Find(art, @"(?<up>\d+)층이상또는지하(?<down>\d+)층이하인층에설치하는직통계단");
        if (!m.Success) return null;
        int up = int.Parse(m.Groups["up"].Value), down = int.Parse(m.Groups["down"].Value);
        var quote = $"{up}층 이상 또는 지하 {down}층 이하인 층에 설치하는 직통계단";
        var sp = Law.Find(art, @"(?<a>\d+)층\(공동주택의경우에는(?<h>\d+)층\)이상인층\(바닥면적이(?<s>[0-9][0-9,.천백만]*)제곱미터미만인층은제외한다\)또는지하(?<b>\d+)층이하인층");
        var proviso = Law.Find(art, @"(?<f>\d+)층이상인층의바닥면적의합계가(?<n>[0-9][0-9,.천백만]*)제곱미터이하인경우");

        if (_f.FloorsAbove is not int a)
            return Cond($"{up}층 이상 또는 지하 {down}층 이하인 층이 있으면 피난계단", "지상 층수 모름", quote);
        var apt = Sq(_f.ClassName) == "공동주택";
        if (sp.Success)
        {
            var spUp = int.Parse(apt ? sp.Groups["h"].Value : sp.Groups["a"].Value);
            var spDown = int.Parse(sp.Groups["b"].Value);
            if (a >= spUp || _f.FloorsBelow >= spDown)
                return Yes("특별피난계단", $"{(a >= spUp ? $"지상 {a}층 ≥ {spUp}층" : $"지하 {_f.FloorsBelow}층")} · 바닥면적 {sp.Groups["s"].Value}㎡ 미만인 층은 제외",
                    $"제1항에도 불구하고 특별피난계단으로 설치하여야 한다");
        }
        var below = _f.FloorsBelow;
        if (a >= up)
        {
            if (proviso.Success && Num(proviso.Groups["n"].Value) is double pn && SumAbove(int.Parse(proviso.Groups["f"].Value)) is double sum && sum <= pn)
                return No($"{proviso.Groups["f"].Value}층 이상 층 바닥면적 합계 {A(sum)}㎡ ≤ {A(pn)}㎡ ({AreaBasis}) — 주요구조부 내화구조·불연재료일 때 단서",
                    $"{proviso.Groups["f"].Value}층 이상인 층의 바닥면적의 합계가 {proviso.Groups["n"].Value}제곱미터 이하인 경우");
            return Yes("피난계단 또는 특별피난계단", $"지상 {a}층 ≥ {up}층", quote);
        }
        if (below is int b && b >= down) return Yes("피난계단 또는 특별피난계단", $"지하 {b}층", quote);
        if (below is null) return Cond($"지하 {down}층 이하인 층을 두면 피난계단", $"지상 {a}층 < {up}층 · 지하층 모름", quote);
        return No($"지상 {a}층 < {up}층 · 지하 {below}층", quote);
    }

    /// <summary>시행령 제46조① 주요구조부 내화구조·불연재료 + 연면적 1천㎡ 초과.</summary>
    private Judgment? FireCompartment(Law law)
    {
        var art = law.Body("건축법 시행령", "46");
        var m = Law.Find(art, @"연면적이(?<n>[0-9][0-9,.천백만]*)제곱미터를넘는것");
        if (!m.Success || Num(m.Groups["n"].Value) is not double n || _f.TotalArea <= 0) return null;
        var quote = $"연면적이 {m.Groups["n"].Value} 제곱미터를 넘는 것";
        if (_f.TotalArea <= n) return No($"연면적 {A(_f.TotalArea)}㎡ ≤ {A(n)}㎡", quote);
        if (Fireproof || _f.FloorsAbove >= 3)
            return Yes("방화구획 설치", $"연면적 {A(_f.TotalArea)}㎡ > {A(n)}㎡" + (Fireproof ? $" · {_f.Structure}" : " · 주요구조부 내화구조(3층 이상 — 시행령 제56조)"), quote);
        return Cond("주요구조부가 내화구조·불연재료면 방화구획", $"연면적 {A(_f.TotalArea)}㎡ > {A(n)}㎡", quote);
    }

    /// <summary>시행령 제56조① 각 호 — 제5호(3층 이상·지하층), 제2호·제4호(용도·바닥면적), 제1호(관람실·집회실), 제3호(공장).</summary>
    private Judgment? FireResistance(Law law)
    {
        var art = law.Body("건축법 시행령", "56");
        var items = Items(Paragraph(art, '①'));
        if (!items.TryGetValue("5", out var i5)) return null;
        var m5 = Regex.Match(Sq(i5), @"(?<n>\d+)층이상인건축물및지하층이있는건축물");
        if (!m5.Success) return null;
        var n5 = int.Parse(m5.Groups["n"].Value);
        var quote5 = $"{n5}층 이상인 건축물 및 지하층이 있는 건축물";
        var except5 = Regex.Split(i5, @"다만,?")[1..] is { Length: > 0 } ex && Listed(string.Join(" ", ex));
        if (!except5 && _f.FloorsAbove >= n5) return Yes("주요구조부와 지붕 내화구조", $"지상 {_f.FloorsAbove}층 ≥ {n5}층", quote5);
        if (!except5 && _f.FloorsBelow >= 1) return Yes("지하층 부분 내화구조", $"지하 {_f.FloorsBelow}층 — 2층 이하 건축물은 지하층 부분만", quote5);

        foreach (var k in new[] { "2", "3", "4" })
        {
            if (!items.TryGetValue(k, out var it) || !Listed(it)) continue;
            var need = Regex.Match(Sq(it), @"바닥면적의합계가(?<n>[0-9][0-9,.천백만]*)제곱미터이상");
            if (!need.Success || Num(need.Groups["n"].Value) is not double n) continue;
            if (_f.TotalArea > 0 && _f.TotalArea < n) continue;
            var q = $"바닥면적의 합계가 {need.Groups["n"].Value} 제곱미터 이상인 건축물";
            if (k == "4") return Cond($"2층을 {Use} 용도로 쓰고 그 바닥면적 합계 {A(n)}㎡ 이상이면 내화구조", $"연면적 {A(_f.TotalArea)}㎡", q);
            return Cond($"{Use} 용도 바닥면적 합계 {A(n)}㎡ 이상이면 내화구조", $"연면적 {A(_f.TotalArea)}㎡ ≥ {A(n)}㎡", q);
        }
        if (items.TryGetValue("1", out var i1) && Listed(i1))
            return Cond("관람실·집회실 바닥면적 합계 200㎡(옥외관람석 1천㎡) 이상이면 내화구조", Use, "관람실 또는 집회실의 바닥면적의 합계가");
        if (_f.FloorsAbove is not int a) return null;
        if (except5) return No($"{Use} — 제5호 단서로 제외된 용도", quote5);
        if (_f.FloorsBelow is null) return Cond("지하층을 두면 지하층 부분 내화구조", $"지상 {a}층 < {n5}층", quote5);
        return No($"지상 {a}층 < {n5}층 · 지하층 없음 · 제1~4호 용도·규모 아님", quote5);
    }

    /// <summary>
    /// 시행령 제61조② 외벽 마감재료(제3호 "3층 이상 또는 높이 9미터 이상" 등)와 ① 내부 마감재료(용도 목록·5층 이상 층 거실 면적·다중이용업).
    /// </summary>
    private Judgment? Finishing(Law law, ProjectInput p)
    {
        var art = law.Body("건축법 시행령", "61");
        var inner = Items(Paragraph(art, '①'));
        var outer = Items(Paragraph(art, '②'));
        if (inner.Count < 5 || outer.Count < 3) return null;
        var hits = new List<string>();
        var conds = new List<string>();
        string? quote = null;

        // ② 외벽
        var o3 = Regex.Match(Sq(outer.GetValueOrDefault("3") ?? ""), @"(?<f>\d+)층이상또는높이(?<h>[0-9.]+)미터이상인건축물");
        if (o3.Success)
        {
            int f = int.Parse(o3.Groups["f"].Value);
            var h = double.Parse(o3.Groups["h"].Value, System.Globalization.CultureInfo.InvariantCulture);
            var q = $"{f}층 이상 또는 높이 {o3.Groups["h"].Value}미터 이상인 건축물";
            if (_f.FloorsAbove >= f || _f.Height >= h) { hits.Add($"외벽 마감재료 (지상 {_f.FloorsAbove}층 ≥ {f}층)"); quote ??= q; }
            else if (_f.Height is null) { conds.Add($"높이 {A(h)}m 이상이면 외벽 마감재료"); quote ??= q; }
        }
        if (Listed(outer.GetValueOrDefault("2") ?? "")) { hits.Add("외벽 마감재료 (제61조②2호 용도)"); quote ??= "의료시설, 교육연구시설, 노유자시설 및 수련시설의 용도로 쓰는 건축물"; }
        var o1 = outer.GetValueOrDefault("1") ?? "";
        if (p.UseZones.Any(z => Sq(z).Contains("상업지역") && !Sq(z).Contains("근린상업")) && Listed(o1)
            && Regex.Match(Sq(o1), @"바닥면적의합계가(?<n>[0-9][0-9,.천백만]*)제곱미터이상") is { Success: true } on && Num(on.Groups["n"].Value) is double onv
            && _f.TotalArea >= onv)
            conds.Add($"{Use} 바닥면적 합계 {A(onv)}㎡ 이상이면 외벽 마감재료");

        // ① 내부 — 용도 목록(제5호·제8호 빼고)
        foreach (var (k, v) in inner)
        {
            if (k is "5" or "8" || v.Contains("삭제")) continue;
            if (Listed(v)) { hits.Add($"내부 마감재료 (제61조①{k}호 용도)"); quote ??= Regex.Replace(v.Split('\n')[0], @"\(.*$", "").Trim(); break; }
        }
        var i5 = Regex.Match(Sq(inner.GetValueOrDefault("5") ?? ""), @"(?<f>\d+)층이상인층거실의바닥면적의합계가(?<n>[0-9][0-9,.천백만]*)제곱미터이상");
        if (i5.Success && Num(i5.Groups["n"].Value) is double n5)
        {
            var f5 = int.Parse(i5.Groups["f"].Value);
            if (_f.FloorsAbove is int a && a >= f5 && SumAbove(f5) is double s && s >= n5) conds.Add($"{f5}층 이상 층 거실 합계 {A(n5)}㎡ 이상이면 내부 마감재료");
            else if (_f.FloorsAbove is null) conds.Add($"{f5}층 이상 층 거실 합계 {A(n5)}㎡ 이상이면 내부 마감재료");
        }
        if (inner.TryGetValue("8", out var i8) && i8.Contains("다중이용업") && !Regex.IsMatch(Sq(_f.ClassName), "단독주택|공동주택"))
            conds.Add("다중이용업 용도로 쓰면 내부 마감재료");
        quote ??= "다중이용업의 용도로 쓰는 건축물";

        var facts = _f.FloorsAbove is int fa ? $"지상 {fa}층" : "";
        if (hits.Count > 0)
            return Yes(string.Join(" · ", hits.Select(h => h.Split(" (")[0]).Distinct()),
                string.Join(" · ", hits.Concat(conds.Select(c => "조건부: " + c))), quote);
        if (conds.Count > 0) return Cond(string.Join(" / ", conds), $"{facts} {Use}".Trim(), quote);
        if (_f.FloorsAbove is null) return null;
        return No($"{facts} · {Use} — 제61조①·② 용도·규모 아님", quote);
    }

    /// <summary>시행령 제51조② 제1호(6층 이상 + 용도 목록), 제2호(층수와 관계없는 용도).</summary>
    private Judgment? SmokeVent(Law law)
    {
        var art = law.Body("건축법 시행령", "51");
        var items = Items(Paragraph(art, '②'));
        if (!items.TryGetValue("1", out var i1) || !items.TryGetValue("2", out var i2)) return null;
        var m = Regex.Match(Sq(i1), @"(?<n>\d+)층이상인건축물로서");
        if (!m.Success) return null;
        var n = int.Parse(m.Groups["n"].Value);
        var quote = $"{n}층 이상인 건축물로서 다음 각 목에 해당하는 용도로 쓰는 건축물";
        // 각 목이 한 줄씩이라 목마다 본다("제2종 근린생활시설 중 공연장, 종교집회장 …" 목은 그 줄 끝까지가 세부 목록).
        bool Any(string text) => text.Split('\n').Skip(1).Any(l => Listed(Regex.Replace(l, @"^[가-힣]\.\s*", "")));
        if (Any(i2)) return Yes("배연설비 (층수와 관계없음)", $"{Use} — 제51조②2호 용도", "다음 각 목에 해당하는 용도로 쓰는 건축물");
        var listed = Any(i1);
        if (_f.FloorsAbove is int a)
        {
            if (a < n) return No($"지상 {a}층 < {n}층", quote);
            return listed ? Yes("거실에 배연설비 (피난층 거실 제외)", $"지상 {a}층 ≥ {n}층 · {Use}", quote)
                : No($"{Use} — 제51조② 용도 아님", quote);
        }
        return listed ? Cond($"{n}층 이상이면 배연설비", Use, quote) : No($"{Use} — 제51조② 용도 아님", quote);
    }

    /// <summary>건축법 제64조② 높이 31미터 초과(높이를 알면 견주고, 모르면 조건부).</summary>
    private Judgment? EmergencyElevator(Law law)
    {
        var art = law.Body("건축법", "64");
        var m = Law.Find(art, @"높이(?<n>[0-9.]+)미터를초과하는건축물");
        if (!m.Success) return null;
        var n = double.Parse(m.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var quote = $"높이 {m.Groups["n"].Value}미터를 초과하는 건축물";
        if (_f.Height is double h) return h > n ? Yes("비상용승강기 추가 설치", $"높이 {A(h)}m > {A(n)}m", quote) : No($"높이 {A(h)}m ≤ {A(n)}m", quote);
        return Cond($"높이 {A(n)}m를 넘으면 비상용승강기", _f.FloorsAbove is int a ? $"지상 {a}층 · 높이 모름" : "높이 모름", quote);
    }

    /// <summary>
    /// 녹색건축법 시행령 제10조① — 연면적 합계 500㎡ 이상(엔진 거르기가 미달은 이미 해당 없음으로 뺐다).
    /// 단서 제외: 제1호 단독주택, 제2호 동ㆍ식물원, 제3호 별표 1 "제17호부터 제23호까지 …" 중 냉방·난방 설비를 모두 설치하지 않는 건축물.
    /// 법 제14조①: 건축허가, 용도변경 허가·신고, 대장 기재내용 변경 때 제출.
    /// </summary>
    private Judgment? EnergyPlan(Law law, ProjectInput p)
    {
        var dec = law.Body("녹색건축물 조성 지원법 시행령", "10");
        var m = Law.Find(dec, @"연면적의합계가(?<n>[0-9][0-9,.천백만]*)제곱미터이상인건축물");
        if (!m.Success || Num(m.Groups["n"].Value) is not double n || _f.TotalArea <= 0) return null;
        var items = Items(Paragraph(dec, '①'));
        var cls = Sq(_f.ClassName);
        if (items.TryGetValue("1", out var i1) && Sq(i1).Contains("단독주택") && cls == "단독주택")
            return No("단독주택 — 제출 제외(시행령 제10조①1호)", "별표 1 제1호에 따른 단독주택");
        if (items.TryGetValue("2", out var i2) && Listed(i2))
            return No($"{Use} — 제출 제외(시행령 제10조①2호)", "문화 및 집회시설 중 동ㆍ식물원");
        var quote = $"연면적의 합계가 {m.Groups["n"].Value}제곱미터 이상인 건축물";
        var when = p.Mode == ProjectMode.용도변경 ? "용도변경 허가·신고 때 제출" : "건축허가 신청 때 제출";
        if (_f.TotalArea < n) return No($"연면적 {A(_f.TotalArea)}㎡ < {A(n)}㎡", quote);
        if (items.TryGetValue("3", out var i3) && _f.ClassNo > 0)
        {
            // "제17호부터 제23호까지, 제23호의2 및 제24호부터 제26호까지" — 범위를 원문에서 읽는다.
            var inRange = Regex.Matches(Sq(i3), @"제(\d+)호부터제(\d+)호까지")
                .Any(r => _f.ClassNo >= int.Parse(r.Groups[1].Value) && _f.ClassNo <= int.Parse(r.Groups[2].Value));
            if (inRange)
                return Cond($"냉방·난방 설비를 모두 설치하지 않으면 제외, 아니면 {when}", $"연면적 {A(_f.TotalArea)}㎡ ≥ {A(n)}㎡ · 별표 1 제{_f.ClassNo}호", quote);
        }
        return Yes(when, $"연면적 {A(_f.TotalArea)}㎡ ≥ {A(n)}㎡", quote);
    }

    /// <summary>편의증진법 제10조의2③ — 민간(공공기관 외의 자)은 시행령 별표 2의3 시설주·시설만.</summary>
    private Judgment? BfCert(Law law, ProjectInput p)
    {
        if (p.IsPublic) return null;
        var act = law.AllOf("편의증진") + law.All;
        if (!Law.Has(act, "공공기관외의자가신축ㆍ증축ㆍ개축또는재축하는공공건물및공중이용시설")) return null;
        // 별표 2의3 표는 칸 글이 줄마다 끊겨 온다 — 한 줄에 온전히 든 "초고층 및 지하연계 복합건축물"(법률 이름)로 그 줄이 있는지 본다.
        var annex = law.All;
        if (!Law.Has(annex, "초고층및지하연계복합건축물")) return null;
        if (_f.FloorsAbove is int a && a < 11)
            return No($"민간 · 지상 {a}층 — 별표 2의3 시설(초고층·지하연계 복합건축물) 아님", "공공기관 외의 자가 신축ㆍ증축ㆍ개축 또는 재축하는 공공건물 및 공중이용시설");
        return Cond("초고층 건축물·지하연계 복합건축물이면 인증", "민간 건축주 — 별표 2의3 제6호", "공공기관 외의 자가 신축ㆍ증축ㆍ개축 또는 재축하는 공공건물 및 공중이용시설");
    }

    /// <summary>
    /// 도시교통정비 촉진법 시행령 별표 1(용도별 건축 연면적) — 인용된 별표 발췌에서 이 용도 줄의 가장 작은 규모를 읽는다.
    /// 시행령 제13조의2⑦ 제1호: 대도시 조례로 별표 1 규모의 100분의 50까지 낮출 수 있다 — 그 아래면 해당 없음.
    /// </summary>
    private Judgment? Traffic(Law law)
    {
        var dec = law.Body("도시교통정비 촉진법 시행령", "13의2");
        var half = Law.Find(dec, @"별표1에서정한규모의(?<d>\d+)분의(?<u>\d+)이상");
        if (!half.Success || _f.TotalArea <= 0) return null;
        var ratio = double.Parse(half.Groups["u"].Value) / double.Parse(half.Groups["d"].Value);
        var annex = law.All;
        var rows = Regex.Matches(Sq(annex), @"건축연면적(?<n>[0-9][0-9,.]*)㎡이상").Select(x => Num(x.Groups["n"].Value)).OfType<double>().ToList();
        if (rows.Count == 0 || !Law.Has(annex, Sq(_f.ClassName))) return null;
        var min = rows.Min();
        var quote = $"별표 1에서 정한 규모의 {half.Groups["d"].Value}분의 {half.Groups["u"].Value} 이상";
        if (_f.TotalArea < min * ratio)
            return No($"연면적 {A(_f.TotalArea)}㎡ < {A(min * ratio)}㎡ (별표 1 {A(min)}㎡의 {half.Groups["d"].Value}분의 {half.Groups["u"].Value})", quote);
        if (_f.TotalArea >= min) return Yes("교통영향평가 실시", $"연면적 {A(_f.TotalArea)}㎡ ≥ {A(min)}㎡ (별표 1)", quote);
        return Cond($"조례로 정한 규모({A(min * ratio)}㎡~{A(min)}㎡) 이상이면 교통영향평가", $"연면적 {A(_f.TotalArea)}㎡", quote);
    }
}

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using LawReview.Core.LawApi;
using LawReview.Core.Models;

namespace LawReview.Core.Review;

/// <summary>조례로 정하라고 맡긴 모법 조문 (예: 국토계획법 시행령 제84조 → 도시계획 조례의 건폐율 조문).</summary>
public sealed record ParentArticle(string LawId, string Article, string LawName)
{
    /// <summary>"국토의 계획 및 이용에 관한 법률 시행령 제84조".</summary>
    public string Label => $"{LawName} {MolegClient.ArticleLabel(Article)}";
}

/// <summary>
/// 조례 값을 찾을 때 출발하는 모법 조문. **법제처 연계로 확인한 것만** 둔다(2026-11-23 실측 — 대전·서울·수원·안양·성남 조례 조문이 나옴).
/// 모법 조문번호는 법령ID처럼 고정이다(조례 조문번호는 박지 않는다 — 그것을 찾는 것이 이 표의 목적이다).
/// </summary>
public static class ParentArticles
{
    private const string Kukto = "국토의 계획 및 이용에 관한 법률 시행령";
    private const string BuildingDecree = "건축법 시행령";
    private const string EcoDecree = "환경친화적 자동차의 개발 및 보급 촉진에 관한 법률 시행령";

    public static readonly ParentArticle Coverage = new("009419", "84", Kukto);          // 용도지역 안에서의 건폐율
    public static readonly ParentArticle FloorArea = new("009419", "85", Kukto);         // 용도지역 안에서의 용적률
    public static readonly ParentArticle ParkingStandard = new(ParkingRatioResolver.ParkingDecreeId, "6", "주차장법 시행령"); // 부설주차장의 설치기준
    public static readonly ParentArticle Committee = new("002118", "5의5", BuildingDecree);  // 지방건축위원회
    public static readonly ParentArticle Landscape = new("002118", "27", BuildingDecree);   // 대지의 조경
    public static readonly ParentArticle OpenSpace = new("002118", "27의2", BuildingDecree); // 공개 공지 등의 확보
    public static readonly ParentArticle Sunlight = new("002118", "86", BuildingDecree);    // 일조 등의 확보를 위한 건축물의 높이 제한
    public static readonly ParentArticle Setback = new("001823", "58", "건축법");           // 대지 안의 공지 (시행령 제80조의2는 연계 0건)
    public static readonly ParentArticle EcoTarget = new(ParkingRatioResolver.EcoDecreeId, "18의5", EcoDecree); // 전용주차구역 설치 대상
    public static readonly ParentArticle EcoRatio = new(ParkingRatioResolver.EcoDecreeId, "18의6", EcoDecree);  // 전용주차구역 설치 비율

    public static IReadOnlyList<ParentArticle> All { get; } = new[]
        { Coverage, FloorArea, ParkingStandard, Committee, Landscape, OpenSpace, Sunlight, Setback, EcoTarget, EcoRatio };

    /// <summary>체크리스트의 <c>parent</c> 값("009419:84")을 읽는다. 위 표에 있으면 법령 이름도 붙인다.</summary>
    public static ParentArticle? Parse(string? code)
    {
        var parts = (code ?? "").Split(':', 2, StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0) return null;
        return All.FirstOrDefault(p => p.LawId == parts[0] && p.Article == parts[1]) ?? new ParentArticle(parts[0], parts[1], "");
    }
}

/// <summary>
/// 찾은 조례 하나. <see cref="Linked"/>는 법제처 연계로 모법 조문과 이어진 조례 조문(현행 본문에서 다시 찾은 것)이다.
/// 연계가 없어 이름으로 찾았으면 비어 있고, 그때는 호출부가 지금까지처럼 제목·본문 문구로 조문을 찾는다.
/// </summary>
public sealed record LocatedOrdinance(LawText Text, string Authority, string OrdinanceId,
    IReadOnlyList<Article> Linked, ParentArticle? Parent, string Route, string? Note = null,
    IReadOnlyList<AnnexLines>? AnnexTexts = null)
{
    public bool ByLink => Route == OrdinanceLocator.RouteLink;

    /// <summary>연계 조문을 먼저, 그다음 <paramref name="others"/>(겹치는 조문은 한 번만).</summary>
    public IEnumerable<Article> LinkedFirst(IEnumerable<Article> others) =>
        Linked.Concat(others.Where(a => Linked.All(l => l.Number != a.Number)));

    /// <summary>연계 조문이 가리키는 별표 번호 — "부설주차장의 설치기준은 별표 2와 같다" → "2". 나온 순서대로.</summary>
    public IReadOnlyList<string> ReferencedAnnexes =>
        Linked.SelectMany(a => OrdinanceLocator.AnnexRefs(a.Body)).Distinct().ToList();

    /// <summary>찾은 길 — 진행 기록·점검표에 쓴다. "법제처 연계: 주차장법 시행령 제6조 → 대전광역시 주차장 조례 제16조".</summary>
    public string Trail => (ByLink
            ? $"법제처 연계: {Parent?.Label} → {Text.Name} {string.Join("·", Linked.Select(a => ParkingRatioResolver.JoLabel(a.Number)))}"
            : $"조례 이름 검색: {Text.Name}") + (Note is null ? "" : $" ({Note})");
}

/// <summary>별표 하나의 본문 줄("별표 24", 제목, 줄들). 조례 별표는 HWP를 받아 읽은 줄이다.</summary>
public sealed record AnnexLines(string Label, string Title, IReadOnlyList<string> Lines);

/// <summary>
/// 조례 위치 찾기 — 세 입구·검토 엔진이 모두 쓰는 한 곳 (3-A).
/// ① 법제처 연계(모법 조문 → 그 지자체 조례 조문) → ② 그 조문이 가리키는 별표(<see cref="LocatedOrdinance.ReferencedAnnexes"/>)
/// → ③ 연계가 없으면 호출부의 이름 검색 → ④ 그래도 없으면 빈 목록(호출부가 "건축사 확인 필요").
/// </summary>
public sealed class OrdinanceLocator
{
    public const string RouteLink = "연계";
    public const string RouteName = "이름 검색";

    private readonly MolegClient _law;
    private readonly OrdinanceLinkCache _cache;

    public OrdinanceLocator(MolegClient law, OrdinanceLinkCache? cache = null)
    {
        _law = law;
        _cache = cache ?? OrdinanceLinkCache.Shared;
    }

    /// <summary>
    /// 지자체 하나(<paramref name="authority"/>, 예: "대전광역시"·"수원시")에서 모법 조문을 받은 조례를 찾는다.
    /// 연계된 조례가 여럿이면(서울 친환경 비율: 환경친화적 자동차 조례 + 주차장 조례) 이름에 <paramref name="nameHint"/>가
    /// 든 것부터 돌려준다. 연계가 하나도 없으면 <paramref name="byName"/>(지금까지의 이름 검색)으로 찾는다.
    /// </summary>
    public async Task<IReadOnlyList<LocatedOrdinance>> LocateAsync(ParentArticle? parent, string authority,
        Func<CancellationToken, Task<LawText?>>? byName = null, string? nameHint = null, CancellationToken ct = default)
    {
        var result = new List<LocatedOrdinance>();
        if (parent is not null && authority.Length > 0)
        {
            var links = await TryAsync(() => _cache.LinksAsync(_law, parent, ct)) ?? Array.Empty<OrdinanceLink>();
            var groups = Pick(links, authority)
                .GroupBy(l => l.OrdinanceId)
                .OrderByDescending(g => nameHint is not null && g.First().OrdinanceName.Contains(nameHint))
                .ToList();
            foreach (var g in groups)
            {
                var text = await TryAsync(() => _cache.TextAsync(_law, g.Key, ct));
                if (text is null) continue;
                // 연계 목록이 개정을 늦게 따라갈 수 있어 조문은 **현행 본문에서 다시 찾는다.** 없어진 조문은 버린다.
                var linked = g.Select(l => l.ArticleNumber).OfType<string>().Distinct()
                    .Select(n => text.FindArticle(n)).OfType<Article>().ToList();
                if (linked.Count == 0) continue;
                var when = g.First().EffectiveDate;
                var note = when.Length > 0 && text.EffectiveDate.Length > 0 && when != text.EffectiveDate
                    ? $"연계 목록은 {when} 판 기준 — 조문은 현행({text.EffectiveDate}) 본문에서 다시 찾음" : null;
                result.Add(new LocatedOrdinance(text, authority, g.Key, linked, parent, RouteLink, note));
            }
        }
        if (result.Count == 0 && byName is not null && await TryAsync(() => byName(ct)) is { } named)
            result.Add(new LocatedOrdinance(named, authority, "", Array.Empty<Article>(), parent, RouteName,
                parent is null ? null : $"{parent.Label} 연계 없음"));
        return result;
    }

    /// <summary>
    /// ② 연계 조문이 가리킨 별표의 본문을 붙인다 — "건폐율 및 용적률은 별표 24에 따른다"(울산)처럼 값이 별표에 있는 조례.
    /// 본문 조회에 별표 내용이 텍스트로 오면 그것을, 아니면 첨부(HWP)를 받아 읽는다. 못 받은 별표는 빠진다.
    /// </summary>
    public async Task<LocatedOrdinance> WithReferencedAnnexesAsync(LocatedOrdinance o, CancellationToken ct = default)
    {
        if (o.AnnexTexts is not null || o.ReferencedAnnexes.Count == 0) return o;
        var refs = o.ReferencedAnnexes;
        var list = new List<AnnexLines>();
        foreach (var a in ReferencedFirst(o.Text.Annexes ?? Array.Empty<Annex>(), refs).Where(a => refs.Contains(AnnexNo(a))))
        {
            IReadOnlyList<string> lines = a.Content.Length > 0 ? a.Content.Split('\n')
                : a.Link.Length > 0 ? await TryAsync(() => _cache.AnnexAsync(_law, a.Link, ct)) ?? Array.Empty<string>()
                : Array.Empty<string>();
            if (lines.Count > 0) list.Add(new AnnexLines(ParkingRatioResolver.AnnexLabel(a), a.Title, lines));
        }
        return o with { AnnexTexts = list };
    }

    /// <summary>별표 하나의 본문 줄 — 텍스트로 왔으면 그것을, 아니면 첨부(HWP)를 받아 읽는다(보관). 못 받으면 빈 목록.</summary>
    public async Task<IReadOnlyList<string>> AnnexLinesAsync(Annex a, CancellationToken ct = default) =>
        a.Content.Length > 0 ? a.Content.Split('\n')
        : a.Link.Length > 0 ? await TryAsync(() => _cache.AnnexAsync(_law, a.Link, ct)) ?? Array.Empty<string>()
        : Array.Empty<string>();

    /// <summary>별표 번호 — 제목 머리를 먼저("별표 5 교통약자…" → "5"), 없으면 응답의 번호.</summary>
    internal static string AnnexNo(Annex a) => ParkingRatioResolver.AnnexLabel(a).Replace("별표", "").Trim();

    /// <summary>
    /// 법 위계 순서(기초 → 광역, <see cref="Municipality.OrdinanceHierarchy"/>)로 지자체마다 찾은 첫 조례를 모은다.
    /// <paramref name="byName"/>은 지자체 이름을 받아 이름 검색 함수를 돌려준다.
    /// </summary>
    public async Task<IReadOnlyList<LocatedOrdinance>> LocateChainAsync(ParentArticle? parent, string province, string city,
        Func<string, Func<CancellationToken, Task<LawText?>>>? byName = null, string? nameHint = null, CancellationToken ct = default)
    {
        var list = new List<LocatedOrdinance>();
        foreach (var authority in Municipality.OrdinanceHierarchy(province, city))
            if ((await LocateAsync(parent, authority, byName?.Invoke(authority), nameHint, ct)).FirstOrDefault() is { } o)
                list.Add(o);
        return list;
    }

    /// <summary>
    /// 지금까지의 이름 검색(③) — "대전광역시 도시계획 조례"처럼 이름을 짐작해 검색하고, 같은 지자체·같은 낱말인 것만 고른다
    /// (<see cref="ReviewEngine.PickBestMatch"/>). 연계가 없는 지자체에서만 쓴다.
    /// </summary>
    public static Func<CancellationToken, Task<LawText?>> ByName(MolegClient law, string ordinanceName) => async ct =>
    {
        var hits = await law.SearchAsync(ordinanceName, LawTarget.Ordinance, ct);
        var best = ReviewEngine.PickBestMatch(hits, ordinanceName);
        return best is null ? null : await law.GetLawTextAsync(best.SerialNo, LawTarget.Ordinance, ct);
    };

    /// <summary>그 지자체 자신의 조례만 — 자치구·군 조례("서울특별시 강남구 …")와 규칙은 뺀다.</summary>
    internal static IEnumerable<OrdinanceLink> Pick(IEnumerable<OrdinanceLink> links, string authority) =>
        links.Where(l => l.Kind == "조례" && BelongsTo(l.OrdinanceName, authority) && l.OrdinanceId.Length > 0);

    private static readonly Regex SubUnit = new(@"^[가-힣]{1,4}[구군]$", RegexOptions.Compiled);

    internal static bool BelongsTo(string ordinanceName, string authority)
    {
        if (authority.Length == 0 || !ordinanceName.StartsWith(authority + " ", StringComparison.Ordinal)) return false;
        var next = ordinanceName[(authority.Length + 1)..].Split(' ', 2)[0];
        return !SubUnit.IsMatch(next);
    }

    /// <summary>
    /// 조문 후보 — 연계 조문을 먼저, 그다음 제목에 <paramref name="titleKeyword"/>가 든 조문(지금까지의 방식).
    /// 연계 조문의 제목이 낱말과 달라도(지자체마다 제목이 다르다) 후보에 든다. 값을 읽지 못하면 다음 후보로 넘어가는 것은 호출부 몫이다.
    /// </summary>
    public static IEnumerable<Article> Candidates(LawText text, string titleKeyword, IReadOnlyList<Article>? linked) =>
        (linked ?? Array.Empty<Article>()).Concat(text.FindArticlesByTitle(titleKeyword)).DistinctBy(a => a.Number);

    private static readonly Regex AnnexRef = new(@"별표\s*([0-9]+(?:\s*의\s*[0-9]+)?)", RegexOptions.Compiled);

    /// <summary>조문이 가리키는 별표 번호들("별표 3", "[별표 1의2]" → "3", "1의2").</summary>
    internal static IEnumerable<string> AnnexRefs(string body) =>
        AnnexRef.Matches(body ?? "").Select(m => Regex.Replace(m.Groups[1].Value, @"\s", ""));

    /// <summary>별표 목록을 조문이 가리킨 별표부터 오게 다시 늘어놓는다(나머지는 원래 순서).</summary>
    public static IReadOnlyList<Annex> ReferencedFirst(IEnumerable<Annex> annexes, IReadOnlyList<string> refs)
    {
        var list = annexes.ToList();
        int Rank(Annex a)
        {
            var label = ParkingRatioResolver.AnnexLabel(a).Replace("별표", "").Trim();
            var i = refs.ToList().IndexOf(label);
            return i < 0 ? int.MaxValue : i;
        }
        return list.Select((a, i) => (a, i)).OrderBy(x => Rank(x.a)).ThenBy(x => x.i).Select(x => x.a).ToList();
    }

    private static async Task<T?> TryAsync<T>(Func<Task<T>> f)
    {
        // 연계·본문 조회가 실패해도 이름 검색으로 내려가면 된다 — 조회 실패로 검토를 멈추지 않는다.
        try { return await f(); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException
                                       or FormatException or TaskCanceledException { CancellationToken.IsCancellationRequested: false })
        { return default; }
    }
}

/// <summary>
/// 연계 목록(조문마다 수백~천여 건, 최대 18쪽)과 조례 본문을 한동안 다시 받지 않게 둔다.
/// 연계는 조례 개정 때만 바뀌므로 12시간이면 충분하다. 실패한 조회는 남기지 않는다.
/// </summary>
public sealed class OrdinanceLinkCache
{
    public static OrdinanceLinkCache Shared { get; } = new();

    private static readonly TimeSpan Life = TimeSpan.FromHours(12);
    private readonly ConcurrentDictionary<string, (DateTime At, Task<IReadOnlyList<OrdinanceLink>> Task)> _links = new();
    private readonly ConcurrentDictionary<string, (DateTime At, Task<LawText> Task)> _texts = new();

    public Task<IReadOnlyList<OrdinanceLink>> LinksAsync(MolegClient law, ParentArticle parent, CancellationToken ct) =>
        Get(_links, $"{parent.LawId}|{parent.Article}", () => law.GetOrdinanceLinksAsync(parent.LawId, parent.Article, ct));

    public Task<LawText> TextAsync(MolegClient law, string ordinanceId, CancellationToken ct) =>
        Get(_texts, ordinanceId, () => law.GetOrdinanceByIdAsync(ordinanceId, ct));

    private readonly ConcurrentDictionary<string, (DateTime At, Task<IReadOnlyList<string>> Task)> _annexes = new();

    /// <summary>별표 첨부(HWP) 줄. 못 받으면(빈 목록) 남기지 않는다 — 다음에 다시 받는다.</summary>
    public async Task<IReadOnlyList<string>> AnnexAsync(MolegClient law, string link, CancellationToken ct)
    {
        var lines = await Get(_annexes, link, () => law.DownloadAnnexTextAsync(link, ct));
        if (lines.Count == 0) _annexes.TryRemove(link, out _);
        return lines;
    }

    private static async Task<T> Get<T>(ConcurrentDictionary<string, (DateTime At, Task<T> Task)> map, string key, Func<Task<T>> load)
    {
        var now = DateTime.UtcNow;
        var entry = map.AddOrUpdate(key,
            _ => (now, load()),
            (_, old) => now - old.At > Life || old.Task.IsFaulted || old.Task.IsCanceled ? (now, load()) : old);
        try { return await entry.Task; }
        catch
        {
            map.TryRemove(new KeyValuePair<string, (DateTime, Task<T>)>(key, entry));
            throw;
        }
    }
}

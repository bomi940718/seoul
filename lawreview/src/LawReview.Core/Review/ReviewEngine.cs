using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using LawReview.Core.Ai;
using LawReview.Core.LawApi;
using LawReview.Core.Models;
using LawReview.Core.Municipal;

namespace LawReview.Core.Review;

/// <summary>
/// 검토 파이프라인 오케스트레이터.
/// 흐름: 근거 법령 조회(법제처) → 정량 계산 → 항목별 판정(코드/AI) → ReviewResult.
/// 결과는 DocxReportBuilder가 검토서로 조립한다.
/// </summary>
public sealed partial class ReviewEngine
{
    private readonly MolegClient _law;
    private readonly IJudgmentProvider _judge;
    private readonly IDistrictPlanProvider? _districtPlan;
    private readonly IProgress<string>? _progress;

    // 같은 법령을 항목마다 다시 받지 않도록 세션 내 캐시.
    private readonly IDictionary<string, LawText?> _lawCache;
    // 조례 위치(모법 조문 + 지자체 → 찾은 조례·연계 조문)도 검토 한 번 안에서는 한 번만 찾는다.
    private readonly IDictionary<string, LocatedOrdinance?> _locatedCache;
    private readonly OrdinanceLocator _locator;

    /// <param name="shared">
    /// 여러 검토가 함께 쓰는 법령·조례 위치 보관소(건축주·중개사 체크리스트 — 요청마다 같은 법령을 다시 받지 않게).
    /// 없으면 이 검토 한 번 안에서만 보관한다.
    /// </param>
    public ReviewEngine(MolegClient law, IJudgmentProvider judge, IProgress<string>? progress = null,
        IDistrictPlanProvider? districtPlan = null, OrdinanceLinkCache? linkCache = null, ReviewCache? shared = null)
    {
        _law = law;
        _judge = judge;
        _progress = progress;
        _districtPlan = districtPlan;
        _locator = new OrdinanceLocator(law, linkCache);
        _lawCache = shared is null ? new Dictionary<string, LawText?>() : (IDictionary<string, LawText?>)shared.Laws;
        _locatedCache = shared is null ? new Dictionary<string, LocatedOrdinance?>() : (IDictionary<string, LocatedOrdinance?>)shared.Located;
    }

    /// <summary>
    /// 항목마다 법령해석례(참고 자료)를 **안건명에 항목 이름이 든 것**으로 찾아 붙일지 — 예전 방식이라 기본은 끈다.
    /// 5단계(11-26)부터 참고 해석은 "그 줄이 인용한 조문을 똑같이 인용한 것만"(<see cref="ReferenceFinder"/>)이고,
    /// 건축사 화면의 판정 카드를 펼칠 때 찾는다. 검토서(DOCX)에 싣는 것은 마지막 검토서 정리 때 정한다.
    /// </summary>
    public bool WithInterpretations { get; init; } = false;

    public async Task<ReviewResult> RunAsync(ProjectInput project, IReadOnlyList<ChecklistItem> checklist,
        CancellationToken ct = default)
    {
        var result = new ReviewResult { Project = project };

        // 주차 비율(장애인전용·확장형·친환경)은 현행 원문에서 읽는다 — 화면 자동조회에서 이미 읽어 왔으면 그대로 쓴다.
        if (checklist.Any(i => i.Id == "parking")
            && (project.Parking.Disabled is null || project.Parking.Expanded is null || project.Parking.Eco is null))
        {
            Report("주차 비율(장애인전용·확장형·친환경)을 현행 원문에서 읽는 중...");
            var ratios = await ParkingRatioResolver.ResolveAsync(_law, project.Province, project.City, ct: ct);
            project.Parking.Disabled ??= ratios.Disabled;
            project.Parking.Expanded ??= ratios.Expanded;
            project.Parking.Eco ??= ratios.Eco;
            if (project.Parking.ReadLaws.Count == 0) project.Parking.ReadLaws = ratios.ReadLaws;
        }
        foreach (var law in project.Parking.ReadLaws)
            if (law.Name.Length > 0) result.ReviewedLaws.TryAdd(law.Name, law.EffectiveDate);

        Report("정량 항목 계산 중 (건폐율·용적률·주차)...");
        result.Overview = QuantitativeCalculator.Calculate(project);

        foreach (var item in checklist)
        {
            ct.ThrowIfCancellationRequested();
            Report($"검토 중: {item.Title}");
            // "법적 기준" 칸은 원문 발췌로만 채운다(아래 1-c). 사람이 쓴 요약(LegalCriterion)은 쓰지 않는다.
            var row = new ReviewRow { Item = item };

            // 1) 근거 조문 원문 수집 — 검토서에 인용되는 유일한 출처.
            foreach (var basis in item.Basis)
            {
                var lawName = ResolvePlaceholders(basis.LawName, project);
                // 조례는 받은 모법 조문이 있으면 법제처 연계로 찾는다(이름·조문 위치가 지자체마다 다르다 — 3-A).
                LocatedOrdinance? located = null;
                LawText? lawText;
                if (basis.Target == LawTarget.Ordinance && ParentArticles.Parse(basis.Parent) is { } parent)
                {
                    located = await LocateCachedAsync(parent, AuthorityOf(basis.LawName, lawName, project), lawName, ct);
                    lawText = located?.Text;
                    if (located is not null) Report($"{item.Title}: {located.Trail}");
                }
                else lawText = await GetLawCachedAsync(lawName, basis.Target, ct, basis.LawId);
                if (lawText is null)
                {
                    row.Citations.Add(new CitedArticle(lawName, basis.Article ?? "-", "(조회 실패)",
                        "법제처에서 해당 법령을 찾지 못했습니다. 법령명이 바뀌었거나 폐지됐을 수 있습니다.", ""));
                    continue;
                }
                // 검토법규 탭에는 법제처의 현행 이름으로 올린다(체크리스트 이름이 옛 이름이어도).
                result.ReviewedLaws.TryAdd(lawText.Name.Length > 0 ? lawText.Name : lawName, lawText.EffectiveDate);

                if (basis.Article is string artNo)
                {
                    var art = lawText.FindArticle(artNo);
                    if (art is not null)
                        row.Citations.Add(new CitedArticle(lawText.Name, art.Number, art.Title,
                            basis.Items is { Length: > 0 } its ? ArticleText.KeepItems(art.Body, its.Split(',')) : art.Body,
                            lawText.EffectiveDate));
                    else
                        row.Citations.Add(new CitedArticle(lawText.Name, artNo, "(조문 없음)",
                            $"제{artNo}조를 현행 법령에서 찾지 못했습니다. 개정으로 조문번호가 바뀌었을 수 있습니다.", lawText.EffectiveDate));
                }
                else if (basis.ArticleTitleKeyword is string keyword)
                {
                    var matches = PickOrdinanceArticles(lawText, located?.Linked, keyword, basis.ArticleBodyKeyword);
                    if (matches.Count > 0)
                        foreach (var art in matches)
                            row.Citations.Add(new CitedArticle(lawText.Name, art.Number, art.Title, art.Body, lawText.EffectiveDate));
                    else
                        row.Citations.Add(new CitedArticle(lawText.Name, "-", "(조문 없음)",
                            $"제목에 \"{keyword}\"가 들어간 조문을 찾지 못했습니다. 해당 법령 전문을 직접 확인하세요.", lawText.EffectiveDate));
                }

                if (basis.Annex is string annexName)
                    row.Citations.Add(await GetAnnexCitationAsync(lawText, lawName, annexName, project, ct));
            }

            // 1-a) 법령해석례는 판정 근거가 아니라 참고 자료다 — 조문 수집이 끝난 뒤 뒤에 붙인다.
            if (WithInterpretations) await AddInterpretationsAsync(row, ct);

            // 1-b) 값이 조례에 있는 항목은 법 위계대로 내려가 실제 기준을 붙인다.
            //      (조문만 인용하면 "…기준은 별표 3과 같다"처럼 숫자가 없는 인용이 된다)
            switch (item.Id)
            {
                case "setback": await EnrichSetbackAsync(row, project, ct); break;
                case "open_space": await EnrichOpenSpaceAsync(row, project, ct); break;
                case "sunlight_height": await EnrichSunlightAsync(row, project, ct); break;
            }

            // 1-c) 기준값과 "법적 기준" 원문 발췌 — 검토할 때마다 현행 원문에서 읽는다(대원칙 3).
            var screenValues = await ResolveCriteriaAsync(item, project, row, ct);
            // 요약표 "설계 기준" 칸에 적을 이 사업의 값(행위·주체·규모) — 거르기 결과와 상관없이 적는다.
            var facts = item.Screen is { } sc && screenValues.Problem is null ? ScreenFacts(sc, project, screenValues) : null;
            var screenedOut = false;

            // 2) 판정.
            switch (item.Judgment)
            {
                case JudgmentType.Quantitative:
                    ApplyQuantitative(row, item.Id, result.Overview, project);
                    break;

                case JudgmentType.Ai when screenValues.Problem is { } problem:
                    // 대상 요건을 정한 원문 문구가 지금 원문에 없다 — 법이 바뀐 것이다. 옛 기준으로 거르지 않는다(대원칙 4).
                    row.Applicability = Applicability.확인필요;
                    row.Reason = problem;
                    break;

                case JudgmentType.Ai when item.Screen is { } screen && ScreenOut(screen, project, screenValues) is { } excluded:
                    // 대상 요건(행위·규모·주체)에 명백히 못 미치면 AI 없이 해당없음으로 확정한다.
                    row.Applicability = Applicability.해당없음;
                    row.Reason = excluded.Reason;
                    screenedOut = true;
                    break;

                case JudgmentType.Ai:
                    // 판정 근거는 **조문 원문만**이다(원칙 1). 참고 자료(법령해석례)는 사람이
                    // 더 확인할 거리로 검토서에만 싣고 AI에게는 넘기지 않는다.
                    var valid = row.Citations.Where(c => c.Title != "(조회 실패)" && c.Title != "(조문 없음)"
                                                         && c.LawName != ReferenceLawName).ToList();
                    if (valid.Count == 0)
                    {
                        row.Applicability = Applicability.확인필요;
                        row.Reason = "근거 조문 조회 실패 — 판정 보류";
                    }
                    else
                    {
                        // 판정 한 건이 실패해도 나머지 50여 항목의 검토를 잃지 않도록 항목 단위로 격리한다.
                        try
                        {
                            var judgment = await _judge.JudgeAsync(item, valid, project, ct);
                            (row.Applicability, row.Reason) = CheckEvidence(judgment, valid);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            Report($"판정 실패: {item.Title} — {ex.Message}");
                            row.Applicability = Applicability.확인필요;
                            row.Reason = $"AI 판정 오류 — 판정 보류 ({ex.Message})";
                        }
                    }
                    break;

                case JudgmentType.Manual:
                    row.Applicability = Applicability.확인필요;
                    row.Reason = item.Note ?? "자동 판정 대상이 아닙니다. 원문·도면을 직접 확인하세요.";
                    if (item.Id == "district_unit_plan")
                    {
                        // 토지이용계획(지역·지구)에 지구단위계획구역이 없으면 해당 없음이다 — 같은 동의 다른
                        // 구역 고시를 끌어오면 안 된다(2026-11-16 동교동 153-8에 157-1번지 구역이 붙었던 일).
                        if (project.DistrictPlanFiles.Count == 0 && project.UseZones.Count > 0
                            && !project.UseZones.Any(z => z.Replace(" ", "").Contains("지구단위계획구역")))
                        {
                            row.Applicability = Applicability.해당없음;
                            row.Reason = "지구단위계획구역 아님 (토지이용계획확인원 지역·지구)";
                        }
                        else await EnrichDistrictPlanAsync(row, project, ct);
                    }
                    break;
            }

            FinishSummaryCells(row, facts, screenedOut, screenValues.Conditions);
            result.Rows.Add(row);
        }

        // 3) 다른 법령의 지역·지구(5-B) — 「해당 지번 관련 주요 법규」를 검토할 때만(기본 검토).
        if (WithSiteZones && checklist.Any(i => i.Section == SiteSection))
            await AddZoneRowsAsync(project, checklist, result, ct);

        Report("검토 완료.");
        return result;
    }

    private static int CountOf(string text, string word)
    {
        int n = 0, i = 0;
        while ((i = text.IndexOf(word, i, StringComparison.Ordinal)) >= 0) { n++; i += word.Length; }
        return n;
    }

    /// <summary>
    /// AI 판정의 근거 문구가 **실제 인용 조문 원문에 있는지** 확인한다(대원칙 2).
    /// 적용·해당없음 판정인데 근거 문구가 없거나 원문에서 찾지 못하면 그 판정은 버리고 확인필요로 둔다 —
    /// 원문에 없는 기준으로 결론을 낸 것일 수 있기 때문이다. 확인된 문구는 사유 뒤에 그대로 붙여 사람이 볼 수 있게 한다.
    /// </summary>
    internal static (Applicability Applicability, string Reason) CheckEvidence(
        Judgment judgment, IReadOnlyList<CitedArticle> citations)
    {
        var quote = judgment.Quote?.Trim() ?? "";
        var found = quote.Length > 0 && CriterionReader.Squeeze(quote).Squeezed.Length >= 6
                    && citations.Any(c => CriterionReader.ContainsLoosely($"{c.Title}\n{c.Body}", quote));
        if (judgment.Applicability == Applicability.확인필요)
            return (Applicability.확인필요, found ? $"{judgment.Reason}\n근거 원문: 「{quote}」" : judgment.Reason);
        if (!found)
            return (Applicability.확인필요,
                $"근거 문구가 현행 원문에 없음 — 판정 보류 (AI: {judgment.Applicability}, {judgment.Reason})");
        return (judgment.Applicability, $"{judgment.Reason}\n근거 원문: 「{quote}」");
    }

    /// <summary>
    /// **체크리스트 원문 점검** — 모든 항목의 기준 문구가 지금 법제처 원문에서 찾아지는지 본다(검토 없이).
    /// 법이 바뀌어 문구가 사라졌거나 숫자가 달라졌는지 한눈에 보는 용도다(CLI <c>--check-criteria</c>).
    /// </summary>
    public async Task<IReadOnlyList<(ChecklistItem Item, string? Criterion, string? Problem, ScreenValues Values)>>
        CheckCriteriaAsync(IEnumerable<ChecklistItem> checklist, ProjectInput project, CancellationToken ct = default)
    {
        var list = new List<(ChecklistItem, string?, string?, ScreenValues)>();
        foreach (var item in checklist.Where(i => i.Screen is not null || i.Criteria.Count > 0))
        {
            var row = new ReviewRow { Item = item };
            var v = await ResolveCriteriaAsync(item, project, row, ct);
            list.Add((item, row.CriterionText, v.Problem, v));
        }
        return list;
    }

    /// <summary>
    /// 항목의 기준 문구를 현행 원문에서 찾는다: 거르기 숫자(면적·층수·높이), 조건 문구(공공·신축 등), "법적 기준" 발췌.
    /// 거르기에 쓰는 문구를 못 찾으면 <see cref="ScreenValues.Problem"/>에 사유를 담는다 — 그 항목은 판정하지 않는다.
    /// "법적 기준" 칸에만 쓰는 문구(<see cref="ChecklistItem.Criteria"/>)를 못 찾으면 칸에 그 사실을 적고 판정은 계속한다.
    /// </summary>
    private async Task<ScreenValues> ResolveCriteriaAsync(ChecklistItem item, ProjectInput project, ReviewRow row,
        CancellationToken ct)
    {
        var excerpts = new List<string>();
        var problems = new List<string>();
        var v = new ScreenValues();

        async Task<CriterionMatch?> Read(CriterionSource src, bool required)
        {
            var lawName = ResolvePlaceholders(src.LawName, project);
            var lawText = await GetLawCachedAsync(lawName, src.Target, ct, src.LawId);
            var where = src.Where(lawText?.Name);
            string? text = null;
            if (lawText is not null)
            {
                if (src.Annex is { Length: > 0 } annexName)
                {
                    var no = annexName.Replace("별표", "").Replace(" ", "");
                    text = (lawText.Annexes ?? Array.Empty<Annex>()).FirstOrDefault(a => a.Number == no && a.Content.Length > 0)?.Content;
                }
                else if (src.Article is { Length: > 0 } art && lawText.FindArticle(art) is { } article)
                    text = $"{article.Title}\n{article.Body}";
            }
            var hit = text is null ? null : CriterionReader.Find(text, src.Pattern);
            if (hit is null)
            {
                var what = src.Label.Length > 0 ? src.Label : "기준 문구";
                var msg = text is null
                    ? $"{where}을(를) 법제처에서 받지 못해 {what}을 확인하지 못했습니다"
                    : $"{where} 현행 원문에서 {what}을 찾지 못했습니다 — 법령이 바뀌었을 수 있습니다";
                if (required) problems.Add(msg);
                else excerpts.Add($"({where} {what} 원문 없음)");
                return null;
            }
            // 요약표 "법적 기준" 칸은 원문의 핵심 구절만 — 법령 이름은 "대상" 칸에 있으므로 다시 붙이지 않는다(11-23 사용자 지적).
            excerpts.Add(hit.Short);
            return hit;
        }

        if (item.Screen is { } s)
        {
            var phrases = new List<string>();
            if (s.MinArea is { } a && await Read(a, true) is { } ha)
            {
                if (ha.Number is null) problems.Add($"{a.Where()}에서 면적 숫자를 읽지 못했습니다");
                v = v with { MinArea = ha.Number, AreaExclusive = ha.Exclusive };
                phrases.Add(ha.Excerpt);
            }
            if (s.MinFloors is { } f && await Read(f, true) is { } hf)
            {
                if (hf.Number is null) problems.Add($"{f.Where()}에서 층수 숫자를 읽지 못했습니다");
                v = v with { MinFloors = hf.Number };
            }
            if (s.MinHeight is { } h && await Read(h, true) is { } hh)
            {
                if (hh.Number is null) problems.Add($"{h.Where()}에서 높이 숫자를 읽지 못했습니다");
                v = v with { MinHeight = hh.Number, HeightExclusive = hh.Exclusive };
            }
            foreach (var anchor in s.Anchors)
                if (await Read(anchor, true) is { } hit) phrases.Add(hit.Short);
            // 업무 유형 9종(6단계): 신축만 거르는 항목은 원문이 정한 대상 행위("신축ㆍ증축 또는 개축")를 읽어 둔다.
            if (s.NewWorkOnly && ActionWordsIn(phrases) is { Count: > 0 } acts)
                v = v with { Actions = acts.Select(x => x.Word).Distinct().ToList(), ActionPhrase = acts[0].Phrase };
        }
        foreach (var c in item.Criteria) await Read(c, false);

        // 같은 문구가 더 긴 발췌 안에 이미 들어 있으면 뺀다(조건 문구가 기준 문구 안에 있는 경우 등).
        var shown = excerpts.Distinct().ToList();
        shown = shown.Where(e => !shown.Any(o => o != e && o.Length > e.Length && o.Contains(e))).ToList();
        // 조례에서 읽은 실제 값(일조 이격·대지 안의 공지 거리·공개공지 비율)이 이미 있으면 지우지 않고 그 위에 대상 요건을 얹는다.
        if (shown.Count > 0)
        {
            row.CriterionText = string.IsNullOrWhiteSpace(row.CriterionText)
                ? string.Join("\n", shown)
                : string.Join("\n", shown) + "\n" + row.CriterionText;
            v = v with { Conditions = string.Join("\n", shown) };
        }
        if (problems.Count > 0)
            v = v with { Problem = string.Join(" / ", problems) + " — 판정 보류" };
        return v;
    }

    /// <summary>
    /// 대상 요건 거르기. 요건에 명백히 못 미치면 사유를 돌려주고(→ 해당없음), 판단이 필요하면 null(→ AI).
    /// 숫자 기준(<paramref name="v"/>)은 현행 원문에서 읽은 값이다 — 코드에 박힌 숫자가 없다.
    /// 면적: <see cref="ItemScreen.AreaBasis"/>가 "work"면 신축은 연면적·그 밖에는 증가 연면적, "total"이면 공사 뒤 연면적 전체.
    /// 면적이 늘지 않는 리모델링·용도변경은 신축·증축이 아니다.
    /// </summary>
    private static readonly Regex ActionRunRx = new(
        @"(?:신축|증축|개축|재축|이전|대수선|리모델링|용도변경)(?:\s*(?:ㆍ|·|,|또는|및)\s*(?:신축|증축|개축|재축|이전|대수선|리모델링|용도변경))*",
        RegexOptions.Compiled);

    /// <summary>
    /// 원문 구절의 행위 낱말 — “신축ㆍ증축 또는 개축”처럼 이어진 묶음 단위로 읽는다. “이전”은 “그 이전”처럼 다른 뜻이 있어
    /// 다른 행위 낱말과 한 묶음일 때만 센다.
    /// </summary>
    internal static List<(string Word, string Phrase)> ActionWordsIn(IEnumerable<string> phrases)
    {
        var found = new List<(string, string)>();
        foreach (var text in phrases)
            foreach (Match m in ActionRunRx.Matches(text))
            {
                var words = Regex.Matches(m.Value, "신축|증축|개축|재축|이전|대수선|리모델링|용도변경").Select(x => x.Value).ToList();
                if (words.Count == 1 && words[0] == "이전") continue;
                foreach (var w in words) found.Add((w, m.Value));
            }
        // 사유에 실을 구절 = 원문 묶음들(같은 묶음은 한 번) — “신축ㆍ증축 또는 개축”, BEMS는 “신축 · 증축”
        var runs = found.Select(x => x.Item2).Distinct().ToList();
        // 다른 묶음 안에 든 짧은 묶음("증축" ⊂ "신축ㆍ증축")은 뺀다 — 같은 낱말이 두 번 보이지 않게
        runs = runs.Where(r => !runs.Any(o => o != r && o.Contains(r, StringComparison.Ordinal))).ToList();
        var phrase = string.Join(" · ", runs);
        return found.Select(x => (x.Item1, phrase)).ToList();
    }

    internal static (string Reason, string Calculation)? ScreenOut(ItemScreen s, ProjectInput p, ScreenValues v)
    {
        var isNew = p.Mode == ProjectMode.신축;
        // 개축·재축·이전(법 제2조제1항제8호 "건축")은 면적이 늘지 않아도 건축이다. 다시 짓는 부분의 면적은 입력에 없고
        // 공사 뒤 연면적이 그 위 한도 — "못 미침"만 정할 수 있다.
        var rebuild = p.Mode is ProjectMode.개축 or ProjectMode.재축 or ProjectMode.이전;
        var workArea = isNew || rebuild ? p.GrossFloorArea : Math.Max(0, p.GrossFloorAreaDelta);
        var useTotal = s.AreaBasis == "total";
        var area = useTotal ? p.GrossFloorArea : workArea;
        var areaLabel = useTotal || isNew ? "연면적" : rebuild ? $"{p.Mode} 부분 연면적(≤ 공사 뒤)" : "증가 연면적";
        var reasons = new List<string>();
        var calcs = new List<string>();

        // 원문이 정한 대상 행위(6단계): 이 사업의 행위가 그 낱말에 없으면 대상 아님.
        // 리모델링(법 제2조①10호 = 대수선 또는 일부 증축·개축)은 증축 면적이 있으면 증축으로 본다.
        var outOfActs = false;
        if (s.NewWorkOnly && v.Actions.Count > 0 && !isNew)
        {
            var mine = p.Mode.ToString();
            var inActs = v.Actions.Contains(mine)
                         || p.Mode == ProjectMode.리모델링 && (v.Actions.Contains("증축") && p.GrossFloorAreaDelta > 0 || v.Actions.Contains("개축"));
            if (!inActs)
            {
                outOfActs = true;
                reasons.Add($"{p.Mode} — 원문 대상 행위({v.ActionPhrase}) 아님");
            }
        }
        var noWork = !outOfActs && s.NewWorkOnly && !isNew && !rebuild && workArea <= 0;

        // 사유·산정은 검토서 말투로 짧게 — 판정을 가른 사실만 적는다(11-23 사용자: "~에 해당하며…" 같은 설명문 금지).
        if (noWork)
            reasons.Add($"{p.Mode} — 면적 증가 없음");
        if (s.PublicOnly && !p.IsPublic)
            reasons.Add("민간 건축주 — 공공 건축물만 대상");

        // 숫자 요건 — 프로젝트 값을 알 수 있는 것만 비교한다(모르면 거르지 않는다).
        var checks = new List<(bool Below, string Reason)>();
        var specified = 0;
        if (v.MinArea is double minA)
        {
            specified++;
            if (!noWork && !outOfActs)
            {
                var below = v.AreaExclusive ? area <= minA : area < minA;
                var text = $"{areaLabel} {area:#,##0.00}㎡ {(below ? (v.AreaExclusive ? "≤" : "<") : (v.AreaExclusive ? ">" : "≥"))} {minA:#,##0.##}㎡";
                calcs.Add(text);
                // 개축·재축·이전의 "넘음"은 위 한도라 결론이 아니다(다시 짓는 부분이 작을 수 있다).
                if (below || !rebuild || useTotal) checks.Add((below, text));
            }
        }
        if (v.MinFloors is double minF)
        {
            specified++;
            if (p.PlannedFloorsAbove > 0)
            {
                var below = p.PlannedFloorsAbove < minF;
                var text = $"지상 {p.PlannedFloorsAbove}층 {(below ? "<" : "≥")} {minF:0}층";
                calcs.Add(text);
                checks.Add((below, text));
            }
        }
        if (v.MinHeight is double minH)
        {
            specified++;
            if (double.TryParse(p.PlannedHeight, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var height) && height > 0)
            {
                var below = v.HeightExclusive ? height <= minH : height < minH;
                var text = $"높이 {height:0.##}m {(below ? (v.HeightExclusive ? "≤" : "<") : (v.HeightExclusive ? ">" : "≥"))} {minH:0.##}m";
                calcs.Add(text);
                checks.Add((below, text));
            }
        }

        var numericOut = s.Combine == "any"
            ? checks.Count == specified && specified > 0 && checks.All(c => c.Below)   // 하나라도 모르면 "모두 못 미침"을 말할 수 없다
            : checks.Any(c => c.Below);
        if (numericOut) reasons.AddRange(checks.Where(c => c.Below).Select(c => c.Reason));

        if (reasons.Count == 0) return null;
        return (string.Join(" / ", reasons), string.Join(" / ", calcs));
    }

    /// <summary>
    /// 요약표 "설계 기준" 칸에 싣는 프로젝트 사실 — 대상 요건(행위·주체·규모)에 맞춰 이 사업의 값을 한 줄로 적는다.
    /// 거르기 결과와 상관없이 늘 적는다(예: "신축 · 민간 · 연면적 2,484.43㎡ ≥ 1,000㎡").
    /// </summary>
    internal static string ScreenFacts(ItemScreen s, ProjectInput p, ScreenValues v)
    {
        var facts = new List<string>();
        if (s.NewWorkOnly) facts.Add(p.Mode.ToString());
        if (s.PublicOnly) facts.Add(p.IsPublic ? "공공" : "민간");
        var isNew = p.Mode == ProjectMode.신축;
        var rebuild = p.Mode is ProjectMode.개축 or ProjectMode.재축 or ProjectMode.이전;
        var useTotal = s.AreaBasis == "total";
        var area = useTotal ? p.GrossFloorArea : (isNew || rebuild ? p.GrossFloorArea : Math.Max(0, p.GrossFloorAreaDelta));
        var areaLabel = useTotal || isNew ? "연면적" : rebuild ? $"{p.Mode} 부분 연면적(≤ 공사 뒤)" : "증가 연면적";
        if (v.ActionPhrase is { Length: > 0 } acts && s.NewWorkOnly) facts.Add($"원문 대상 행위: {acts}");
        if (v.MinArea is double minA)
        {
            var below = v.AreaExclusive ? area <= minA : area < minA;
            facts.Add($"{areaLabel} {area:#,##0.00}㎡ {(below ? (v.AreaExclusive ? "≤" : "<") : (v.AreaExclusive ? ">" : "≥"))} {minA:#,##0.##}㎡");
        }
        if (v.MinFloors is double minF && p.PlannedFloorsAbove > 0)
            facts.Add($"지상 {p.PlannedFloorsAbove}층 {(p.PlannedFloorsAbove < minF ? "<" : "≥")} {minF:0}층");
        if (v.MinHeight is double minH && double.TryParse(p.PlannedHeight, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var h) && h > 0)
        {
            var below = v.HeightExclusive ? h <= minH : h < minH;
            facts.Add($"높이 {h:0.##}m {(below ? (v.HeightExclusive ? "≤" : "<") : (v.HeightExclusive ? ">" : "≥"))} {minH:0.##}m");
        }
        return string.Join(" · ", facts);
    }

    /// <summary>
    /// 요약표 두 칸을 마무리한다(검토서 서식: 법적 기준 = 원문 구절, 설계 기준 = 이 사업의 값·산정식).
    /// <list type="bullet">
    /// <item>법적 기준이 비었으면 판정 근거로 확인된 원문 문구(「…」)를 싣는다.</item>
    /// <item>설계 기준: 정량 항목은 산정식 그대로. 그 밖에는 프로젝트 사실(<paramref name="facts"/>) + 판정 사유 첫 줄.
    ///       대상 요건으로 거른 항목은 사실 줄만(사유가 같은 내용이다).</item>
    /// </list>
    /// </summary>
    internal static void FinishSummaryCells(ReviewRow row, string? facts, bool screenedOut, string? conditions = null)
    {
        if (row.Item.Judgment == JudgmentType.Quantitative) return;
        // 해당없음이면 조례 수치(이격거리·인동거리 등)는 싣지 않고 대상 요건 구절만 — 적용되지 않는 기준값은 칸만 길게 한다.
        if (row.Applicability == Applicability.해당없음 && !string.IsNullOrWhiteSpace(conditions)) row.CriterionText = conditions;
        var (head, quote) = SplitReason(row.Reason);
        if (string.IsNullOrWhiteSpace(row.CriterionText) && quote is not null) row.CriterionText = $"「{quote}」";
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(facts)) lines.Add(facts);
        if (!screenedOut || lines.Count == 0) { if (head.Length > 0) lines.Add(head); }
        row.CalculationText = lines.Count > 0 ? string.Join("\n", lines) : row.CalculationText;
    }

    /// <summary>
    /// 주차 비율 원문 발췌에서 비율 구절만 떼어 낸다 — "…부설주차장 주차대수의 100분의 3 이상을 장애인 전용주차구획…(조례 제18조)"
    /// → "부설주차장 주차대수의 100분의 3 이상". 원문의 이어진 부분 그대로이며, 못 찾으면 출처 괄호만 뗀 발췌 전체.
    /// </summary>
    internal static string RatioPhrase(string excerpt)
    {
        var body = System.Text.RegularExpressions.Regex.Replace(excerpt, @"\s*\([^()]*\)\s*$", "");
        var m = System.Text.RegularExpressions.Regex.Matches(body,
            @"(?<![가-힣])(?:[가-힣]+\s+(?=[가-힣]+의))?(?:[가-힣]+의\s*)?(?:[0-9]+\s*분의\s*[0-9.]+|[0-9.]+\s*(?:퍼센트|%|％))\s*이상");
        return m.Count > 0 ? m[^1].Value.Trim() : body.Trim();
    }

    /// <summary>
    /// 조례에서 읽은 기준 문구 끝의 출처 줄("(대전광역시 건축 조례 [별표 3])")을 뗀다 —
    /// 요약표는 "대상" 칸에 근거 법규가 있어 같은 이름을 두 번 쓰지 않는다. 출처는 상세 인용에 그대로 남는다.
    /// </summary>
    internal static string WithoutSourceLine(string text)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd()).ToList();
        if (lines.Count > 1 && lines[^1].StartsWith('(') && lines[^1].EndsWith(')')) lines.RemoveAt(lines.Count - 1);
        return string.Join("\n", lines).Trim();
    }

    /// <summary>판정 사유를 "사유 본문"과 "근거 원문 문구"로 나눈다(<see cref="CheckEvidence"/>가 붙인 「…」 줄).</summary>
    internal static (string Head, string? Quote) SplitReason(string? reason)
    {
        const string mark = "\n근거 원문: 「";
        var r = reason ?? "";
        var i = r.IndexOf(mark, StringComparison.Ordinal);
        if (i < 0) return (r.Trim(), null);
        var q = r[(i + mark.Length)..];
        var end = q.LastIndexOf('」');
        return (r[..i].Trim(), end >= 0 ? q[..end] : q);
    }

    /// <summary>정량 항목의 판정과 산정식 채움. 항목 Id로 계산 결과를 매핑한다.</summary>
    internal static void ApplyQuantitative(ReviewRow row, string id, DesignOverview o, ProjectInput p)
    {
        switch (id)
        {
            case "coverage_ratio":
                row.CalculationText = o.CoverageFormula;
                row.CriterionText ??= p.Zoning.MaxCoverageRatio is double c ? $"{c:0.00} % 이하" : null;
                row.Applicability = o.CoverageCompliant is null ? Applicability.확인필요 : Applicability.적용;
                row.Reason = o.CoverageCompliant switch
                {
                    true => $"건폐율 {o.CoverageRatio:0.00}% ≤ {p.Zoning.MaxCoverageRatio:0.00}%",
                    false => $"건폐율 {o.CoverageRatio:0.00}% > {p.Zoning.MaxCoverageRatio:0.00}% — 초과",
                    null => "법정 건폐율 미입력",
                };
                break;

            case "floor_area_ratio":
                row.CalculationText = o.FloorAreaRatioFormula;
                row.CriterionText ??= p.Zoning.MaxFloorAreaRatio is double f ? $"{f:0.00} % 이하" : null;
                row.Applicability = o.FloorAreaCompliant is null ? Applicability.확인필요 : Applicability.적용;
                row.Reason = o.FloorAreaCompliant switch
                {
                    true => $"용적률 {o.FloorAreaRatio:0.00}% ≤ {p.Zoning.MaxFloorAreaRatio:0.00}%",
                    false => $"용적률 {o.FloorAreaRatio:0.00}% > {p.Zoning.MaxFloorAreaRatio:0.00}% — 초과",
                    null => "법정 용적률 미입력",
                };
                break;

            case "parking":
            {
                row.CalculationText = string.Join("\n", new[]
                {
                    o.Parking.TotalFormula,
                    $"장애인전용: {o.Parking.DisabledFormula}",
                    $"확장형: {o.Parking.ExpandedFormula}",
                    $"친환경: {o.Parking.EcoFormula}",
                });
                // "법적 기준"은 원문 발췌 — 설치기준(조례 별표)과, 비율을 읽은 시행령·시행규칙·조례 문구.
                var criteria = new List<string>();
                if (row.CriterionText is { Length: > 0 } existing) criteria.Add(existing);
                else criteria.Add($"시설면적 {p.Parking.AreaPerSpace:0.00} ㎡ 당 1대");
                // 요약 칸에는 비율 구절만("주차대수의 100분의 3 이상"), 범위·대상 규모·끝수까지 담은 원문 전부는 상세 검토 인용으로 싣는다.
                foreach (var (label, ratio) in new (string, ParkingRatio?)[]
                             { ("장애인전용", p.Parking.Disabled), ("확장형", p.Parking.Expanded), ("친환경", p.Parking.Eco) })
                {
                    if (ratio is null) continue;
                    if (ratio.RatioExcerpt.Length > 0) criteria.Add($"{label}: {RatioPhrase(ratio.RatioExcerpt)}");
                    if (ratio.Excerpt.Length > 0 && row.Citations.All(c => c.Title != $"{label} 주차 — 비율·대상 규모·끝수 원문"))
                        row.Citations.Add(new CitedArticle(ratio.Basis.Split('\n')[0], "-",
                            $"{label} 주차 — 비율·대상 규모·끝수 원문", ratio.Excerpt.Replace("\n", "\n\n"), ""));
                }
                row.CriterionText = string.Join("\n", criteria);
                row.Applicability = Applicability.적용;
                var parts = new List<string> { $"법정 {o.Parking.TotalSpaces}대 이상" };
                if (o.Parking.DisabledSpaces is int d) parts.Add($"장애인전용 {d}대 이상");
                if (o.Parking.ExpandedSpaces is int x) parts.Add($"확장형 {x}대 이상");
                if (o.Parking.EcoSpaces is int e) parts.Add($"친환경 전용주차구역 {e}대 이상");
                row.Reason = string.Join(", ", parts);
                var open = new[] { p.Parking.Disabled?.Note, p.Parking.Expanded?.Note, p.Parking.Eco?.Note }
                    .Where(n => !string.IsNullOrEmpty(n)).ToList();
                if (open.Count > 0) row.Reason += " ※ 원문 미확인: " + string.Join(" / ", open);
                break;
            }

            default:
                row.Applicability = Applicability.확인필요;
                row.Reason = $"정량 판정 매핑이 없는 항목입니다: {id}";
                break;
        }
    }

    /// <summary>
    /// "{시}" "{구}" 자리표시자를 프로젝트 지자체명으로 치환. 조례가 항상 해당 지자체 것만 조회되게 한다.
    /// {시}는 **조례를 제정하는 지자체**로 바뀐다 — 광역시는 광역시가, 도 산하는 시·군이 제정하므로
    /// 강원특별자치도 속초시라면 "속초시 건축 조례"가 된다 (Municipality 참고).
    /// </summary>
    internal static string ResolvePlaceholders(string lawName, ProjectInput p) =>
        lawName.Replace("{시}", Municipality.OrdinanceAuthority(p.Province, p.City))
               .Replace("{구}", p.City);

    /// <summary>
    /// 별표는 내용이 파일(HWP 등)이므로 검토서에는 별표명 + 원문 링크로 인용한다.
    /// 본문 조회에 딸려온 별표 목록을 우선 쓰고(일부 법령은 별표 검색 색인에 없음), 없으면 별표 검색으로 보완한다.
    /// </summary>
    private async Task<CitedArticle> GetAnnexCitationAsync(LawText lawText, string lawName, string annexName,
        ProjectInput project, CancellationToken ct)
    {
        if (lawText.FindAnnex(annexName) is Annex annex)
        {
            // 법령 별표는 본문 텍스트가 함께 온다 — 링크만 인용하면 판정이 근거 없이 이뤄지므로
            // 원문을 인용에 담는다. 다만 별표 전문이 수만 자인 경우가 있어(편의증진법 시행령 별표 2)
            // 해당 용도 항목만 발췌하고, 발췌 사실과 원문 링크를 함께 남긴다.
            var excerpt = AnnexText.ExcerptForUse(annex.Content, project.PrimaryUse);
            var body = excerpt.Length > 0
                ? $"{excerpt}\n\n(원문: {annex.Link})"
                : $"별표 내용은 원문 파일을 확인하세요: {annex.Link}";
            return new CitedArticle(lawText.Name, "-", $"[별표 {annex.Number}] {annex.Title}",
                body, lawText.EffectiveDate);
        }
        try
        {
            var normalized = annexName.Replace(" ", "").Replace("별표", "");
            var hit = (await _law.SearchAnnexesAsync(lawName, ct)).FirstOrDefault(a =>
                a.LawName.Replace(" ", "") == lawName.Replace(" ", "") && a.Number == normalized);
            if (hit is not null)
                return new CitedArticle(lawName, "-", $"[별표 {hit.Number}] {hit.Name}",
                    $"별표 내용은 원문 파일을 확인하세요: {hit.Link}", lawText.EffectiveDate);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            Report($"별표 조회 실패: {lawName} {annexName} — {ex.Message}");
        }
        return new CitedArticle(lawName, "-", $"[{annexName}] (조회 실패)",
            $"{lawName}의 {annexName}를 법제처에서 찾지 못했습니다. 원문을 직접 확인하세요.", lawText.EffectiveDate);
    }

    /// <summary>
    /// 법령 원문 조회(검토 한 번 안에서는 캐시). 법령ID가 있으면 ID로 현행 원문을 받는다 — 법령 이름이 바뀌어도
    /// 같은 법령을 따라가고, 검토서에는 법제처가 돌려준 **현행 이름**이 찍힌다.
    /// </summary>
    private async Task<LawText?> GetLawCachedAsync(string lawName, LawTarget target, CancellationToken ct,
        string? lawId = null)
    {
        var cacheKey = lawId is { Length: > 0 } ? $"id:{lawId}" : lawName;
        if (_lawCache.TryGetValue(cacheKey, out var cached)) return cached;

        LawText? text = null;
        try
        {
            if (lawId is { Length: > 0 } && target == LawTarget.Law)
            {
                text = await _law.GetLawTextByIdAsync(lawId, ct);
                if (text.Name.Length > 0 && NormalizeLawName(text.Name) != NormalizeLawName(lawName))
                    Report($"법령 이름이 바뀌었습니다: {lawName} → {text.Name} (검토서에는 현행 이름을 씁니다)");
            }
            else
            {
                var hits = await _law.SearchAsync(lawName, target, ct);
                var best = PickBestMatch(hits, lawName);
                if (best is not null)
                    text = await _law.GetLawTextAsync(best.SerialNo, target, ct);
                else if (hits.Count > 0)
                    Report($"'{lawName}'과 이름이 맞는 법령이 없습니다(검색 첫 결과: {hits[0].Name}) — 이름이 바뀌었거나 폐지됐을 수 있습니다.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            Report($"법령 조회 실패: {lawName} — {ex.Message}");
        }
        _lawCache[cacheKey] = text;
        return text;
    }

    /// <summary>검토서에서 참고 자료를 조문 인용과 구분하는 이름.</summary>
    internal const string ReferenceLawName = "법령해석례 (참고)";

    /// <summary>
    /// 항목에 관한 **법제처 법령해석례**를 참고로 붙인다.
    ///
    /// 해석례는 조문이 아니므로 판정 근거로 쓰지 않는다(원칙 1 — 인용은 현행 조문 원문만).
    /// 대신 "이런 유권해석이 있다"를 알려 사람이 더 확인하게 한다.
    ///
    /// **안건명에 항목명이 그대로 들어간 것만** 가져온다. 해석례는 수천 건이라 느슨하게 고르면
    /// 상관없는 사안이 검토서에 실린다 — 안 붙는 편이 엉뚱한 것이 붙는 것보다 낫다.
    /// </summary>
    private async Task AddInterpretationsAsync(ReviewRow row, CancellationToken ct)
    {
        var query = SearchableTitle(row.Item.Title);
        if (query.Length < 4) return;   // "조경"처럼 짧은 말은 걸러지지 않는다

        try
        {
            // 같은 해석례가 여러 건으로 돌아오는 일이 있다(안건번호만 다른 중복) — 안건명으로 추린다.
            var hits = (await _law.SearchInterpretationsAsync(query, ct))
                .Where(i => i.Title.Contains(query, StringComparison.Ordinal))
                .GroupBy(i => i.Title).Select(g => g.First())
                .Take(3).ToList();
            if (hits.Count == 0) return;

            var body = string.Join("\n", hits.Select(i =>
                $"· {i.Title}\n  {i.Organ} {i.CaseNo} ({i.ReplyDate})" +
                (i.Link.Length > 0 ? $"\n  {i.Link}" : "")));

            row.Citations.Add(new CitedArticle(ReferenceLawName, "-", $"{row.Item.Title} 관련 해석례 {hits.Count}건",
                $"{body}\n\n※ 법제처 유권해석입니다. 조문이 아니므로 판정 근거로 쓰지 않았습니다.", ""));
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException
                                   && !ct.IsCancellationRequested)
        {
            // 참고 자료가 없다고 검토를 멈출 이유는 없다.
        }
    }

    /// <summary>
    /// 항목명을 해석례 검색어로 다듬는다.
    /// "건축물의 높이 (일조 등의 확보)" → "일조 등의 확보" (괄호 안이 더 구체적이다)
    /// </summary>
    internal static string SearchableTitle(string title)
    {
        var open = title.IndexOf('(');
        var close = title.IndexOf(')', open + 1);
        if (open > 0 && close > open)
        {
            var inner = title[(open + 1)..close].Trim();
            if (inner.Length >= 4) return inner;
            return title[..open].Trim();
        }
        return title.Trim();
    }

    /// <summary>
    /// 건축조례를 **적용 우선순위 순서**(기초 → 광역)로 하나씩 돌려준다.
    /// 조례에 값이 있는 항목은 모두 이 순서로 내려가며 먼저 값을 주는 조례를 쓴다
    /// (법 위계 — 3절 대원칙). 조회에 실패한 지자체는 건너뛴다.
    /// 조례는 <paramref name="parent"/>(모법 조문)의 법제처 연계로 찾고, 없으면 "○○ 건축 조례" 이름 검색(3-A).
    /// </summary>
    private async IAsyncEnumerable<LocatedOrdinance> BuildingOrdinancesAsync(
        ProjectInput project, ParentArticle parent, [EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var authority in Municipality.OrdinanceHierarchy(project.Province, project.City))
        {
            var located = await LocateCachedAsync(parent, authority, $"{authority} 건축 조례", ct);
            if (located is not null) yield return located;
        }
    }

    /// <summary>모법 조문을 받은 지자체 조례 — 연계 → 이름 검색(<paramref name="fallbackName"/>). 검토 한 번 안에서는 캐시.</summary>
    private async Task<LocatedOrdinance?> LocateCachedAsync(ParentArticle parent, string authority, string fallbackName,
        CancellationToken ct)
    {
        var key = $"{parent.LawId}|{parent.Article}|{authority}|{fallbackName}";
        if (_locatedCache.TryGetValue(key, out var cached)) return cached;
        var hint = fallbackName.Length > authority.Length ? fallbackName[authority.Length..].Trim().Split(' ')[0] : null;
        var located = (await _locator.LocateAsync(parent, authority,
            c => GetLawCachedAsync(fallbackName, LawTarget.Ordinance, c), hint, ct)).FirstOrDefault();
        _locatedCache[key] = located;
        return located;
    }

    /// <summary>체크리스트 조례 이름의 지자체 — "{시}"는 조례를 제정하는 지자체, "{구}"는 입력 시군구, 아니면 첫 낱말.</summary>
    internal static string AuthorityOf(string rawName, string resolvedName, ProjectInput p) =>
        rawName.Contains("{시}") ? Municipality.OrdinanceAuthority(p.Province, p.City)
        : rawName.Contains("{구}") ? p.City
        : resolvedName.Split(' ', 2)[0];

    /// <summary>
    /// 조례에서 인용할 조문을 고른다. 순서: 연계 조문 중 제목이 맞는 것 → 제목이 맞는 것(지금까지) →
    /// 본문 낱말이 가장 많이 나오는 조문 하나(연계 조문 안에서 먼저) → 연계 조문(제목이 지자체마다 달라 낱말이 안 맞을 때, 3개까지).
    /// </summary>
    internal static List<Article> PickOrdinanceArticles(LawText text, IReadOnlyList<Article>? linked,
        string titleKeyword, string? bodyKeyword)
    {
        var links = linked ?? Array.Empty<Article>();
        var titleHits = titleKeyword.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(k => text.FindArticlesByTitle(k))
            .DistinctBy(a => a.Number).ToList();
        var matches = titleHits.Where(a => links.Any(l => l.Number == a.Number)).ToList();
        if (matches.Count == 0) matches = titleHits;
        // 본문 검색은 그 낱말이 가장 많이 나오는 조문 하나만 — 정의 조문(서울 제7조)이 잡히고,
        // 지나가며 언급만 하는 조문(제9조 회의 등)은 빠진다.
        if (matches.Count == 0 && bodyKeyword is { Length: > 0 } bodyKey)
            matches = MostMentions(links, bodyKey) ?? MostMentions(text.Articles, bodyKey) ?? new List<Article>();
        if (matches.Count == 0) matches = links.Take(3).ToList();
        return matches;
    }

    /// <summary>낱말이 가장 많이 나오는 조문 하나. "|"로 여러 낱말을 주면 나온 횟수를 더한다(띄어쓰기는 무시).</summary>
    private static List<Article>? MostMentions(IEnumerable<Article> articles, string keyword)
    {
        var words = keyword.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(w => w.Replace(" ", "")).ToList();
        var best = articles.Select(a => (Art: a, Hits: words.Sum(w => CountOf(a.Body.Replace(" ", ""), w))))
            .Where(x => x.Hits > 0).OrderByDescending(x => x.Hits).Select(x => x.Art).FirstOrDefault();
        return best is null ? null : new List<Article> { best };
    }

    /// <summary>
    /// 공개 공지(건축법 제43조) 항목에 **조례가 정한 면적 비율과 의무 면적**을 붙인다.
    ///
    /// 시행령 제27조의2제2항은 "대지면적의 100분의 10 이하의 범위에서 건축조례로 정한다"라고만 해
    /// **폴백할 값이 모법에 없다.** 조례에서 못 찾으면 기준 없이 두고(확인필요),
    /// 표가 이미지인 조례(안양)는 그 사실을 그대로 알린다.
    /// </summary>
    private async Task EnrichOpenSpaceAsync(ReviewRow row, ProjectInput project, CancellationToken ct)
    {
        await foreach (var located in BuildingOrdinancesAsync(project, ParentArticles.OpenSpace, ct))
        {
            var standard = OpenSpaceRatioResolver.Resolve(located.Text, located.Linked);
            if (standard.Rules.Count == 0 && standard.Note is null) continue;

            if (standard.CriterionText(project.PrimaryUse, project.SiteArea) is string criterion)
            {
                Report($"공개공지 비율: {standard.Basis}");
                row.CriterionText = WithoutSourceLine(criterion);
            }
            else if (standard.Note is not null)
            {
                Report($"공개공지 비율: {standard.Basis} — 표가 이미지라 읽지 못함");
                row.CriterionText = standard.Note;
            }
            return;
        }
    }

    /// <summary>
    /// 일조 등의 확보를 위한 높이 제한(건축법 제61조) 항목에 **조례가 정한 이격거리·인동거리**를 붙인다.
    /// 인동거리 배수는 지자체마다 실제로 다르다(대전 1배 / 안양 0.8배 / 서울 0.5배).
    /// </summary>
    private async Task EnrichSunlightAsync(ReviewRow row, ProjectInput project, CancellationToken ct)
    {
        await foreach (var located in BuildingOrdinancesAsync(project, ParentArticles.Sunlight, ct))
        {
            var standard = SunlightHeightResolver.Resolve(located.Text, located.Linked);
            if (standard.CriterionText() is not string criterion) continue;

            Report($"일조 높이제한: {standard.Basis}");
            row.CriterionText = WithoutSourceLine(criterion);
            return;
        }
    }

    /// <summary>
    /// 대지 안의 공지(건축법 제58조) 항목에 **실제 적용 이격거리**를 붙인다.
    ///
    /// 조례 조문은 "…기준은 별표 3과 같다"로 끝나 그것만 인용하면 숫자가 하나도 없다.
    /// 값은 조례 별표(HWP)에 있으므로 법 위계대로 **기초 조례 → 광역 조례 → 건축법 시행령 별표 2**
    /// 순으로 내려가며 표를 읽는다(<see cref="SetbackStandardResolver"/>).
    ///
    /// 판정은 하지 않는다 — 표의 각 행에 "산업단지에 건축하는 공장은 제외한다" 같은 단서가 붙어
    /// 용도명만으로 단정할 수 없다. 해당될 수 있는 행을 원문 그대로 인용해 AI·사람이 판단하게 한다.
    /// </summary>
    private async Task EnrichSetbackAsync(ReviewRow row, ProjectInput project, CancellationToken ct)
    {
        var ordinances = new List<OrdinanceAnnex>();
        await foreach (var located in BuildingOrdinancesAsync(project, ParentArticles.Setback, ct))
        {
            var ordinance = located.Text;
            // 조례 별표는 한 HWP에 [별표 1]…[별표 N]이 모두 들어 있기도 하고 별표마다 파일이 따로이기도 하다.
            // 건축법 제58조를 받은 조문이 가리키는 별표("…기준은 별표 3과 같다")가 있으면 그것을 읽는다(3-A).
            var lines = new List<string>();
            string? source = null;
            foreach (var link in await OrdinanceAnnexLinksAsync(ordinance, "공지 기준", located.ReferencedAnnexes, ct))
            {
                var text = await _law.DownloadAnnexTextAsync(link, ct);
                if (text.Count == 0) continue;
                lines.AddRange(text);
                source ??= link;
            }
            // 별표를 못 읽었어도 조례는 목록에 남긴다 — 어느 조례를 확인해야 하는지 알려야 하기 때문이다.
            ordinances.Add(new OrdinanceAnnex(ordinance.Name, source ?? "", lines, ordinance.EffectiveDate));
        }

        var decree = await GetLawCachedAsync("건축법 시행령", LawTarget.Law, ct);
        var standard = SetbackStandardResolver.ResolveChain(ordinances, decree);
        // "제2종 근린생활시설(휴게음식점)"처럼 업종이 붙으면 표의 용도 칸과 맞지 않는다 — 호 이름으로도 찾는다.
        var useKey = System.Text.RegularExpressions.Regex.Replace(project.PrimaryUse ?? "", @"\s*\([^()]*\)\s*$", "");
        if (standard.Rules.Any(r => r.Mentions(project.PrimaryUse ?? ""))) useKey = project.PrimaryUse ?? "";
        var matched = standard.MatchedFor(useKey);
        if (matched.Count == 0)
        {
            // 조례 별표를 읽었는데 이 용도 행도 "그 밖의 건축물" 행도 없다 — 표 전체를 인용해 사람이(규칙 판정이) 볼 수 있게 한다.
            if (standard.Rules.Count > 0 && standard.Note is null && standard.SourceName.Contains("조례"))
                row.Citations.Add(new CitedArticle(standard.SourceName, "-",
                    $"[{standard.AnnexLabel}] 대지 안의 공지 기준 — 이 용도 행 없음",
                    string.Join("\n", standard.Rules.Select(r => r.CitationLine)),
                    standard.EffectiveDate));
            return;
        }

        Report($"대지 안의 공지 기준: {standard.Basis}");
        row.CriterionText = standard.CriterionText(useKey) is { } sbText ? WithoutSourceLine(sbText) : row.CriterionText;

        var body = new StringBuilder();
        foreach (var rule in matched) body.AppendLine(rule.CitationLine);
        if (matched.Any(r => r.HasProviso))
            body.AppendLine("\n※ 각 행의 괄호 안 단서(제외 규정)에 해당하는지 확인해야 합니다.");
        if (standard.Note is not null) body.AppendLine($"\n※ {standard.Note}");
        if (standard.AnnexLink.Length > 0) body.AppendLine($"\n(원문: {standard.AnnexLink})");

        row.Citations.Add(new CitedArticle(standard.SourceName, "-",
            $"[{standard.AnnexLabel}] 대지 안의 공지 기준", body.ToString().TrimEnd(), standard.EffectiveDate));
    }

    /// <summary>
    /// 고시문 첨부를 받아 **결정조서 본문**을 인용에 붙인다(한 건만).
    ///
    /// 지금까지는 링크만 걸어 사람이 파일을 따로 열어야 했다. 결정조서에는 그 구역의 용도지역·
    /// 건폐율·용적률·면적이 들어 있고 적용 우선순위가 가장 높다(원칙 6).
    ///
    /// **고시문 PDF는 스캔 이미지인 경우가 많다**(서울 고시문 실측: 74쪽에 글자 2천여 자).
    /// 그때는 값을 지어내지 않고 "본문을 읽지 못했다"고 적는다. 어느 경우든 판정은 확인필요다.
    /// </summary>
    private async Task AddNoticeTextCitationAsync(ReviewRow row, DistrictPlanRecord record, CancellationToken ct)
    {
        if (_districtPlan is null || record.NoticePdfUrl.Length == 0) return;

        var temp = Path.Combine(Path.GetTempPath(), $"lawreview_notice_{Guid.NewGuid():N}");
        try
        {
            Report($"고시문 본문 읽는 중 ({record.NoticeNo})...");
            if (!await _districtPlan.DownloadNoticePdfAsync(record, temp, ct)) return;

            var lines = NoticeTextExtractor.ExtractLines(await File.ReadAllBytesAsync(temp, ct));
            var excerpt = NoticeTextExtractor.Excerpt(lines);

            var body = excerpt.Length > 0
                ? $"{record.ZoneName} — {record.NoticeNo} 결정조서 발췌\n\n{excerpt}\n\n" +
                  $"※ 지침은 지침도(도면)와 함께 읽어야 합니다. 값은 고시문 원문으로 확인하세요.\n" +
                  $"(원문: {record.NoticePdfUrl})"
                : $"{record.NoticeNo} 고시문에서 본문 텍스트를 읽지 못했습니다" +
                  $"(스캔 이미지이거나 지원하지 않는 형식). 원문을 직접 확인하세요.\n" +
                  $"(원문: {record.NoticePdfUrl})";

            row.Citations.Add(new CitedArticle("지구단위계획 결정조서", "-", record.ZoneName, body, record.NoticeDate));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException
                                   && !ct.IsCancellationRequested)
        {
            Report($"고시문 본문 조회 실패: {record.NoticeNo} — {ex.Message}");
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { /* 임시 파일은 남아도 된다 */ }
        }
    }

    /// <summary>
    /// 조례 별표 파일 링크를 모은다.
    /// 본문 조회에 별표가 딸려오면 그것을 쓰고, **하나도 없으면**(서울특별시 건축 조례가 그렇다)
    /// 자치법규 별표 검색(ordinbyl)으로 보완한다. 검색 결과에는 다른 지자체 조례도 섞이므로
    /// 자치법규명이 일치하는 것만 고른다.
    /// </summary>
    private async Task<IReadOnlyList<string>> OrdinanceAnnexLinksAsync(
        LawText ordinance, string titleKeyword, IReadOnlyList<string> referenced, CancellationToken ct)
    {
        var key = AnnexText.Normalize(titleKeyword);
        var annexes = (ordinance.Annexes ?? Array.Empty<Annex>()).Where(a => a.Link.Length > 0).ToList();

        // 연계 조문이 가리킨 별표가 본문 목록에 있으면 그것만 받는다.
        var pointed = OrdinanceLocator.ReferencedFirst(annexes, referenced)
            .Where(a => referenced.Contains(ParkingRatioResolver.AnnexLabel(a).Replace("별표", "").Trim())).ToList();
        if (pointed.Count > 0) return pointed.Select(a => a.Link).Distinct().ToList();

        // 별표 제목이 있으면 필요한 것만 받는다. 제목이 "별표"뿐인 조례(대전)는 전부 받아야 한다
        // — 한 파일에 별표가 모두 들어 있기 때문이다.
        var titled = annexes.Where(a => AnnexText.Normalize(a.Title).Contains(key)).ToList();
        if (titled.Count > 0) return titled.Select(a => a.Link).Distinct().ToList();
        if (annexes.Count > 0) return annexes.Select(a => a.Link).Distinct().ToList();

        try
        {
            var name = ordinance.Name.Replace(" ", "");
            var hits = (await _law.SearchOrdinanceAnnexesAsync(ordinance.Name, ct))
                .Where(a => a.LawName.Replace(" ", "") == name && a.Link.Length > 0
                            && !a.Name.StartsWith("삭제")).ToList();
            var match = hits.Where(a => AnnexText.Normalize(a.Name).Contains(key)).ToList();
            return (match.Count > 0 ? match : hits).Select(a => a.Link).Distinct().ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            Report($"자치법규 별표 검색 실패: {ordinance.Name} — {ex.Message}");
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// 지구단위계획 항목의 근거를 붙인다. 출처 우선순위:
    ///   1) 사용자가 직접 등록한 결정도서 파일 — 해당 필지 문서를 직접 지정한 것이므로 가장 우선하며,
    ///      이때 포털 후보 목록은 노이즈가 되므로 조회하지 않는다.
    ///   2) 해당 지자체 포털 수집기(현재 서울) — 법정동 키워드로 후보 구역 조회.
    ///   3) 둘 다 없으면 체크리스트의 수동 확인 안내를 유지.
    /// 어느 경로든 판정은 "확인필요"를 유지한다 (도면 규제는 자동 판정 불가 — 검토 품질 원칙 5).
    /// </summary>
    private async Task EnrichDistrictPlanAsync(ReviewRow row, ProjectInput project, CancellationToken ct)
    {
        if (project.DistrictPlanFiles.Count > 0)
        {
            AddUploadedDistrictPlanCitations(row, project);
            return;     // 직접 등록이 있으면 포털 조회는 건너뛴다
        }
        if (_districtPlan is null) return;
        if (!_districtPlan.Matches(project.Province, project.City)) return;
        var keyword = DistrictPlanProviders.KeywordFromAddress(project.SiteAddress);
        if (keyword is null) return;

        try
        {
            Report($"지구단위계획 조회 중 ({_districtPlan.Name} \"{keyword}\")...");
            var records = await _districtPlan.SearchAsync(keyword, ct);
            if (records.Count == 0)
            {
                row.Reason = $"\"{keyword}\" 검색 결과 지구단위계획구역이 조회되지 않았습니다. " +
                             $"{_districtPlan.Name}에서 필지 기준으로 재확인하세요.";
                return;
            }
            foreach (var r in records.Take(5))
            {
                // 위치·구역면적은 포털마다 있을 수도 없을 수도 있다(안양 고시공고에는 없다).
                // 빈 칸을 "위치: "처럼 남기면 검토서에 빈 항목이 실린다.
                var body = $"{r.NoticeOrgan} {r.NoticeNo} ({r.NoticeDate} 고시) — {r.NoticeTitle}" +
                           (r.Location.Length > 0 ? $"\n위치: {r.Location}" : "") +
                           (r.AreaAfter is double a ? $"\n구역면적: {a:N1} ㎡" : "") +
                           (r.NoticePdfUrl.Length > 0 ? $"\n고시문 원문: {r.NoticePdfUrl}" : "") +
                           $"\n포털 열람: {r.PortalUrl}";
                row.Citations.Add(new CitedArticle("지구단위계획", "-", r.ZoneName, body, ""));
            }
            row.Reason = $"\"{keyword}\" 기준 후보 구역 {records.Count}건 조회. 해당 필지의 구역 포함 여부와 " +
                         "지침(도면 포함)은 결정도서 원문으로 직접 확인하세요. 지침도 규제는 자동 판정 대상이 아닙니다.";

            // 가장 최근 고시 한 건은 본문까지 읽어 결정조서를 인용한다 — 적용 우선순위가
            // 지구단위계획 > 조례 > 시행령(원칙 6)이라 검토에서 가장 먼저 봐야 할 값이다.
            await AddNoticeTextCitationAsync(row, records[0], ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException)
        {
            Report($"지구단위계획 조회 실패: {ex.Message}");
            row.Reason = $"지구단위계획 포털 조회에 실패했습니다 ({ex.Message}). 포털에서 직접 확인하세요: " +
                         SeoulUrbanPortalClient.PortalPageUrl;
        }
    }

    /// <summary>
    /// 사용자가 직접 등록한 결정도서를 검토서 근거로 인용한다.
    /// 파일 내용(특히 지침도)은 자동 해석하지 않으므로 출처·경로만 명시하고 판정은 확인필요를 유지한다.
    /// </summary>
    internal static void AddUploadedDistrictPlanCitations(ReviewRow row, ProjectInput project)
    {
        var missing = new List<string>();
        foreach (var f in project.DistrictPlanFiles)
        {
            var exists = f.FilePath.Length > 0 && File.Exists(f.FilePath);
            if (!exists) missing.Add(f.DisplayName);

            var lines = new List<string>();
            if (f.NoticeNo is { Length: > 0 } no)
                lines.Add(no + (f.NoticeDate is { Length: > 0 } d ? $" ({d} 고시)" : ""));
            else if (f.NoticeDate is { Length: > 0 } d2)
                lines.Add($"{d2} 고시");
            lines.Add($"등록 파일: {(f.FilePath.Length > 0 ? f.FilePath : "(경로 없음)")}");
            if (!exists) lines.Add("⚠ 파일을 찾을 수 없습니다. 경로를 확인하세요.");
            lines.Add("지침 내용(도면 포함)은 등록된 원본 문서에서 직접 확인해야 합니다.");

            row.Citations.Add(new CitedArticle(
                "지구단위계획 (직접 등록)", "-", f.DisplayName,
                string.Join("\n", lines), f.NoticeDate ?? ""));
        }

        row.Reason = $"사용자가 등록한 지구단위계획 결정도서 {project.DistrictPlanFiles.Count}건을 근거로 합니다" +
                     (missing.Count > 0 ? $" (파일 확인 필요: {string.Join(", ", missing)})" : "") +
                     ". 지침도 규제는 자동 판정 대상이 아니므로 원본 문서로 직접 확인하세요.";
    }

    /// <summary>
    /// 검색 결과에서 원하는 법령을 고른다. **이름이 맞는 것만 고른다 — "첫 결과"로 넘어가지 않는다.**
    ///
    /// 2026-11-22: 예전에는 일치하는 이름이 없으면 첫 검색 결과를 썼다. 법령 이름이 바뀌면(신에너지 및 재생에너지 …
    /// → 재생에너지 … 촉진법, 2026-09-18) 다른 법령을 인용할 수 있는 구조라 없앴다. 법령은 법령ID로 조회하므로
    /// 이름이 바뀌어도 따라간다(<see cref="LawBasis.LawId"/>).
    ///
    /// 조례만은 실제 이름이 지자체마다 다르다(예: "서울특별시 주차장 설치 및 관리 조례"). 그래서 조례는
    /// **같은 지자체(첫 낱말)로 시작하고, 나머지 낱말을 모두 포함하는 "…조례"** 중 가장 짧은 이름을 고른다.
    /// 다른 지자체 조례나 "…기본조례"처럼 낱말이 붙은 다른 조례는 고르지 않는다(대전광역시 건축 조례 ≠ 건축기본조례).
    /// </summary>
    public static LawSummary? PickBestMatch(IReadOnlyList<LawSummary> hits, string lawName)
    {
        var key = NormalizeLawName(lawName);
        var exact = hits.FirstOrDefault(h => h.Name == lawName)
                    ?? hits.FirstOrDefault(h => NormalizeLawName(h.Name) == key);
        if (exact is not null || !lawName.EndsWith("조례", StringComparison.Ordinal)) return exact;

        var words = lawName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) return null;
        var authority = words[0];
        var keywords = words.Skip(1).Where(w => w != "조례").ToArray();
        return hits
            .Where(h => h.Name.StartsWith(authority + " ", StringComparison.Ordinal) && h.Name.EndsWith(" 조례", StringComparison.Ordinal))
            .Where(h => h.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
                         .Count(w => keywords.Contains(w)) == keywords.Length)   // 낱말 단위로 — "건축기본조례"는 "건축"이 아니다
            .OrderBy(h => h.Name.Length)
            .FirstOrDefault();
    }

    /// <summary>공백을 지우고 가운뎃점 변형(ㆍ·・•)을 하나로 맞춘다. 법제처 표기는 "ㆍ"(U+318D)다.</summary>
    internal static string NormalizeLawName(string name) =>
        name.Replace(" ", "").Replace('·', 'ㆍ').Replace('・', 'ㆍ').Replace('•', 'ㆍ');

    private void Report(string msg) => _progress?.Report(msg);
}

/// <summary>검토 전체 결과. 검토서 생성의 입력이 된다.</summary>
public sealed class ReviewResult
{
    public required ProjectInput Project { get; init; }
    public DesignOverview Overview { get; set; } = new();
    public List<ReviewRow> Rows { get; } = new();
    /// <summary>검토에 사용된 법령과 시행일자 — "검토법규" 목록이 된다.</summary>
    public Dictionary<string, string> ReviewedLaws { get; } = new();
}

/// <summary>
/// 여러 검토가 함께 쓰는 법령 본문·조례 위치 보관소. 동시에 여러 요청이 써도 되게 ConcurrentDictionary.
/// 만든 지 <see cref="MaxAge"/>가 지나면 쓰는 쪽이 새로 만든다(법령은 바뀐다 — 오래 들고 있지 않는다).
/// </summary>
public sealed class ReviewCache
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);
    public DateTime CreatedUtc { get; } = DateTime.UtcNow;
    public bool Expired => DateTime.UtcNow - CreatedUtc > MaxAge;
    public System.Collections.Concurrent.ConcurrentDictionary<string, LawText?> Laws { get; } = new();
    public System.Collections.Concurrent.ConcurrentDictionary<string, LocatedOrdinance?> Located { get; } = new();
}

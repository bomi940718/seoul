using LawReview.Core.Ai;
using LawReview.Core.LawApi;
using LawReview.Core.Models;
using LawReview.Core.Report;
using LawReview.Core.Review;
using Microsoft.Extensions.Hosting;

// 개발·검증용 콘솔 러너 — 둔곡 프로젝트(실무 검토서의 검증 기준)로 전체 파이프라인을 실행한다.
//   사용법: dotnet run --project src/LawReview.Cli -- <OC키> [출력.docx]
//   Claude 키(환경변수 ANTHROPIC_API_KEY)가 없으면 AI 판정은 "확인필요"로 두고 조문 인용만 검증한다.

// --web [포트]: 화면(HTML)을 로컬 호스트로 띄운다. WebView2 없이 브라우저로 화면을 확인할 때 쓴다.
//   dotnet run --project src/LawReview.Cli -- --web 5099   → http://127.0.0.1:5099
//   화면 파일은 저장소의 wwwroot에서 직접 읽는다 — 고치고 새로고침하면 바로 보인다(빌드 불필요).
//   --public을 붙이면 공개 모드(건축주·중개사 입구만, 건축사 화면·설정·키 API 없음)로 띄운다.
if (args.Length >= 1 && args[0] == "--web")
{
    var webPort = args.Length >= 2 && int.TryParse(args[1], out var p) ? p : 5099;
    var publicMode = args.Contains("--public");
    var wwwroot = FindRepoDir(Path.Combine("src", "LawReview.Web", "wwwroot"));
    var (webApp, webUrl) = await LawReview.Web.WebHostRunner.StartAsync(fixedPort: webPort, wwwrootPath: wwwroot,
        publicMode: publicMode);
    Console.WriteLine($"화면 호스트 실행 중{(publicMode ? " (공개 모드)" : "")}: {webUrl}   (Ctrl+C로 종료)");
    Console.WriteLine(wwwroot is null
        ? "화면 파일: 어셈블리 내장본 (저장소 wwwroot를 못 찾음 — 고쳐도 다시 빌드해야 반영됨)"
        : $"화면 파일: {wwwroot}");
    await webApp.WaitForShutdownAsync();
    return 0;
}

// --check-criteria <OC키>: 체크리스트의 기준 문구가 지금 법제처 원문에서 찾아지는지 점검한다(검토·AI 없이).
//   법이 바뀌어 문구가 사라졌거나 숫자가 달라졌는지 본다. 못 찾은 항목이 있으면 종료 코드 2.
if (args.Length >= 2 && args[0] == "--check-criteria")
{
    using var ccHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    var ccEngine = new ReviewEngine(new MolegClient(ccHttp, args[1]), new OfflineJudgmentProvider(),
        new Progress<string>(m => { if (m.Contains("이름") || m.Contains("실패")) Console.WriteLine($"  [알림] {m}"); }));
    var ccList = ChecklistLoader.Load(FindRepoDir(Path.Combine("src", "LawReview.Core", "checklists"))! + "/standard.json");
    var ccResults = await ccEngine.CheckCriteriaAsync(ccList, new ProjectInput { City = "서울특별시", Province = "서울특별시" });
    var bad = 0;
    foreach (var (item, criterion, problem, v) in ccResults)
    {
        Console.WriteLine($"■ {item.Title} ({item.Id})");
        if (criterion is not null) foreach (var line in criterion.Split('\n')) Console.WriteLine($"    {line}");
        var nums = string.Join(", ", new[] { v.MinArea is double a ? $"면적 {a:0.##}{(v.AreaExclusive ? " 초과" : "")}" : null,
            v.MinFloors is double f ? $"층수 {f:0}" : null,
            v.MinHeight is double h ? $"높이 {h:0.##}{(v.HeightExclusive ? " 초과" : " 이상")}" : null }.Where(s => s is not null));
        if (nums.Length > 0) Console.WriteLine($"    → 읽은 기준값: {nums}");
        if (problem is not null) { bad++; Console.WriteLine($"    ✗ {problem}"); }
    }
    // 주차 비율의 법령 부분(시행령·시행규칙 문구)도 함께 점검한다 — 조례 부분은 지자체마다 달라 --check-parking으로 본다.
    var pr = await ParkingRatioResolver.ResolveAsync(new MolegClient(ccHttp, args[1]), "", "");
    var statute = new (string What, bool Ok)[]
    {
        ("장애인전용 범위·대상 규모 (주차장법 시행령 별표 1 비고)", pr.Disabled.FloorRatio is not null && pr.Disabled.MinTotal is not null),
        ("장애인전용 끝수 (편의증진법 시행령 별표 2)", pr.Disabled.Rounding == "ceil"),
        ("확장형 대상 규모 (주차장법 시행규칙 제11조)", pr.Expanded.MinTotal is not null),
        ("확장형 비율 (주차장법 시행규칙 제6조)", pr.Expanded.Ratio is not null),
        ("친환경 대상 규모·용도 (환경친화적자동차법 시행령 제18조의5)", pr.Eco.MinTotal is not null && pr.Eco.TargetUses.Count > 0),
        ("친환경 비율 하한·기축시설·끝수 (같은 시행령 제18조의6)", pr.Eco.FloorRatio is not null && pr.Eco.ExistingFloorRatio is not null
                                                           && pr.Eco.ExistingCutoff is not null && pr.Eco.Rounding == "round"),
    };
    Console.WriteLine("\n■ 주차 비율 — 법령 문구");
    foreach (var (what, ok) in statute) Console.WriteLine($"    {(ok ? "✓" : "✗")} {what}");
    bad += statute.Count(s => !s.Ok);
    Console.WriteLine(bad == 0 ? $"\n모든 항목({ccResults.Count}개)과 주차 비율 법령 문구를 현행 원문에서 찾았습니다." : $"\n못 찾은 항목 {bad}개.");
    return bad == 0 ? 0 : 2;
}

// --checklist-audit <이전 standard.json> <출력.md>: 이전 체크리스트와 지금 체크리스트를 항목별로 나란히 적은 점검표를 만든다.
if (args.Length >= 3 && args[0] == "--checklist-audit")
{
    var current = FindRepoDir(Path.Combine("src", "LawReview.Core", "checklists"))! + "/standard.json";
    File.WriteAllText(args[2], ChecklistAudit.Build(File.ReadAllText(args[1]), File.ReadAllText(current), args[1]),
        new System.Text.UTF8Encoding(false));
    Console.WriteLine($"점검표 저장: {args[2]}");
    return 0;
}

// --annex-table <파일> <용도>: 별표 원문(텍스트 파일)의 상자 표에서 용도 행을 칸별로 풀어 쓴 결과를 보여 준다(점검용).
// --sewage-rows <파일>: 오수발생량 고시 별표를 읽은 결과(용도 묶음·값)를 찍는다(점검용).
if (args.Length >= 2 && args[0] == "--sewage-rows")
{
    var sw = SewageRules.Parse(File.ReadAllText(args[1]));
    foreach (var r in sw?.Rows ?? Array.Empty<SewageRow>())
        Console.WriteLine($"[{r.No}] {r.Group} :: {r.Names} => " + string.Join(" / ", r.Values.Select(v => $"{v.Rate} (BOD {v.Bod}) {v.Note} | {v.Persons} [{v.PerSqm}, {v.PersonCoef}]")));
    return 0;
}

// --annex-rows <파일>: 별표 상자 표를 칸으로 나눈 결과(머리글·행)를 찍는다(점검용).
if (args.Length >= 2 && args[0] == "--annex-rows")
{
    foreach (var t in AnnexTable.Parse(File.ReadAllText(args[1])))
    {
        Console.WriteLine($"## 표 [{t.Caption}] 머리글: {string.Join(" | ", t.Headers)}");
        foreach (var r in t.Rows) Console.WriteLine("  " + string.Join(" | ", r.Select(c => c.Replace("\n", " "))));
    }
    return 0;
}

if (args.Length >= 3 && args[0] == "--annex-table")
{
    Console.WriteLine(AnnexText.ExcerptForUse(File.ReadAllText(args[1]), args[2]));
    return 0;
}

// --hwp-text <파일.hwp> <출력.txt>: HWP 5.0 문서의 글자를 줄 단위로 뽑는다(레퍼런스 서식 대조용).
if (args.Length >= 3 && args[0] == "--hwp-text")
{
    File.WriteAllLines(args[2], HwpTextExtractor.ExtractLines(File.ReadAllBytes(args[1])), new System.Text.UTF8Encoding(false));
    Console.WriteLine($"저장: {args[2]}");
    return 0;
}

// --dump-parking-ordinance <OC키> <지자체> <낱말>: 주차장 조례 본문·별표(HWP)에서 낱말이 든 곳을 보여 준다(점검용).
if (args.Length >= 4 && args[0] == "--dump-parking-ordinance")
{
    using var dHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
    var o = await ParkingRatioResolver.FindParkingOrdinanceAsync(new MolegClient(dHttp, args[1]), args[2]);
    if (o is null) { Console.WriteLine("조례를 찾지 못했습니다."); return 2; }
    Console.WriteLine($"## {o.Name} — 조문 {o.Text?.Articles.Count ?? 0}개, 별표 줄 {o.AnnexLines.Count}개");
    foreach (var an in o.Text?.Annexes ?? Array.Empty<Annex>())
    {
        var head = "";
        try
        {
            using var dreq = new HttpRequestMessage(HttpMethod.Get, an.Link); dreq.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)"); var bytes = await (await dHttp.SendAsync(dreq)).Content.ReadAsByteArrayAsync();
            head = $"{bytes.Length}B, 앞 8바이트 {Convert.ToHexString(bytes.AsSpan(0, Math.Min(8, bytes.Length)))}, HWP={LawReview.Core.LawApi.HwpTextExtractor.LooksLikeHwp(bytes)}";
        }
        catch (Exception ex) { head = $"받기 실패: {ex.Message}"; }
        Console.WriteLine($"  별표 {an.Number} [{an.Kind}] {an.Title} | {an.Link} | {head}");
    }
    foreach (var a in o.Text?.Articles ?? Array.Empty<Article>())
        if ($"{a.Title}{a.Body}".Contains(args[3])) Console.WriteLine($"[제{a.Number}조 {a.Title}] {a.Body}\n");
    for (var i = 0; i < o.AnnexLines.Count; i++)
        if (o.AnnexLines[i].Contains(args[3]))
            Console.WriteLine($"[별표 {i}] " + string.Join(" ⏎ ", o.AnnexLines.Skip(Math.Max(0, i - 2)).Take(6)));
    return 0;
}

// --check-parking <OC키> [광역 기초]: 주차 비율(장애인전용·확장형·친환경)을 지자체별로 현행 원문에서 읽어 보여 준다.
//   지자체를 안 주면 대전광역시 유성구 · 서울특별시 마포구 · 경기도 수원시를 본다.
if (args.Length >= 2 && args[0] == "--check-parking")
{
    using var cpHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
    var cpMoleg = new MolegClient(cpHttp, args[1]);
    var places = args.Length >= 4 ? new[] { (args[2], args[3]) }
        : new[] { ("대전광역시", "유성구"), ("서울특별시", "마포구"), ("경기도", "수원시") };
    foreach (var (prov, city) in places)
    {
        Console.WriteLine($"\n══ {prov} {city} ══");
        var r = await ParkingRatioResolver.ResolveAsync(cpMoleg, prov, city);
        foreach (var (label, x) in new (string, ParkingRatio)[] { ("장애인전용", r.Disabled), ("확장형", r.Expanded), ("친환경", r.Eco) })
        {
            Console.WriteLine($"■ {label}: 비율 {Pct(x.Ratio)} (법령 하한 {Pct(x.FloorRatio)}) · 대상 {x.MinTotal?.ToString() ?? "?"} 이상 · 끝수 {(x.Rounding.Length > 0 ? x.Rounding : "?")}");
            if (x is EcoParkingRatio e)
                Console.WriteLine($"    기축시설({e.ExistingCutoff ?? "?"} 전 허가): {Pct(e.ExistingRatio)} (하한 {Pct(e.ExistingFloorRatio)}) · 대상 용도 {e.TargetUses.Count}개 ({e.TargetBasis}): {string.Join(", ", e.TargetUses)}");
            foreach (var line in x.Basis.Split('\n')) Console.WriteLine($"    근거: {line}");
            foreach (var line in x.Excerpt.Split('\n')) Console.WriteLine($"    원문: {line}");
            if (x.Note is not null) Console.WriteLine($"    ※ {x.Note}");
        }
        Console.WriteLine($"  읽은 법령: {string.Join(", ", r.ReadLaws.Select(l => $"{l.Name}({l.EffectiveDate})"))}");
    }
    return 0;

    static string Pct(double? v) => v is double d ? $"{d * 100:0.##}%" : "?";
}

// --check-locator <OC키> <출력.html> [광역 기초 ...]: 조례 위치 찾기 점검표(3-A) — 지자체마다 항목별로
//   예전 방식(조례 이름 짐작 + 조문 제목)과 새 방식(법제처 연계: 모법 조문 → 조례 조문)의 결과를 나란히 적는다.
//   지자체를 안 주면 특별·광역시 8곳 + 도의 시 12곳 + 군 5곳을 본다.
if (args.Length >= 3 && args[0] == "--check-locator")
{
    using var clHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
    var clMoleg = new MolegClient(clHttp, args[1]);
    var clPlaces = args.Length >= 5
        ? args.Skip(3).Chunk(2).Where(c => c.Length == 2).Select(c => (c[0], c[1])).ToArray()
        : new[]
        {
            ("서울특별시", "마포구"), ("부산광역시", "해운대구"), ("대구광역시", "수성구"), ("인천광역시", "연수구"),
            ("광주광역시", "북구"), ("대전광역시", "유성구"), ("울산광역시", "남구"), ("세종특별자치시", "세종특별자치시"),
            ("경기도", "수원시"), ("경기도", "성남시 분당구"), ("경기도", "안양시"), ("경기도", "화성시"),
            ("강원특별자치도", "속초시"), ("충청북도", "청주시"), ("충청남도", "천안시"), ("전북특별자치도", "전주시"),
            ("전라남도", "순천시"), ("경상북도", "포항시"), ("경상남도", "창원시"), ("제주특별자치도", "제주시"),
            ("경기도", "가평군"), ("경기도", "양평군"), ("충청북도", "음성군"), ("강원특별자치도", "홍천군"), ("경상남도", "함양군"),
        };
    var clRows = new List<OrdinanceLocatorAudit.Row>();
    var clWatch = System.Diagnostics.Stopwatch.StartNew();
    foreach (var (prov, city) in clPlaces)
    {
        var row = await OrdinanceLocatorAudit.RunAsync(clMoleg, prov, city);
        clRows.Add(row);
        Console.WriteLine($"{row.Place} ({row.Authority}) {clWatch.Elapsed.TotalSeconds:0}초: " +
                          string.Join(" ", OrdinanceLocatorAudit.Items.Select(i => $"{i}{row.Cells[i].Mark}")));
    }
    File.WriteAllText(args[2], OrdinanceLocatorAudit.ToHtml(clRows, DateTime.Now), new System.Text.UTF8Encoding(false));
    Console.WriteLine($"점검표 저장: {args[2]}");
    return 0;
}

// --uses <OC키> [업종 면적 ...]: 건축법 시행령 [별표 1] 용도 목록(현행 원문)을 읽어 보여 주고, 업종·면적을 주면 분류한다(3-B 점검용).
//   예) --uses OC 휴게음식점 350 사무소 100 학원 600
if (args.Length >= 2 && args[0] == "--uses")
{
    using var uHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
    var decree = await new MolegClient(uHttp, args[1]).GetLawTextByIdAsync(UseCatalog.DecreeId);
    var catalog = UseCatalog.FromDecree(decree);
    if (catalog is null) { Console.WriteLine("별표 1 본문을 받지 못했습니다."); return 2; }
    Console.WriteLine($"{catalog.Source} (시행 {catalog.EffectiveDate}) — 호 {catalog.Classes.Count}개, 목 {catalog.Items.Count()}개, 모두 합산: {string.Join(",", catalog.AlwaysSummed)}");
    if (args.Length == 2)
        foreach (var c in catalog.Classes)
        {
            Console.WriteLine($"■ 제{c.No}호 {c.Name}");
            foreach (var i in c.Items)
                Console.WriteLine($"   {(i.Mark.Length > 0 ? i.Mark : "-")}. {(i.Text.Length > 70 ? i.Text[..70] + "…" : i.Text)}" +
                                  (i.Limit is { } l ? $"  ⟨{l.Value:#,##0}㎡ {l.Relation}{(l.AppliesTo is null ? "" : $" · {l.AppliesTo}에만")}{(l.MoreConditions ? " · 다른 요건" : "")}⟩" : ""));
        }
    for (var ui = 2; ui + 1 < args.Length; ui += 2)
    {
        var d = catalog.Resolve(args[ui], double.TryParse(args[ui + 1], out var ua) ? ua : null);
        Console.WriteLine($"\n▶ {args[ui]} {args[ui + 1]}㎡ → [{d.Status}] {d.Result?.Label ?? "-"}\n   {d.Message}");
        foreach (var n in d.Notes) Console.WriteLine($"   ※ {n}");
        foreach (var c in d.Candidates) Console.WriteLine($"   · 후보 {c.Label}: {(c.Text.Length > 60 ? c.Text[..60] + "…" : c.Text)}");
    }
    return 0;
}

// --dump-annex <OC키> <법령ID:조문> <지자체> <낱말>: 연계로 찾은 조례의 별표 파일을 모두 받아 낱말이 든 줄과 별표 머리글을 보여 준다(점검용).
if (args.Length >= 5 && args[0] == "--dump-annex")
{
    using var daHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
    var daMoleg = new MolegClient(daHttp, args[1]);
    var daParent = ParentArticles.Parse(args[2]);
    var daFound = daParent is null ? null : (await new OrdinanceLocator(daMoleg).LocateAsync(daParent, args[3])).FirstOrDefault();
    if (daFound is null) { Console.WriteLine("조례를 찾지 못했습니다."); return 2; }
    Console.WriteLine($"## {daFound.Text.Name}");
    foreach (var an in daFound.Text.Annexes ?? Array.Empty<Annex>())
    {
        var lines = an.Content.Length > 0 ? an.Content.Split('\n') : (await daMoleg.DownloadAnnexTextAsync(an.Link)).ToArray();
        Console.WriteLine($"\n[{an.Number}] {an.Title} — {lines.Length}줄");
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].Contains("별표") && lines[i].Length < 60 || lines[i].Replace(" ", "").Contains(args[4].Replace(" ", "")))
                Console.WriteLine($"  {i,5}: {lines[i]}");
    }
    return 0;
}

// --dump-article <OC키> <법령ID> <조문…>: 현행 법령(eflaw)의 조문 원문을 그대로 찍는다(점검용). 조문 자리에 "별표N"을 주면 별표 내용.
//   예) --dump-article OC 002118 34 35 46 별표2
if (args.Length >= 4 && args[0] == "--dump-article")
{
    using var dArtHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
    var dArtLaw = await new MolegClient(dArtHttp, args[1]).GetLawTextByIdAsync(args[2]);
    Console.WriteLine($"## {dArtLaw.Name} (시행 {dArtLaw.EffectiveDate})");
    foreach (var no in args.Skip(3))
    {
        if (no.StartsWith("별표"))
        {
            var an = (dArtLaw.Annexes ?? Array.Empty<Annex>()).FirstOrDefault(a => a.Number == no[2..]);
            Console.WriteLine($"\n### [별표 {no[2..]}] {an?.Title}\n{an?.Content ?? "(없음)"}");
            continue;
        }
        var art = dArtLaw.FindArticle(no);
        Console.WriteLine(art is null ? $"\n### 제{no}조 (없음)" : $"\n### 제{art.Number}조({art.Title})\n{art.Body}");
    }
    return 0;
}

// --dump-law-name <OC키> <법령 이름> <조문…>: 이름으로 찾은 법령(이름이 같은 것)의 조문 원문과 법령ID를 찍는다(점검용).
if (args.Length >= 4 && args[0] == "--dump-law-name")
{
    using var lnHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
    var lnMoleg = new MolegClient(lnHttp, args[1]);
    var lnHits = await lnMoleg.SearchAsync(args[2]);
    var lnHit = lnHits.FirstOrDefault(h => h.Name.Replace(" ", "") == args[2].Replace(" ", "")) ?? lnHits.FirstOrDefault();
    if (lnHit is null) { Console.WriteLine("못 찾음"); return 2; }
    var lnText = await lnMoleg.GetLawTextAsync(lnHit.SerialNo);
    Console.WriteLine($"## {lnText.Name} (시행 {lnText.EffectiveDate}) 일련번호 {lnHit.SerialNo}");
    foreach (var no in args.Skip(3))
    {
        if (no.StartsWith("별표"))
        {
            var an = (lnText.Annexes ?? Array.Empty<Annex>()).FirstOrDefault(a => a.Number == no[2..]);
            Console.WriteLine($"\n### [별표 {no[2..]}] {an?.Title}\n{an?.Content ?? "(없음)"}");
            continue;
        }
        var art = lnText.FindArticle(no);
        Console.WriteLine(art is null ? $"\n### 제{no}조 (없음)" : $"\n### 제{art.Number}조({art.Title})\n{art.Body}");
    }
    return 0;
}

// --site-zones <OC키> <지역·지구…>: 「해당 지번 관련 주요 법규」의 다른 법령 지역·지구 행만 만든다(AI 없이, 점검용 — 5-B).
//   예) --site-zones OC 대공방어협조구역 과밀억제권역 가축사육제한구역 지구단위계획구역
if (args.Length >= 3 && args[0] == "--site-zones")
{
    using var szHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
    var szEngine = new ReviewEngine(new MolegClient(szHttp, args[1]), new OfflineJudgmentProvider()) { WithInterpretations = false };
    var szItem = new ChecklistItem { Id = "site-check", Title = "(점검)", Section = "해당 지번 관련 주요 법규", Judgment = JudgmentType.Manual };
    var szResult = await szEngine.RunAsync(new ProjectInput { UseZones = args.Skip(2).ToList() }, new List<ChecklistItem> { szItem });
    foreach (var r in szResult.Rows.Where(r => r.Item.Id != "site-check"))
    {
        Console.WriteLine($"\n## {r.Item.Title} — {r.Applicability}\n{r.Reason}");
        foreach (var c in r.Citations)
            Console.WriteLine($"  [{c.LawName} 제{c.ArticleNo}조 {c.Title}] {(c.Body.Length > 160 ? c.Body[..160].Replace("\n", " ") + " …" : c.Body.Replace("\n", " "))}");
    }
    return 0;
}

// --dump-admrul <OC키> <행정규칙 이름>: 행정규칙(고시·훈령) 검색 결과와 첫 결과의 본문·별표 목록을 찍는다(점검용).
if (args.Length >= 3 && args[0] == "--dump-admrul")
{
    using var arHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
    var arMoleg = new MolegClient(arHttp, args[1]);
    var hits = await arMoleg.SearchAsync(args[2], LawTarget.AdminRule);
    foreach (var h in hits.Take(10)) Console.WriteLine($"- {h.Name} | {h.SerialNo} | {h.Department}");
    if (hits.Count == 0) return 2;
    var arText = await arMoleg.GetLawTextAsync(hits[0].SerialNo, LawTarget.AdminRule);
    Console.WriteLine($"\n## {arText.Name} (시행 {arText.EffectiveDate})");
    foreach (var a in arText.Articles) Console.WriteLine($"\n### 제{a.Number}조({a.Title})\n{a.Body}");
    foreach (var an in arText.Annexes ?? Array.Empty<Annex>())
        Console.WriteLine($"\n### [별표 {an.Number}] {an.Title} — 글자 {an.Content.Length} · {an.Link}\n{an.Content}");
    return 0;
}

// --sewer-charge <OC키> <시도> <시군구>: 하수도 원인자부담금 기준(하수도법 제61조를 받은 조례)을 찾아 읽은 값을 찍는다(점검용).
//   예) --sewer-charge OC 서울특별시 마포구
if (args.Length >= 4 && args[0] == "--sewer-charge")
{
    using var scHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
    var sc = await SewerCharge.FindAsync(new OrdinanceLocator(new MolegClient(scHttp, args[1])), args[2], args[3]);
    Console.WriteLine(sc is null ? "조례를 찾지 못함"
        : $"{sc.Where} · 기준 {sc.Threshold?.ToString() ?? "(못 읽음)"}㎥/일 · 전체 부과 {sc.Whole} · 단가 {sc.UnitPrice?.ToString("#,0") ?? "공고"}\n「{sc.Quote}」");
    return 0;
}

// --dump-linked <OC키> <법령ID:조문> <지자체> [글자수]: 모법 조문을 받은 그 지자체 조례 조문(법제처 연계)의 본문을 보여 준다(점검용).
//   예) --dump-linked OC 009419:84 울산광역시
if (args.Length >= 4 && args[0] == "--dump-linked")
{
    using var dlHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
    var dlParent = ParentArticles.Parse(args[2]);
    if (dlParent is null) { Console.WriteLine("모법 조문은 \"법령ID:조문\" 형식입니다 (예: 009419:84)."); return 2; }
    var dlMax = args.Length >= 5 && int.TryParse(args[4], out var mx) ? mx : 1500;
    var dlFound = await new OrdinanceLocator(new MolegClient(dlHttp, args[1])).LocateAsync(dlParent, args[3]);
    if (dlFound.Count == 0) Console.WriteLine("연계된 조례가 없습니다.");
    foreach (var o in dlFound)
    {
        Console.WriteLine($"## {o.Trail}\n   별표 {o.Text.Annexes?.Count ?? 0}개: {string.Join(" / ", (o.Text.Annexes ?? Array.Empty<Annex>()).Select(x => $"{x.Number} {x.Title}"))}");
        foreach (var a in o.Linked)
            Console.WriteLine($"\n[제{a.Number}조 {a.Title}]\n{(a.Body.Length > dlMax ? a.Body[..dlMax] + " …" : a.Body)}");
        // 연계 조문이 가리키는 별표도 받아 앞부분을 보여 준다("…별표 24에 따른다").
        foreach (var annex in OrdinanceLocator.ReferencedFirst(o.Text.Annexes ?? Array.Empty<Annex>(), o.ReferencedAnnexes)
                     .Where(x => o.ReferencedAnnexes.Contains(ParkingRatioResolver.AnnexLabel(x).Replace("별표", "").Trim())))
        {
            var lines = annex.Content.Length > 0 ? annex.Content.Split('\n')
                : (await new MolegClient(dlHttp, args[1]).DownloadAnnexTextAsync(annex.Link)).ToArray();
            Console.WriteLine($"\n[{ParkingRatioResolver.AnnexLabel(annex)}] {annex.Title} — {lines.Length}줄");
            foreach (var line in lines.Take(dlMax / 20)) Console.WriteLine($"  {line}");
        }
    }
    return 0;
}

// --districtplan <키워드>: 서울도시공간포털 지구단위계획 실조회만 단독 실행 (OC 키 불필요)
if (args.Length >= 2 && args[0] == "--districtplan")
{
    using var dpHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    var seoul = new LawReview.Core.Municipal.SeoulUrbanPortalClient(dpHttp);
    var found = await seoul.SearchAsync(args[1]);
    Console.WriteLine($"\"{args[1]}\" 검색 결과 {found.Count}건:");
    foreach (var r in found)
    {
        Console.WriteLine($"  · {r.ZoneName}");
        Console.WriteLine($"    {r.Location} | {r.NoticeOrgan} {r.NoticeNo} ({r.NoticeDate})" +
                          (r.AreaAfter is double a ? $" | 구역면적 {a:N1}㎡" : ""));
        if (r.NoticePdfUrl.Length > 0) Console.WriteLine($"    고시문: {r.NoticePdfUrl}");
    }
    if (args.Length >= 3 && found.Count > 0)
    {
        var ok = await seoul.DownloadNoticePdfAsync(found[0], args[2]);
        Console.WriteLine(ok
            ? $"고시문 PDF 저장: {args[2]} ({new FileInfo(args[2]).Length:N0} bytes)"
            : "고시문 PDF 다운로드 실패.");
    }
    return 0;
}

// --landuse <지번주소>: VWorld 토지이음 색인 단독 실행 (환경변수 VWORLD_KEY, VWORLD_DOMAIN)
if (args.Length >= 2 && args[0] == "--landuse")
{
    var vwKey = Environment.GetEnvironmentVariable("VWORLD_KEY") ?? "";
    if (vwKey.Length == 0) { Console.Error.WriteLine("환경변수 VWORLD_KEY가 필요합니다."); return 1; }
    using var vwHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    var vworld = new LawReview.Core.LandUse.VworldClient(vwHttp, vwKey,
        Environment.GetEnvironmentVariable("VWORLD_DOMAIN") ?? "http://localhost");
    var index = await vworld.GetLandUseIndexAsync(args[1]);
    if (index is null) { Console.WriteLine("PNU를 찾지 못했습니다 — 지번 주소인지 확인하세요."); return 2; }
    Console.WriteLine($"주소:     {index.RefinedAddress}");
    Console.WriteLine($"PNU:      {index.Pnu}");
    Console.WriteLine($"지자체:   {index.Province} / {index.City}");
    Console.WriteLine(index.Area is double a
        ? $"대지면적: {a:N2} ㎡ ({index.Category})"
        : "대지면적: (조회 실패 — 직접 입력 필요)");
    Console.WriteLine($"용도지역·지구 ({index.Zones.Count}):");
    foreach (var z in index.Zones) Console.WriteLine($"  - {z}");
    return 0;
}

var oc = args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("LAWREVIEW_OC");
if (string.IsNullOrWhiteSpace(oc))
{
    Console.Error.WriteLine("법제처 OC 키가 필요합니다: dotnet run --project src/LawReview.Cli -- <OC키> [출력.docx]");
    return 1;
}
// 모르는 명령(--로 시작)을 OC 키로 받아 검토를 돌리면 둘째 인수 자리의 파일을 검토서로 덮어쓴다
// (11-23 레퍼런스 HWP를 덮어쓴 사고). 명령 이름이 틀렸거나, 출력이 .docx가 아니거나, 이미 있는 다른 파일이면 멈춘다.
if (oc.StartsWith("--"))
{
    Console.Error.WriteLine($"모르는 명령입니다: {oc} (이 실행 파일에 없는 명령이면 다시 빌드하세요)");
    return 1;
}
var outPath = args.Length > 1 ? args[1] : Path.Combine(Environment.CurrentDirectory, "검토서_둔곡_검증.docx");
if (!outPath.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine($"출력 파일은 .docx여야 합니다: {outPath}");
    return 1;
}

var project = new ProjectInput
{
    ProjectName = "세이퍼존 둔곡 공장",
    Client = "(주)세이퍼존",
    SiteAddress = "대전광역시 유성구 둔곡동 407-5",
    Province = "대전광역시",
    City = "유성구",
    UseZones = { "도시지역", "일반공업지역", "지구단위계획구역(국제과학비즈니스벨트 거점지구)" },
    PrimaryUse = "공장",
    SiteArea = 6030.10,
    PlannedBuildingArea = 1453.22,
    PlannedFloorsAbove = 2,
    Buildings =
    {
        new BuildingArea
        {
            Name = "A(공장동)",
            Floors =
            {
                new FloorArea { FloorLabel = "PIT", Use = "공장", CommonArea = 110.06, ExcludeFromGrossArea = true },
                new FloorArea { FloorLabel = "1층", Use = "공장", ExclusiveArea = 926.81, CommonArea = 241.07 },
                new FloorArea { FloorLabel = "2층", Use = "공장", ExclusiveArea = 1110.72, CommonArea = 187.03 },
            },
        },
        new BuildingArea
        {
            Name = "B(경비동)",
            Floors = { new FloorArea { FloorLabel = "1층", Use = "경비실", ExclusiveArea = 18.80 } },
        },
    },
    Zoning = new ZoningLimits
    {
        MaxCoverageRatio = 70.0,
        MaxFloorAreaRatio = 350.0,
        MaxFloors = 7,
        Source = "국제과학비즈니스벨트 거점지구단위계획",
    },
    Parking = new ParkingRule { AreaPerSpace = 200.0, Source = "대전광역시 주차장 조례 제16조" },
};

var checklistPath = FindRepoFile(Path.Combine("src", "LawReview.Core", "checklists", "standard.json"));
var checklist = ChecklistLoader.Load(checklistPath);
Console.WriteLine($"체크리스트 {checklist.Count}항목 로드: {checklistPath}");

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
var moleg = new MolegClient(http, oc!);

var claudeKey = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
IJudgmentProvider judge = string.IsNullOrWhiteSpace(claudeKey)
    ? new OfflineJudgmentProvider()
    : new ClaudeJudgmentProvider(http, claudeKey);
Console.WriteLine(judge is OfflineJudgmentProvider
    ? "Claude 키 없음 — AI 판정은 '확인필요'로 두고 조문 조회만 검증합니다."
    : "Claude 판정 사용.");

var progress = new Progress<string>(msg => Console.WriteLine("  " + msg));
var engine = new ReviewEngine(moleg, judge, progress);
var result = await engine.RunAsync(project, checklist);

// ── 결과 요약 ─────────────────────────────────────────────
Console.WriteLine();
Console.WriteLine($"검토법규 {result.ReviewedLaws.Count}건:");
foreach (var (name, date) in result.ReviewedLaws.OrderBy(kv => kv.Key))
    Console.WriteLine($"  {name} (시행 {FormatDate(date)})");

var failures = new List<string>();
Console.WriteLine();
Console.WriteLine($"검토 항목 {result.Rows.Count}건:");
foreach (var row in result.Rows)
{
    var bad = row.Citations.Where(c => c.Title is "(조회 실패)" or "(조문 없음)" || c.Title.EndsWith("(조회 실패)")).ToList();
    var mark = bad.Count == 0 ? "○" : "×";
    Console.WriteLine($"  {mark} [{row.Applicability}] {row.Item.Title} — 인용 {row.Citations.Count}건" +
                      (bad.Count > 0 ? $" (실패 {bad.Count})" : ""));
    // 확인필요는 사유까지 보여 준다 — "확인필요 남발" 여부를 바로 보기 위해.
    if (row.Applicability == Applicability.확인필요 && row.Reason is { Length: > 0 } why)
        Console.WriteLine($"      → {why.Replace('\n', ' ')}");
    foreach (var c in bad)
    {
        Console.WriteLine($"      ! {c.LawName} {c.ArticleNo}: {c.Body.Split('\n')[0]}");
        failures.Add($"{row.Item.Id}: {c.LawName} {c.ArticleNo}");
    }
}

new DocxReportBuilder().Build(result, outPath);
Console.WriteLine();
Console.WriteLine($"검토서 생성: {outPath} ({new FileInfo(outPath).Length:N0} bytes)");

Console.WriteLine();
Console.WriteLine(failures.Count == 0
    ? "조문 인용 전 항목 성공."
    : $"조문 인용 실패 {failures.Count}건 — 위 목록 확인.");
return failures.Count == 0 ? 0 : 2;

static string FormatDate(string yyyymmdd) =>
    yyyymmdd.Length == 8 ? $"{yyyymmdd[..4]}.{yyyymmdd[4..6]}.{yyyymmdd[6..]}." : yyyymmdd;

static string FindRepoFile(string relative)
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        var candidate = Path.Combine(dir.FullName, relative);
        if (File.Exists(candidate)) return candidate;
        dir = dir.Parent!;
    }
    throw new FileNotFoundException(relative);
}


/// <summary>개발 중에만 쓰는 경로 찾기 — 실행 폴더에서 위로 올라가며 저장소 폴더를 찾는다.</summary>
static string? FindRepoDir(string relative)
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        var candidate = Path.Combine(dir.FullName, relative);
        if (Directory.Exists(candidate)) return candidate;
        dir = dir.Parent!;
    }
    return null;
}

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LawReview.Core.LawApi;

/// <summary>
/// 참고 해석의 종류. **모두 조문이 아니다.** 검토서의 판정 근거는 현행 조문 원문뿐이고(검토 품질 원칙 1),
/// 이 자료들은 "같은 질문에 정부·법원이 어떻게 답했나"를 보여 주는 참고로만 쓴다.
/// </summary>
public enum ReferenceKind
{
    /// <summary>법제처 법령해석례 (target=expc).</summary>
    Interpretation,
    /// <summary>국토교통부 질의회신 — 법제처의 "중앙부처 1차 해석" (target=molitCgmExpc).</summary>
    MinistryReply,
    /// <summary>판례 (target=prec).</summary>
    Precedent,
    /// <summary>행정심판례 (target=decc).</summary>
    AdminAppeal,
}

/// <summary>참고 해석 검색 결과 한 건.</summary>
/// <param name="Id">법제처 일련번호. 본문 조회(<see cref="MolegClient.GetReferenceCaseAsync"/>)에 쓴다</param>
/// <param name="Title">안건명·사건명</param>
/// <param name="CaseNo">안건번호·사건번호</param>
/// <param name="Organ">회신·해석 기관, 법원, 재결청</param>
/// <param name="Date">회신일·해석일·선고일·의결일 (yyyy.MM.dd)</param>
/// <param name="Source">데이터 출처. 판례만 온다(대법원 / 국세법령정보시스템 등)</param>
/// <param name="Link">공개 열람 주소. 키가 박힌 상세링크는 쓰지 않는다. 공개 주소가 없으면 빈 문자열</param>
public sealed record ReferenceCase(
    ReferenceKind Kind, string Id, string Title, string CaseNo, string Organ, string Date, string Source, string Link);

/// <summary>참고 해석 검색 결과. <paramref name="TotalCount"/>는 법제처가 알려 준 전체 건수(이번 쪽 건수가 아니다).</summary>
public sealed record ReferenceSearchResult(int TotalCount, IReadOnlyList<ReferenceCase> Items);

/// <summary>참고 해석 본문. 종류마다 필드 이름이 달라 네 칸으로 맞춘다.</summary>
/// <param name="Question">질의요지 / 판시사항 / 청구취지</param>
/// <param name="Answer">회답 / 판결요지 / 주문 + 재결요지</param>
/// <param name="Reason">이유 / 판례 전문 / 재결 이유</param>
/// <param name="RelatedLaws">관련법령 / 참조조문. 없으면 빈 문자열</param>
public sealed record ReferenceCaseBody(ReferenceCase Case, string Question, string Answer, string Reason, string RelatedLaws);

/// <summary>하루 동안 바뀐 조문 한 건 (target=lsJoHstInf).</summary>
/// <param name="LawSerialNo">바뀐 뒤 법령의 일련번호(MST). 본문 조회에 쓴다</param>
/// <param name="ArticleNo">조문 번호. "7의6" = 제7조의6</param>
/// <param name="ChangeReason">조문변경 / 본조신설 / 삭제 등 법제처 표기 그대로</param>
/// <param name="ArticleEffectiveDate">조문 시행일 (yyyyMMdd)</param>
/// <param name="ArticleAmendedDate">조문 개정일 (yyyyMMdd)</param>
public sealed record ArticleChange(
    string LawName, string LawId, string LawSerialNo, string LawKind,
    string ArticleNo, string ChangeReason, string ArticleEffectiveDate, string ArticleAmendedDate);

/// <summary>
/// 참고 해석(해석례·국토부 질의회신·판례·행정심판례)과 바뀐 조문 조회.
///
/// 실 API 확인(2026-11-18)으로 본 응답 구조 — 종류마다 이름이 다르다:
///  · 검색: 해석례 Expc.expc[] / 국토부 CgmExpc.cgmExpc[] / 판례 PrecSearch.prec[] / 행정심판 Decc.decc[]
///          — 한 건이면 배열이 아니라 객체로 온다
///  · 본문: 해석례 ExpcService / 국토부 CgmExpcService / 판례 PrecService / **행정심판례도 PrecService**
///          — 없는 건은 {"Law":"일치하는 판례가 없습니다..."} 문자열 하나로 온다
///          (국세법령정보시스템 출처 판례는 검색에는 나오지만 본문이 없다)
///  · 바뀐 조문: LawSearch.law[] — 법령마다 법령정보 + 조문정보.jo(한 건이면 객체). totalCnt는 법령 수다
/// </summary>
public sealed partial class MolegClient
{
    /// <summary>화면·검토서에 쓰는 이름.</summary>
    public static string Label(ReferenceKind kind) => kind switch
    {
        ReferenceKind.Interpretation => "법제처 해석례",
        ReferenceKind.MinistryReply => "국토부 질의회신",
        ReferenceKind.Precedent => "판례",
        ReferenceKind.AdminAppeal => "행정심판례",
        _ => "참고 해석",
    };

    internal static string ReferenceTarget(ReferenceKind kind) => kind switch
    {
        ReferenceKind.Interpretation => "expc",
        ReferenceKind.MinistryReply => "molitCgmExpc",
        ReferenceKind.Precedent => "prec",
        ReferenceKind.AdminAppeal => "decc",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static string ReferenceItemKey(ReferenceKind kind) => kind switch
    {
        ReferenceKind.Interpretation => "expc",
        ReferenceKind.MinistryReply => "cgmExpc",
        ReferenceKind.Precedent => "prec",
        ReferenceKind.AdminAppeal => "decc",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// 참고 해석 검색. <paramref name="searchBody"/>가 false면 제목(안건명·사건명)만, true면 본문까지 찾는다.
    /// 검색어를 비우면 전체 목록이 쪽 단위로 온다(내려받아 둘 때 쓴다). 한 쪽은 최대 100건이다.
    /// </summary>
    public async Task<ReferenceSearchResult> SearchReferenceCasesAsync(
        ReferenceKind kind, string query, bool searchBody = false, int display = 20, int page = 1,
        CancellationToken ct = default, bool newestFirst = false)
    {
        using var doc = await GetJsonAsync(BuildReferenceSearchUri(kind, query, searchBody, display, page, newestFirst), ct);
        return ParseReferenceSearch(kind, doc.RootElement);
    }

    /// <summary>참고 해석 본문. 법제처에 본문이 없는 건(국세 출처 판례 등)은 null.</summary>
    public async Task<ReferenceCaseBody?> GetReferenceCaseAsync(
        ReferenceKind kind, string id, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync(BuildReferenceServiceUri(kind, id), ct);
        return ParseReferenceBody(kind, id, doc.RootElement);
    }

    /// <summary>
    /// 그날 바뀐 조문 전부. 날짜는 법제처에 변경이 등록된 날이다(공포일과 같을 때가 많다).
    /// 저장한 검토서의 인용 조문, 옛 질의회신이 인용한 조문이 그 뒤에 바뀌었는지 알리는 데 쓴다.
    /// </summary>
    public async Task<IReadOnlyList<ArticleChange>> GetChangedArticlesAsync(
        DateOnly date, CancellationToken ct = default)
    {
        const int pageSize = 100;
        var all = new List<ArticleChange>();
        for (var page = 1; page <= 50; page++)   // 하루 5천 개 법령이 바뀌는 일은 없다 — 무한 반복만 막는다
        {
            using var doc = await GetJsonAsync(BuildArticleChangeUri(date, page, pageSize), ct);
            var (totalLaws, lawsOnPage, items) = ParseArticleChanges(doc.RootElement);
            all.AddRange(items);
            if (lawsOnPage == 0 || page * pageSize >= totalLaws) break;
        }
        return all;
    }

    internal Uri BuildReferenceSearchUri(ReferenceKind kind, string query, bool searchBody, int display, int page,
        bool newestFirst = false)
    {
        var sb = new StringBuilder($"{BaseUrl}/lawSearch.do?OC={Uri.EscapeDataString(_oc)}")
            .Append("&target=").Append(ReferenceTarget(kind))
            .Append("&type=JSON&display=").Append(Math.Clamp(display, 1, 100))
            .Append("&page=").Append(Math.Max(1, page));
        if (searchBody) sb.Append("&search=2");
        // 날짜 내림차순(2026-11-26 실측: 해석례·질의회신·판례·행정심판 모두 sort=ddes를 받는다)
        if (newestFirst) sb.Append("&sort=ddes");
        if (!string.IsNullOrWhiteSpace(query)) sb.Append("&query=").Append(Uri.EscapeDataString(query.Trim()));
        return new Uri(sb.ToString());
    }

    internal Uri BuildReferenceServiceUri(ReferenceKind kind, string id) =>
        new($"{BaseUrl}/lawService.do?OC={Uri.EscapeDataString(_oc)}&target={ReferenceTarget(kind)}" +
            $"&type=JSON&ID={Uri.EscapeDataString(id)}");

    internal Uri BuildArticleChangeUri(DateOnly date, int page, int display) =>
        new($"{BaseUrl}/lawSearch.do?OC={Uri.EscapeDataString(_oc)}&target=lsJoHstInf&type=JSON" +
            $"&regDt={date:yyyyMMdd}&display={display}&page={page}");

    internal static ReferenceSearchResult ParseReferenceSearch(ReferenceKind kind, JsonElement root)
    {
        var itemKey = ReferenceItemKey(kind);
        var items = new List<ReferenceCase>();
        var total = 0;
        foreach (var container in root.EnumerateObject())
        {
            var body = container.Value;
            if (body.ValueKind != JsonValueKind.Object) continue;
            total = Math.Max(total, GetInt(body, "totalCnt"));
            if (!body.TryGetProperty(itemKey, out var list)) continue;
            foreach (var item in EnumerateArrayOrSingle(list))
            {
                var c = ToReferenceCase(kind, item, fallbackId: "");
                if (c.Title.Length > 0) items.Add(c);
            }
        }
        return new ReferenceSearchResult(Math.Max(total, items.Count), items);
    }

    internal static ReferenceCaseBody? ParseReferenceBody(ReferenceKind kind, string id, JsonElement root)
    {
        // 루트 이름은 종류마다 다르고 행정심판례는 PrecService로 온다 → 이름 대신 "객체인 첫 값"을 본다.
        foreach (var container in root.EnumerateObject())
        {
            var b = container.Value;
            if (b.ValueKind != JsonValueKind.Object) continue;   // {"Law":"일치하는 판례가 없습니다"} 같은 안내 문자열

            string T(params string[] keys) => keys
                .Select(k => CleanCaseText(GetText(b, k)))
                .Where(s => s.Length > 0)
                .Aggregate("", (acc, s) => acc.Length == 0 ? s : acc + "\n" + s);

            var (question, answer, reason, related) = kind switch
            {
                ReferenceKind.Precedent => (T("판시사항"), T("판결요지"), T("판례내용"), T("참조조문")),
                ReferenceKind.AdminAppeal => (T("청구취지"), T("주문", "재결요지"), T("이유"), ""),
                ReferenceKind.MinistryReply => (T("질의요지"), T("회답"), T("이유"), T("관련법령")),
                _ => (T("질의요지"), T("회답"), T("이유"), T("관련법령")),
            };
            if (question.Length == 0 && answer.Length == 0 && reason.Length == 0) continue;
            return new ReferenceCaseBody(ToReferenceCase(kind, b, id), question, answer, reason, related);
        }
        return null;
    }

    internal static (int TotalLaws, int LawsOnPage, List<ArticleChange> Items) ParseArticleChanges(JsonElement root)
    {
        var items = new List<ArticleChange>();
        int total = 0, laws = 0;
        foreach (var container in root.EnumerateObject())
        {
            var body = container.Value;
            if (body.ValueKind != JsonValueKind.Object) continue;
            total = Math.Max(total, GetInt(body, "totalCnt"));
            if (!body.TryGetProperty("law", out var lawList)) continue;
            foreach (var law in EnumerateArrayOrSingle(lawList))
            {
                laws++;
                var info = law.TryGetProperty("법령정보", out var i) ? i : default;
                if (!law.TryGetProperty("조문정보", out var joInfo) || !joInfo.TryGetProperty("jo", out var joList)) continue;
                foreach (var jo in EnumerateArrayOrSingle(joList))
                {
                    var raw = (GetString(jo, "조문번호") ?? "").Trim();
                    items.Add(new ArticleChange(
                        LawName: GetString(info, "법령명한글") ?? "",
                        LawId: GetString(info, "법령ID") ?? "",
                        LawSerialNo: GetString(info, "법령일련번호") ?? "",
                        LawKind: GetString(info, "법령구분명") ?? "",
                        ArticleNo: raw.Length == 6 && raw.All(char.IsDigit) ? FormatBranchedNumber(raw[..4], raw[4..]) : raw,
                        ChangeReason: GetString(jo, "변경사유") ?? "",
                        ArticleEffectiveDate: GetString(jo, "조문시행일") ?? "",
                        ArticleAmendedDate: GetString(jo, "조문개정일") ?? ""));
                }
            }
        }
        return (Math.Max(total, laws), laws, items);
    }

    private static ReferenceCase ToReferenceCase(ReferenceKind kind, JsonElement e, string fallbackId)
    {
        string S(params string[] keys) =>
            keys.Select(k => GetString(e, k)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";

        // 검색과 본문의 필드 이름이 조금씩 다르다(예: 판례일련번호 / 판례정보일련번호, 회신일자 / 해석일자).
        var (id, title, no, organ, date, source) = kind switch
        {
            ReferenceKind.Interpretation => (S("법령해석례일련번호"), S("안건명"), S("안건번호"),
                S("회신기관명", "해석기관명"), S("회신일자", "해석일자"), ""),
            ReferenceKind.MinistryReply => (S("법령해석일련번호"), S("안건명"), S("안건번호"),
                S("해석기관명"), S("해석일자"), ""),
            ReferenceKind.Precedent => (S("판례일련번호", "판례정보일련번호"), S("사건명"), S("사건번호"),
                S("법원명"), S("선고일자"), S("데이터출처명")),
            _ => (S("행정심판재결례일련번호", "행정심판례일련번호"), S("사건명"), S("사건번호"),
                S("재결청"), S("의결일자"), ""),
        };
        if (id.Length == 0) id = fallbackId;
        return new ReferenceCase(kind, id, StripTags(title).Trim(), no, organ, NormalizeCaseDate(date), source,
            PublicReferenceLink(kind, id));
    }

    /// <summary>
    /// 공개 열람 주소. 응답의 상세링크에는 **우리 OC 키가 박혀 있어** 검토서·화면에 그대로 쓰면 안 된다.
    /// 해석례·판례·행정심판례는 일련번호로 공개 주소를 만든다(11-18 열어서 제목 일치 확인).
    /// 국토부 질의회신은 공개 주소를 찾지 못했다(cgmExpcInfoP.do?cgmExpcSeq= 는 빈 창) →
    /// 안건번호·해석일로 인용하고, 본문은 API로 받아 앱 안에서 보여 준다.
    /// </summary>
    internal static string PublicReferenceLink(ReferenceKind kind, string? id) =>
        string.IsNullOrWhiteSpace(id) ? "" : kind switch
        {
            ReferenceKind.Interpretation => PublicInterpretationLink(id),
            ReferenceKind.Precedent => $"https://www.law.go.kr/precInfoP.do?precSeq={id}",
            ReferenceKind.AdminAppeal => $"https://www.law.go.kr/LSW/deccInfoP.do?deccSeq={id}",
            _ => "",
        };

    /// <summary>"20241226" → "2024.12.26". 이미 점이 찍혀 있거나 모양이 다르면 그대로.</summary>
    internal static string NormalizeCaseDate(string s)
    {
        s = s.Trim();
        return s.Length == 8 && s.All(char.IsDigit) ? $"{s[..4]}.{s[4..6]}.{s[6..]}" : s;
    }

    private static readonly Regex LineBreakTag = new(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex BlankLines = new(@"\n{3,}", RegexOptions.Compiled);

    /// <summary>본문의 &lt;br/&gt;을 줄바꿈으로, 나머지 태그는 지우고, 엔티티를 풀고, 줄 앞뒤 공백을 정리한다.</summary>
    internal static string CleanCaseText(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var text = WebUtility.HtmlDecode(StripTags(LineBreakTag.Replace(s, "\n")));
        var lines = text.Replace("\r", "").Split('\n').Select(l => l.Trim());
        return BlankLines.Replace(string.Join("\n", lines), "\n\n").Trim();
    }

    /// <summary>숫자 또는 숫자 문자열로 오는 건수 필드.</summary>
    private static int GetInt(JsonElement el, string prop)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(prop, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        return v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var m) ? m : 0;
    }
}

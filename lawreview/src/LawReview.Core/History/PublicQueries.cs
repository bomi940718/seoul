namespace LawReview.Core.History;

/// <summary>공개 입구(건축주·중개사) 조회 한 건 — 기록 목록 CSV 한 줄이 된다.</summary>
public sealed record PublicQuery(
    string Id, DateTime At, string Entry, string Work, string Address, string Refined,
    string Dong, string Floor, string Ho, string Use, string Area, string Outcome)
{
    /// <summary>입구 이름(agent → 중개사, owner → 개인 — 11-29에 "건축주"에서 바꿈, 그 전 기록 CSV에는 "건축주"로 남아 있다).</summary>
    public string Who => Entry == "agent" ? "중개사" : Entry == "owner" ? "개인" : Entry;
}

/// <summary>목록에 보일 한 줄(사이드바 「건축주·중개사」).</summary>
public sealed record PublicQueryRow(string Id, string At, string Who, string Work, string Address, string Unit, string Use, string Area, string Outcome);

/// <summary>
/// 건축주·중개사 조회 기록 — <c>{root}\건축주_중개사\yyyy-MM\</c>에 한 건당 JSON(입력과 그때 내보낸 결과 그대로) +
/// 달별 목록 CSV(엑셀로 바로 열림). 사이드바 목록은 이 CSV를 읽는다(NAS에서 JSON을 다 열지 않게).
/// </summary>
public static class PublicQueries
{
    public static readonly string[] Header =
        { "기록ID", "시각", "입구", "공사", "입력 주소", "조회 주소", "동", "층", "호", "용도", "면적(㎡)", "결과", "기록 파일" };

    public static string FileName(PublicQuery q) =>
        $"{q.Id}_{q.Who}_{QueryLog.SafeName(q.Refined.Length > 0 ? q.Refined : q.Address)}.json";

    private static string Month(DateTime at) => at.ToString("yyyy-MM");
    private static string CsvPath(string month) => Path.Combine(QueryLog.PublicFolder, month, $"조회목록_{month}.csv");

    /// <summary>한 건을 남기는 쓰기 두 개 — JSON 파일과 목록 CSV 한 줄.</summary>
    public static QueryLog.Write[] Writes(PublicQuery q, string json)
    {
        var month = Month(q.At);
        var file = FileName(q);
        return new[]
        {
            new QueryLog.Write(Path.Combine(QueryLog.PublicFolder, month, file), json),
            new QueryLog.Write(CsvPath(month), CsvHeader: Header, CsvRow: new[]
            {
                q.Id, q.At.ToString("yyyy-MM-dd HH:mm:ss"), q.Who, q.Work, q.Address, q.Refined,
                q.Dong, q.Floor, q.Ho, q.Use, q.Area, q.Outcome, file,
            }),
        };
    }

    /// <summary>최근 달부터 목록(대기 폴더 + NAS). 같은 ID는 한 번만.</summary>
    public static IReadOnlyList<PublicQueryRow> List(QueryLog log, DateTime now, int months = 3, int max = 500) =>
        ListIn(Roots(log), now, months, max);

    /// <summary>
    /// NAS 기록만 — 폴더가 안 열리면(끊김) null. 끊긴 망 드라이브는 오래 멈출 수 있어 부르는 쪽이 시간 제한을 건다.
    /// </summary>
    public static IReadOnlyList<PublicQueryRow>? ListNas(QueryLog log, DateTime now, int months = 3, int max = 500) =>
        log.Root.Length > 0 && (SafeExists(log.Root, directory: true) || SafeExists(Path.GetDirectoryName(log.Root) ?? "", directory: true))
            ? ListIn(new[] { log.Root }, now, months, max) : null;

    /// <summary>이 PC 대기 폴더(NAS에 아직 못 옮긴 것)만 — 바로 읽힌다.</summary>
    public static IReadOnlyList<PublicQueryRow> ListPending(QueryLog log, DateTime now, int months = 3, int max = 500) =>
        ListIn(new[] { log.PendingRoot }, now, months, max);

    private static IReadOnlyList<PublicQueryRow> ListIn(IEnumerable<string> roots, DateTime now, int months, int max)
    {
        var rows = new List<PublicQueryRow>();
        var seen = new HashSet<string>();
        var rootList = roots.Where(r => r.Length > 0).ToList();
        for (int m = 0; m < months; m++)
        {
            var month = now.AddMonths(-m).ToString("yyyy-MM");
            foreach (var root in rootList)
            {
                var path = Path.Combine(root, CsvPath(month));
                if (!SafeExists(path)) continue;
                IReadOnlyList<QueryLog.CsvRecord> lines;
                try { lines = QueryLog.ReadCsvLines(path); }
                catch (IOException) { continue; }
                foreach (var l in lines.Skip(1))
                {
                    var f = l.Fields;
                    if (f.Count < Header.Length || !seen.Add(f[0])) continue;
                    var unit = string.Join(" ", new[] { Unit(f[6], "동"), Unit(f[7], "층"), Unit(f[8], "호") }.Where(x => x.Length > 0));
                    rows.Add(new PublicQueryRow(f[0], f[1], f[2], f[3], f[5].Length > 0 ? f[5] : f[4], unit, f[9], f[10], f[11]));
                }
            }
        }
        return rows.OrderByDescending(r => r.Id, StringComparer.Ordinal).Take(max).ToList();
    }

    /// <summary>숫자로 끝나는 입력에만 단위를 붙인다("101" → 101동, "신관" → 신관, "지하1" → 지하1층).</summary>
    internal static string Unit(string s, string suffix)
    {
        s = (s ?? "").Trim();
        return s.Length > 0 && char.IsDigit(s[^1]) ? s + suffix : s;
    }

    /// <summary>ID로 그때의 기록(JSON)을 읽는다 — 이 PC 대기 폴더부터(바로 읽힘), 다음 NAS. 없으면 null.</summary>
    public static string? Load(QueryLog log, string id, bool nas = true)
    {
        if (!QueryLog.IsId(id)) return null;
        foreach (var root in nas ? Roots(log) : new[] { log.PendingRoot })
        {
            var dir = Path.Combine(root, QueryLog.PublicFolder, QueryLog.MonthOf(id));
            if (!SafeExists(dir, directory: true)) continue;
            var file = Directory.EnumerateFiles(dir, id + "_*.json").FirstOrDefault();
            if (file is not null) return File.ReadAllText(file);
        }
        return null;
    }

    /// <summary>대기 폴더 먼저(로컬이라 빠르다), NAS는 뒤.</summary>
    private static IEnumerable<string> Roots(QueryLog log) =>
        new[] { log.PendingRoot, log.Root }.Where(r => r.Length > 0);

    private static bool SafeExists(string path, bool directory = false)
    {
        try { return path.Length > 0 && (directory ? Directory.Exists(path) : File.Exists(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}

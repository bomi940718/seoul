using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using System.Threading.Channels;

namespace LawReview.Core.History;

/// <summary>
/// 조회 기록을 NAS(설정 <see cref="AppSettings.QueryLogRoot"/>, 기본 <see cref="DefaultRoot"/>)에 남긴다 — 11-25 사용자 지시
/// ("어디서 어떻게 궁금한지 알 수 있게, 추후 문의가 들어왔을 때 편하게").
///
/// <para>폴더: <c>{root}\건축주_중개사\yyyy-MM\</c> = 공개 입구 조회 한 건당 JSON(입력 + 내보낸 결과 그대로) + 달별 목록 CSV,
/// <c>{root}\건축사\{PC 이름}\yyyy-MM\</c> = 건축사 조회 사본(사이드바 기록과 같은 내용) + 목록 CSV.</para>
///
/// <para>NAS는 VPN 너머라 끊길 수 있다(실제로 며칠씩 끊긴 적 있음). 쓰지 못하면 이 PC의 대기 폴더에 같은 경로로 두고,
/// 다음에 쓰기가 되면 옮긴다 — 기록이 빠지지 않게. 쓰기는 한 줄로 세운 뒤 뒤에서 하므로 조회 응답이 NAS를 기다리지 않는다.
/// CSV를 엑셀로 열어 두면 잠겨 쓰지 못하는데, 그때도 대기 폴더로 갔다가 닫은 뒤 붙는다.</para>
///
/// <para><b>배포 때 바꿀 것</b>(docs/platform-plan.md "배포 때 바꿀 것 — 조회 기록"): 공개 서버가 이 PC가 아니면 Y:가 없다.
/// 협력사 PC의 건축사 사본도 이 NAS로 쓰면 안 된다(남의 기록이 보인다).</para>
/// </summary>
public sealed class QueryLog
{
    /// <summary>다른 도구(WorkReport)처럼 NAS 개인자료 아래 도구 이름 폴더. 소우주 공유 폴더(8.Tools)는 피했다.</summary>
    public const string DefaultRoot = @"Y:\100.개인자료\lawreview\조회기록";
    public const string PublicFolder = "건축주_중개사";
    public const string ArchitectFolder = "건축사";

    /// <summary>기록 파일의 JSON 모양 — 화면이 받는 응답과 같은 이름(camelCase), 한글은 그대로 읽히게.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    public string Root { get; }
    public string PendingRoot { get; }

    private readonly Channel<Write[]> _queue = Channel.CreateUnbounded<Write[]>(new UnboundedChannelOptions { SingleReader = true });
    private readonly object _gate = new();

    /// <param name="root">NAS 기록 폴더. 비어 있으면 대기 폴더에만 쓴다(NAS를 쓰지 않는 PC).</param>
    /// <param name="pendingRoot">NAS에 못 쓴 것을 잠시 두는 이 PC의 폴더.</param>
    /// <param name="retryAfter">
    /// NAS 쓰기에 실패하면 이 시간 동안은 NAS를 건너뛰고 바로 대기 폴더에 쓴다. 끊긴 망 드라이브는 쓰기 한 번에
    /// 1분 가까이 멈추므로(11-25 실측 57초) 매번 기다리지 않게. 기본 2분.
    /// </param>
    public QueryLog(string root, string pendingRoot, bool background = true, TimeSpan? retryAfter = null)
    {
        Root = root ?? "";
        PendingRoot = pendingRoot;
        _retryAfter = retryAfter ?? TimeSpan.FromMinutes(2);
        if (background) _ = Task.Run(PumpAsync);
    }

    private readonly TimeSpan _retryAfter;
    private DateTime _nasFailedAt = DateTime.MinValue;

    private static readonly object SharedGate = new();
    private static QueryLog? _shared;

    /// <summary>앱 전체가 함께 쓰는 기록기. 설정에서 기록 폴더를 바꾸면 다음 기록부터 새 폴더로 간다(앱을 다시 켜지 않아도).</summary>
    public static QueryLog Shared
    {
        get
        {
            var root = (AppSettings.Load().QueryLogRoot ?? "").Trim();
            lock (SharedGate)
            {
                if (_shared is null || _shared.Root != root)
                    _shared = new QueryLog(root, Path.Combine(DataLocation.Root, "조회기록-대기"));
                return _shared;
            }
        }
    }

    /// <summary>파일 하나 쓰기. <see cref="CsvRow"/>가 있으면 그 CSV에 한 줄 붙이고(없으면 머리글부터), 없으면 Content로 덮어쓴다.</summary>
    public sealed record Write(string RelativePath, string? Content = null, IReadOnlyList<string>? CsvHeader = null, IReadOnlyList<string>? CsvRow = null);

    /// <summary>뒤에서 쓰도록 줄 세운다(응답을 막지 않는다).</summary>
    public void Enqueue(params Write[] writes)
    {
        // 사용자판(협력사)은 기록하지 않는다 — 기록 폴더가 비어 있으면 이 PC 대기 폴더에도 쌓지 않는다.
        if (!Edition.IsAdmin && Root.Length == 0) return;
        _queue.Writer.TryWrite(writes);
    }

    private async Task PumpAsync()
    {
        await foreach (var batch in _queue.Reader.ReadAllAsync())
            WriteNow(batch);
    }

    /// <summary>
    /// 지금 바로 쓴다(테스트·뒤 작업이 부른다). NAS에 쓰면 그 김에 대기 폴더에 쌓인 것도 옮긴다.
    /// 돌려주는 값 = NAS에 썼는지.
    /// </summary>
    public bool WriteNow(IReadOnlyList<Write> batch)
    {
        lock (_gate)
        {
            var tryNas = Root.Length > 0 && DateTime.UtcNow - _nasFailedAt >= _retryAfter;
            var toNas = tryNas && TryWriteAll(Root, batch);
            if (tryNas && !toNas) _nasFailedAt = DateTime.UtcNow;
            if (!toNas) TryWriteAll(PendingRoot, batch);
            else FlushPending();
            return toNas;
        }
    }

    private static bool TryWriteAll(string root, IReadOnlyList<Write> batch)
    {
        try
        {
            foreach (var w in batch) Apply(root, w);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    private static void Apply(string root, Write w)
    {
        var path = Path.Combine(root, w.RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (w.CsvRow is { } row)
            AppendCsv(path, w.CsvHeader, new[] { CsvLine(row) });
        else
            File.WriteAllText(path, w.Content ?? "", new UTF8Encoding(false));
    }

    /// <summary>엑셀이 한글을 바로 읽도록 새 파일은 BOM + 머리글로 시작한다.</summary>
    private static void AppendCsv(string path, IReadOnlyList<string>? header, IEnumerable<string> lines)
    {
        var isNew = !File.Exists(path) || new FileInfo(path).Length == 0;
        using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        using var sw = new StreamWriter(fs, isNew ? new UTF8Encoding(true) : new UTF8Encoding(false));
        if (isNew && header is not null) sw.Write(CsvLine(header) + "\r\n");
        foreach (var l in lines) sw.Write(l + "\r\n");
    }

    /// <summary>대기 폴더의 파일을 NAS로 옮긴다. CSV는 머리글을 빼고 이어 붙인다. 옮기지 못한 것은 남겨 다음에 다시 본다.</summary>
    private void FlushPending()
    {
        if (!Directory.Exists(PendingRoot)) return;
        foreach (var file in Directory.EnumerateFiles(PendingRoot, "*", SearchOption.AllDirectories).ToList())
        {
            try
            {
                var rel = Path.GetRelativePath(PendingRoot, file);
                var target = Path.Combine(Root, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                {
                    var lines = ReadCsvLines(file);
                    if (lines.Count > 0) AppendCsv(target, lines[0].Fields, lines.Skip(1).Select(l => l.Raw));
                    File.Delete(file);
                }
                else
                {
                    File.Copy(file, target, overwrite: true);
                    File.Delete(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 엑셀이 열고 있는 CSV 등 — 다음 쓰기 때 다시 옮긴다.
            }
        }
    }

    // ── CSV ─────────────────────────────────────────────────────────────

    /// <summary>모든 칸을 따옴표로 감싼다(줄바꿈·쉼표가 든 판정 문구 때문).</summary>
    public static string CsvLine(IEnumerable<string> fields) =>
        string.Join(",", fields.Select(f => "\"" + (f ?? "").Replace("\"", "\"\"").Replace("\r", "").Replace("\n", " / ") + "\""));

    public sealed record CsvRecord(string Raw, IReadOnlyList<string> Fields);

    /// <summary>이 기록기가 쓴 CSV를 읽는다(한 줄 = 한 기록, 칸은 모두 따옴표).</summary>
    public static IReadOnlyList<CsvRecord> ReadCsvLines(string path)
    {
        string text;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            text = sr.ReadToEnd();
        return text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0)
            .Select(l => new CsvRecord(l, SplitCsv(l))).ToList();
    }

    internal static IReadOnlyList<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields;
    }

    // ── 이름 ────────────────────────────────────────────────────────────

    /// <summary>파일 이름에 넣을 수 있게(주소의 / 등). 너무 길면 자른다.</summary>
    public static string SafeName(string s, int max = 60)
    {
        var t = (s ?? "").Trim();
        foreach (var c in Path.GetInvalidFileNameChars()) t = t.Replace(c, '_');
        t = t.Replace("..", "_");
        return t.Length > max ? t[..max] : t;
    }

    /// <summary>기록 ID = 시각(밀리초까지). 같은 ms에 둘이 오면 뒤에 붙는 꼬리(입구)로 갈린다.</summary>
    public static string NewId(DateTime at, string? tail = null) =>
        at.ToString("yyyyMMdd-HHmmss-fff") + (string.IsNullOrEmpty(tail) ? "" : "-" + tail);

    /// <summary>ID 모양 확인 — 경로를 만들 때 쓰므로 바깥에서 온 값은 이것을 거친다.</summary>
    public static bool IsId(string? id) =>
        id is not null && System.Text.RegularExpressions.Regex.IsMatch(id, @"^\d{8}-\d{6}-\d{3}(-[a-z]{1,10})?$");

    /// <summary>ID의 달 폴더(yyyy-MM).</summary>
    public static string MonthOf(string id) => $"{id[..4]}-{id[4..6]}";
}

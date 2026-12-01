using System.Text.Json;

namespace LawReview.Core.History;

/// <summary>사이드바 목록 한 줄.</summary>
public sealed record HistoryMeta(
    string Id, string Address, string Mode, string ProjectName,
    string CreatedAt, string UpdatedAt, bool HasResult, string Pc);

/// <summary>
/// 건축사 「이전 조회」 사이드바 — 자동조회한 주소마다 그때의 화면 전체(설계개요·면적표·검토 결과)를 남긴다(11-25 사용자 지시).
///
/// <para>원본은 <b>이 PC</b>(%APPDATA%\LawReview\history)에 있다 — 사이드바는 이것만 읽으므로 배포판에서도
/// "본인 컴퓨터에서 돌린 것만" 보인다. 같은 내용을 NAS 기록 폴더(<c>건축사\{PC}\yyyy-MM\</c>)에도 사본으로 남긴다 —
/// 사용자는 전부 봐야 하므로. 협력사 PC에서 이 NAS로 쓰는 것은 배포 때 바꾼다(platform-plan.md "배포 때 바꿀 것").</para>
///
/// <para>한 항목 = 파일 둘: <c>{id}.json</c>(화면 상태 — 화면이 정한 모양 그대로) + <c>{id}.meta.json</c>(목록용 요약).
/// 목록을 볼 때 큰 화면 상태를 다 열지 않으려고 나눴다.</para>
/// </summary>
public sealed class HistoryStore
{
    private readonly string _dir;
    private readonly Func<QueryLog?> _mirror;
    private readonly string _pc;
    private readonly string _user;
    private readonly object _gate = new();

    private static JsonSerializerOptions Json => QueryLog.JsonOptions;

    /// <param name="mirror">NAS 사본을 쓸 기록기(부를 때마다 설정을 다시 본다). null을 돌려주면 사본을 남기지 않는다.</param>
    public HistoryStore(string dir, Func<QueryLog?> mirror, string pc, string user = "")
    {
        _dir = dir;
        _mirror = mirror;
        _pc = pc;
        _user = user;
    }

    private static readonly Lazy<HistoryStore> SharedStore = new(() =>
        new HistoryStore(Path.Combine(DataLocation.Root, "history"), () => QueryLog.Shared, Environment.MachineName, Environment.UserName));

    public static HistoryStore Shared => SharedStore.Value;

    public string Pc => _pc;

    /// <summary>최근 것부터.</summary>
    public IReadOnlyList<HistoryMeta> List(int max = 500)
    {
        if (!Directory.Exists(_dir)) return Array.Empty<HistoryMeta>();
        var list = new List<HistoryMeta>();
        foreach (var f in Directory.EnumerateFiles(_dir, "*.meta.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<HistoryMeta>(File.ReadAllText(f), Json) is { } m && QueryLog.IsId(m.Id)) list.Add(m);
            }
            catch (Exception ex) when (ex is IOException or JsonException) { /* 깨진 요약 하나 때문에 목록이 안 뜨면 안 된다 */ }
        }
        return list.OrderByDescending(m => m.UpdatedAt, StringComparer.Ordinal).ThenByDescending(m => m.Id, StringComparer.Ordinal)
            .Take(max).ToList();
    }

    /// <summary>그때의 화면 상태(JSON). 없으면 null.</summary>
    public string? Load(string id)
    {
        if (!QueryLog.IsId(id)) return null;
        var p = Path.Combine(_dir, id + ".json");
        return File.Exists(p) ? File.ReadAllText(p) : null;
    }

    /// <summary>
    /// 새로 남기거나(id 없음) 고쳐 쓴다(같은 주소로 검토를 돌린 뒤 등). 주소·처음 시각은 처음 남길 때 정해진다.
    /// 없는 id나 잘못된 id면 새로 만든다.
    /// </summary>
    public HistoryMeta Save(string? id, string address, string mode, string projectName, bool hasResult, string snapshotJson, DateTime now)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(_dir);
            var old = QueryLog.IsId(id) ? Meta(id!) : null;
            var stamp = now.ToString("yyyy-MM-dd HH:mm:ss");
            var meta = old is null
                ? new HistoryMeta(QueryLog.NewId(now), address.Trim(), mode, projectName.Trim(), stamp, stamp, hasResult, _pc)
                : old with { Mode = mode, ProjectName = projectName.Trim(), UpdatedAt = stamp, HasResult = hasResult || old.HasResult };
            File.WriteAllText(Path.Combine(_dir, meta.Id + ".json"), snapshotJson);
            File.WriteAllText(Path.Combine(_dir, meta.Id + ".meta.json"), JsonSerializer.Serialize(meta, Json));
            _mirror()?.Enqueue(MirrorWrites(meta, snapshotJson, isNew: old is null));
            return meta;
        }
    }

    private HistoryMeta? Meta(string id)
    {
        var p = Path.Combine(_dir, id + ".meta.json");
        try { return File.Exists(p) ? JsonSerializer.Deserialize<HistoryMeta>(File.ReadAllText(p), Json) : null; }
        catch (Exception ex) when (ex is IOException or JsonException) { return null; }
    }

    public static readonly string[] CsvHeader = { "기록ID", "시각", "모드", "주소", "사업명", "PC", "Windows 사용자" };

    /// <summary>NAS 사본 — 요약 + 화면 상태를 한 파일로, 처음 남길 때만 목록 CSV에 한 줄.</summary>
    internal QueryLog.Write[] MirrorWrites(HistoryMeta meta, string snapshotJson, bool isNew)
    {
        var month = QueryLog.MonthOf(meta.Id);
        var folder = Path.Combine(QueryLog.ArchitectFolder, QueryLog.SafeName(_pc, 40), month);
        var body = "{\n\"meta\": " + JsonSerializer.Serialize(meta, Json) + ",\n\"snapshot\": " + snapshotJson + "\n}";
        var writes = new List<QueryLog.Write>
        {
            new(Path.Combine(folder, $"{meta.Id}_{QueryLog.SafeName(meta.Address)}.json"), body),
        };
        if (isNew)
            writes.Add(new(Path.Combine(folder, $"조회목록_{month}.csv"), CsvHeader: CsvHeader,
                CsvRow: new[] { meta.Id, meta.CreatedAt, meta.Mode, meta.Address, meta.ProjectName, _pc, _user }));
        return writes.ToArray();
    }
}

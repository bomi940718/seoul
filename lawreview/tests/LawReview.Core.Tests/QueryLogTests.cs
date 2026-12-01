using System.Text.Json;
using LawReview.Core.History;
using Xunit;

namespace LawReview.Core.Tests;

/// <summary>
/// 조회 기록(11-25) — 건축주·중개사 조회는 NAS에 JSON + 목록 CSV로, 건축사 조회는 이 PC(사이드바) + NAS 사본으로 남는다.
/// NAS가 끊겨도 기록이 빠지지 않는지(대기 폴더 → 다시 붙으면 옮김)를 본다.
/// </summary>
public sealed class QueryLogTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "lawreview-log-" + Guid.NewGuid().ToString("N"));
    private string Nas => Path.Combine(_tmp, "nas");
    private string Pending => Path.Combine(_tmp, "pending");

    public void Dispose()
    {
        try { Directory.Delete(_tmp, recursive: true); } catch (IOException) { }
    }

    private static PublicQuery Query(DateTime at, string entry = "agent", string address = "서울특별시 중구 태평로1가 31") =>
        new(QueryLog.NewId(at, entry), at, entry, "용도변경", address, address, "", "1", "", "휴게음식점", "350",
            "제4호 제2종 근린생활시설 아목 · 용도지역 가능 · 허가 — 주거업무시설군 → 근린생활시설군");

    [Fact]
    public void 공개_조회는_한_건당_JSON과_달별_목록_CSV_한_줄이_남는다()
    {
        var log = new QueryLog(Nas, Pending, background: false);
        var at = new DateTime(2026, 11, 25, 15, 30, 12, 345);
        var q = Query(at);
        Assert.True(log.WriteNow(PublicQueries.Writes(q, "{\"ok\":true}")));

        var month = Path.Combine(Nas, QueryLog.PublicFolder, "2026-11");
        Assert.True(File.Exists(Path.Combine(month, "20261125-153012-345-agent_중개사_서울특별시 중구 태평로1가 31.json")));
        var csv = QueryLog.ReadCsvLines(Path.Combine(month, "조회목록_2026-11.csv"));
        Assert.Equal(PublicQueries.Header, csv[0].Fields);
        Assert.Equal("중개사", csv[1].Fields[2]);
        Assert.Contains("허가", csv[1].Fields[11]);

        var rows = PublicQueries.List(log, at);
        Assert.Equal(q.Id, Assert.Single(rows).Id);
        Assert.Equal("1층", rows[0].Unit);
        Assert.Equal("{\"ok\":true}", PublicQueries.Load(log, q.Id));
        Assert.Null(PublicQueries.Load(log, "..\\..\\settings"));   // 경로로 쓰는 ID는 모양부터 본다
    }

    [Fact]
    public void NAS에_못_쓰면_이_PC에_두었다가_다시_붙을_때_옮긴다()
    {
        // NAS 자리에 파일이 있어 폴더를 만들 수 없는 상황 = 끊긴 드라이브와 같이 쓰기 실패.
        Directory.CreateDirectory(_tmp);
        File.WriteAllText(Nas, "막힘");
        var log = new QueryLog(Nas, Pending, background: false, retryAfter: TimeSpan.Zero);
        var first = Query(new DateTime(2026, 11, 25, 9, 0, 0));
        Assert.False(log.WriteNow(PublicQueries.Writes(first, "{}")));
        Assert.True(File.Exists(Path.Combine(Pending, QueryLog.PublicFolder, "2026-11", PublicQueries.FileName(first))));
        Assert.Single(PublicQueries.List(log, first.At));   // 대기 중인 것도 목록에 보인다
        Assert.NotNull(PublicQueries.Load(log, first.Id));

        File.Delete(Nas);
        var second = Query(new DateTime(2026, 11, 25, 10, 0, 0), "owner", "경기도 안양시 동안구 관양동 1588");
        Assert.True(log.WriteNow(PublicQueries.Writes(second, "{}")));

        var csv = QueryLog.ReadCsvLines(Path.Combine(Nas, QueryLog.PublicFolder, "2026-11", "조회목록_2026-11.csv"));
        Assert.Equal(3, csv.Count);                          // 머리글 한 번 + 두 줄
        Assert.Single(csv, l => l.Fields[0] == "기록ID");
        Assert.False(Directory.EnumerateFiles(Pending, "*", SearchOption.AllDirectories).Any());
        Assert.Equal(2, PublicQueries.List(log, second.At).Count);
    }

    [Fact]
    public void NAS_쓰기에_실패하면_잠시_NAS를_건너뛰고_바로_이_PC에_둔다()
    {
        Directory.CreateDirectory(_tmp);
        File.WriteAllText(Nas, "막힘");
        var log = new QueryLog(Nas, Pending, background: false);   // 기본 2분
        Assert.False(log.WriteNow(PublicQueries.Writes(Query(new DateTime(2026, 11, 25, 9, 0, 0)), "{}")));
        File.Delete(Nas);
        // NAS가 돌아왔어도 2분 안에는 다시 기다리지 않는다 — 끊긴 드라이브는 한 번에 1분 가까이 멈춘다.
        Assert.False(log.WriteNow(PublicQueries.Writes(Query(new DateTime(2026, 11, 25, 9, 1, 0)), "{}")));
        Assert.Equal(2, PublicQueries.List(log, new DateTime(2026, 11, 25)).Count);
    }

    [Theory]
    [InlineData("101", "동", "101동")]
    [InlineData("신관", "동", "신관")]
    [InlineData("지하1", "층", "지하1층")]
    [InlineData("2층", "층", "2층")]
    [InlineData("", "호", "")]
    public void 동_층_호는_숫자로_끝날_때만_단위를_붙인다(string s, string suffix, string expected) =>
        Assert.Equal(expected, PublicQueries.Unit(s, suffix));

    [Fact]
    public void CSV는_따옴표_쉼표_줄바꿈이_든_칸도_되읽힌다()
    {
        var line = QueryLog.CsvLine(new[] { "a,b", "그는 \"허가\"", "줄\n바꿈" });
        Assert.Equal(new[] { "a,b", "그는 \"허가\"", "줄 / 바꿈" }, QueryLog.SplitCsv(line));
    }

    [Fact]
    public void 건축사_조회는_이_PC에_남고_같은_항목을_고쳐_쓰며_NAS_사본은_PC별_폴더로_간다()
    {
        var log = new QueryLog(Nas, Pending, background: false);
        var store = new HistoryStore(Path.Combine(_tmp, "history"), () => log, "DESKTOP-A", "user");
        var t0 = new DateTime(2026, 11, 25, 14, 0, 0);
        var snap = JsonSerializer.Serialize(new { project = new { lookedUpAddress = "대전광역시 유성구 둔곡동 1" } });

        var m1 = store.Save(null, "대전광역시 유성구 둔곡동 1", "신축", "둔곡 공장", false, snap, t0);
        var m2 = store.Save(m1.Id, "다른 주소", "신축", "둔곡 공장", true, snap, t0.AddMinutes(20));
        Assert.Equal(m1.Id, m2.Id);
        Assert.Equal("대전광역시 유성구 둔곡동 1", m2.Address);   // 주소는 처음 남길 때 정해진다
        Assert.True(m2.HasResult);
        Assert.Equal("2026-11-25 14:00:00", m2.CreatedAt);

        var m3 = store.Save("잘못된-id", "서울특별시 마포구 동교동 1", "용도변경", "", false, snap, t0.AddHours(1));
        Assert.NotEqual(m1.Id, m3.Id);
        Assert.Equal(new[] { m3.Id, m1.Id }, store.List().Select(m => m.Id));   // 최근 것부터
        Assert.Equal(snap, store.Load(m1.Id));
        Assert.Null(store.Load("..\\settings"));

        // NAS 사본 — 뒤에서 쓰므로 여기서는 같은 쓰기를 바로 만들어 본다.
        var writes = store.MirrorWrites(m1, snap, isNew: true);
        Assert.Contains(writes, w => w.RelativePath.StartsWith(Path.Combine(QueryLog.ArchitectFolder, "DESKTOP-A", "2026-11")) && w.Content!.Contains("\"snapshot\""));
        Assert.Contains(writes, w => w.CsvRow is not null);
        Assert.DoesNotContain(store.MirrorWrites(m2, snap, isNew: false), w => w.CsvRow is not null);   // 목록 줄은 처음 한 번만
        Assert.True(log.WriteNow(writes));
        var mirrored = Directory.EnumerateFiles(Path.Combine(Nas, QueryLog.ArchitectFolder, "DESKTOP-A", "2026-11"), "*.json").Single();
        using var doc = JsonDocument.Parse(File.ReadAllText(mirrored));
        Assert.Equal("DESKTOP-A", doc.RootElement.GetProperty("meta").GetProperty("pc").GetString());
    }

    [Theory]
    [InlineData("20261125-153012-345", true)]
    [InlineData("20261125-153012-345-agent", true)]
    [InlineData("20261125-153012-345-../x", false)]
    [InlineData("", false)]
    public void 기록_ID_모양(string id, bool ok) => Assert.Equal(ok, QueryLog.IsId(id));
}

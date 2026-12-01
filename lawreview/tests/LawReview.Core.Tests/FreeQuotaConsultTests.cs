using System.Text.Json;
using LawReview.Core.Entry;
using LawReview.Core.History;

namespace LawReview.Core.Tests;

/// <summary>
/// 11-29 단계 화면: 개인 무료 확인(IP당 주소 2곳) · 등록 건축사 목록 · 상담 신청 기록.
/// </summary>
public sealed class FreeQuotaConsultTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"lawreview-free-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void 개인_무료는_IP당_주소_2곳_같은_주소는_다시_세지_않는다()
    {
        var q = new FreeQuota(Path.Combine(_dir, "quota.json"));
        const string ip = "203.0.113.7";
        Assert.True(q.Allows(ip, "서울특별시 마포구 동교동 153-8"));
        Assert.Equal(1, q.Add(ip, "서울특별시 마포구 동교동 153-8"));
        Assert.Equal(1, q.Add(ip, "서울특별시마포구 동교동153-8"));     // 띄어쓰기는 보지 않는다 — 같은 주소
        Assert.Equal(2, q.Add(ip, "서울특별시 마포구 동교동 147-1"));
        Assert.False(q.Allows(ip, "서울특별시 중구 태평로1가 31"));     // 세 번째 주소는 막힘
        Assert.True(q.Allows(ip, "서울특별시 마포구 동교동 153-8"));    // 이미 본 주소는 다시 볼 수 있다
        Assert.True(q.Allows("198.51.100.2", "서울특별시 중구 태평로1가 31"));   // 다른 IP는 따로 센다
        Assert.Equal(2, new FreeQuota(Path.Combine(_dir, "quota.json")).Used(ip));   // 파일에 남는다
    }

    [Fact]
    public void 무료_횟수_파일에는_IP를_그대로_남기지_않는다()
    {
        var path = Path.Combine(_dir, "quota.json");
        new FreeQuota(path).Add("203.0.113.7", "서울특별시 마포구 동교동 153-8");
        var text = File.ReadAllText(path);
        Assert.DoesNotContain("203.0.113.7", text);
        Assert.Contains("Salt", text);
    }

    [Fact]
    public void 망을_바꿔도_같은_브라우저면_시크릿_창이어도_같은_IP면_같이_센다()
    {
        var q = new FreeQuota(Path.Combine(_dir, "quota.json"));
        const string device = "0123456789ABCDEF0123456789ABCDEF";
        q.Add("203.0.113.7", "서울특별시 마포구 동교동 153-8", device);
        q.Add("203.0.113.7", "서울특별시 마포구 동교동 147-1", device);
        // 와이파이 → LTE(IP가 바뀜) — 브라우저 표식이 같아 막힌다
        Assert.False(q.Allows("198.51.100.2", "서울특별시 중구 태평로1가 31", device));
        Assert.Equal(2, q.Used("198.51.100.2", device));
        // 시크릿 창(표식 없음 · 새 표식) — IP가 같아 막힌다
        Assert.False(q.Allows("203.0.113.7", "서울특별시 중구 태평로1가 31", "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"));
        Assert.False(q.Allows("203.0.113.7", "서울특별시 중구 태평로1가 31"));
        // 이미 본 주소는 어느 쪽으로 와도 다시 볼 수 있다
        Assert.True(q.Allows("198.51.100.2", "서울특별시 마포구 동교동 153-8", device));
        // IP도 표식도 다른 사람은 따로
        Assert.True(q.Allows("192.0.2.1", "서울특별시 중구 태평로1가 31", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"));
    }

    [Fact]
    public void IPv6은_앞_64비트로_센다()
    {
        // 휴대폰은 뒤쪽 64비트(개인정보 보호 주소)를 자주 바꾼다 — 같은 가입자 망이면 같은 사람
        Assert.Equal(FreeQuota.IpKey("2001:db8:1:2:aaaa::1"), FreeQuota.IpKey("2001:db8:1:2:bbbb:cccc:dddd:eeee"));
        Assert.NotEqual(FreeQuota.IpKey("2001:db8:1:2::1"), FreeQuota.IpKey("2001:db8:1:3::1"));
        Assert.Equal("203.0.113.7", FreeQuota.IpKey("::ffff:203.0.113.7"));
        var q = new FreeQuota(Path.Combine(_dir, "quota.json"));
        q.Add("2001:db8:1:2::10", "가");
        q.Add("2001:db8:1:2::20", "나");
        Assert.False(q.Allows("2001:db8:1:2::30", "다"));
    }

    [Theory]
    [InlineData("http://pf.kakao.com/_xAbCd", "https://pf.kakao.com/_xAbCd/chat")]
    [InlineData("https://pf.kakao.com/_xAbCd/", "https://pf.kakao.com/_xAbCd/chat")]
    [InlineData("pf.kakao.com/_xAbCd/chat", "https://pf.kakao.com/_xAbCd/chat")]
    [InlineData("https://example.com/_xAbCd", "")]          // 카카오톡 채널 주소가 아니면 쓰지 않는다
    [InlineData("", "")]
    public void 카카오톡_채널_대화창_주소(string url, string expected) =>
        Assert.Equal(expected, RegisteredArchitect.ChatUrlOf(url));

    [Fact]
    public void 기본_등록_건축사는_김주영_백보미_두_분이고_백보미_건축사는_카카오톡_채널로_이어진다()
    {
        var list = RegisteredArchitects.Defaults;
        Assert.Equal(new[] { "김주영 건축사", "백보미 건축사" }, list.Select(a => a.Name));
        Assert.Equal(new[] { "010-3385-1213", "010-8512-0546" }, list.Select(a => a.Phone));
        Assert.Equal("", list[0].KakaoChatUrl);                                   // 김주영 건축사 — 신청서로
        Assert.Equal("https://pf.kakao.com/_WYxgsX/chat", list[1].KakaoChatUrl);
        Assert.DoesNotContain(list, a => a.Name.Contains("미유헌종합건축사사무소"));   // 사무소 한 곳 카드는 없앤다
    }

    [Theory]
    [InlineData("203.0.113.7", "1.1.1.1, 198.51.100.9", "127.0.0.1", "203.0.113.7")]   // 터널 머리글이 먼저
    [InlineData("", "1.1.1.1, 198.51.100.9", "127.0.0.1", "198.51.100.9")]            // 앞쪽은 꾸밀 수 있어 마지막 값
    [InlineData("", "", "127.0.0.1", "127.0.0.1")]
    public void 요청한_사람의_IP(string cf, string xff, string remote, string expected) =>
        Assert.Equal(expected, FreeQuota.ClientIp(cf, xff, remote));

    [Fact]
    public void 등록_건축사_파일이_없거나_깨지면_기본_등록_건축사()
    {
        Assert.Equal(RegisteredArchitects.Defaults, RegisteredArchitects.Load(Path.Combine(_dir, "없음.json")));
        Directory.CreateDirectory(_dir);
        var broken = Path.Combine(_dir, "broken.json");
        File.WriteAllText(broken, "{ 깨진");
        Assert.Equal(new[] { "kim-juyoung", "baek-bomi" }, RegisteredArchitects.Load(broken).Select(x => x.Id));
    }

    [Fact]
    public void 등록_건축사_파일이_있으면_그_목록()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "architects.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new[]
        {
            new { id = "a1", name = "가 건축사사무소", region = "서울" },
            new { id = "", name = "아이디 없음", region = "" },
        }));
        var list = RegisteredArchitects.Load(path);
        Assert.Equal("가 건축사사무소", Assert.Single(list).Name);
    }

    [Fact]
    public void 상담_신청은_상담신청_폴더에_JSON과_목록_CSV()
    {
        var nas = Path.Combine(_dir, "nas");
        var log = new QueryLog(nas, Path.Combine(_dir, "pending"), background: false);
        var at = new DateTime(2026, 11, 29, 12, 0, 0);
        var c = new ConsultRequest(QueryLog.NewId(at, "consult"), at, "agent", "miyouhun", "미유헌종합건축사사무소",
            "홍길동", "010-0000-0000", "평일 오후", "상담 내용", "서울특별시 마포구 동교동 153-8", "신축", "사무소", "330",
            "사무소 가능 — 가능·없음 2");
        Assert.True(log.WriteNow(Consultations.Writes(c)));
        var month = Path.Combine(nas, Consultations.Folder, "2026-11");
        var json = Assert.Single(Directory.GetFiles(month, "*.json"));
        Assert.Contains("미유헌종합건축사사무소", Path.GetFileName(json));
        Assert.Contains("\"who\": \"중개사\"", File.ReadAllText(json));
        var rows = QueryLog.ReadCsvLines(Path.Combine(month, "상담목록_2026-11.csv"));
        Assert.Equal(Consultations.Header, rows[0].Fields);
        Assert.Equal("010-0000-0000", rows[1].Fields[5]);
        // 조회 기록(건축주_중개사) 폴더와 섞이지 않는다 — 연락처가 들어 있어서
        Assert.False(Directory.Exists(Path.Combine(nas, QueryLog.PublicFolder)));

        // 카카오톡 채널로 이어진 신청 — 목록 칸 수는 그대로, 입구 칸에 표시
        var k = c with { Id = QueryLog.NewId(at.AddMinutes(1), "consult"), At = at.AddMinutes(1), Phone = "", Name = "", Via = "kakao" };
        Assert.True(log.WriteNow(Consultations.Writes(k)));
        rows = QueryLog.ReadCsvLines(Path.Combine(month, "상담목록_2026-11.csv"));
        Assert.Equal(Consultations.Header.Length, rows[2].Fields.Count);
        Assert.Equal("중개사 · 카카오톡", rows[2].Fields[2]);
    }

    [Fact]
    public void 개인_입구_이름()
    {
        var q = new PublicQuery("id", DateTime.Now, "owner", "신축", "", "", "", "", "", "", "", "");
        Assert.Equal("개인", q.Who);
        Assert.Equal("중개사", (q with { Entry = "agent" }).Who);
    }
}

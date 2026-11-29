using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LawReview.Core.Entry;

/// <summary>
/// 무료 확인 — 한 사람에 주소 2곳(11-29 사용자 지시: "개인은 IP를 따다가 2회만 무료").
///
/// <para><b>누구를 한 사람으로 보나</b>(11-29 둘째 지시 "개인 2회 제한은 IP로 막을 방법이 없을까?"): 접속 IP와 브라우저 표식(쿠키) 두 가지로 센다.
/// 둘 중 하나라도 2곳을 다 썼으면 막는다 — 망을 바꿔도(와이파이 ↔ LTE) 같은 브라우저면, 시크릿 창으로 바꿔도 같은 IP면 걸린다.
/// IPv6은 앞 64비트(가입자 한 곳)만 본다 — 휴대폰은 뒤쪽 64비트를 하루에도 몇 번씩 바꾼다.
/// 중개사 화면도 로그인(월 구독 계정)이 생기기 전까지는 같이 센다 — 주소만 바꿔 /agent로 들어가 피하지 못하게.</para>
///
/// <para>세는 단위는 <b>주소</b>다 — 같은 주소에서 용도·면적만 바꿔 다시 확인하는 것은 한 번으로 본다(조회 결과를 고쳐 보는 일까지 막지 않게).
/// 확인에 성공한 주소만 센다(주소를 못 찾은 조회는 세지 않음).</para>
///
/// <para>IP는 그대로 남기지 않는다 — 이 서버에서만 쓰는 소금(처음 한 번 만들어 같은 파일에 둠)과 함께 SHA-256을 내 앞 16자만 쓴다.
/// 조회 기록에는 IP를 남기지 않는다(platform-plan.md "배포 때 바꿀 것" 4항).</para>
/// </summary>
public sealed class FreeQuota(string path)
{
    public const int Max = 2;

    private static readonly object Gate = new();
    public static FreeQuota Shared { get; } = new(Path.Combine(DataLocation.Root, "free", "quota.json"));

    private sealed class Store
    {
        public string Salt { get; set; } = "";
        public Dictionary<string, List<string>> Ips { get; set; } = new();
        public Dictionary<string, List<string>> Devices { get; set; } = new();
    }

    /// <summary>주소 비교 키 — 띄어쓰기를 뺀다(질의 횟수와 같은 방식).</summary>
    public static string AddressKey(string address) => Regex.Replace(address ?? "", @"\s+", "");

    /// <summary>IP 비교 키 — IPv4는 그대로, IPv6은 앞 64비트만(IPv4를 감싼 IPv6은 IPv4로).</summary>
    public static string IpKey(string ip)
    {
        ip = (ip ?? "").Trim();
        if (!IPAddress.TryParse(ip, out var a)) return ip;
        if (a.IsIPv4MappedToIPv6) return a.MapToIPv4().ToString();
        if (a.AddressFamily == AddressFamily.InterNetworkV6) return Convert.ToHexString(a.GetAddressBytes(), 0, 8) + "/64";
        return a.ToString();
    }

    /// <summary>이 사람(IP · 브라우저 표식)이 이미 확인한 주소 수 — 둘 중 많은 쪽.</summary>
    public int Used(string ip, string? device = null)
    {
        lock (Gate)
        {
            var s = Load();
            return Lists(s, ip, device, create: false).Select(l => l.Count).DefaultIfEmpty(0).Max();
        }
    }

    /// <summary>이 주소를 확인해도 되는지 — IP · 브라우저 표식 각각에서 이미 본 주소이거나 남은 횟수가 있어야 된다.</summary>
    public bool Allows(string ip, string address, string? device = null)
    {
        lock (Gate)
        {
            var s = Load();
            var a = AddressKey(address);
            return Lists(s, ip, device, create: false).All(l => l.Contains(a) || l.Count < Max);
        }
    }

    /// <summary>확인한 주소를 센다(이미 센 주소면 그대로). 돌려주는 값 = 센 뒤의 주소 수(IP · 표식 중 많은 쪽).</summary>
    public int Add(string ip, string address, string? device = null)
    {
        lock (Gate)
        {
            var s = Load();
            var a = AddressKey(address);
            var lists = Lists(s, ip, device, create: true);
            foreach (var l in lists)
                if (a.Length > 0 && !l.Contains(a)) l.Add(a);
            Save(s);
            return lists.Max(l => l.Count);
        }
    }

    private static List<List<string>> Lists(Store s, string ip, string? device, bool create)
    {
        var lists = new List<List<string>>();
        void Take(Dictionary<string, List<string>> d, string key)
        {
            if (d.TryGetValue(key, out var l)) lists.Add(l);
            else if (create) { d[key] = l = new List<string>(); lists.Add(l); }
        }
        Take(s.Ips, Hash(s, IpKey(ip)));
        if (!string.IsNullOrWhiteSpace(device)) Take(s.Devices, Hash(s, "device|" + device.Trim()));
        return lists;
    }

    private static string Hash(Store s, string ip)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(s.Salt + "|" + (ip ?? "").Trim()));
        return Convert.ToHexString(bytes)[..16];
    }

    private Store Load()
    {
        Store? s = null;
        try { if (File.Exists(path)) s = JsonSerializer.Deserialize<Store>(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { s = null; }
        s ??= new Store();
        if (s.Salt.Length == 0)
        {
            s.Salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            Save(s);
        }
        return s;
    }

    private void Save(Store s)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(s));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 저장이 안 되면 이번 서버 실행 동안만 센다(다음 Load에서 새로 시작) — 확인 응답은 막지 않는다.
        }
    }

    /// <summary>
    /// 요청한 사람의 IP. 공개 서버는 127.0.0.1에만 묶여 있고 터널(Cloudflare 등)을 거쳐 들어오므로, 터널이 붙이는 머리글을 먼저 본다:
    /// CF-Connecting-IP → X-Forwarded-For의 마지막 값(터널이 덧붙인 값 — 앞쪽은 보낸 사람이 꾸밀 수 있다) → 연결 주소.
    /// </summary>
    public static string ClientIp(string? cfConnectingIp, string? forwardedFor, string? remote)
    {
        if (!string.IsNullOrWhiteSpace(cfConnectingIp)) return cfConnectingIp.Trim();
        if (!string.IsNullOrWhiteSpace(forwardedFor))
        {
            var last = forwardedFor.Split(',').Select(x => x.Trim()).LastOrDefault(x => x.Length > 0);
            if (last is not null) return last;
        }
        return (remote ?? "").Trim();
    }
}

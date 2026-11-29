using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LawReview.Core.Entry;

/// <summary>
/// 개인 입구 무료 확인 — IP 하나에 주소 2곳(11-29 사용자 지시: "개인은 IP를 따다가 2회만 무료", 중개사는 월 구독이라 세지 않음).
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
    }

    /// <summary>주소 비교 키 — 띄어쓰기를 뺀다(질의 횟수와 같은 방식).</summary>
    public static string AddressKey(string address) => Regex.Replace(address ?? "", @"\s+", "");

    /// <summary>이 IP가 이미 확인한 주소 수.</summary>
    public int Used(string ip)
    {
        lock (Gate)
        {
            var s = Load();
            return s.Ips.TryGetValue(Hash(s, ip), out var list) ? list.Count : 0;
        }
    }

    /// <summary>이 주소를 확인해도 되는지 — 이미 본 주소이거나 남은 횟수가 있으면 된다.</summary>
    public bool Allows(string ip, string address)
    {
        lock (Gate)
        {
            var s = Load();
            if (!s.Ips.TryGetValue(Hash(s, ip), out var list)) return true;
            return list.Contains(AddressKey(address)) || list.Count < Max;
        }
    }

    /// <summary>확인한 주소를 센다(이미 센 주소면 그대로). 돌려주는 값 = 센 뒤의 주소 수.</summary>
    public int Add(string ip, string address)
    {
        lock (Gate)
        {
            var s = Load();
            var key = Hash(s, ip);
            if (!s.Ips.TryGetValue(key, out var list)) s.Ips[key] = list = new List<string>();
            var a = AddressKey(address);
            if (a.Length > 0 && !list.Contains(a)) list.Add(a);
            Save(s);
            return list.Count;
        }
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

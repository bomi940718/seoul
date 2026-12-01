using System.Text.Json;
using LawReview.Core.History;

namespace LawReview.Core.Entry;

/// <summary>상담을 받는 등록 건축사 한 곳 — 개인·중개사 화면 맨 아래 「건축사에게 상담 받기」에서 고른다.</summary>
/// <param name="Kakao">카카오톡 채널 이름(화면에 보이는 글자).</param>
/// <param name="KakaoUrl">
/// 카카오톡 채널 주소(<c>https://pf.kakao.com/_…</c> — 채널 QR이 가리키는 주소). 있으면 상담 신청이 그 채널 1:1 대화창으로 이어진다
/// (11-29 사용자 지시 "상담 신청 알림은 카카오톡 채널로") — 신청한 사람이 대화창에 확인 결과를 붙여 보내면 채널 관리자 앱에 알림이 온다.
/// </param>
public sealed record RegisteredArchitect(
    string Id, string Name, string Region = "", string Intro = "",
    string Phone = "", string Email = "", string Kakao = "", string Instagram = "", string Address = "", string KakaoUrl = "")
{
    /// <summary>채널 1:1 대화창 주소 — pf.kakao.com 채널 주소만 받는다(다른 주소는 빈칸).</summary>
    public string KakaoChatUrl => ChatUrlOf(KakaoUrl);

    public static string ChatUrlOf(string? url)
    {
        var m = System.Text.RegularExpressions.Regex.Match((url ?? "").Trim(), @"^(?:https?://)?pf.kakao.com/(_[A-Za-z0-9]+)(?:/chat)?/?$");
        return m.Success ? $"https://pf.kakao.com/{m.Groups[1].Value}/chat" : "";
    }
}

/// <summary>
/// 등록 건축사 목록(11-29 사용자 지시: "법규검토가 끝나면 최하단에 문의하기 → 등록 건축사 선택 → 상담 연결").
/// <c>%APPDATA%\LawReview\architects.json</c>(배열)이 있으면 그것을, 없으면 기본 등록 건축사(Defaults)를 쓴다.
/// 건축사를 늘릴 때는 그 파일만 고치면 된다(다시 빌드하지 않음).
/// </summary>
public static class RegisteredArchitects
{
    /// <summary>
    /// 기본 등록 건축사(11-29 사용자 지시: "등록건축사는 현재 김주영 / 010-3385-1213, 백보미 / 010-8512-0546 두 개만" — 사무소 한 곳 카드는 없앤다).
    /// 백보미 건축사는 미유헌 카카오톡 채널(채널 QR 11-29, 1:1 채팅 켜짐 확인)로 상담이 이어지고, 김주영 건축사는 채널이 없어 신청서(전화번호)로 받는다.
    /// </summary>
    public static readonly IReadOnlyList<RegisteredArchitect> Defaults = new[]
    {
        new RegisteredArchitect("kim-juyoung", "김주영 건축사", Phone: "010-3385-1213"),
        new RegisteredArchitect("baek-bomi", "백보미 건축사", Phone: "010-8512-0546", Kakao: "미유헌건축", KakaoUrl: "https://pf.kakao.com/_WYxgsX"),
    };

    public static string FilePath => Path.Combine(DataLocation.Root, "architects.json");

    public static IReadOnlyList<RegisteredArchitect> Load(string? path = null)
    {
        path ??= FilePath;
        try
        {
            if (File.Exists(path)
                && JsonSerializer.Deserialize<List<RegisteredArchitect>>(File.ReadAllText(path), QueryLog.JsonOptions) is { Count: > 0 } list)
                return list.Where(a => !string.IsNullOrWhiteSpace(a.Id) && !string.IsNullOrWhiteSpace(a.Name)).ToList();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // 파일이 깨졌으면 기본 목록 — 상담 칸이 비지 않게.
        }
        return Defaults;
    }
}

/// <summary>상담 신청 한 건. Summary = 신청한 사람 화면에 보였던 확인 결과 요약(주소·공사·용도·결과 건수).</summary>
public sealed record ConsultRequest(
    string Id, DateTime At, string Entry, string ArchitectId, string ArchitectName,
    string Name, string Phone, string When, string Message,
    string Address, string Work, string Use, string Area, string Summary, string Via = "");

/// <summary>
/// 상담 신청 기록 — 조회 기록과 같은 기록기(<see cref="QueryLog"/>, NAS → 끊기면 이 PC 대기 폴더)로
/// <c>{root}\상담신청\yyyy-MM\</c>에 한 건당 JSON + 달별 목록 CSV. 연락처가 들어 있어 조회 기록(건축주_중개사)과 폴더를 나눴다.
/// </summary>
public static class Consultations
{
    public const string Folder = "상담신청";

    public static readonly string[] Header =
        { "신청ID", "시각", "입구", "건축사", "이름", "연락처", "연락 시간", "주소", "공사", "용도", "면적(㎡)", "확인 결과", "상담 내용", "기록 파일" };

    public static string Who(string entry) => entry == "agent" ? "중개사" : entry == "owner" ? "개인" : entry;

    /// <summary>목록 CSV 「입구」 칸 — 카카오톡 채널로 이어진 신청은 표시를 붙인다(목록 칸 수는 그대로 — 지난 달 목록과 맞게).</summary>
    public static string WhoVia(ConsultRequest c) => Who(c.Entry) + (c.Via == "kakao" ? " · 카카오톡" : "");

    public static QueryLog.Write[] Writes(ConsultRequest c)
    {
        var month = c.At.ToString("yyyy-MM");
        var file = $"{c.Id}_{QueryLog.SafeName(c.ArchitectName)}_{QueryLog.SafeName(c.Address.Length > 0 ? c.Address : "주소없음")}.json";
        var json = JsonSerializer.Serialize(new
        {
            id = c.Id, at = c.At.ToString("yyyy-MM-dd HH:mm:ss"), entry = c.Entry, who = Who(c.Entry),
            architect = new { id = c.ArchitectId, name = c.ArchitectName },
            name = c.Name, phone = c.Phone, when = c.When, message = c.Message,
            address = c.Address, work = c.Work, use = c.Use, area = c.Area, summary = c.Summary,
            via = c.Via == "kakao" ? "카카오톡 채널" : "신청서",
        }, QueryLog.JsonOptions);
        return new[]
        {
            new QueryLog.Write(Path.Combine(Folder, month, file), json),
            new QueryLog.Write(Path.Combine(Folder, month, $"상담목록_{month}.csv"), CsvHeader: Header, CsvRow: new[]
            {
                c.Id, c.At.ToString("yyyy-MM-dd HH:mm:ss"), WhoVia(c), c.ArchitectName, c.Name, c.Phone, c.When,
                c.Address, c.Work, c.Use, c.Area, c.Summary, c.Message, file,
            }),
        };
    }
}

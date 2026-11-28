namespace LawReview.Web;

/// <summary>
/// 공개 입구 「일시 점검」 상태(11-28 사용자 지시: "건축물대장 서버 미응답 시, 웹사이트 일시점검으로 화면 변경").
/// 조회 중 건축물대장(건축HUB)·토지이용계획(VWorld) 서버가 응답하지 않으면 몇 분 동안 점검 상태로 둔다 —
/// 그동안 처음·건축주·중개사 화면은 입력 대신 점검 화면을 보인다. 정해진 시간이 지나거나 조회가 한 번 성공하면 풀린다.
/// 잘못된 결과(대장 없이 판정)를 내보내지 않는 것이 목적이다.
/// </summary>
public static class PublicStatus
{
    /// <summary>점검 화면을 보이는 시간 — 건축HUB 503은 대개 몇 분 안에 풀린다(2026-11-16 실측).</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromMinutes(3);

    private static readonly object Gate = new();
    private static DateTime _until = DateTime.MinValue;
    private static string _what = "";

    /// <summary>서버 하나가 응답하지 않았다 — 지금부터 <see cref="Hold"/> 동안 점검.</summary>
    public static void Mark(string what)
    {
        lock (Gate) { _until = DateTime.Now + Hold; _what = what; }
    }

    /// <summary>조회가 끝까지 됐다 — 점검을 푼다.</summary>
    public static void Clear()
    {
        lock (Gate) _until = DateTime.MinValue;
    }

    /// <summary>(점검 중인가, 응답하지 않은 서버, 풀리는 시각).</summary>
    public static (bool Active, string What, DateTime Until) Now()
    {
        lock (Gate) return (DateTime.Now < _until, _what, _until);
    }

    public static string Message(string what) =>
        $"{what} 서버가 응답하지 않아 잠시 점검 중입니다. 몇 분 뒤 다시 시도해 주세요.";
}

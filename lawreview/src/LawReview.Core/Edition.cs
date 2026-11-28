namespace LawReview.Core;

/// <summary>
/// 관리자판 / 사용자판(7단계) — 빌드할 때 정한다(<c>-p:LawReviewEdition=user</c> → USER_EDITION). 설정 파일로는 바꿀 수 없다.
///  · 관리자판(사용자 본인 PC): 전부 — 건축주·중개사 조회 기록 보기, 「모든 PC」, NAS 조회 기록 쓰기.
///  · 사용자판(협력사 배포 exe): 건축사 화면과 그 PC의 「이전 조회」만. NAS 기록·건축주·중개사 기록 보기·관리자 사이드바가 없다.
/// 공개 모드(건축주·중개사 입구만)는 판과 따로 — 공개 화면에는 어느 판이든 관리자 화면 조각이 나가지 않는다.
/// </summary>
public static class Edition
{
#if USER_EDITION
    public const bool IsAdmin = false;
#else
    public const bool IsAdmin = true;
#endif

    public static string Name => IsAdmin ? "관리자판" : "사용자판";
}

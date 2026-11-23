using LawReview.Core.Models;
using LawReview.Core.Review;

namespace LawReview.Core.Ai;

/// <summary>
/// 정성 항목의 "적용/해당없음" 판정자.
/// 조문 원문을 옮겨 쓰는 일은 하지 않는다 — 원문은 항상 법제처 API에서 오고,
/// 판정자는 이 프로젝트에 해당 조문이 적용되는지 여부와 사유만 답한다.
/// </summary>
public interface IJudgmentProvider
{
    Task<Judgment> JudgeAsync(ChecklistItem item, IReadOnlyList<CitedArticle> articles,
        ProjectInput project, CancellationToken ct = default);
}

/// <summary>판정 결과.</summary>
/// <param name="Quote">
/// 판정의 근거가 된 조문 원문 문구(AI가 원문에서 그대로 옮긴 것). 엔진이 이 문구가 실제 인용 조문에 있는지 확인하고,
/// 없으면 판정을 버린다 — 원문에 없는 기준으로 판정하지 못하게 하는 장치(대원칙 2).
/// </param>
public sealed record Judgment(Applicability Applicability, string Reason, string? Quote = null);

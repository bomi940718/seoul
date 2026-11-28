using System.Text.RegularExpressions;
using LawReview.Core.LawApi;

namespace LawReview.Core.Review;

/// <summary>한국건축규정 조항 하나가 이 지번·이 건물과 어떻게 이어지는지 — 모두 원문 이름이 같은지로만 정한다.</summary>
public enum CodeStatus
{
    /// <summary>조항 제목·체크항목에 나온 지역·지구가 이 지번 토지이용계획에 있다.</summary>
    ZonePresent,
    /// <summary>조항 제목·체크항목에 나온 지역·지구가 이 지번 토지이용계획에 없다 → 해당 없음.</summary>
    ZoneAbsent,
    /// <summary>개별용도 시설기준의 용도가 이 건물 용도(건축법 시행령 별표 1 호)다.</summary>
    UsePresent,
    /// <summary>개별용도 시설기준의 용도가 이 건물 용도가 아니다 → 해당 없음.</summary>
    UseAbsent,
    /// <summary>검토서 체크리스트가 같은 법령·같은 조문을 인용해 검토한다.</summary>
    Reviewed,
    /// <summary>조항 제목엔 지역·지구 이름이 없지만, 같은 법률이 근거인 지역·지구가 이 지번에 있다.</summary>
    SameLawZone,
    /// <summary>원문 이름으로 가를 수 없다 — 별표 2 체크항목을 건축사가 본다.</summary>
    Other,
}

/// <param name="ReviewedBy">같은 조문을 인용하는 체크리스트 항목(id, 제목)</param>
public sealed record CodeMatch(CodeProvision Provision, CodeStatus Status, string Reason,
    IReadOnlyList<string> ZonesPresent, IReadOnlyList<string> ZonesAbsent, IReadOnlyList<ZoneLaw> SameLawZones,
    IReadOnlyList<(string Id, string Title)> ReviewedBy);

public static class BuildingCodeMatch
{
    /// <summary>
    /// 조항마다 상태를 정한다.
    /// <paramref name="siteZones"/> = 토지이용계획 지역·지구 이름, <paramref name="uses"/> = 이 건물 용도(별표 1 호 이름),
    /// <paramref name="allUses"/> = 현행 별표 1 호 이름 전부(개별용도 이름이 현행 호 이름과 맞을 때만 "용도 아님"이라 한다).
    /// </summary>
    public static IReadOnlyList<CodeMatch> Match(BuildingCode code, ZoneLaws zoneLaws, IReadOnlyList<string> siteZones,
        IReadOnlyList<string> uses, IReadOnlyList<string> allUses, IReadOnlyList<ChecklistItem> checklist)
    {
        var site = siteZones.Select(ZoneKey).Where(k => k.Length > 0).ToHashSet();
        var useKeys = uses.Select(BuildingCode.Squeeze).Where(k => k.Length > 0).ToList();
        var allUseKeys = allUses.Select(BuildingCode.Squeeze).Where(k => k.Length > 0).ToList();
        var cited = checklist
            .SelectMany(i => i.Basis.Where(b => b.Target == LawTarget.Law && b.Article is { Length: > 0 })
                .Select(b => (Item: i, Law: BuildingCode.Squeeze(b.LawName), Article: b.Article!)))
            .ToList();
        // 이 지번 지역·지구 중 목록에서 근거 법률을 찾은 것
        var siteRows = siteZones.SelectMany(z => zoneLaws.Find(StripNote(z))).ToList();
        // "같은 법률" 표시는 다른 법령의 지역·지구만(국토계획법 지역·지구는 어느 땅에나 있고 설계개요·용도지역·지구단위계획 줄이 다룬다).
        var siteLaws = siteRows.Where(z => !ZoneLaws.IsPlanningAct(z)).ToList();

        var list = new List<CodeMatch>();
        foreach (var p in code.Provisions)
        {
            var names = ZoneNames(p, zoneLaws);
            var present = names.Where(n => site.Contains(ZoneKey(n))).ToList();
            // 확인서는 아래 단계 이름만 적기도 한다(“상대보호구역”만 있고 “교육환경보호구역”은 없음 — 근거 제8조제1항제2호 ⊂ 제8조).
            // 같은 법률·같은 조가 근거인 지역·지구가 이 지번에 있으면 "없음"이라 하지 않는다 — 같은 법률 지역·지구로 둔다.
            var related = names.Where(n => !site.Contains(ZoneKey(n)))
                .SelectMany(n => siteRows.Where(s => zoneLaws.Find(n).Any(z => SameArticle(z, s))).Select(s => s.Zone))
                .Distinct().ToList();
            var absent = names.Where(n => !site.Contains(ZoneKey(n))
                                          && !siteRows.Any(s => zoneLaws.Find(n).Any(z => SameArticle(z, s)))).ToList();
            var reviewed = p.Article is null ? new List<(string, string)>()
                : cited.Where(c => c.Law == BuildingCode.Squeeze(p.LawName) && c.Article == p.Article)
                    .Select(c => (c.Item.Id, c.Item.Title)).Distinct().ToList();
            var sameLaw = siteLaws.Where(z => ZoneLaws.SameLaw(z.LawName, p.LawName)).ToList();

            CodeStatus status;
            string reason;
            if (present.Count > 0)
                (status, reason) = (CodeStatus.ZonePresent, $"이 지번 지역·지구: {string.Join(", ", present)}");
            else if (related.Count > 0)
                (status, reason) = (CodeStatus.SameLawZone,
                    $"같은 법률·같은 조가 근거인 지역·지구가 이 지번에 있음: {string.Join(", ", related)} (조항 이름: {string.Join(", ", names)})");
            else if (absent.Count > 0)
                (status, reason) = (CodeStatus.ZoneAbsent, $"토지이용계획에 없음: {string.Join(", ", absent)}");
            else if (p.Use is { Length: > 0 } use && allUseKeys.Any(k => k.Contains(BuildingCode.Squeeze(use), StringComparison.Ordinal)))
            {
                var mine = uses.Where(u => BuildingCode.Squeeze(u).Contains(BuildingCode.Squeeze(use), StringComparison.Ordinal)).ToList();
                (status, reason) = mine.Count > 0
                    ? (CodeStatus.UsePresent, $"이 건물 용도: {string.Join(", ", mine.Distinct())}")
                    : (CodeStatus.UseAbsent, uses.Count > 0 ? $"이 건물 용도({string.Join(", ", uses.Distinct())})가 아님" : "용도 입력 없음");
                if (uses.Count == 0) status = CodeStatus.Other;
            }
            else if (reviewed.Count > 0)
                (status, reason) = (CodeStatus.Reviewed, $"검토서 「{string.Join("」·「", reviewed.Select(r => r.Item2))}」 줄");
            else if (sameLaw.Count > 0 && p.Use is null)   // 개별용도 시설기준 줄은 용도로만 가른다
                (status, reason) = (CodeStatus.SameLawZone,
                    $"같은 법률이 근거인 지역·지구가 이 지번에 있음: {string.Join(", ", sameLaw.Select(z => z.Zone).Distinct())}");
            else
                (status, reason) = (CodeStatus.Other, "");
            list.Add(new CodeMatch(p, status, reason, present, absent, sameLaw, reviewed));
        }
        return list;
    }

    /// <summary>
    /// 조항이 다루는 지역·지구 이름(토지이용규제 기본법령 목록의 이름 그대로):
    ///  · 조문 제목 — 어느 법률 목록의 이름이든(네 글자 이상) 그대로 들어 있으면
    ///  · 별표 2 체크항목 첫 줄 — 같은 법률이 근거인 이름만(다른 법의 지역 이름이 선택지로 섞여 있어서)
    /// 다른 이름 안에 든 짧은 이름(“보호구역” ⊂ “교육환경보호구역”)은 뺀다.
    /// </summary>
    public static IReadOnlyList<string> ZoneNames(CodeProvision p, ZoneLaws zoneLaws)
    {
        var title = BuildingCode.Squeeze(p.ArticleTitle ?? "");
        // 체크항목 첫 줄 중 "□ …"(고르는 칸)은 머리가 아니다 — 다른 지역 이름이 선택지로 들어 있다.
        var heads = p.CheckHeads.Where(h => !h.TrimStart().StartsWith('□')).Select(BuildingCode.Squeeze).ToList();
        var found = new List<string>();
        foreach (var z in zoneLaws.Rows)
        {
            var key = BuildingCode.Squeeze(z.Zone);
            if (key.Length < 2 || ZoneLaws.IsUseDistrict(z)) continue;
            var inTitle = key.Length >= 4 && title.Contains(key, StringComparison.Ordinal);
            var inHead = ZoneLaws.SameLaw(z.LawName, p.LawName) && heads.Any(h => h.Contains(key, StringComparison.Ordinal));
            if ((inTitle || inHead) && !found.Contains(z.Zone)) found.Add(z.Zone);
        }
        return found.Where(n => !found.Any(o => o != n && BuildingCode.Squeeze(o).Contains(BuildingCode.Squeeze(n), StringComparison.Ordinal)))
            .ToList();
    }

    /// <summary>
    /// 지역·지구 a(조항 이름)가 이 지번의 b를 품는지 — 같은 법률이고 a의 근거(조·항·호)가 b 근거의 앞부분이면.
    /// “제8조”(교육환경보호구역) ⊃ “제8조제1항제2호”(상대보호구역). “제6조제1항제1호”(과밀)와 “…제2호”(성장관리)는 형제라 아니다.
    /// </summary>
    public static bool SameArticle(ZoneLaw a, ZoneLaw b)
    {
        if (!ZoneLaws.SameLaw(a.LawName, b.LawName)) return false;
        var x = ZoneLaws.Chain(a.Basis);
        var y = ZoneLaws.Chain(b.Basis);
        return x.Count > 0 && x.Count <= y.Count && x.SequenceEqual(y.Take(x.Count));
    }

    /// <summary>확인서 이름 뒤 괄호·꺾쇠(“비행안전제6구역(전술)”, “…<가축분뇨법>”)는 이름이 아니다.</summary>
    public static string StripNote(string zone) => Regex.Replace(zone, @"\s*[\(<（].*?[\)>）]\s*", "").Trim();

    public static string ZoneKey(string zone) => BuildingCode.Squeeze(StripNote(zone));
}

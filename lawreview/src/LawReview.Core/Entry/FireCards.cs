using LawReview.Core.LandUse;
using LawReview.Core.Review;

namespace LawReview.Core.Entry;

/// <summary>
/// 체크리스트 「소방시설 (소방시설법)」 줄 — 소방시설법 시행령 [별표 4]로 설치 대상 소방시설을 센다(<see cref="FireSystemRules"/>).
/// 건축물(동) 하나를 특정소방대상물로 본다: 신축은 입력 연면적·층수·건축면적, 증축은 대장 + 증축 면적, 용도변경은 해당 동의 대장 값(층별 면적 포함).
/// 설치 대상 / 조건부(설계 때 정해지는 조건만 남음 — 원문 조건을 그대로 보인다) / 해당 없음으로 나눈다.
/// </summary>
public static class FireCards
{
    public static JudgmentCard Row(EntryFacts f)
    {
        const string id = "fire";
        const string title = "소방시설 (소방시설법)";
        const string law = "소방시설법 시행령 별표 4";
        var g = EngineCards.G소방;
        if (f.Fire is not { } rules)
            return new(id, title, CardStatus.확인필요, "소방시설법 시행령 원문을 법제처에서 받지 못함", Group: g, Law: law);
        if (f.Classification?.Result is not { } use || rules.CategoryOf(use.ClassName) is not { } cat)
            return new(id, title, CardStatus.확인필요, "용도를 별표 2 특정소방대상물로 이어야 정함", Group: g, Law: law);
        if (Building(f, cat, use.ClassName) is not { } b)
            return new(id, title, CardStatus.확인필요, "면적을 넣으면 정합니다", Group: g, Law: law);

        var rs = rules.Evaluate(b);
        var hit = rs.Where(r => r.Kind == FireKind.대상).ToList();
        var cond = rs.Where(r => r.Kind == FireKind.조건부).ToList();
        var open = rs.Where(r => r.Kind == FireKind.확인필요).ToList();
        var lines = new List<string>
        {
            $"특정소방대상물: {cat} (별표 2) · 연면적 {b.TotalArea:#,0.##}㎡ · 지상 {(b.FloorsAbove > 0 ? $"{b.FloorsAbove}층" : "층수 모름")}" +
            (b.Floors.Count > 0 ? " · 층별 면적 대장" : b.MaxFloorArea is double m ? $" · 층 바닥면적 ≤ 건축면적 {m:#,0.##}㎡" : "") +
            (b.BelowKnown ? "" : " · 지하층 모름"),
        };
        lines.AddRange(hit.Select(r => $"설치: {r.Facility.Name} — {r.Verdict}"));
        lines.AddRange(cond.Select(r => $"조건부: {r.Facility.Name} — {r.Verdict}"));
        if (open.Count > 0) lines.Add("건축사 확인: " + string.Join(", ", open.Select(r => r.Facility.Name)) + " (원문을 풀지 못함)");
        var none = rs.Where(r => r.Kind == FireKind.해당없음).Select(r => r.Facility.Name).ToList();
        if (none.Count > 0) lines.Add("해당 없음: " + string.Join(", ", none));
        var status = hit.Count > 0 ? CardStatus.대상 : cond.Count > 0 ? CardStatus.조건부 : open.Count > 0 ? CardStatus.확인필요 : CardStatus.해당없음;
        return new(id, title, status,
            $"설치 대상 {hit.Count}가지" + (hit.Count > 0 ? $"({string.Join("·", hit.Take(3).Select(r => r.Facility.Name))}{(hit.Count > 3 ? " 등" : "")})" : "")
            + (cond.Count > 0 ? $" · 조건부 {cond.Count}가지" : "") + (open.Count > 0 ? $" · 건축사 확인 {open.Count}가지" : ""),
            string.Join("\n", lines), "소방시설 설치 및 관리에 관한 법률 시행령 [별표 4] · [별표 2]", "",
            NeedsArchitect: open.Count > 0, Group: g, Law: law,
            Result: hit.Count > 0 ? $"소방시설 {hit.Count}가지 설치" : cond.Count > 0 ? $"조건부 {cond.Count}가지" : open.Count > 0 ? "건축사 확인 필요" : "해당 없음");
    }

    /// <summary>판정에 넘길 건축물(동) — 모르는 값은 0·빈 목록(그 조건은 정하지 않는다).</summary>
    internal static FireBuilding? Building(EntryFacts f, string category, string className)
    {
        var words = new[] { category, className, f.Use }.Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w.Trim()).Distinct().ToList();
        var reg = f.Register;
        RegisterBuilding? dong = reg is { HasBuildings: true }
            ? (f.UnitDong is { Length: > 0 } d ? reg.Buildings.FirstOrDefault(x => x.DongName.Replace(" ", "").Contains(d.Replace(" ", "").Replace("동", ""))) : null)
              ?? (reg.Buildings.Count(x => !x.IsAnnex) == 1 ? reg.Buildings.First(x => !x.IsAnnex) : null)
            : null;
        // 주요구조부 내화구조 — 대장 주구조, 또는 3층 이상(건축법 시행령 제56조①5호가 내화구조로 하게 한다).
        static bool Fire(string? structure, int floors) =>
            floors >= 3 || System.Text.RegularExpressions.Regex.IsMatch((structure ?? "").Replace(" ", ""), "철근콘크리트|철골철근콘크리트|철골조|강구조|철골구조");
        switch (f.Work)
        {
            case EntryWork.신축:
                if (f.Area is not double a) return null;
                return new FireBuilding(category, words, a, a, f.Floors ?? 0, f.FloorsBelow ?? 0, Array.Empty<(int, bool, double)>(),
                    BelowKnown: f.FloorsBelow is not null, MaxFloorArea: f.BuildingArea, Fireproof: Fire(null, f.Floors ?? 0));
            case EntryWork.증축:
                if (f.Area is not double add) return null;
                var baseArea = dong?.GrossFloorArea ?? 0;
                var up = Math.Max(dong?.FloorsAbove ?? 0, f.Floors ?? 0);
                return new FireBuilding(category, words, baseArea + add, add, up, f.FloorsBelow ?? dong?.FloorsBelow ?? 0,
                    Array.Empty<(int, bool, double)>(), BelowKnown: f.FloorsBelow is not null || dong is not null, MaxFloorArea: f.BuildingArea, Fireproof: Fire(dong?.Structure, up));
            default:
                if (dong is null) return f.Area is double ua ? new FireBuilding(category, words, ua, ua, 0, 0, Array.Empty<(int, bool, double)>(), true, BelowKnown: false) : null;
                var floors = dong.Floors.GroupBy(x => (x.Number, x.Below))
                    .Select(gr => (gr.Key.Number, gr.Key.Below, gr.Sum(x => x.Area))).Where(x => x.Number > 0).ToList();
                return new FireBuilding(category, words, dong.GrossFloorArea ?? floors.Sum(x => x.Item3), f.Area ?? 0,
                    dong.FloorsAbove, dong.FloorsBelow, floors, true, Fireproof: Fire(dong.Structure, dong.FloorsAbove));
        }
    }
}

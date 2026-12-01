using System.Text.RegularExpressions;
using LawReview.Core.Review;

namespace LawReview.Core.Entry;

/// <summary>
/// 체크리스트 「정화조 · 오수 (하수도법)」 줄(4-D) — 오수발생량 고시 별표로 1일 오수발생량·정화조 처리대상인원을 셈하고,
/// 하수도법 시행령 제24조②로 설치 시설을 하수처리구역·하수관로 방식별로 보인다(그 사실은 토지이용계획에 없어 갈래로 보인다).
/// 용도변경은 대장의 지금 용도로도 셈해 늘어나는 오수량을 보인다.
/// </summary>
public static class SewageCards
{
    public const string Id = "septic";
    private const string Title = "정화조 · 오수 (하수도법)";
    private const string Law = "하수도법 시행령 제24조 · 오수발생량 고시";

    public static JudgmentCard Row(EntryFacts f)
    {
        var g = EntryCards.G설비;
        if (f.Sewage is not { } rules)
            return new(Id, Title, CardStatus.확인필요, "오수발생량 고시를 법제처에서 받지 못함", Group: g, Law: Law);
        var word = Keyword(f);
        var row = rules.Find(word) ?? rules.Find(f.Classification?.Result?.ClassName);
        if (row is null)
            return new(Id, Title, CardStatus.확인필요, $"고시 별표에서 \"{word}\" 줄을 찾지 못함 — 업종 이름(예: 휴게음식점·사무소)으로 넣으면 셉니다",
                "고시 별표는 업종 이름으로 줄이 나뉩니다", Basis(rules), Group: g, Law: Law);
        if (f.Area is not double area || area <= 0)
            return new(Id, Title, CardStatus.확인필요, "면적을 넣으면 오수량을 셉니다", Line(row), Basis(rules), Group: g, Law: Law);

        var calc = new List<string> { Line(row), "연면적(고시 주 2): 그 용도로 쓰는 바닥면적 합계 — 부설주차장은 빼고 공용면적은 넣음" };
        var options = row.Values.Select(v => (V: v, M3: v.PerSqm * area / 1000, N: v.PersonCoef * area)).ToList();
        if (options.All(o => o.M3 is null))
        {
            calc.Add($"1일 오수발생량 {row.Values[0].Rate} — 인원·개소 단위라 거실 수·정원으로 셈함 ({row.Values[0].Persons})");
            return new(Id, Title, CardStatus.조건부, $"{Short(row.Names)} {row.Values[0].Rate} — 인원으로 셈함", string.Join("\n", calc), Basis(rules),
                NeedsArchitect: false, Group: g, Law: Law, Result: "조건부 대상");
        }
        foreach (var o in options.Where(o => o.M3 is not null))
            calc.Add($"{(o.V.Note.Length > 0 && options.Count > 1 ? $"[{o.V.Note}] " : "")}오수: {o.V.Rate} × {area:#,0.##}㎡ = {o.M3 * 1000:#,0.#} L/일 = {o.M3:0.##}㎥/일"
                     + (o.N is double n ? $" · 처리대상인원 {o.V.Persons.Split(" N")[0].Trim()} → {n:#,0.#}인" : ""));

        var m3 = options.Where(o => o.M3 is not null).Max(o => o.M3!.Value);
        var persons = options.Where(o => o.N is not null).Select(o => o.N!.Value).DefaultIfEmpty().Max();
        // 하수도법 시행령 제24조② — 하수처리구역 밖은 1일 오수발생량 기준(원문)으로 갈린다.
        var th = SewageRules.OutsideThreshold(f.SewerText);
        var outside = th is double t ? (m3 > t ? $"오수처리시설 (1일 {m3:0.##}㎥ > {t:0.##}㎥)" : $"정화조 (1일 {m3:0.##}㎥ ≤ {t:0.##}㎥)") : "1일 오수발생량 기준으로 오수처리시설·정화조";
        calc.Add("설치 시설(하수도법 시행령 제24조②·법 제34조①): " +
                 $"하수처리구역 밖 — {outside} / 하수처리구역 안 합류식하수관로 지역 — 정화조(처리대상인원 {persons:#,0.#}인) / 분류식하수관로로 연결 — 설치하지 않음");

        // 용도변경 — 대장의 지금 용도로 같은 면적을 셈해 늘어나는 오수량.
        double? load = f.Work == EntryWork.용도변경 ? null : m3;       // 원인자부담금을 보는 이번 공사의 오수량
        if (f.Work == EntryWork.용도변경 && f.Before?.FirstOrDefault()?.RegisterUse is { Length: > 0 } beforeUse
            && rules.Find(beforeUse) is { } before && before.Values.FirstOrDefault(v => v.PerSqm is not null) is { } bv)
        {
            var b3 = bv.PerSqm!.Value * area / 1000;
            load = Math.Max(0, m3 - b3);
            calc.Add($"지금 용도({beforeUse}): {bv.Rate} × {area:#,0.##}㎡ = {b3:0.##}㎥/일 → " +
                     (m3 > b3 ? $"{m3 - b3:0.##}㎥/일 늘어남 — 개인하수처리시설 규모·처리용량을 바꾸면 미리 변경 신고(법 제34조②)" : "늘지 않음"));
        }

        // 하수도 원인자부담금(하수도법 제61조 · 지자체 조례) — 기준 오수량은 조례 원문, 단위단가는 조례에 금액이 있을 때만 곱한다.
        var what = f.Work switch { EntryWork.신축 => "신축 오수량", EntryWork.증축 => "증축 부분 오수량", _ => "늘어나는 오수량" };
        var (due, chargeShort, chargeLine) = load is double l
            ? SewerCharge.Judge(f.SewerCharge, l, what)
            : ((bool?)null, "원인자부담금 건축사 확인", "원인자부담금(하수도법 제61조): 지금 용도의 오수량을 셀 수 없어 늘어나는 양을 정하지 못함 — 건축사 확인");
        calc.Add(chargeLine);

        var verdict = $"{Short(row.Names)} {options[0].V.Rate} × {area:#,0.##}㎡ = 1일 {m3:0.##}㎥ · 처리대상인원 {persons:#,0.#}인 · {chargeShort}";
        return new(Id, Title, CardStatus.산정, verdict, string.Join("\n", calc), Basis(rules, f.SewerCharge), "",
            NeedsArchitect: due is null, Group: g, Law: Law,
            Result: $"오수 {m3:0.##}㎥/일 · {(due is true ? "부담금 대상" : due is false ? "부담금 없음" : "부담금 확인")}");
    }

    /// <summary>업종 낱말 — 입력("휴게음식점", "제2종 근린생활시설(휴게음식점)")에서 괄호 속 업종을 먼저.</summary>
    private static string Keyword(EntryFacts f)
    {
        var u = (f.Use ?? "").Trim();
        return Regex.Match(u, @"\(([^()]+)\)\s*$") is { Success: true } m ? m.Groups[1].Value.Trim() : u;
    }

    private static string Line(SewageRow r) => $"고시 줄: {(r.Group.Length > 0 ? r.Group + " — " : "")}{r.Names}";
    private static string Short(string s) => s.Length <= 20 ? s : s[..20] + "…";
    private static string Basis(SewageRules r, SewerChargeRule? charge = null) =>
        $"「{SewageRules.NoticeName}」 별표" + (r.EffectiveDate.Length > 0 ? $" (시행 {r.EffectiveDate})" : "") + " · 하수도법 제34조 · 시행령 제24조"
        + " · 하수도법 제61조" + (charge is null ? "" : $" · {charge.Where}");
}

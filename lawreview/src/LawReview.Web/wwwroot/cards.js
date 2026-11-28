// 판정 카드 — 세 입구(건축주·중개사·건축사)가 같이 쓰는 화면 조각.
// 카드 = 판정 + 계산 과정 + 근거 원문 위치. NeedsArchitect면 "건축사 확인 필요"를 반드시 띄운다(대원칙 5).
// 서버 모양: LawReview.Core.Entry.JudgmentCard (id, title, status, verdict, calc, basis, excerpt, needsArchitect, stage)

const CARD_STATUS_CLASS = {
  "가능": "ok",
  "불가": "no",
  "조건부": "cond",
  "산정": "sum",
  "분류": "sum",
  "확인 필요": "check",
  "준비 중": "soon",
};

function cardEsc(s) {
  return String(s ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
}

/** 카드 한 장의 HTML. */
function cardHtml(c) {
  const cls = CARD_STATUS_CLASS[c.status] || "check";
  const basis = c.basis || c.excerpt
    ? `<details class="card-basis"><summary>근거 원문</summary>
         ${c.basis ? `<p class="card-cite">${cardEsc(c.basis)}</p>` : ""}
         ${c.excerpt ? `<blockquote>${cardEsc(c.excerpt)}</blockquote>` : ""}
       </details>`
    : "";
  return `<article class="card card-${cls}" data-card="${cardEsc(c.id)}">
    <header class="card-head">
      <span class="card-badge">${cardEsc(c.status)}</span>
      <h3 class="card-title">${cardEsc(c.title)}</h3>
    </header>
    <p class="card-verdict">${cardEsc(c.verdict)}</p>
    ${c.calc ? `<p class="card-calc">${cardEsc(c.calc)}</p>` : ""}
    ${basis}
    ${c.needsArchitect ? `<p class="card-arch">건축사 확인 필요</p>` : ""}
  </article>`;
}

/** 카드 목록을 그린다. */
function renderCards(container, cards) {
  container.innerHTML = (cards || []).map(cardHtml).join("") || `<p class="empty">결과가 없습니다.</p>`;
}

// ── 체크리스트 (4-A, 11-24 사용자 지시) ─────────────────────────
// 건축주·중개사 결과 화면: 확인할 것 | 이 건물 | 근거 | 결과(오른쪽). PC 폭에서 줄마다 한 줄(줄바꿈 없음).
// 줄을 누르면 산정 과정·근거 원문이 펼쳐진다(법률 용어는 펼친 칸에만 길게 나온다).

const CHECK_PILL = {
  "가능": "ok", "신청 없음": "ok",
  "불가": "no",
  "조건부": "cond", "적용": "cond", "허가": "cond", "대상": "cond",
  "산정": "sum", "분류": "sum", "신고": "sum", "기재변경": "sum",
  "확인 필요": "check",
  "준비 중": "soon", "해당 없음": "na",
};

/** 결과 칸 — 뜻까지 쓴 결과(서버 result: "제2종 근린생활시설", "용도변경 허가" …). 건축사가 봐야 하면 "건축사 확인 필요"를 옆에 붙인다(대원칙 5). */
function checkPills(c) {
  const label = c.result || (c.status === "확인 필요" ? "건축사 확인 필요" : c.status);
  const main = `<span class="pill pill-${CHECK_PILL[c.status] || "check"}">${cardEsc(label)}</span>`;
  const arch = c.needsArchitect && c.status !== "확인 필요" && c.status !== "준비 중"
    ? `<span class="pill pill-check pill-small">건축사 확인 필요</span>` : "";
  return main + arch;
}

function checkDetail(c) {
  const parts = [];
  if (c.calc) parts.push(`<div class="cd-calc">${cardEsc(c.calc)}</div>`);
  if (c.basis) parts.push(`<div class="cd-cite">근거: ${cardEsc(c.basis)}</div>`);
  if (c.excerpt) parts.push(`<blockquote>${cardEsc(c.excerpt)}</blockquote>`);
  if (c.needsArchitect && c.status !== "준비 중") parts.push(`<div class="cd-arch">건축사 확인 필요</div>`);
  return parts.join("") || `<div class="cd-calc">추가 설명 없음</div>`;
}

// ── 체크리스트 (11-28 사용자 지시) — 확인할 것 | 이 건물 | 결과. 근거 열 없음.
//    결과는 기호 없이 글자만, 색으로 구분(11-28 둘째 지시): 초록 = 가능·추가 없음 · 파랑 = 정해진 할 일(허가·설치·대상)
//    · 보라 = 건축사 확인 필요 · 빨강 = 안 됨. 서버의 mark(O·X·△)로 색을 고른다.
//    위 칸 = 기본사항·규모·추가 필요사항, 아래 칸 = 「건축사 세부 확인 필요 사항」(소방·피난, 에너지·인증·심의 — 따로 떼어 놓음).
function markWord(c) {
  if (c.listed) return "건축사 확인";
  if (c.mark === "X") return c.result || "불가";
  if (c.mark === "△") return c.result && c.result !== c.status ? c.result : "건축사 확인";
  return c.result || (c.status === "가능" ? "가능" : c.status);
}
function toneOf(c) {
  if (c.listed || c.mark === "△") return "check";
  if (c.mark === "X") return "no";
  return /없음|가능|아님/.test(`${c.result || ""} ${c.status || ""}`) ? "ok" : "sum";
}
const TONE_WORD = { ok: "가능·없음", sum: "해야 할 것", check: "건축사 확인", no: "안 됨" };
function renderMarked(container, list, work) {
  const upper = list.filter((c) => !c.section);
  const lower = list.filter((c) => c.section);
  let i = 0;
  const table = (rows) => {
    const groups = [];
    for (const c of rows) {
      let g = groups.find((x) => x.name === c.group);
      if (!g) groups.push(g = { name: c.group, rows: [] });
      g.rows.push(c);
    }
    const body = groups.map((g) => `<tr class="cl-group"><td colspan="3">${cardEsc(g.name)}</td></tr>` + g.rows.map((c) => {
      const k = i++;
      const me = c.listed ? c.law : c.verdict;
      return `<tr class="cl-row${c.listed ? " cl-listed" : ""}" data-i="${k}" tabindex="0">
          <td class="cl-q">${cardEsc(c.title)}</td>
          <td class="cl-me${c.listed ? " cl-lawname" : ""}" title="${cardEsc(me)}">${cardEsc(me)}</td>
          <td class="cl-r"><span class="rt rt-${toneOf(c)}">${cardEsc(markWord(c))}</span></td></tr>
        <tr class="cl-detail" data-for="${k}" hidden><td colspan="3">${c.listed ? `<div class="cd-cite">근거 법령: ${cardEsc(c.law)}</div><div class="cd-arch">건축사 확인 필요</div>` : checkDetail(c)}</td></tr>`;
    }).join("")).join("");
    return `<div class="cl-scroll"><table class="checklist marked">
      <colgroup><col class="c-q"><col><col class="c-r"></colgroup>
      <thead><tr><th>확인할 것</th><th>이 건물</th><th class="cl-r">결과</th></tr></thead>
      <tbody>${body}</tbody></table></div>`;
  };
  const count = (rows) => {
    const n = { ok: 0, sum: 0, check: 0, no: 0 };
    rows.forEach((c) => n[toneOf(c)]++);
    return ["ok", "sum", "check", "no"].filter((t) => n[t] || t !== "no")
      .map((t) => `<span class="rt rt-${t}">${TONE_WORD[t]} ${n[t]}</span>`).join(" · ");
  };
  const use = list.find((c) => c.id === "use");
  const tone = use?.mark === "X" ? "no" : use?.mark === "O" ? "ok" : "check";
  const lowerName = lower[0]?.section || "건축사 세부 확인 필요 사항";
  container.innerHTML = `
    <div class="cl-head cl-${tone}"><b>${cardEsc(work)} — ${cardEsc(use ? `${use.title.replace(/ 가능 여부$/, "")} ${use.mark === "O" ? "가능" : use.mark === "X" ? "불가" : "건축사 확인"}` : "")}</b>
      <span>줄을 누르면 산정·원문이 펼쳐집니다</span></div>
    <p class="rt-legend">${count(upper)}</p>
    ${table(upper)}
    ${lower.length ? `<section class="cl-lower">
      <h3>${cardEsc(lowerName)}</h3>
      <p class="cl-lower-note">설계 단계에서 건축사가 도면으로 확인할 항목입니다. 원문 기준과 이 건물에 맞춰 본 결과를 참고로 보입니다.</p>
      ${table(lower)}</section>` : ""}`;
  const toggle = (tr) => {
    const d = container.querySelector(`tr.cl-detail[data-for="${tr.dataset.i}"]`);
    if (!d) return;
    d.hidden = !d.hidden;
    tr.classList.toggle("open", !d.hidden);
  };
  container.querySelectorAll("tr.cl-row[data-i]").forEach((tr) => {
    tr.addEventListener("click", () => toggle(tr));
    tr.addEventListener("keydown", (e) => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); toggle(tr); } });
  });
}

/** 체크리스트를 그린다. 기호(mark)가 있으면 새 틀(O·X·△), 없으면(예전 기록) 예전 틀. */
function renderChecklist(container, cards, work) {
  const list = cards || [];
  if (!list.length) { container.innerHTML = `<p class="empty">결과가 없습니다.</p>`; return; }
  if (list.some((c) => c.mark)) { renderMarked(container, list, work); return; }
  const by = (id) => list.find((c) => c.id === id);
  const head = [];
  const zone = by("zone");
  if (zone) head.push(`용도지역 ${zone.status === "가능" ? "허용" : zone.status === "불가" ? "불허" : zone.status === "조건부" ? "조건부 허용" : "건축사 확인"}`);
  const proc = by("procedure");
  if (proc && proc.status !== "준비 중") head.push(proc.status === "확인 필요" ? "절차 건축사 확인" : proc.status === "신청 없음" ? "기재변경 신청 없음" : `${proc.status} 대상`);
  const arch = list.filter((c) => c.needsArchitect && c.status !== "준비 중").length;
  const soon = list.filter((c) => c.status === "준비 중").length;
  const cond = list.filter((c) => c.status === "조건부" && c.id !== "zone").length;
  const tone = zone?.status === "불가" ? "no" : zone?.status === "가능" ? "ok" : "check";

  let group = "";
  const rows = list.map((c, i) => {
    const g = c.group && c.group !== group ? `<tr class="cl-group"><td colspan="4">${cardEsc(c.group)}</td></tr>` : "";
    group = c.group || group;
    return `${g}<tr class="cl-row${c.status === "준비 중" ? " cl-soon" : ""}" data-i="${i}" tabindex="0">
        <td class="cl-q">${cardEsc(c.title)}</td>
        <td class="cl-me" title="${cardEsc(c.verdict)}">${cardEsc(c.verdict)}</td>
        <td class="cl-law" title="${cardEsc(c.law || "")}">${cardEsc(c.law || "")}</td>
        <td class="cl-r">${checkPills(c)}</td></tr>
      <tr class="cl-detail" data-for="${i}" hidden><td colspan="4">${checkDetail(c)}</td></tr>`;
  }).join("");

  container.innerHTML = `
    <div class="cl-head cl-${tone}"><b>${cardEsc(work)} — ${cardEsc(head.join(" · "))}</b>
      <span>건축사 확인 ${arch}건 · 조건부 ${cond}건${soon ? ` · 준비 중 ${soon}건` : ""} · 줄을 누르면 근거 원문이 펼쳐집니다</span></div>
    <div class="cl-scroll"><table class="checklist">
      <colgroup><col class="c-q"><col><col class="c-law"><col class="c-r"></colgroup>
      <thead><tr><th>확인할 것</th><th>이 건물</th><th>근거</th><th class="cl-r">결과</th></tr></thead>
      <tbody>${rows}</tbody></table></div>`;

  const toggle = (tr) => {
    const d = container.querySelector(`tr.cl-detail[data-for="${tr.dataset.i}"]`);
    d.hidden = !d.hidden;
    tr.classList.toggle("open", !d.hidden);
  };
  container.querySelectorAll("tr.cl-row").forEach((tr) => {
    tr.addEventListener("click", () => toggle(tr));
    tr.addEventListener("keydown", (e) => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); toggle(tr); } });
  });
}

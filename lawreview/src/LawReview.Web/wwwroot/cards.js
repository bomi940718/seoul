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

/** 체크리스트를 그린다. 위에 한 줄 요약(용도지역·절차 결과와 건축사 확인 건수)을 붙인다. */
function renderChecklist(container, cards, work) {
  const list = cards || [];
  if (!list.length) { container.innerHTML = `<p class="empty">결과가 없습니다.</p>`; return; }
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

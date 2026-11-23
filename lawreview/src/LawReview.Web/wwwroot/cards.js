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

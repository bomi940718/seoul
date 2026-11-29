// 공개 입구 화면(개인 /owner · 중개사 /agent) — 11-29 사용자 지시로 단계 화면이 됐다:
//   1 공사 종류(신축 · 증축 · 용도변경) → 2 문의부터 완공까지 진행 절차 → 3 법규검토가 먼저 필요한 이유
//   → 4 법규검토(입력 → 결과) → 5 건축사 상담(등록 건축사 고르기 → 상담 신청).
// 개인과 중개사는 하는 일이 같다 — 전면 탭과 요금 안내만 다르다(개인 = IP당 주소 2곳 무료, 중개사 = 월 구독).
// 두 화면(owner.html · agent.html)은 껍데기만 있고 본문은 이 파일이 그린다 — 따로 배포해도 내용이 갈라지지 않게.
// 계산·판정은 모두 서버(엔진)가 한다. 이 파일은 입력을 모으고 결과를 그릴 뿐이다.

const entry = document.body.dataset.entry;          // "owner"(개인) | "agent"(중개사)
const WHO = entry === "agent" ? "중개사" : "개인";
const $ = (s) => document.querySelector(s);
let work = "";
let lastResult = null;                               // 마지막 확인 결과(상담 신청에 요약을 붙인다)

// ── 1 공사 종류 ──────────────────────────────────────────────
const WORKS = {
  "신축": { desc: "빈 땅에 새로 짓거나, 있던 건물을 헐고 다시 짓습니다", eg: "예: 단독주택 · 근린생활시설 · 다가구주택" },
  "증축": { desc: "있는 건물에 층이나 면적을 늘립니다", eg: "예: 한 층 올리기 · 옆으로 넓히기" },
  "용도변경": { desc: "건물 일부(한 층 · 한 칸)를 다른 용도로 바꿔 씁니다", eg: "예: 사무소 → 카페 · 상가 → 학원" },
};
// 공사 종류별 칸 이름 — 같은 칸이 뜻만 바뀐다.
const LABELS = {
  "신축": { use: "지을 용도", area: "연면적 (㎡)" },
  "증축": { use: "증축하는 부분의 용도", area: "증축 면적 (㎡)" },
  "용도변경": { use: "들어올 업종 (바꿀 용도)", area: "쓰는 면적 (㎡)" },
};

// ── 2 문의부터 완공까지(11-29 사용자 지시) — 단계마다 누가 하는지와 그 절차를 정한 조문(건축법 원문 11-29 확인) ──
// 판정은 4 법규검토가 원문으로 한다. 여기 조문은 "어느 법이 이 단계를 정하는지"만 보인다.
const J = (t, who, d, law = "", here = false) => ({ t, who, d, law, here });
const JOURNEY = {
  "신축": [
    J("문의 · 상담", "건축주 → 건축사", "땅 주소와 하려는 것(용도 · 대략의 규모)을 알려 상담합니다."),
    J("법규검토", "이 화면 → 건축사", "이 땅에 지을 수 있는 용도, 건폐율 · 용적률로 정해지는 크기, 주차 대수, 정화조 · 장애인 편의시설을 확인합니다.",
      "국토계획법 · 건축법 · 주차장법 · 하수도법", true),
    J("설계 계약 · 설계", "건축주 ↔ 건축사", "허가 · 신고 대상 건축물은 건축사가 설계합니다.", "건축법 제23조"),
    J("건축허가 · 신고", "건축사 → 시 · 군 · 구", "규모에 따라 허가 또는 신고입니다. 있던 건물을 헐면 해체 허가 · 신고도 합니다.",
      "건축법 제11조 · 제14조 · 건축물관리법 제30조"),
    J("착공신고", "건축주 → 시 · 군 · 구", "공사를 시작하기 전에 공사계획을 신고합니다.", "건축법 제21조"),
    J("시공 · 감리", "시공자 · 감리자", "시공자는 설계도서대로 짓고, 감리자는 설계대로 되는지 확인합니다. 시공자는 건설산업기본법의 시공자 제한에 맞게 정합니다.",
      "건축법 제21조⑤ · 제24조 · 제25조"),
    J("사용승인 · 완공", "건축주 → 시 · 군 · 구", "공사를 마치면 사용승인을 받아야 쓸 수 있고, 이때 건축물대장이 만들어집니다.", "건축법 제22조 · 제38조"),
  ],
  "증축": [
    J("문의 · 상담", "건축주 → 건축사", "주소와 늘리려는 층 · 면적을 알려 상담합니다."),
    J("법규검토", "이 화면 → 건축사", "지금 건물(건축물대장의 면적 · 용도)과 남은 건폐율 · 용적률, 늘어나는 면적만큼 더 필요한 주차 · 정화조를 확인합니다.",
      "건축법 · 국토계획법 · 주차장법 · 하수도법", true),
    J("설계 계약 · 설계", "건축주 ↔ 건축사", "허가 · 신고 대상은 건축사가 설계합니다.", "건축법 제23조"),
    J("건축허가 · 신고", "건축사 → 시 · 군 · 구", "늘리는 면적 · 층수에 따라 허가 또는 신고입니다.", "건축법 제11조 · 제14조"),
    J("착공신고", "건축주 → 시 · 군 · 구", "공사를 시작하기 전에 공사계획을 신고합니다.", "건축법 제21조"),
    J("시공 · 감리", "시공자 · 감리자", "시공자는 설계도서대로 짓고, 감리자는 설계대로 되는지 확인합니다.", "건축법 제24조 · 제25조"),
    J("사용승인 · 완공", "건축주 → 시 · 군 · 구", "공사를 마치면 사용승인을 받고, 건축물대장의 면적이 바뀝니다.", "건축법 제22조 · 제38조"),
  ],
  "용도변경": [
    J("문의 · 상담", "임차인 · 건물주 · 중개사 → 건축사", "주소와 층, 들어올 업종, 쓰는 면적을 알려 상담합니다. 임대차 · 매매 계약 전에 하는 것이 좋습니다."),
    J("법규검토", "이 화면 → 건축사", "그 업종의 건축법상 용도, 그 땅에서 되는 용도인지(용도지역 · 지구단위계획), 건축물대장의 지금 용도, 더 갖출 주차 · 정화조 · 장애인 편의시설을 확인합니다.",
      "건축법 시행령 별표 1 · 국토계획법 · 주차장법 · 하수도법 · 장애인등편의법", true),
    J("설계 · 도면 작성", "건축사", "허가 · 신고에 낼 도면을 만듭니다. 허가 대상이면서 바꾸는 바닥면적 합계가 500㎡ 이상이면 건축사가 설계합니다.", "건축법 제19조⑥"),
    J("허가 · 신고 · 기재변경", "건축사 → 시 · 군 · 구",
      "지금 용도와 바꿀 용도의 시설군으로 갈립니다. 번호가 작은 시설군(상위군)으로 바꾸면 허가, 큰 시설군(하위군)으로 바꾸면 신고, 같은 시설군 안에서는 건축물대장 기재내용 변경 신청입니다.",
      "건축법 제19조②~④"),
    J("공사 (인테리어)", "시공자", "바꿀 용도의 건축기준에 맞게 공사합니다.", "건축법 제19조①"),
    J("사용승인", "건축주 → 시 · 군 · 구", "허가 · 신고 대상으로 바꾸는 바닥면적 합계가 100㎡ 이상이면 사용승인을 받습니다. 500㎡ 미만이고 대수선 공사가 없으면 받지 않습니다.",
      "건축법 제19조⑤"),
    J("영업 신고 · 영업 시작", "영업자 → 업종 담당 부서", "업종별 법에 따라 영업 허가 · 신고를 합니다. 예: 음식점은 식품위생법.", "업종별 법"),
  ],
};

// ── 3 법규검토가 먼저 필요한 이유 ───────────────────────────────
const WHY = {
  "신축": {
    lead: "땅마다 지을 수 있는 용도와 크기가 법으로 정해져 있습니다. 땅을 사거나 설계를 시작하기 전에 확인해야 되돌리기 어려운 일이 생기지 않습니다.",
    risks: [
      ["원하는 용도를 지을 수 없음", "용도지역마다 지을 수 있는 건축물이 정해져 있고, 시 · 군 조례가 더 좁히기도 합니다."],
      ["생각보다 작은 건물", "건폐율 · 용적률이 건물 크기의 한도입니다. 같은 용도지역이라도 조례에 따라 한도가 다릅니다."],
      ["설계 변경 · 비용 증가", "주차 대수, 정화조 용량, 하수도 원인자부담금, 장애인 편의시설을 늦게 알면 설계를 고치거나 예산이 늘어납니다."],
    ],
  },
  "증축": {
    lead: "지금 건물이 쓰고 있는 면적만큼 늘릴 수 있는 양이 줄어듭니다. 공사 계획 전에 남은 한도와 더 갖출 시설을 확인해야 합니다.",
    risks: [
      ["늘릴 면적이 없음", "지금 건물이 건폐율 · 용적률 한도를 거의 쓰고 있으면 늘릴 수 없거나 조금만 늘릴 수 있습니다."],
      ["더 갖출 시설", "늘어나는 면적만큼 주차 대수 · 정화조 용량이 더 필요할 수 있습니다."],
      ["위반건축물 표시", "건축물대장에 위반건축물로 표시돼 있으면 위반 내용에 따라 허가 · 신고가 어려울 수 있습니다."],
    ],
  },
  "용도변경": {
    lead: "계약하고 인테리어를 한 뒤에 용도변경이나 영업 신고가 안 되는 일이 생깁니다. 계약 전에 이 자리에 이 업종이 들어올 수 있는지, 무엇을 더 갖춰야 하는지 확인해야 합니다.",
    risks: [
      ["계약했는데 영업을 못 함", "그 땅의 용도지역이나 지구단위계획에서 안 되는 업종이면 계약 · 인테리어를 해도 들어올 수 없습니다."],
      ["예상 못 한 비용", "바뀐 용도 기준으로 주차장, 정화조 용량, 하수도 원인자부담금, 장애인 편의시설이 더 필요할 수 있습니다."],
      ["생각보다 긴 절차", "시설군에 따라 허가 · 신고 · 기재변경으로 갈리고, 면적에 따라 건축사 설계와 사용승인까지 필요해 기간이 달라집니다."],
    ],
  },
};
// 이 법규검토에서 확인하는 것 — 결과 체크리스트의 묶음(EntryLayout)과 같은 이름.
const DETAIL = ["건축사 세부 확인", "소방 · 피난, 에너지 · 인증 · 심의 — 원문 기준과 이 건물로 본 결과를 참고로 보입니다"];
const MORE = ["추가 필요사항", "장애인 편의시설 · 정화조 · 오수량 · 하수도 원인자부담금"];
const SCOPE = {
  "신축": [["기본사항", "지을 용도가 그 땅에서 되는지(용도 분류 · 용도지역 · 지구단위계획) · 건축허가 / 신고 · 있던 건물 해체"],
    ["규모", "건폐율 · 용적률 · 주차 대수"], MORE, DETAIL],
  "증축": [["기본사항", "증축 부분의 용도가 되는지 · 건축허가 / 신고 · 위반건축물"],
    ["규모", "건폐율 · 용적률(지금 건물 + 증축) · 주차 대수"], MORE, DETAIL],
  "용도변경": [["기본사항", "들어올 업종이 그 자리에서 되는지(용도 분류 · 용도지역 · 지금 용도 → 바꿀 용도 · 지구단위계획) · 허가 / 신고 / 기재변경 · 위반건축물"],
    ["규모", "주차 대수(바뀐 용도 기준)"], MORE, DETAIL],
};

const STEPS = ["공사 종류", "진행 절차", "필요한 이유", "법규검토", "건축사 상담"];

// ── 화면 뼈대 ────────────────────────────────────────────────
$("#app").innerHTML = `
<ol class="stepper" id="stepper">${STEPS.map((s, i) => `<li data-step="${i + 1}"><button type="button" data-goto="${i + 1}" aria-label="${i + 1}단계 ${s}" disabled>
  <span class="st-no">${i + 1}</span><span class="st-name">${s}</span></button></li>`).join("")}</ol>

<section class="panel step" id="step1">
  <h2>무엇을 하시나요?</h2>
  <p class="step-lead">공사 종류를 고르면 문의부터 완공까지의 절차와 법규검토가 왜 먼저 필요한지 보여 드리고, 그다음 주소로 법규검토를 합니다.</p>
  <div class="work-cards">${Object.entries(WORKS).map(([w, d]) => `<button type="button" class="work-card" data-work="${w}">
    <b>${w}</b><span>${d.desc}</span><small>${d.eg}</small></button>`).join("")}</div>
</section>

<section class="panel step" id="step2" hidden>
  <div class="step-head"><h2 id="flowTitle"></h2><button type="button" class="link-btn" data-goto="1">공사 종류 바꾸기</button></div>
  <ol class="journey" id="journey"></ol>
  <div class="step-nav"><button type="button" class="btn-sub" data-goto="1">← 공사 종류</button>
    <button type="button" class="go" data-goto="3">다음 — 법규검토가 왜 먼저인가요?</button></div>
</section>

<section class="panel step" id="step3" hidden>
  <h2 id="whyTitle"></h2>
  <p class="step-lead" id="whyLead"></p>
  <div class="risks" id="risks"></div>
  <h3 class="sub-h">이 법규검토에서 확인하는 것</h3>
  <dl class="scope" id="scope"></dl>
  <p class="scope-note">법령 원문으로 정해지는 것은 결론을 내고, 도면 · 현장으로 정해지는 것은 「건축사 확인」으로 표시합니다. 결과 맨 아래에서 등록 건축사에게 상담을 신청할 수 있습니다.</p>
  <div class="step-nav"><button type="button" class="btn-sub" data-goto="2">← 진행 절차</button>
    <button type="button" class="go" data-goto="4">법규검토 시작</button></div>
</section>

<section class="panel step" id="step4" hidden>
  <div class="step-head"><h2 id="checkTitle"></h2><button type="button" class="link-btn" data-goto="1">공사 종류 바꾸기</button></div>
  <p class="plan-note" id="planNote"></p>
  <div id="formBody">
    <label class="field"><span>주소</span>
      <input id="address" placeholder="지번 또는 도로명 주소" autocomplete="street-address"></label>
    <div class="row2" data-only="용도변경" hidden>
      <label class="field"><span>층</span><input id="floor" placeholder="예: 2, 지하1"></label>
      <label class="field"><span>동 (건물이 여러 동일 때만)</span><input id="dong" placeholder="모르면 비워 두세요"></label>
    </div>
    <p class="hint" data-only="용도변경" hidden>층만 적으면 됩니다 — 호수는 적지 않아도 됩니다. 같은 층을 나눠 쓰면 아래 면적에 내 칸 면적만 적으세요.</p>
    <label class="field"><span id="useLabel">지을 용도</span>
      <input id="use" placeholder="예: 휴게음식점, 사무소, 학원" autocomplete="off">
      <span class="hint">업종을 치면 건축법 시행령 별표 1(현행 원문)에서 그 낱말이 나오는 목을 보여 줍니다</span>
    </label>
    <label class="field"><span id="areaLabel">연면적 (㎡)</span>
      <input id="area" inputmode="decimal" placeholder="예: 330"></label>
    <div class="row3 row3-long" data-only="신축 증축" hidden>
      <label class="field"><span>지상 층수 (공사 뒤)</span><input id="floors" inputmode="numeric" placeholder="예: 4"></label>
      <label class="field"><span>지하 층수 (없으면 0, 모르면 비움)</span><input id="floorsBelow" inputmode="numeric" placeholder="예: 1"></label>
      <label class="field"><span>건축면적 (㎡, 모르면 비움)</span><input id="buildingArea" inputmode="decimal" placeholder="1층 바닥 면적 — 예: 120"></label>
    </div>
    <p class="hint" data-only="신축 증축" hidden>층수 · 건축면적은 건축허가 · 신고 구분과 건폐율에 씁니다. 모르면 비워 두세요.</p>
    <button type="button" class="go" id="go">확인하기</button>
    <p class="save-note">넣은 주소와 확인 결과는 문의에 답하기 위해 저장됩니다.</p>
    <p class="msg" id="msg" hidden></p>
  </div>
</section>

<section id="result" hidden>
  <section class="panel site" id="site"></section>
  <p class="guide">원문에서 정해지는 것은 결론을 내고, 도면 · 현장으로 정해지는 것은 「건축사 확인」으로 표시합니다.</p>
  <div class="use-warn-banner" id="useWarn" hidden></div>
  <div class="cards" id="cards"></div>
</section>

<section class="panel ask" id="ask" hidden>
  <h2>이 주소로 물어보기 <small id="askLeft"></small></h2>
  <p class="ask-note">위 확인 결과에 실린 법령 원문으로만 답합니다. 원문으로 정해지지 않는 것은 "건축사 확인 필요"로 답합니다. 주소 하나에 5번까지.</p>
  <textarea id="askText" rows="3" maxlength="500" placeholder="예) 1층을 카페로 쓰면 주차장을 더 만들어야 하나요?" disabled></textarea>
  <button type="button" class="go" id="askGo" disabled>먼저 위에서 확인하기를 누르세요</button>
  <div class="ask-list" id="askList"></div>
</section>

<section class="panel consult" id="consult" hidden>
  <h2>건축사에게 상담 받기</h2>
  <p class="step-lead" id="consultLead">위 확인 결과를 가지고 등록 건축사와 상담할 수 있습니다. 건축사를 고르고 신청하면 확인 결과가 함께 전달됩니다.</p>
  <div class="arch-list" id="archList" role="radiogroup" aria-label="등록 건축사"></div>
  <form class="consult-form" id="consultForm" hidden>
    <div class="cf-to" id="cfTo"></div>
    <div class="row2 row2-even">
      <label class="field"><span>이름</span><input id="cfName" autocomplete="name" maxlength="40" placeholder="예: 홍길동"></label>
      <label class="field"><span id="cfPhoneLabel">연락처 (필수)</span><input id="cfPhone" inputmode="tel" autocomplete="tel" maxlength="30" placeholder="010-0000-0000"></label>
    </div>
    <label class="field"><span>연락받기 편한 시간 (선택)</span><input id="cfWhen" maxlength="60" placeholder="예: 평일 오후"></label>
    <label class="field"><span>상담 내용</span><textarea id="cfText" rows="4" maxlength="1000"></textarea></label>
    <div class="cf-attach" id="cfAttach"></div>
    <label class="cf-agree"><input type="checkbox" id="cfAgree"> 개인정보 수집 · 이용에 동의합니다 <span id="cfAgreeNote">(필수)</span></label>
    <details class="cf-privacy"><summary>무엇을 왜 받나요?</summary>
      <p>받는 것: 이름, 연락처, 연락받기 편한 시간, 상담 내용, 이 화면의 확인 결과(주소 · 공사 · 용도 · 면적 · 결과 요약)<br>
      쓰는 곳: 고른 건축사가 상담 연락을 드리는 데만 씁니다<br>
      보관: 상담을 마치면 지체 없이 지웁니다<br>
      <span class="cf-kakao-only">카카오톡 채널로 보내면 그 대화는 카카오톡에도 남습니다(카카오 개인정보 처리방침을 따릅니다).<br></span>
      동의하지 않으셔도 됩니다 — 그때는 <span class="cf-kakao-only">이름 · 연락처를 비우고 카카오톡 채널로 보내거나 </span>위 건축사 연락처로 직접 문의해 주세요.</p></details>
    <button type="submit" class="go" id="cfGo">상담 신청</button>
    <p class="msg" id="cfMsg" hidden></p>
  </form>
  <div class="consult-done" id="consultDone" hidden></div>
</section>`;

// ── 단계 이동 ────────────────────────────────────────────────
let current = 1;                                     // 지금 단계
let reached = 1;                                     // 지금까지 간 가장 먼 단계(스텝 표시에서 그 단계까지 눌러 돌아갈 수 있다)
let viewingLog = false;                              // 관리자 기록 보기(?log=) — 상담 신청을 받지 않는다
const consultOpen = () => $("#consult").dataset.open === "1";

function paintStepper() {
  document.querySelectorAll("#stepper li").forEach((li) => {
    const k = +li.dataset.step;
    li.classList.toggle("current", current === 5 ? k === 5 : k === current);
    li.classList.toggle("done", k < current || (k === 4 && !!lastResult));
    li.classList.toggle("ready", k === 5 && current === 4 && consultOpen());
    li.querySelector("button").disabled = k === 5 ? !(consultOpen() && work) : k > reached;
  });
}
function goStep(n, { scroll = true } = {}) {
  if (n > 1 && !work) n = 1;
  current = n;
  reached = Math.max(reached, Math.min(n, 4));
  // 1~3은 한 화면씩, 4부터는 입력 아래로 결과 · 질의 · 상담이 이어진다(법규검토가 끝나면 맨 아래 상담 — 사용자 지시).
  const below = n >= 4;
  for (let i = 1; i <= 4; i++) $(`#step${i}`).hidden = below ? i !== 4 : i !== n;
  $("#result").hidden = !(below && lastResult);
  $("#ask").hidden = !(below && lastResult && $("#ask").dataset.ready);
  $("#consult").hidden = !(below && consultOpen());
  paintStepper();
  if (n === 5) { $("#consult").scrollIntoView({ behavior: "smooth", block: "start" }); return; }
  if (scroll) window.scrollTo({ top: 0, behavior: "smooth" });
}
document.addEventListener("click", (e) => {
  const b = e.target.closest("[data-goto]");
  if (!b || b.disabled) return;
  goStep(+b.dataset.goto);
  if (+b.dataset.goto === 4) $("#address")?.focus({ preventScroll: true });
});

function setWork(w) {
  if (work && w !== work) clearResult();             // 다른 공사의 결과는 지운다(그 공사 기준으로 낸 결과라서)
  work = w;
  document.querySelectorAll(".work-card").forEach((b) => b.classList.toggle("active", b.dataset.work === w));
  document.querySelectorAll("[data-only]").forEach((el) => { el.hidden = !el.dataset.only.split(" ").includes(w); });
  $("#useLabel").textContent = LABELS[w].use;
  $("#areaLabel").textContent = LABELS[w].area;
  $("#flowTitle").textContent = `${w} — 문의부터 완공까지`;
  $("#journey").innerHTML = JOURNEY[w].map((s) => `<li class="${s.here ? "here" : ""}"><div class="jy-box">
      <div class="jy-head"><b>${s.t}</b>${s.here ? `<span class="jy-here">지금 여기</span>` : ""}<span class="jy-who">${s.who}</span></div>
      <p>${s.d}</p>${s.law ? `<small>${s.law}</small>` : ""}</div></li>`).join("");
  $("#whyTitle").textContent = `${w} 전에 법규검토가 먼저 필요한 이유`;
  $("#whyLead").textContent = WHY[w].lead;
  $("#risks").innerHTML = WHY[w].risks.map(([t, d], i) => `<div class="risk"><span class="risk-no">${i + 1}</span><b>${t}</b><p>${d}</p></div>`).join("");
  $("#scope").innerHTML = SCOPE[w].map(([g, d]) => `<dt>${g}</dt><dd>${d}</dd>`).join("");
  $("#checkTitle").textContent = `${w} 법규검토`;
}
document.querySelectorAll(".work-card").forEach((b) => b.addEventListener("click", () => { setWork(b.dataset.work); goStep(2); }));

function clearResult() {
  lastResult = null;
  $("#result").hidden = true;
  $("#cards").innerHTML = "";
  $("#ask").hidden = true;
  delete $("#ask").dataset.ready;
  $("#askList").innerHTML = "";
  $("#consult").dataset.open = "";
  $("#consult").hidden = true;
  reached = Math.min(reached, 4);
}

// ── 요금 안내(개인 무료 2곳 · 중개사 월 구독) ─────────────────────
// 무료 횟수는 한 사람(접속 IP · 이 브라우저)에 주소 2곳. 중개사 월 구독은 계정(로그인)이 생겨야 가릴 수 있어서
// 그 전까지는 중개사 화면도 같은 횟수로 센다(11-29 둘째 지시 — /agent로 피해 가지 못하게).
let free = null;                                     // { max, used, left, enforced }
function renderPlan() {
  const p = $("#planNote");
  const max = free?.max || 2;
  const head = entry === "agent"
    ? `<b>중개사 월 구독</b>은 계정(로그인)을 열면 시작합니다. 그 전까지는 개인과 같이 <b>무료 확인 주소 ${max}곳</b>까지입니다.`
    : `무료 확인은 한 사람(접속 IP · 이 브라우저)에 주소 ${max}곳까지입니다.`;
  if (!free) { p.innerHTML = head; return; }
  if (!free.enforced) {
    p.innerHTML = `${head} <span class="plan-admin">이 PC(관리자 서버)에서는 횟수를 세지 않습니다.</span>`;
    return;
  }
  p.classList.toggle("plan-out", free.left === 0);
  p.innerHTML = free.left > 0
    ? `${head} <b>남은 무료 확인 ${free.left}곳</b> · 같은 주소는 다시 확인해도 줄지 않습니다.`
    : `무료 확인(주소 ${free.max}곳)을 모두 쓰셨습니다. 이미 확인한 주소는 다시 볼 수 있습니다. 다른 주소는 아래 건축사 상담으로 문의해 주세요.`
      + (entry === "agent" ? " 중개사 월 구독은 계정을 여는 대로 안내드립니다." : "");
  if (free.left === 0) openConsult();
}
fetch("/api/public/free").then((r) => r.json()).then((d) => { free = d; renderPlan(); }).catch(() => renderPlan());

// ── 일시 점검(11-28 사용자 지시) — 건축물대장 서버가 응답하지 않으면 대장 없이 판정하지 않고 화면 전체를 점검 안내로 바꾼다.
//    서버가 몇 분(PublicStatus.Hold) 점검 상태를 기억한다 — 그동안 화면을 새로 열어도 점검 화면. 지난 기록 보기(?log=)는 막지 않는다.
function showMaintenance(message, until) {
  let box = $("#maint");
  if (!box) {
    box = document.createElement("section");
    box.id = "maint";
    box.className = "panel maint";
    $("#app").prepend(box);
  }
  box.innerHTML = `<div class="maint-icon">🛠</div><h2>잠시 점검 중입니다</h2>
    <p>${cardEsc(message || "외부 서버가 응답하지 않아 잠시 점검 중입니다.")}</p>
    ${until ? `<p class="maint-until">${cardEsc(until)}쯤 다시 열립니다.</p>` : ""}
    <p class="maint-sub">건축물대장 없이 판정하면 결과가 틀릴 수 있어 확인을 잠시 멈췄습니다. 급하시면 아래 연락처로 문의해 주세요.</p>
    <button class="go" id="maintRetry">다시 확인</button>`;
  box.hidden = false;
  document.querySelectorAll("#app > section:not(#maint), #stepper").forEach((s) => { s.hidden = true; });
  $("#maintRetry").addEventListener("click", () => location.reload());
  window.scrollTo({ top: 0 });
}
async function checkStatus(fallbackMessage) {
  if (new URLSearchParams(location.search).has("log")) return;
  try {
    const d = await (await fetch("/api/public/status")).json();
    if (d.maintenance) showMaintenance(d.message, d.until);
    else if (fallbackMessage) showMaintenance(fallbackMessage, "");
  } catch {
    if (fallbackMessage) showMaintenance(fallbackMessage, "");
  }
}
checkStatus();

function val(id) {
  const el = document.getElementById(id);
  return el && !el.closest("[hidden]") ? el.value.trim() : "";
}

// 용도 고르기(별표 1) — 면적을 바꾸면 분류도 다시 본다.
const areaNum = () => parseFloat(val("area").replace(/,/g, "")) || null;
const usePicker = attachUsePicker($("#use"), { area: areaNum });
$("#area").addEventListener("change", () => usePicker.refresh());

function showMsg(text) {
  $("#msg").textContent = text;
  $("#msg").hidden = !text;
}

const fmt = (n) => (n == null ? "-" : Number(n).toLocaleString("ko-KR", { maximumFractionDigits: 2 }));

function renderSite(d) {
  const s = d.site;
  const b = d.building;
  const rows = [
    ["주소", cardEsc(s.address) + (s.fromRoadAddress ? " <small>(도로명 → 지번으로 조회)</small>" : "")],
    ["지역·지구", cardEsc((s.zones || []).join(", ") || "-")],
    ["대지면적", s.area ? `${fmt(s.area)}㎡${s.category ? ` (${cardEsc(s.category)})` : ""}` : "-"],
  ];
  const mainB = (b?.buildings || []).find((x) => !x.annex);
  if (b?.exists)
    rows.push(["건축물대장", `${cardEsc(b.mainUse || "-")} · 연면적 ${fmt(b.grossFloorArea)}㎡`
      + (mainB?.height > 0 ? ` · 높이 ${fmt(mainB.height)}m` : "")   // 높이는 대장에 있을 때만(11-28)
      + (b.approvalDate ? ` · 사용승인 ${cardEsc(b.approvalDate)}` : "")]);
  else if (b) rows.push(["건축물대장", "건물 없음"]);
  else if (d.registerError) rows.push(["건축물대장", cardEsc(d.registerError)]);
  if ((d.unit || []).length)
    rows.push(["해당 층 대장 용도", d.unit.map((u) => `${cardEsc(u.dongName || "")} ${cardEsc(u.label)} ${cardEsc(u.use)} ${fmt(u.area)}㎡`.trim()).join("<br>")]);
  else if (work === "용도변경" && val("floor"))
    rows.push(["해당 층 대장 용도", "대장 층별 개요에서 찾지 못했습니다"]);
  // 층별 면적표(대장) — 용도변경이면 고른 층을 강조한다(11-28 사용자 지시).
  const unit = d.unit || [];
  const mine = (f) => unit.some((u) => u.label === f.label && u.use === f.use && Math.abs((u.area || 0) - (f.area || 0)) < 0.01);
  const blds = (b?.buildings || []).filter((x) => (x.floors || []).length);
  const table = blds.length ? `<div class="site-floors"><table><thead><tr><th>동</th><th>층</th><th>용도</th><th class="num">면적(㎡)</th></tr></thead><tbody>${
    blds.map((x) => x.floors.map((f, i) => `<tr class="${work === "용도변경" && mine(f) ? "hl" : ""}">
        <td>${i === 0 ? cardEsc(x.dong || "") + (x.height > 0 ? `<br><small>높이 ${fmt(x.height)}m</small>` : "") : ""}</td>
        <td>${cardEsc(f.label)}</td><td>${cardEsc(f.use)}</td><td class="num">${fmt(f.area)}</td></tr>`).join("")).join("")
  }</tbody></table></div>${work === "용도변경" && unit.length ? `<p class="site-note">색칠한 층이 이번에 용도를 바꾸는 층입니다.</p>` : ""}` : "";
  $("#site").innerHTML = `<dl>${rows.map(([k, v]) => `<dt>${k}</dt><dd>${v}</dd>`).join("")}</dl>${table}`;
}

/** 층이 많으면 표가 안에서 스크롤된다 — 색칠한 층이 가운데 보이게 내려 둔다(태평로1가 31 신관 1층은 30줄 중 22번째). 결과가 보인 뒤에 부른다. */
function scrollFloorTable() {
  const hl = $("#site .site-floors tr.hl");
  if (!hl) return;
  const box = hl.closest(".site-floors");
  box.scrollTop += hl.getBoundingClientRect().top - box.getBoundingClientRect().top - (box.clientHeight - hl.offsetHeight) / 2;
}

$("#go").addEventListener("click", async () => {
  showMsg("");
  const address = val("address");
  if (!address) { showMsg("주소를 넣으세요."); return; }
  const btn = $("#go");
  btn.disabled = true;
  // 처음 조회는 법령·조례 원문을 받느라 15초쯤 걸린다(다음부터는 2초 안팎) — 기다리는 동안 경과 시간을 보인다.
  const started = Date.now();
  const tick = () => { btn.textContent = `확인하는 중… 법제처 원문·건축물대장 조회 ${Math.round((Date.now() - started) / 1000)}초 (처음엔 20초쯤)`; };
  tick();
  const timer = setInterval(tick, 1000);
  try {
    const res = await fetch("/api/public/check", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        entry, work, address,
        dong: val("dong") || null, floor: val("floor") || null, ho: val("ho") || null,
        use: val("use") || null,
        useId: $("#use").dataset.useId || null,
        area: areaNum(),
        floors: parseInt(val("floors")) || null,
        floorsBelow: val("floorsBelow") === "" ? null : (parseInt(val("floorsBelow")) >= 0 ? parseInt(val("floorsBelow")) : null),
        buildingArea: parseFloat(val("buildingArea").replace(/,/g, "")) || null,
        violation: val("violation") || null,
      }),
    });
    const d = await res.json();
    if (d.maintenance) { checkStatus(d.message); return; }
    if (d.freeUsedUp) {
      showMsg(d.message);
      if (free) { free.left = 0; free.used = free.max; renderPlan(); }
      openConsult();
      return;
    }
    if (!d.ok) { showMsg(d.message || "확인하지 못했습니다."); return; }
    if (d.free && free) { Object.assign(free, d.free); renderPlan(); }
    showResult(d);
  } catch {
    showMsg("서버에 연결하지 못했습니다.");
  } finally {
    btn.disabled = false;
    clearInterval(timer);
    btn.textContent = "확인하기";
  }
});

function showResult(d) {
  lastResult = { ...d, input: { address: val("address"), use: val("use"), area: val("area"), floor: val("floor"), dong: val("dong") } };
  renderSite(d);
  // 면적 기준으로 용도가 바뀌었으면 맨 위에 알린다(별표 1 — 경고 후 자동 전환).
  const c = d.classification;
  $("#useWarn").hidden = !(c && c.switched);
  if (c && c.switched) $("#useWarn").innerHTML = `⚠ 용도가 바뀌었습니다 → <b>${cardEsc(c.result.label)}</b><br>${cardEsc(c.message)}`;
  renderChecklist($("#cards"), d.cards, d.work);
  $("#result").hidden = false;
  scrollFloorTable();
  $("#result").scrollIntoView({ behavior: "smooth", block: "start" });
  askReady(d);
  if (!viewingLog) openConsult();
  paintStepper();
}

// ── 건축주 질의(6단계 6-E) — 주소 하나에 5회. 근거는 위 확인 결과에 실린 원문뿐(서버가 인용을 대조한다) ──
let askCtx = null;
async function askReady(d) {
  const box = $("#ask");
  if (!box || !d?.site?.address) return;
  askCtx = { entry, address: d.site.address, work: d.work || work, cards: (d.cards || []).map((c) => ({
    title: c.title, result: c.result, verdict: c.verdict, calc: c.calc, basis: c.basis, excerpt: c.excerpt, law: c.law })) };
  box.dataset.ready = "1";
  box.hidden = false;
  try {
    const q = await (await fetch(`/api/public/ask/quota?address=${encodeURIComponent(askCtx.address)}`)).json();
    askLeft(q.used, q.max);
  } catch { askLeft(0, 5); }
}
function askLeft(used, max) {
  const left = Math.max(0, max - used);
  $("#askLeft").textContent = `— 남은 질문 ${left}/${max}`;
  $("#askText").disabled = left === 0;
  $("#askGo").disabled = left === 0;
  $("#askGo").textContent = left === 0 ? "질문을 모두 쓰셨습니다 — 아래에서 건축사에게 상담을 신청하세요" : "물어보기";
}
$("#askGo").addEventListener("click", async () => {
  const text = $("#askText").value.trim();
  if (!askCtx || text.length < 2) return;
  const btn = $("#askGo");
  btn.disabled = true; btn.textContent = "원문으로 답을 만드는 중…";
  const item = document.createElement("div");
  item.className = "ask-item";
  item.innerHTML = `<div class="ask-q">Q. ${cardEsc(text)}</div><div class="ask-a wait">…</div>`;
  $("#askList").prepend(item);
  try {
    const d = await (await fetch("/api/public/ask", { method: "POST", headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ ...askCtx, question: text }) })).json();
    item.querySelector(".ask-a").className = "ask-a" + (d.ok ? "" : " held");
    item.querySelector(".ask-a").textContent = d.ok ? d.answer : d.message;
    if (d.ok) $("#askText").value = "";
    askLeft(d.used ?? 0, d.max ?? 5);
  } catch (e) {
    item.querySelector(".ask-a").textContent = "답을 받지 못했습니다 — 잠시 뒤 다시 물어보세요.";
    btn.disabled = false; btn.textContent = "물어보기";
  }
});

// ── 5 건축사 상담(11-29 사용자 지시) — 법규검토가 끝나면 맨 아래: 등록 건축사 고르기 → 연락처 남기기 → 상담 연결 ──
let architects = null;
let chosen = null;
/** 확인 결과 한 줄 요약 — 상담 신청에 붙여 보낸다(색 글자 건수는 체크리스트 머리와 같은 셈). */
function resultSummary() {
  if (!lastResult) return "";
  const n = { ok: 0, sum: 0, check: 0, no: 0 };
  (lastResult.cards || []).filter((c) => !c.section).forEach((c) => n[toneOf(c)]++);
  const counts = ["ok", "sum", "check", "no"].filter((t) => n[t]).map((t) => `${TONE_WORD[t]} ${n[t]}`).join(" · ");
  const use = (lastResult.cards || []).find((c) => c.id === "use");
  return [use ? `${use.title.replace(/ 가능 여부$/, "")} ${markWord(use)}` : "", counts].filter(Boolean).join(" — ");
}
function consultContext() {
  const i = lastResult?.input || {};
  return {
    address: lastResult?.site?.address || val("address"),
    use: i.use || val("use") || (lastResult?.classification?.result?.label) || "",
    area: i.area || val("area"),
    unit: [i.dong && `${i.dong}동`, i.floor && `${i.floor}층`].filter(Boolean).join(" "),
  };
}
async function openConsult() {
  const box = $("#consult");
  box.dataset.open = "1";
  box.hidden = current < 4;
  // 새로 확인했으면 상담 칸도 그 결과로 다시 — 끝난 신청 안내는 접고, 상담 내용은 새 주소로 채운다.
  $("#consultDone").hidden = true;
  $("#consultForm").hidden = !chosen;
  delete $("#cfText").dataset.touched;
  paintStepper();
  $("#consultLead").textContent = lastResult
    ? "위 확인 결과를 가지고 등록 건축사와 상담할 수 있습니다. 건축사를 고르고 신청하면 확인 결과가 함께 전달됩니다."
    : "등록 건축사를 고르고 신청하면 상담 연락을 드립니다.";
  if (!architects) {
    try { architects = await (await fetch("/api/public/architects")).json(); }
    catch { architects = []; }
    renderArchitects();
  }
  fillConsultText();
}
function contactLine(a) {
  const kakao = a.kakao && (a.kakaoChat
    ? `<a href="${cardEsc(a.kakaoChat)}" target="_blank" rel="noopener">카카오톡 채널 「${cardEsc(a.kakao)}」</a>`
    : `카카오톡 채널 「${cardEsc(a.kakao)}」`);
  return [a.phone && `전화 ${cardEsc(a.phone)}`, kakao, a.email && cardEsc(a.email)].filter(Boolean).join(" · ");
}
function renderArchitects() {
  const list = architects || [];
  $("#archList").innerHTML = list.length ? list.map((a) => `<label class="arch-card">
      <input type="radio" name="arch" value="${cardEsc(a.id)}">
      <span class="ac-body"><span class="ac-name"><b>${cardEsc(a.name)}</b>${a.region ? `<span class="ac-region">${cardEsc(a.region)}</span>` : ""}</span>
        ${a.intro ? `<span class="ac-intro">${cardEsc(a.intro)}</span>` : ""}
        <span class="ac-contact">${contactLine(a)}</span></span></label>`).join("")
    : `<p class="empty">등록 건축사 목록을 받지 못했습니다 — 화면 맨 아래 연락처로 문의해 주세요.</p>`;
  $("#archList").querySelectorAll("input[name=arch]").forEach((r) => r.addEventListener("change", () => chooseArchitect(r.value)));
  if (list.length === 1) {                           // 한 곳뿐이면 미리 골라 둔다(고르는 수고만 줄인다 — 신청은 사람이 누른다)
    const r = $("#archList input[name=arch]");
    r.checked = true;
    chooseArchitect(r.value);
  }
}
function chooseArchitect(id) {
  chosen = (architects || []).find((a) => a.id === id) || null;
  document.querySelectorAll(".arch-card").forEach((c) => c.classList.toggle("on", c.querySelector("input").value === id));
  $("#consultForm").hidden = !chosen;
  $("#consultDone").hidden = true;
  // 카카오톡 채널 주소가 있는 건축사는 신청이 그 채널 대화창으로 이어진다(11-29 사용자 지시 — 상담 알림은 카카오톡 채널로).
  // 답을 카카오톡으로 받으니 전화번호는 선택, 이름·연락처를 적을 때만 동의를 받는다.
  const k = !!chosen?.kakaoChat;
  $("#cfPhoneLabel").textContent = k ? "연락처 (선택)" : "연락처 (필수)";
  $("#cfAgreeNote").textContent = k ? "(이름 · 연락처를 적으면 필수)" : "(필수)";
  document.querySelectorAll(".cf-kakao-only").forEach((el) => { el.hidden = !k; });
  $("#cfGo").textContent = k ? "카카오톡 채널로 상담 신청" : "상담 신청";
  $("#cfGo").classList.toggle("kakao", k);
  if (chosen) $("#cfTo").innerHTML = k
    ? `<b>${cardEsc(chosen.name)}</b> 카카오톡 채널 「${cardEsc(chosen.kakao)}」 대화창으로 상담을 신청합니다 — 누르면 대화창이 열리고 아래 내용이 복사됩니다`
    : `<b>${cardEsc(chosen.name)}</b>에 상담을 신청합니다`;
  fillConsultText();
}
function fillConsultText() {
  const t = $("#cfText");
  if (!t || t.dataset.touched) return;
  const c = consultContext();
  t.value = lastResult
    ? `${c.address}${c.unit ? ` ${c.unit}` : ""} — ${lastResult.work || work}${c.use ? ` · ${c.use}` : ""}${c.area ? ` ${c.area}㎡` : ""} 법규검토 결과를 보고 상담을 받고 싶습니다.`
    : `${work ? `${work} ` : ""}상담을 받고 싶습니다.`;
  const sum = resultSummary();
  $("#cfAttach").innerHTML = lastResult
    ? `<b>함께 보내는 확인 결과</b><span>${cardEsc(c.address)} · ${cardEsc(lastResult.work || work)}${sum ? ` · ${cardEsc(sum)}` : ""}</span>`
    : "";
  $("#cfAttach").hidden = !lastResult;
}
$("#cfText").addEventListener("input", () => { $("#cfText").dataset.touched = "1"; });

$("#consultForm").addEventListener("submit", async (e) => {
  e.preventDefault();
  const out = $("#cfMsg");
  const say = (t) => { out.textContent = t; out.hidden = !t; };
  say("");
  if (!chosen) { say("상담할 건축사를 고르세요."); return; }
  const kakao = chosen.kakaoChat || "";
  const phone = $("#cfPhone").value.trim();
  const name = $("#cfName").value.trim();
  const digits = phone.replace(/\D/g, "").length;
  if (!kakao && digits < 9) { say("연락받을 전화번호를 적어 주세요."); $("#cfPhone").focus(); return; }
  if (phone && digits < 9) { say("전화번호를 다시 확인해 주세요."); $("#cfPhone").focus(); return; }
  const agree = $("#cfAgree").checked;
  if (!agree && (!kakao || phone || name)) {
    say(kakao ? "이름 · 연락처를 남기려면 개인정보 수집 · 이용에 동의해 주세요(비우고 보내셔도 됩니다)." : "개인정보 수집 · 이용에 동의해야 신청할 수 있습니다.");
    return;
  }
  const c = consultContext();
  // 카카오톡: 대화창은 누른 그 자리에서 열어야 막히지 않는다(기다린 뒤 열면 팝업 차단) — 내용을 복사하고 연 다음 기록을 남긴다.
  const text = kakao ? consultMessage(name, phone) : "";
  const copied = kakao ? copyText(text) : Promise.resolve(false);
  if (kakao) window.open(kakao, "_blank", "noopener");
  const btn = $("#cfGo");
  const label = btn.textContent;
  btn.disabled = true; btn.textContent = "신청하는 중…";
  try {
    const d = await (await fetch("/api/public/consult", { method: "POST", headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        entry, architectId: chosen.id, name, phone, when: $("#cfWhen").value.trim(),
        message: $("#cfText").value.trim(), address: c.address, work: lastResult?.work || work, use: c.use, area: c.area,
        summary: resultSummary(), agree, via: kakao ? "kakao" : "form",
      }) })).json();
    if (!d.ok) { say(d.message || "신청하지 못했습니다."); return; }
    if (kakao) showKakaoDone(text, await copied);
    else showConsultDone(d.saved, phone);
  } catch {
    if (kakao) showKakaoDone(text, await copied);   // 기록이 안 남아도 카카오톡 대화는 이어진다
    else say("서버에 연결하지 못했습니다 — 아래 연락처로 바로 문의해 주세요.");
  } finally {
    btn.disabled = false; btn.textContent = label;
  }
});

/** 카카오톡 채널 대화창에 붙여 보낼 글 — 고른 건축사가 받아 보는 내용 그대로. */
function consultMessage(name, phone) {
  const c = consultContext();
  const lines = [
    "[법규검토 상담 신청]",
    `주소: ${c.address || "-"}${c.unit ? ` ${c.unit}` : ""}`,
    `공사: ${[lastResult?.work || work, c.use, c.area && `${c.area}㎡`].filter(Boolean).join(" · ")}`,
    lastResult && `확인 결과: ${resultSummary()}`,
    `상담 내용: ${$("#cfText").value.trim()}`,
    (name || phone) && `연락처: ${[name, phone].filter(Boolean).join(" ")}`,
    $("#cfWhen").value.trim() && `연락받기 편한 시간: ${$("#cfWhen").value.trim()}`,
    `(${entry === "agent" ? "중개사" : "개인"} 법규검토 화면에서 보냄)`,
  ];
  return lines.filter(Boolean).join("\n");
}
/** 글을 복사한다 — 성공 여부를 돌려준다(복사가 막힌 브라우저면 화면에 글을 펼쳐 보인다). */
function copyText(text) {
  if (navigator.clipboard?.writeText) return navigator.clipboard.writeText(text).then(() => true, () => copyFallback(text));
  return Promise.resolve(copyFallback(text));
}
function copyFallback(text) {
  const t = document.createElement("textarea");
  t.value = text; t.setAttribute("readonly", ""); t.style.position = "fixed"; t.style.opacity = "0";
  document.body.appendChild(t); t.select();
  let ok = false;
  try { ok = document.execCommand("copy"); } catch { ok = false; }
  t.remove();
  return ok;
}
function showKakaoDone(text, copied) {
  const a = chosen;
  $("#consultForm").hidden = true;
  $("#consultDone").hidden = false;
  $("#consultDone").innerHTML = `<div class="cd-ok">✓ 카카오톡 채널 「${cardEsc(a.kakao)}」 대화창을 열었습니다</div>
    <p>${copied
      ? "상담 내용과 확인 결과를 복사해 두었습니다. 대화창 입력칸에 <b>붙여넣기</b>(휴대폰은 입력칸을 길게 누르기 → 붙여넣기)한 뒤 보내 주세요."
      : "복사가 되지 않았습니다. 아래 내용을 길게 눌러 복사한 뒤 대화창에 붙여 보내 주세요."}
      보내시면 <b>${cardEsc(a.name)}</b>에서 카카오톡으로 답을 드립니다.</p>
    <div class="cd-direct"><a class="go-sub kakao" href="${cardEsc(a.kakaoChat)}" target="_blank" rel="noopener">대화창 다시 열기</a>
      <button type="button" class="go-sub" id="cdCopy">내용 다시 복사</button>
      ${a.phone ? `<a class="go-sub" href="tel:${cardEsc(a.phone.replace(/[^\d+]/g, ""))}">전화 ${cardEsc(a.phone)}</a>` : ""}</div>
    <details class="cd-text"${copied ? "" : " open"}><summary>보낼 내용 보기</summary><pre>${cardEsc(text)}</pre></details>`;
  $("#cdCopy").addEventListener("click", async () => {
    const ok = await copyText(text);
    $("#cdCopy").textContent = ok ? "복사했습니다" : "복사 안 됨 — 아래 내용을 길게 눌러 복사";
  });
  $("#consultDone").scrollIntoView({ behavior: "smooth", block: "center" });
}

function showConsultDone(saved, phone) {
  const a = chosen;
  const c = consultContext();
  const subject = `[법규검토 상담] ${c.address || ""} ${lastResult?.work || work}`.trim();
  const body = `${$("#cfText").value.trim()}\n\n확인 결과: ${resultSummary()}\n연락처: ${phone}`;
  const direct = [
    a.phone && `<a class="go-sub" href="tel:${cardEsc(a.phone.replace(/[^\d+]/g, ""))}">전화 ${cardEsc(a.phone)}</a>`,
    a.email && `<a class="go-sub" href="mailto:${cardEsc(a.email)}?subject=${encodeURIComponent(subject)}&body=${encodeURIComponent(body)}">이메일 보내기</a>`,
  ].filter(Boolean).join("");
  $("#consultForm").hidden = true;
  $("#consultDone").hidden = false;
  $("#consultDone").innerHTML = saved
    ? `<div class="cd-ok">✓ <b>${cardEsc(a.name)}</b>에 상담을 신청했습니다</div>
       <p>${cardEsc(phone)}(으)로 연락드립니다. 급하시면 바로 연락하셔도 됩니다.</p><div class="cd-direct">${direct}</div>`
    : `<div class="cd-warn">이 서버에서는 상담 신청이 저장되지 않습니다</div>
       <p>아래로 <b>${cardEsc(a.name)}</b>에 바로 연락해 주세요. 이메일에는 확인 결과가 함께 적혀 있습니다.</p><div class="cd-direct">${direct}</div>`;
  $("#consultDone").scrollIntoView({ behavior: "smooth", block: "center" });
}

// ── 기록 보기(?log=ID) — 관리자 화면 사이드바 「조회 기록」에서 연다 ─────────
// 그때 입력과 그때 내보낸 결과를 그대로 보인다(다시 조회하지 않는다). 기록 API는 건축사 서버에만 있어
// 공개 서버에서는 이 주소로 열어도 아무것도 나오지 않는다.
const logId = new URLSearchParams(location.search).get("log");
if (logId) showLog(logId);
else goStep(1, { scroll: false });

async function showLog(id) {
  let rec;
  try {
    const r = await fetch("/api/history/public/" + encodeURIComponent(id));
    if (!r.ok) { goStep(1, { scroll: false }); showMsg((await r.json().catch(() => null))?.message || "기록을 찾지 못했습니다."); return; }
    rec = await r.json();
  } catch { goStep(1, { scroll: false }); showMsg("기록을 읽지 못했습니다."); return; }
  const i = rec.input || {};
  viewingLog = true;
  setWork(LABELS[i.work] ? i.work : "용도변경");   // 예전 중개사 기록은 공사 칸이 비어 있다(그때는 용도변경만)
  reached = 4;
  goStep(4, { scroll: false });
  for (const k of ["address", "dong", "floor", "ho", "use", "area", "floors", "floorsBelow", "buildingArea", "violation"]) {
    const el = document.getElementById(k);
    if (el) { el.value = i[k] ?? ""; el.disabled = true; }
  }
  document.querySelectorAll(".work-card, [data-goto]").forEach((b) => { b.disabled = true; });
  $("#go").hidden = true;
  document.querySelector(".save-note")?.remove();
  const banner = document.createElement("div");
  banner.className = "log-banner";
  banner.innerHTML = `기록 보기 — <b>${cardEsc(rec.at || "")}</b> ${cardEsc(rec.who || "")} 조회 · 그때 내보낸 결과입니다(다시 조회하지 않음)`;
  $("#app").prepend(banner);
  document.title = `기록 — ${i.address || ""}`;
  const d = rec.response;
  if (!d?.ok) { showMsg("그때 결과: " + (d?.message || "확인하지 못함")); return; }
  showResult(d);                                     // 기록 보기에서는 상담 칸을 열지 않는다(viewingLog)
}

// ── 관리자 전면 탭 · 보기(관리자판 건축사 서버에서만 — 공개 모드·사용자판은 서버가 그 묶음을 덜어내고 보낸다) ──
// 사용자 보기 = 공개 화면과 같은 모양(건축사 탭 · 조회 기록 없음). 이 PC 브라우저에 기억(처음 화면과 같은 값).
(() => {
  const tabs = $("#frontTabs");
  const view = $("#viewAs");
  if (!tabs && !view) return;
  const KEY = "lawreview.viewAs";
  const get = () => { try { return localStorage.getItem(KEY) || "admin"; } catch { return "admin"; } };
  const apply = (v) => {
    view?.querySelectorAll("button").forEach((b) => b.classList.toggle("on", b.dataset.view === v));
    const arch = tabs?.querySelector('[data-tab="architect"]');
    if (arch) arch.hidden = v === "user";
    document.body.classList.toggle("view-user", v === "user");
  };
  if (view) {
    view.hidden = false;
    view.addEventListener("click", (e) => {
      const b = e.target.closest("button[data-view]");
      if (!b || b.dataset.view === get()) return;
      try { localStorage.setItem(KEY, b.dataset.view); } catch { /* 무시 */ }
      location.reload();                             // 조회 기록 칸(admin-history.js)이 이 값을 읽고 뜬다
    });
  }
  apply(get());
})();

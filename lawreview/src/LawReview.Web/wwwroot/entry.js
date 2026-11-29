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

// ── 대략 일정(11-29 사용자 제공 — 건축사 실무 기준). 법에 처리 기한이 있는 단계(신고 수리 통지 · 사용승인 검사 등)는 원문으로 따로 붙일 것 ──
// 신축 규모(사용자 기준): 소규모 = 단독 · 다가구 · 다세대주택 — 경계 1,000㎡는 건축법 시행령 별표 1의 다가구 · 다세대 정의(주택으로 쓰는
// 1개 동의 바닥면적 합계 1천㎡ 미만, 11-29 원문 확인)와 같다. 중규모 = 근린생활시설 · 사옥 등(3,000㎡ 이하), 대규모 = 3,000㎡ 초과.
// w = 막대 길이용 대략 개월 수(가운데 값) — 화면에는 글자(기간)만 보이고 막대는 비율만 쓴다.
const SCALES = {
  "소규모": "단독 · 다가구 · 다세대주택 (주택 바닥면적 합계 1,000㎡ 미만)",
  "중규모": "근린생활시설 · 사옥 등 (연면적 3,000㎡ 이하)",
  "대규모": "연면적 3,000㎡ 초과",
};
const SCHEDULE = {
  "용도변경": { "": { design: ["2~3주", 0.6, "기존 도면이 있는지에 따라 다릅니다."], permit: ["2~3주", 0.6], build: ["1~2개월 이상", 1.5, "인테리어 범위에 따라 다릅니다."] } },
  "증축": { "": { design: ["2~3개월", 2.5], permit: ["1~2개월", 1.5], build: ["3~6개월", 4.5] } },
  "신축": {
    "소규모": { design: ["3개월 이상", 3.5], permit: ["1~2개월", 1.5, "심의 대상이면 기간이 늘어납니다."], build: ["6~10개월", 8] },
    "중규모": { design: ["6개월", 6], permit: ["1.5~3개월", 2.25, "심의 대상이면 기간이 늘어납니다."], build: ["8~10개월", 9] },
    "대규모": { design: ["1년", 12], permit: ["3개월", 3, "심의 대상이면 기간이 늘어납니다."], build: ["규모에 따라 다름", 14] },
  },
};
const PHASE = { design: "설계", permit: "인허가", build: "시공" };
/** 절차 단계 이름 → 일정 칸(설계 · 인허가 · 시공). 착공신고 · 영업 신고처럼 기간을 주지 않은 단계는 빈칸. */
function phaseOf(t) {
  if (/착공|영업/.test(t)) return "";
  if (/설계|도면/.test(t)) return "design";
  if (/허가|신고|기재변경/.test(t)) return "permit";
  if (/시공|공사/.test(t)) return "build";
  return "";
}
let scale = "소규모";
const plan = () => SCHEDULE[work]?.[work === "신축" ? scale : ""] || null;

// ── 그림 — 사진 자리에 쓰는 건축 축측 도식(SVG) ─────────────────────────────
// 11-29 사용자: "레퍼런스에서 찾은 느낌이 없다" → 레퍼런스 ①(큰 건물 사진 · 사진 카드)과 3-4(축측 매스 도식에 해당 층만 색칠)를
// 우리 것으로 옮긴다. 저작권 걱정이 없고 건축사다운 선 그림 — 결과 화면에서는 그 땅의 실제 로드뷰 · 항공사진을 쓴다.
const ICON = {
  pin: '<path d="M12 21s-7-6.2-7-11a7 7 0 1 1 14 0c0 4.8-7 11-7 11z"/><circle cx="12" cy="10" r="2.5"/>',
  layers: '<path d="M12 3 2 8l10 5 10-5-10-5z"/><path d="m2 13 10 5 10-5"/>',
  area: '<rect x="4" y="4" width="16" height="16" rx="1.5"/><path d="M4 9h16M9 4v16" opacity=".45"/>',
  building: '<path d="M5 21V4h10v17M15 9h4v12M3 21h18M8 8h3M8 12h3M8 16h3"/>',
  stack: '<path d="m12 3 8 4-8 4-8-4 8-4z"/><path d="m4 12 8 4 8-4M4 16.5l8 4 8-4"/>',
  law: '<path d="M6 3h9l3 3v15H6z"/><path d="M15 3v3h3M9 11h6M9 15h6"/>',
  ruler: '<path d="M3 17 17 3l4 4L7 21z"/><path d="m7 13 2 2M10 10l2 2M13 7l2 2"/>',
  plus: '<rect x="4" y="4" width="16" height="16" rx="3"/><path d="M12 8v8M8 12h8"/>',
  check: '<circle cx="12" cy="12" r="9"/><path d="m8 12 3 3 5-6"/>',
  arrow: '<path d="M5 12h14M13 6l6 6-6 6"/>',
  chat: '<path d="M4 5h16v11H9l-5 4z"/>',
};
const svgIcon = (n) => `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${ICON[n] || ""}</svg>`;

const ISO_C = Math.cos(Math.PI / 6);
/** 축측(아이소메트릭) 장면 — parcels [x, y, 폭, 깊이, {hi}] · boxes [x, y, z0, 폭, 깊이, 높이, {hi, floors, hiFloors, ghost}] · pins [{x, y, z, label}] */
function isoScene({ w, h, scale, ox, oy, boxes = [], parcels = [], pins = [], marks = [], theme = "day" }) {
  const P = (x, y, z) => [ox + (x - y) * ISO_C * scale, oy + (x + y) * 0.5 * scale - z * scale];
  const pts = (arr) => arr.map((p) => P(...p).map((v) => v.toFixed(1)).join(",")).join(" ");
  const night = theme === "night";
  // 바꾸는 부분은 차분한 코발트(--blue #2B5A87) 계열로 칠한다 — 11-29 열째 사용자: "파란 포인트는 직관적, 톤만 바꿔라(빗금보다 잘 보인다)".
  // 윗면이 가장 옅고 오른쪽 · 앞면 순으로 짙어진다(먹선 그대로).
  const T = night
    ? { top: "#353A42", px: "#262A30", py: "#2E333A", line: "#9AA1AC", ground: "#22262B", gline: "#3A3F47", hi: ["#6F93B8", "#2B5A87", "#44709C"], hiLine: "#E0E6EC", hiGround: "#2A3644" }
    : { top: "#FFFFFF", px: "#D9D9D9", py: "#EDEDED", line: "#161616", ground: "#F7F7F7", gline: "#C6C6C6", hi: ["#C9D8E8", "#4F769E", "#7E9DBE"], hiLine: "#161616", hiGround: "#E6EDF4" };
  const defs = "";
  let s = "";
  for (const [x, y, pw, pd, o = {}] of parcels)
    s += `<polygon points="${pts([[x, y, 0], [x + pw, y, 0], [x + pw, y + pd, 0], [x, y + pd, 0]])}" fill="${o.hi ? T.hiGround : T.ground}"
      stroke="${o.hi ? T.hiLine : T.gline}" stroke-width="${o.hi ? 1.6 : 1}"${o.hi ? ' stroke-dasharray="5 4"' : ""}/>`;
  const order = [...boxes].sort((a, b) => (a[0] + a[1]) - (b[0] + b[1]) || a[2] - b[2]);
  for (const [x, y, z0, bw, bd, bh, o = {}] of order) {
    const z1 = z0 + bh;
    const c = o.hi ? T.hi : [T.top, T.px, T.py];
    const ln = o.hi ? T.hiLine : T.line;
    const ghost = o.ghost ? ' stroke-dasharray="4 3" fill-opacity="0.25"' : "";
    s += `<g stroke="${ln}" stroke-width="1" stroke-linejoin="round">`
      + `<polygon points="${pts([[x, y + bd, z0], [x + bw, y + bd, z0], [x + bw, y + bd, z1], [x, y + bd, z1]])}" fill="${c[2]}"${ghost}/>`
      + `<polygon points="${pts([[x + bw, y, z0], [x + bw, y + bd, z0], [x + bw, y + bd, z1], [x + bw, y, z1]])}" fill="${c[1]}"${ghost}/>`
      + `<polygon points="${pts([[x, y, z1], [x + bw, y, z1], [x + bw, y + bd, z1], [x, y + bd, z1]])}" fill="${c[0]}"${ghost}/>`;
    const n = o.floors || 0, fh = n ? bh / n : 0;
    for (let k = 1; k < n; k++) {
      const z = z0 + k * fh;
      s += `<polyline points="${pts([[x, y + bd, z], [x + bw, y + bd, z], [x + bw, y, z]])}" fill="none" stroke-width="0.7" opacity="0.55"/>`;
    }
    for (const k of o.hiFloors || []) {
      const za = z0 + k * fh, zb = za + fh;
      s += `<polygon points="${pts([[x, y + bd, za], [x + bw, y + bd, za], [x + bw, y + bd, zb], [x, y + bd, zb]])}" fill="${T.hi[2]}" stroke="${T.hiLine}"/>`
        + `<polygon points="${pts([[x + bw, y, za], [x + bw, y + bd, za], [x + bw, y + bd, zb], [x + bw, y, zb]])}" fill="${T.hi[1]}" stroke="${T.hiLine}"/>`;
    }
    s += `</g>`;
  }
  for (const p of pins) {
    const [px, py] = P(p.x, p.y, p.z || 0);
    s += `<line x1="${px}" y1="${py}" x2="${px}" y2="${py - 44}" stroke="${night ? "#E0E6EC" : "#161616"}" stroke-width="1.2"/>`
      + `<circle cx="${px}" cy="${py - 50}" r="6" fill="${night ? "#6F93B8" : "#2B5A87"}" stroke="${night ? "#161616" : "#fff"}" stroke-width="2.5"/>`;
    if (p.label) {
      const lw = p.label.length * 12.6 + 22;
      s += `<g transform="translate(${(p.left ? px - 14 - lw : px + 14).toFixed(1)},${(py - 68).toFixed(1)})"><rect rx="7" width="${lw}" height="30" fill="${night ? "#FFFFFF" : "#1B1E22"}"/>`
        + `<text x="11" y="20" font-size="13" font-weight="700" fill="${night ? "#1B1E22" : "#FFFFFF"}">${p.label}</text></g>`;
    }
  }
  for (const m of marks) {                            // 번호 표시(필요한 이유 그림)
    const [mx, my] = P(m.x, m.y, m.z || 0);
    s += `<circle cx="${mx}" cy="${my}" r="14" fill="#1B1E22" stroke="#fff" stroke-width="2"/><text x="${mx}" y="${my + 4.5}" text-anchor="middle" font-size="12" font-weight="700" fill="#fff">${m.t}</text>`;
  }
  return `<svg viewBox="0 0 ${w} ${h}" xmlns="http://www.w3.org/2000/svg" aria-hidden="true" font-family="Pretendard Variable, Pretendard, Malgun Gothic, sans-serif">${defs}${s}</svg>`;
}
const ART = {
  /** 한 구획 — 가운데 필지 하나(점선 · 핀) */
  city(theme = "day", label = "동교동 153-8") {
    const parcels = [], boxes = [];
    for (const [x, y, f] of [[0, 0, 5], [7, 0, 8], [14, 0, 4], [0, 7, 6], [7, 7, 0], [14, 7, 2], [0, 14, 3], [7, 14, 1], [14, 14, 3]]) {
      const hi = f === 0;
      parcels.push([x, y, 6, 6, { hi }]);
      boxes.push(hi ? [x + 0.9, y + 0.9, 0, 4.2, 4.2, 4 * 1.1, { floors: 4, hiFloors: [0] }] : [x + 0.6, y + 0.6, 0, 4.8, 4.8, f * 1.1, { floors: f }]);
    }
    return isoScene({ w: 640, h: 500, scale: 15.5, ox: 320, oy: 100, parcels, boxes, theme, pins: [{ x: 9.9, y: 9.9, z: 4.4, label, left: theme === "day" }] });   // 첫 화면은 오른쪽에 예시 카드가 있어 이름표를 왼쪽에
  },
  신축() {
    return isoScene({ w: 360, h: 230, scale: 15, ox: 180, oy: 112, parcels: [[0, 0, 6, 6, { hi: true }]],
      boxes: [[0.8, 0.8, 0, 4.4, 4.4, 5.5, { hi: true, floors: 5 }]] });
  },
  증축() {
    return isoScene({ w: 360, h: 230, scale: 15, ox: 180, oy: 112, parcels: [[0, 0, 6, 6]],
      boxes: [[0.8, 0.8, 0, 4.4, 3.0, 3.3, { floors: 3 }], [0.8, 0.8, 3.3, 4.4, 3.0, 1.1, { hi: true, floors: 1 }], [0.8, 3.8, 0, 4.4, 1.6, 2.2, { hi: true, floors: 2 }]] });
  },
  용도변경() {
    return isoScene({ w: 360, h: 230, scale: 15, ox: 180, oy: 112, parcels: [[0, 0, 6, 6]],
      boxes: [[0.8, 0.8, 0, 4.4, 4.4, 4.4, { floors: 4, hiFloors: [0] }]] });
  },
  /** 필요한 이유 — 한 건물에 위험 세 군데 번호 */
  why() {
    return isoScene({ w: 520, h: 420, scale: 31, ox: 260, oy: 150, parcels: [[0, 0, 7, 7, { hi: true }]],
      boxes: [[1.2, 1.2, 0, 4.6, 4.6, 5.2, { floors: 4, hiFloors: [0] }]],
      marks: [{ x: 0.2, y: 6.8, t: "01" }, { x: 5.8, y: 4, z: 0.6, t: "02" }, { x: 3.5, y: 3.5, z: 5.2, t: "03" }] });
  },
};
/** 층별 현황 도식(3-4) — 대장 층 개요를 쌓고, 이번에 바꾸는 층만 색칠한다. */
function floorArt(d, unitLabels) {
  const b = (d.building?.buildings || []).find((x) => !x.annex && (x.floors || []).length);
  if (!b) return "";
  const labels = [...new Set(b.floors.map((f) => f.label))];
  const num = (l) => { const m = /(\d+)/.exec(l); return m ? +m[1] : 0; };
  const above = labels.filter((l) => !/지하/.test(l)).sort((p, q) => num(p) - num(q));
  const below = labels.filter((l) => /지하/.test(l)).sort((p, q) => num(p) - num(q));
  if (!above.length) return "";
  const n = above.length, fh = 1.2, s = Math.min(30, 230 / ((n + below.length) * fh + 4));
  const uses = (l) => [...new Set(b.floors.filter((f) => f.label === l).map((f) => f.use))].join(" · ");
  const boxes = above.map((l, k) => [0, 0, k * fh, 6, 6, fh, { hi: unitLabels.includes(l), floors: 1 }]);
  below.forEach((l, k) => boxes.push([0, 0, -(k + 1) * fh, 6, 6, fh, { hi: unitLabels.includes(l), ghost: true }]));
  const svg = isoScene({ w: 580, h: 340, scale: s, ox: 150, oy: 340 - 6 * s - below.length * fh * s - 18, parcels: [[-1, -1, 8, 8]], boxes });
  const P = (z) => 340 - 6 * s - below.length * fh * s - 18 + 6 * 0.5 * s - z * s;   // 오른쪽 모서리(x=6, y=0) 높이
  const tag = [...above.map((l, k) => [l, k * fh + fh / 2]), ...below.map((l, k) => [l, -(k + 0.5) * fh])]
    .map(([l, z]) => `<text x="${(150 + 6 * ISO_C * s + 16).toFixed(1)}" y="${(P(z) + 5).toFixed(1)}" font-size="18" fill="${unitLabels.includes(l) ? "#161616" : "#6F6F6F"}"
      font-weight="${unitLabels.includes(l) ? 700 : 500}">${cardEsc(l)} ${cardEsc(uses(l))}</text>`).join("");
  return svg.replace("</svg>", `${tag}</svg>`);
}

// 첫 화면 그림 위에 띄우는 예시 결과 — 실제 조회 결과 한 건(11-29 동교동 153-8, 엔진이 낸 그대로).
const SAMPLE = [
  ["용도 · 용도지역", "제2종 근린생활시설 · 제2종일반주거지역 허용", "가능", "ok"],
  ["허가 · 신고", "같은 시설군 — 기재변경 신청 없음", "신청 필요 없음", "ok"],
  ["주차", "추가 확보 없이 용도변경", "추가 설치 없음", "ok"],
  ["장애인 편의시설", "의무 3가지 · 권장 6가지", "설치 대상", "sum"],
];
// 근거 법령 띠(레퍼런스 ① 로고 줄) — 체크리스트가 실제로 원문을 읽는 법령들
const LAWS = ["건축법", "국토계획법", "주차장법", "하수도법", "장애인등편의법", "소방시설법", "시 · 군 조례"];
const SCOPE_ICON = { "기본사항": "law", "규모": "ruler", "추가 필요사항": "plus", "건축사 세부 확인": "check" };

// ── 화면 뼈대 — 한 장으로 이어지는 화면(11-29 넷째: 레퍼런스 구획별 보드 1-1 ~ 5-4 · 받은 이미지 ①~④를 실제로 옮김) ─────────
$("#app").innerHTML = `
<ol class="stepper" id="stepper">${STEPS.map((s, i) => `<li data-step="${i + 1}"><button type="button" data-goto="${i + 1}" aria-label="${i + 1}단계 ${s}" disabled>
  <span class="st-no">${i + 1}</span><span class="st-name">${s}</span></button></li>`).join("")}</ol>

<section class="hero step" id="step1">
  <div class="hero-stage">
    <div class="hero-copy">
      <p class="kick">Pre-review · ${WHO} 법규검토</p>
      <h1>이 땅에, 이 건물에<br>무엇을 할 수 있을까요</h1>
      <p class="hero-lead">주소 하나로 건축법 · 국토계획법 · 시 · 군 조례 원문을 기준으로 먼저 확인합니다. 원문으로 정해지는 것은 결론을 내고, 도면 · 현장으로 정해지는 것은 건축사가 확인합니다.</p>
      <div class="hero-cta"><a class="pill-go" href="#worksHead">법규검토 시작 ${svgIcon("arrow")}</a></div>
    </div>
    <div class="hero-art" id="heroArt"></div>
    <figure class="hero-sample" aria-label="예시 결과">
      <div class="hs-cap"><b>예시</b><span>실제 조회 결과 · 11-29</span></div>
      <div class="hs-title">일반음식점 가능</div>
      <ul class="hs-rows">${SAMPLE.map(([q, me, r, t]) => `<li><div>${q}<span>${me}</span></div><em class="rt-${t}">${r}</em></li>`).join("")}</ul>
    </figure>
  </div>
  <div class="hero-stats" id="heroStats">
    <div><b id="statUses">29호 146목</b><span>건축법 시행령 별표 1 용도 분류를 현행 원문으로</span></div>
    <div><b>7단계</b><span>문의부터 완공까지 절차와 대략 일정</span></div>
    <div><b>30초</b><span>주소 하나로 확인 (처음 조회 기준)</span></div>
    <div><b>2곳</b><span>무료 확인 · 이후 건축사 상담으로 연결</span></div>
  </div>
  <div class="law-strip" aria-label="근거 법령">${LAWS.map((l) => `<span>${svgIcon("law")}${l}</span>`).join("")}</div>
  <div class="works-head" id="worksHead">
    <div><p class="kick">Step 01</p><h2 class="sec-title">무엇을<br>하시나요?</h2></div>
    <p class="sec-lead">공사 종류를 고르면 문의부터 완공까지의 절차와 대략 일정, 법규검토가 먼저 필요한 이유를 차례로 보여 드리고, 그다음 주소로 확인합니다.</p>
  </div>
  <div class="work-cards">${Object.entries(WORKS).map(([w, d], i) => `<button type="button" class="work-card" data-work="${w}">
    <span class="wc-art">${ART[w]()}</span>
    <span class="wc-cap"><span class="wc-no">0${i + 1}</span><b>${w}</b><span class="wc-go">${svgIcon("arrow")}</span></span>
    <span class="wc-desc">${d.desc}</span><small>${d.eg}</small></button>`).join("")}</div>
</section>

<section class="sec step band-white" id="step2" hidden>
  <div class="sec-head"><div><p class="kick">Step 02 · Timeline</p><h2 id="flowTitle"></h2></div><button type="button" class="link-btn" data-goto="1">공사 종류 바꾸기</button></div>
  <p class="sec-lead">원을 누르면 그 단계에서 누가 무엇을 하는지, 정한 조문과 대략 기간이 아래에 나옵니다.</p>
  <div class="scale-pick" id="scalePick" data-only="신축" hidden>${Object.entries(SCALES).map(([k, d]) =>
    `<button type="button" data-scale="${k}"><b>${k}</b><span>${d}</span></button>`).join("")}</div>
  <div class="tl-wrap" id="tlWrap"><svg class="tl-line" id="tlLine" aria-hidden="true"></svg><div id="journey"></div></div>
  <div class="tl-detail" id="tlDetail"></div>
  <div class="sched" id="sched"></div>
  <div class="step-nav"><button type="button" class="btn-sub" data-goto="1">← 공사 종류</button>
    <button type="button" class="go" data-goto="3">다음 — 법규검토가 왜 먼저인가요?</button></div>
</section>

<section class="sec step" id="step3" hidden>
  <div class="why-grid">
    <figure class="why-art"><div class="why-pic">${ART.why()}</div><div class="why-badge">계약 · 설계<br><b>전에 먼저</b></div></figure>
    <div>
      <p class="kick">Step 03</p>
      <h2 id="whyTitle"></h2>
      <p class="sec-lead" id="whyLead"></p>
      <ol class="risks" id="risks"></ol>
    </div>
  </div>
  <h3 class="sub-h scope-h">이 법규검토에서 확인하는 것</h3>
  <div class="scope" id="scope"></div>
  <p class="scope-note">법령 원문으로 정해지는 것은 결론을 내고, 도면 · 현장으로 정해지는 것은 「건축사 확인」으로 표시합니다. 결과 맨 아래에서 등록 건축사에게 상담을 신청할 수 있습니다.</p>
  <div class="step-nav"><button type="button" class="btn-sub" data-goto="2">← 진행 절차</button>
    <button type="button" class="go" data-goto="4">법규검토 시작</button></div>
</section>

<section class="step check-sec" id="step4" hidden>
  <div class="check-hero band-dark">
    <div class="ch-copy">
      <p class="kick">Step 04 · Check</p>
      <h2 id="checkTitle"></h2>
      <p class="sec-lead">주소를 넣고 확인하기를 누르세요. 지번 · 도로명 모두 됩니다.</p>
      <p class="plan-note" id="planNote"></p>
    </div>
    <div class="ch-art">${ART.city("night", "이 땅")}</div>
  </div>
  <div class="check-band" id="formBody">
    <div class="cb-main">
      <label class="field"><span>주소</span><input id="address" placeholder="예: 서울특별시 마포구 동교동 153-8" autocomplete="street-address"></label>
    </div>
    <div class="cb-more">
      <div class="cb-use"><label class="field"><span id="useLabel">지을 용도</span>
        <input id="use" placeholder="예: 휴게음식점, 사무소, 학원" autocomplete="off">
        <span class="hint">업종을 치면 건축법 시행령 별표 1(현행 원문)에서 그 낱말이 나오는 목을 보여 줍니다</span>
      </label></div>
      <label class="field"><span id="areaLabel">연면적 (㎡)</span><input id="area" inputmode="decimal" placeholder="예: 330"></label>
      <label class="field" data-only="용도변경" hidden><span>층</span><input id="floor" placeholder="예: 2, 지하1"></label>
      <label class="field" data-only="용도변경" hidden><span>동 (여러 동일 때만)</span><input id="dong" placeholder="모르면 비워 두세요"></label>
      <label class="field" data-only="신축 증축" hidden><span>지상 층수 (공사 뒤)</span><input id="floors" inputmode="numeric" placeholder="예: 4"></label>
      <label class="field" data-only="신축 증축" hidden><span>지하 층수 (없으면 0)</span><input id="floorsBelow" inputmode="numeric" placeholder="모르면 비움"></label>
      <label class="field" data-only="신축 증축" hidden><span>건축면적 (㎡)</span><input id="buildingArea" inputmode="decimal" placeholder="1층 바닥 — 모르면 비움"></label>
    </div>
    <p class="hint" data-only="용도변경" hidden>층만 적으면 됩니다 — 호수는 적지 않아도 됩니다. 같은 층을 나눠 쓰면 면적에 내 칸 면적만 적으세요.</p>
    <p class="hint" data-only="신축 증축" hidden>층수 · 건축면적은 건축허가 · 신고 구분과 건폐율에 씁니다. 모르면 비워 두세요.</p>
    <p class="msg" id="msg" hidden></p>
    <div class="cb-foot"><p class="save-note">넣은 주소와 확인 결과는 문의에 답하기 위해 저장됩니다.</p>
      <button type="button" class="go" id="go">확인하기</button></div>
  </div>
</section>

<section id="result" hidden>
  <div class="res-hero">
    <figure class="res-photo" id="resPhoto"><div class="ph-frame"><div class="ph-empty">건물 사진</div></div></figure>
    <div class="res-head">
      <p class="kick" id="resKick">확인 결과</p>
      <h2 class="res-title" id="resTitle"></h2>
      <div class="res-counts" id="resCounts"></div>
      <div class="res-facts" id="site"></div>
    </div>
  </div>
  <div class="use-warn-banner" id="useWarn" hidden></div>
  <div class="res-body">
    <nav class="res-toc" id="resToc" aria-label="결과 목차"></nav>
    <div>
      <p class="guide" id="resGuide">원문에서 정해지는 것은 결론을 내고, 도면 · 현장으로 정해지는 것은 「건축사 확인」으로 표시합니다. 줄을 누르면 산정 과정과 원문이 펼쳐집니다.</p>
      <div class="cards" id="cards"></div>
      <section class="res-floors" id="siteFloors" hidden></section>
    </div>
  </div>
  <div class="cta-strip" id="ctaStrip" hidden>
    <div><p class="kick">Next</p><p class="cta-title">이 결과 그대로, 건축사와 상담하세요</p></div>
    <button type="button" class="pill-go light" data-goto="5">상담 신청 ${svgIcon("arrow")}</button>
  </div>
</section>

<section class="panel ask" id="ask" hidden>
  <h2>이 주소로 물어보기 <small id="askLeft"></small></h2>
  <p class="ask-note">위 확인 결과에 실린 법령 원문으로만 답합니다. 원문으로 정해지지 않는 것은 "건축사 확인 필요"로 답합니다. 주소 하나에 5번까지.</p>
  <textarea id="askText" rows="3" maxlength="500" placeholder="예) 1층을 카페로 쓰면 주차장을 더 만들어야 하나요?" disabled></textarea>
  <button type="button" class="go" id="askGo" disabled>먼저 위에서 확인하기를 누르세요</button>
  <div class="ask-list" id="askList"></div>
</section>

<section class="consult-band" id="consult" hidden>
  <div class="consult-side" id="consultSide">
    <p class="kick">Step 05 · Consult</p>
    <h2>건축사에게<br>상담 받기</h2>
    <p class="step-lead" id="consultLead">위 확인 결과를 가지고 등록 건축사와 상담할 수 있습니다. 건축사를 고르고 신청하면 확인 결과가 함께 전달됩니다.</p>
    <div class="arch-list" id="archList" role="radiogroup" aria-label="등록 건축사"></div>
  </div>
  <div class="consult-main">
  <p class="consult-pick" id="consultPick">왼쪽에서 상담할 등록 건축사를 고르면 신청서가 나옵니다.</p>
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
  </div>
</section>`;
$("#heroArt").innerHTML = ART.city();
// 큰 숫자 줄 — 별표 1 호 · 목 수는 서버가 읽은 현행 원문에서 센다(숫자를 박아 두지 않는다).
fetch("/api/uses").then((r) => r.json()).then((u) => {
  if (!u?.classes?.length) return;
  const items = u.classes.reduce((a, c) => a + (c.items || []).length, 0);
  $("#statUses").textContent = `${u.classes.length}호 ${items}목`;
}).catch(() => {});


// ── 단계 이동 — 한 장으로 이어지는 화면이라 단계 버튼은 그 구획으로 내려간다 ──────────────
let current = 1;                                     // 지금 보고 있는 단계(화면 위치로 바뀐다)
let viewingLog = false;                              // 관리자 기록 보기(?log=) — 상담 신청을 받지 않는다
const consultOpen = () => $("#consult").dataset.open === "1";

function paintStepper() {
  document.querySelectorAll("#stepper li").forEach((li) => {
    const k = +li.dataset.step;
    li.classList.toggle("current", k === current);
    li.classList.toggle("done", k < current || (k === 4 && !!lastResult));
    li.classList.toggle("ready", k === 5 && current !== 5 && consultOpen());
    li.querySelector("button").disabled = k === 1 ? false : k === 5 ? !consultOpen() : !work;
  });
}
function showSections() {
  const below = current >= 4;
  for (let i = 1; i <= 4; i++) $(`#step${i}`).hidden = below ? i !== 4 : i !== current;
  $("#result").hidden = !(below && lastResult);
  $("#ask").hidden = !(below && lastResult && $("#ask").dataset.ready);
  $("#consult").hidden = !(below && consultOpen());
  if (work && current === 2) renderTimeline();       // 보이는 폭으로 다시 그린다
}
function goStep(n, { scroll = true } = {}) {
  if (n > 1 && n < 5 && !work) n = 1;
  if (n === 5 && !consultOpen()) n = 4;
  current = n;
  showSections();
  paintStepper();
  if (!scroll) return;
  if (n === 5) { $("#consult").scrollIntoView({ behavior: "smooth", block: "start" }); return; }
  window.scrollTo({ top: 0, behavior: "smooth" });
}
document.addEventListener("click", (e) => {
  const b = e.target.closest("[data-goto]");
  if (!b || b.disabled) return;
  goStep(+b.dataset.goto);
  if (+b.dataset.goto === 4) setTimeout(() => $("#address")?.focus({ preventScroll: true }), 400);
});

function setWork(w) {
  if (work && w !== work) clearResult();             // 다른 공사의 결과는 지운다(그 공사 기준으로 낸 결과라서)
  work = w;
  document.querySelectorAll(".work-card").forEach((b) => b.classList.toggle("active", b.dataset.work === w));
  document.querySelectorAll("[data-only]").forEach((el) => { el.hidden = !el.dataset.only.split(" ").includes(w); });
  $("#useLabel").textContent = LABELS[w].use;
  $("#areaLabel").textContent = LABELS[w].area;
  $("#flowTitle").textContent = `${w} — 문의부터 완공까지`;
  tlPick = JOURNEY[w].findIndex((s) => s.here);
  renderTimeline();
  $("#whyTitle").textContent = `${w} 전에 법규검토가 먼저 필요한 이유`;
  $("#whyLead").textContent = WHY[w].lead;
  $("#risks").innerHTML = WHY[w].risks.map(([t, d], i) => `<li class="risk"><span class="risk-no">0${i + 1}</span><div><b>${t}</b><p>${d}</p></div></li>`).join("");
  $("#scope").innerHTML = SCOPE[w].map(([g, d]) => `<div class="scope-tile"><i>${svgIcon(SCOPE_ICON[g] || "check")}</i><b>${g}</b><span>${d}</span></div>`).join("");
  $("#checkTitle").textContent = `${w} 법규검토`;
}
document.querySelectorAll(".work-card").forEach((b) => b.addEventListener("click", () => { setWork(b.dataset.work); goStep(2); }));

// ── 2 타임라인 — 위 줄 왼쪽 → 오른쪽, 오른쪽 끝에서 휘어 아래 줄 오른쪽 → 왼쪽(받은 레퍼런스 ③) ──
let tlPick = 1;
const star = (x, y) => `<path class="tl-start" d="M${x} ${y - 8}L${x + 2.2} ${y - 2.2}L${x + 8} ${y}L${x + 2.2} ${y + 2.2}L${x} ${y + 8}L${x - 2.2} ${y + 2.2}L${x - 8} ${y}L${x - 2.2} ${y - 2.2}Z"/>`;
function renderTimeline() {
  const steps = JOURNEY[work] || [];
  const box = $("#tlWrap");
  const W = box.clientWidth || 1100, n = steps.length, top = Math.ceil(n / 2), bottom = n - top;
  const y1 = 46, y2 = 200, r = (y2 - y1) / 2, left = 80, gap = 70, right = W - 40 - r - gap;
  const xTop = (i) => left + (right - left) * (top === 1 ? 0 : i / (top - 1));
  const sp = (right - left) / Math.max(top - 1, 1);
  const xBot = (j) => right - sp * (j + 0.5);
  const pos = steps.map((_, i) => (i < top ? [xTop(i), y1] : [xBot(i - top), y2]));
  const endX = bottom ? right - sp * bottom : right;
  $("#tlLine").innerHTML = `<path d="M ${left - 50} ${y1} L ${right + gap} ${y1} A ${r} ${r} 0 0 1 ${right + gap} ${y2} L ${endX} ${y2}"/>
    ${star(left - 50, y1)}${star(endX, y2)}<text class="tl-mark" x="${left - 50}" y="${y1 - 16}" text-anchor="middle">START</text><text class="tl-mark" x="${endX}" y="${y2 + 26}" text-anchor="middle">완공</text>`;
  const p = plan();
  $("#journey").innerHTML = steps.map((s, i) => {
    const ph = phaseOf(s.t);
    return `<button type="button" class="tl-node${i === tlPick ? " on" : ""}" data-i="${i}" style="left:${pos[i][0]}px;top:${pos[i][1]}px">
      <i>${String(i + 1).padStart(2, "0")}</i><b>${s.t}</b>${s.here ? `<span class="tl-here">지금 여기</span>` : ""}
      <small>${ph && p?.[ph] ? p[ph][0] : s.here ? "이 화면에서 바로" : ""}</small></button>`;
  }).join("");
  $("#journey").querySelectorAll(".tl-node").forEach((b) => b.addEventListener("click", () => {
    tlPick = +b.dataset.i;
    renderTimeline();
    if (window.innerWidth < 900) $("#tlDetail").scrollIntoView({ behavior: "smooth", block: "nearest" });   // 휴대폰은 상세가 목록 아래라
  }));
  document.querySelectorAll("#scalePick button").forEach((b) => b.classList.toggle("on", b.dataset.scale === scale));
  renderStepDetail();
  renderSchedule();
}
function renderStepDetail() {
  const s = (JOURNEY[work] || [])[tlPick];
  if (!s) { $("#tlDetail").innerHTML = ""; return; }
  const ph = phaseOf(s.t), p = plan()?.[ph];
  $("#tlDetail").innerHTML = `<div class="tld-no">${String(tlPick + 1).padStart(2, "0")}</div>
    <div class="tld-body"><h3>${s.t}</h3><p class="tld-who">${s.who}</p><p>${s.d}</p>${s.law ? `<p class="tld-law">정한 조문 — ${s.law}</p>` : ""}</div>
    <div class="tld-time"><span>대략 기간</span><b>${p ? p[0] : s.here ? "주소 확인 30초 안팎" : "—"}</b>
      <small>${p ? (p[2] ? p[2] + " " : "") + "정확한 일정은 건축사와 따져 봐야 합니다." : s.here ? "처음 조회는 법령 원문을 받느라 20초쯤 걸립니다." : "이 단계는 기간을 따로 잡지 않았습니다."}</small></div>`;
}
function renderSchedule() {
  const p = plan();
  if (!p) { $("#sched").innerHTML = ""; return; }
  const total = ["design", "permit", "build"].reduce((a, k) => a + p[k][1], 0);
  $("#sched").innerHTML = `<div class="sched-head"><b>대략 일정${work === "신축" ? ` — 신축 ${scale}` : ` — ${work}`}</b><span>막대 길이는 기간의 대략적인 비율</span></div>
    <div class="sched-bar">${["design", "permit", "build"].map((k) =>
      `<div class="s-${k}" style="flex:${p[k][1] / total}"><b>${PHASE[k]}</b>${p[k][0]}</div>`).join("")}</div>
    <p class="sched-note">대략적인 기간입니다. 도면 유무 · 심의 · 관계 기관 협의 · 공사 범위에 따라 달라지므로 정확한 일정은 건축사와 따져 봐야 합니다.</p>`;
}
document.querySelectorAll("#scalePick button").forEach((b) => b.addEventListener("click", () => { scale = b.dataset.scale; renderTimeline(); }));
let tlResize = 0;
window.addEventListener("resize", () => { clearTimeout(tlResize); tlResize = setTimeout(() => { if (work) renderTimeline(); }, 150); });

function clearResult() {
  lastResult = null;
  $("#result").hidden = true;
  $("#cards").innerHTML = "";
  $("#ask").hidden = true;
  delete $("#ask").dataset.ready;
  $("#askList").innerHTML = "";
  $("#consult").dataset.open = "";
  $("#consult").hidden = true;
  $("#ctaStrip").hidden = true;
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
    <p class="maint-sub">건축물대장 없이 판정하면 결과가 틀릴 수 있어 확인을 잠시 멈췄습니다. 잠시 뒤 다시 확인해 주세요.</p>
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
  else if (work === "용도변경") {
    const f = lastResult?.input?.floor;
    rows.push(["해당 층 대장 용도", f ? `대장 층별 개요에 「${cardEsc(f)}층」이 없습니다 — 아래 층별 현황에서 층을 확인해 주세요` : "층을 넣지 않아 해당 층을 고르지 않았습니다"]);
  }
  // 층별 면적표(대장) — 용도변경이면 고른 층을 강조한다(11-28 사용자 지시).
  const unit = d.unit || [];
  const mine = (f) => unit.some((u) => u.label === f.label && u.use === f.use && Math.abs((u.area || 0) - (f.area || 0)) < 0.01);
  const blds = (b?.buildings || []).filter((x) => (x.floors || []).length);
  const table = blds.length ? `<div class="site-floors"><table><thead><tr><th>동</th><th>층</th><th>용도</th><th class="num">면적(㎡)</th></tr></thead><tbody>${
    blds.map((x) => x.floors.map((f, i) => `<tr class="${work === "용도변경" && mine(f) ? "hl" : ""}">
        <td>${i === 0 ? cardEsc(x.dong || "") + (x.height > 0 ? `<br><small>높이 ${fmt(x.height)}m</small>` : "") : ""}</td>
        <td>${cardEsc(f.label)}</td><td>${cardEsc(f.use)}</td><td class="num">${fmt(f.area)}</td></tr>`).join("")).join("")
  }</tbody></table></div>${work === "용도변경" && unit.length ? `<p class="site-note">색칠한 층이 이번에 용도를 바꾸는 층입니다.</p>` : ""}` : "";
  const FACT_ICON = { "주소": "pin", "지역·지구": "layers", "대지면적": "area", "건축물대장": "building", "해당 층 대장 용도": "stack" };
  const ORDER = ["주소", "대지면적", "지역·지구", "건축물대장", "해당 층 대장 용도"];
  rows.sort((p, q) => ORDER.indexOf(p[0]) - ORDER.indexOf(q[0]));
  $("#site").innerHTML = rows.map(([k, v]) => `<div class="fact${["지역·지구", "건축물대장", "해당 층 대장 용도"].includes(k) ? " wide" : ""}"><i>${svgIcon(FACT_ICON[k] || "pin")}</i><span>${k}</span><b>${v}</b></div>`).join("");
  const art = floorArt(d, unit.map((u) => u.label));
  $("#siteFloors").innerHTML = table ? `<h3>층별 현황 <small class="empty">건축물대장</small></h3><div class="floors-grid">${art ? `<div class="floor-art">${art}</div>` : ""}<div>${table}</div></div>` : "";
  $("#siteFloors").hidden = !table;
  renderPhoto(s);
}

/** 결과 사진 칸 — 로드뷰(카카오맵, 키가 있을 때) · 항공사진(브이월드) 둘 중 고르기. 로드뷰는 필지에서 가장 가까운 촬영 지점(60m 안)에서
 *  필지 쪽을 바라보게 띄운다. 키가 없거나, 등록 안 된 주소에서 열었거나, 근처에 로드뷰가 없으면 항공사진. */
let mapKey = null;                                   // 카카오 지도 JavaScript 키(설정) — 한 번만 묻는다
let kakaoReady = null;
function loadKakao(key) {
  if (kakaoReady) return kakaoReady;
  kakaoReady = new Promise((ok, fail) => {
    const sc = document.createElement("script");
    sc.src = `https://dapi.kakao.com/v2/maps/sdk.js?appkey=${encodeURIComponent(key)}&autoload=false`;
    sc.onload = () => (window.kakao?.maps?.load ? kakao.maps.load(() => ok(kakao)) : fail(new Error("sdk")));
    sc.onerror = () => fail(new Error("load"));
    document.head.appendChild(sc);
    setTimeout(() => fail(new Error("timeout")), 8000);   // 등록 안 된 도메인이면 load가 끝나지 않는다
  });
  kakaoReady.catch(() => { kakaoReady = null; });
  return kakaoReady;
}
/** 두 점 사이 방위각(북 0° · 시계 방향) — 로드뷰가 필지를 바라보게 */
function bearing(lat1, lng1, lat2, lng2) {
  const r = Math.PI / 180, y = Math.sin((lng2 - lng1) * r) * Math.cos(lat2 * r);
  const x = Math.cos(lat1 * r) * Math.sin(lat2 * r) - Math.sin(lat1 * r) * Math.cos(lat2 * r) * Math.cos((lng2 - lng1) * r);
  return (Math.atan2(y, x) / r + 360) % 360;
}
async function renderPhoto(s) {
  const box = $("#resPhoto");
  if (!(s.x && s.y)) { box.innerHTML = `<div class="ph-frame"><div class="ph-empty">이 주소의 위치를 받지 못해 사진이 없습니다.</div></div>`; return; }
  const big = `https://map.kakao.com/link/roadview/${s.y},${s.x}`;
  box.innerHTML = `<div class="ph-frame"><div class="ph-view" id="phView"></div>
      <div class="ph-tabs" id="phTabs"><button type="button" data-ph="road">로드뷰</button><button type="button" data-ph="air">항공사진</button></div></div>
    <figcaption><span id="phCap"></span><a href="${big}" target="_blank" rel="noopener">카카오맵 로드뷰 크게 보기 ↗</a></figcaption>`;
  const view = $("#phView"), cap = $("#phCap");
  const mark = (k) => box.querySelectorAll("#phTabs button").forEach((b) => b.classList.toggle("on", b.dataset.ph === k));
  const air = (note) => {
    mark("air");
    view.innerHTML = `<img alt="${cardEsc(s.address)} 항공사진" src="/api/public/aerial?x=${s.x}&y=${s.y}"><span class="pin" title="필지 위치"></span>`;
    view.querySelector("img").addEventListener("error", () => { view.innerHTML = `<div class="ph-empty">사진을 받지 못했습니다.</div>`; });
    cap.textContent = note || "항공사진 · 브이월드 — 빨간 점이 이 필지";
  };
  const road = async () => {
    mark("road");
    view.innerHTML = `<div class="ph-empty">로드뷰를 여는 중…</div>`;
    try {
      if (mapKey === null) mapKey = (await (await fetch("/api/public/mapkey")).json()).kakao || "";
      if (!mapKey) throw new Error("nokey");
      const k = await loadKakao(mapKey);
      const pos = new k.maps.LatLng(s.y, s.x);
      const panoId = await new Promise((ok) => new k.maps.RoadviewClient().getNearestPanoId(pos, 60, ok));
      if (!panoId) { air("이 필지 60m 안에 로드뷰가 없어 항공사진을 보입니다 — 브이월드"); return; }
      view.innerHTML = "";
      const rv = new k.maps.Roadview(view);
      k.maps.event.addListener(rv, "init", () => {
        const p = rv.getPosition();
        rv.setViewpoint({ pan: bearing(p.getLat(), p.getLng(), s.y, s.x), tilt: 0, zoom: 0 });
      });
      rv.setPanoId(panoId, pos);
      cap.textContent = "로드뷰 · 카카오맵 — 가장 가까운 촬영 지점에서 이 필지 쪽을 봅니다(촬영 시점은 지금과 다를 수 있음)";
    } catch {
      air();
      box.querySelector('[data-ph="road"]').disabled = true;
    }
  };
  box.querySelectorAll("#phTabs button").forEach((b) => b.addEventListener("click", () => (b.dataset.ph === "road" ? road() : air())));
  road();
}

/** 층이 많으면 표가 안에서 스크롤된다 — 색칠한 층이 가운데 보이게 내려 둔다(태평로1가 31 신관 1층은 30줄 중 22번째). 결과가 보인 뒤에 부른다. */
function scrollFloorTable() {
  const hl = $("#siteFloors .site-floors tr.hl");
  if (!hl) return;
  const box = hl.closest(".site-floors");
  box.scrollTop += hl.getBoundingClientRect().top - box.getBoundingClientRect().top - (box.clientHeight - hl.offsetHeight) / 2;
}

let sentInput = null;                                // 확인하기를 누른 그 순간의 입력(기다리는 사이 칸을 고쳐도 결과는 보낸 값 기준)
$("#go").addEventListener("click", async () => {
  showMsg("");
  const address = val("address");
  if (!address) { showMsg("주소를 넣으세요."); $("#address").focus(); return; }
  if (!val("use")) { showMsg(work === "용도변경" ? "들어올 업종을 넣어 주세요 — 그 업종이 이 자리에서 되는지와 주차 · 정화조를 봅니다." : "용도를 넣어 주세요 — 그 용도로 허용 여부와 주차 · 정화조를 봅니다."); $("#use").focus(); return; }
  if (work === "용도변경" && !val("floor")) { showMsg("바꾸는 층을 넣어 주세요 — 그 층의 지금 용도를 건축물대장에서 찾아 허가 · 신고를 가립니다."); $("#floor").focus(); return; }
  sentInput = { address, use: val("use"), area: val("area"), floor: val("floor"), dong: val("dong") };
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
  lastResult = { ...d, input: sentInput || { address: val("address"), use: val("use"), area: val("area"), floor: val("floor"), dong: val("dong") } };
  renderSite(d);
  // 면적 기준으로 용도가 바뀌었으면 맨 위에 알린다(별표 1 — 경고 후 자동 전환).
  const c = d.classification;
  $("#useWarn").hidden = !(c && c.switched);
  if (c && c.switched) $("#useWarn").innerHTML = `⚠ 용도가 바뀌었습니다 → <b>${cardEsc(c.result.label)}</b><br>${cardEsc(c.message)}`;
  renderChecklist($("#cards"), d.cards, d.work);
  decorateResult(d);
  $("#result").hidden = false;
  scrollFloorTable();
  $("#result").scrollIntoView({ behavior: "smooth", block: "start" });
  askReady(d);
  if (!viewingLog) openConsult();
  paintStepper();
}

/** 결과 머리(결론 한 줄 · 색 글자 건수)와 왼쪽 목차 — 체크리스트가 그린 머리 띠 · 범례를 옮겨 쓴다(내용은 엔진이 낸 그대로). */
function decorateResult(d) {
  const head = $("#cards .cl-head");
  const tone = head ? (head.className.match(/cl-(ok|no|check)/) || [])[1] || "" : "";
  $("#resTitle").textContent = head?.querySelector("b")?.textContent || "";
  $("#resTitle").className = "res-title" + (tone ? " t-" + tone : "");
  $("#resCounts").innerHTML = [...document.querySelectorAll("#cards .rt-legend .rt")].map((x) => x.outerHTML).join("");
  const i = lastResult?.input || {};
  $("#resKick").textContent = ["확인 결과", d.work || work, i.floor && `${i.floor}층`, i.use, i.area && `${i.area}㎡`].filter(Boolean).join(" · ");
  const toc = [];
  const groupLinks = (rows, sub) => rows.forEach((tr) => {
    tr.id = "grp-" + toc.length;
    let n = 0; for (let r = tr.nextElementSibling; r && !r.classList.contains("cl-group"); r = r.nextElementSibling) if (r.classList.contains("cl-row")) n++;
    toc.push(`<a href="#${tr.id}"${sub ? ` class="toc-sub"` : ""}>${cardEsc(tr.innerText.trim())}<small>${n}</small></a>`);
  });
  groupLinks(document.querySelectorAll("#cards > .cl-scroll tr.cl-group"), false);
  const lower = $("#cards .cl-lower");
  if (lower) {
    lower.id = "grp-lower";
    toc.push(`<a href="#grp-lower">건축사 세부 확인</a>`);
    groupLinks(lower.querySelectorAll("tr.cl-group"), true);
  }
  if (!$("#siteFloors").hidden) toc.push(`<a href="#siteFloors">층별 현황</a>`);
  $("#resToc").innerHTML = toc.length ? `<div class="toc-h">목차</div>${toc.join("")}` : "";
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
  // 결과 바로 아래 상담 띠(레퍼런스 4-2) · 상담 칸 왼쪽은 그 땅 항공사진을 어둡게 깐 배경(4-1)
  $("#ctaStrip").hidden = !lastResult;
  const site = lastResult?.site;
  $("#consultSide").style.backgroundImage = site?.x && site?.y
    ? `linear-gradient(rgba(27,30,34,.82),rgba(27,30,34,.94)),url(/api/public/aerial?x=${site.x}&y=${site.y})` : "";
  // 새로 확인했으면 상담 칸도 그 결과로 다시 — 끝난 신청 안내는 접고, 상담 내용은 새 주소로 채운다.
  $("#consultDone").hidden = true;
  $("#consultForm").hidden = !chosen;
  delete $("#cfText").dataset.touched;
  paintStepper();
  $("#consultPick").hidden = !!chosen;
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
    : `<p class="empty">등록 건축사 목록을 받지 못했습니다 — 잠시 뒤 다시 열어 주세요.</p>`;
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
  $("#consultPick").hidden = !!chosen;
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
    else say("서버에 연결하지 못했습니다 — 위 건축사 연락처로 바로 문의해 주세요.");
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

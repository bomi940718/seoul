// 공개 입구 화면(건축주 /owner · 중개사 /agent) — 입력 → /api/public/check → 판정 카드.
// 계산·판정은 모두 서버(엔진)가 한다. 이 파일은 입력을 모으고 결과를 그릴 뿐이다.

const entry = document.body.dataset.entry;          // "owner" | "agent"
const $ = (s) => document.querySelector(s);
let work = entry === "agent" ? "용도변경" : "신축";

// 공사 종류별 칸 이름 — 같은 칸이 뜻만 바뀐다.
const LABELS = {
  "신축": { use: "지을 용도", area: "연면적 (㎡)" },
  "증축": { use: "증축하는 부분의 용도", area: "증축 면적 (㎡)" },
  "용도변경": { use: "바꿀 용도", area: "바꾸는 면적 (㎡)" },
};

// ── 진행 흐름(11-28 사용자 지시) — 공사 종류를 고르면 전체 절차와 법규검토가 왜 필요한지 먼저 보인다 ──
// 단계마다 그 절차를 정한 법 조문을 붙인다(조문 이름만 — 판정은 아래 법규검토가 원문으로 한다).
const FLOW = {
  "신축": [
    ["대지 확인", "용도지역·지구, 지구단위계획, 대지가 도로에 접하는지", "국토계획법 · 건축법 제44조"],
    ["법규검토", "무엇을(용도) 얼마나(건폐율·용적률·주차) 지을 수 있는지", ""],
    ["설계", "허가·신고 대상 건축물은 건축사가 설계", "건축법 제23조"],
    ["건축허가 · 신고", "규모에 따라 허가 또는 신고 — 기존 건물이 있으면 해체 허가·신고도", "건축법 제11조·제14조 · 건축물관리법 제30조"],
    ["착공신고 · 공사 · 감리", "공사 전에 착공신고, 공사 중 감리", "건축법 제21조·제25조"],
    ["사용승인", "다 지은 뒤 사용승인을 받으면 건축물대장이 생긴다", "건축법 제22조"],
  ],
  "증축": [
    ["기존 건물 확인", "건축물대장의 지금 면적·용도, 「위반건축물」 표시", "건축물대장"],
    ["법규검토", "늘릴 수 있는 면적(건폐율·용적률), 늘어나는 주차·정화조", ""],
    ["설계", "허가·신고 대상은 건축사가 설계(작은 증축은 예외)", "건축법 제23조"],
    ["건축허가 · 신고", "증축 면적·층수에 따라 허가 또는 신고", "건축법 제11조·제14조"],
    ["착공신고 · 공사 · 감리", "공사 전에 착공신고, 공사 중 감리", "건축법 제21조·제25조"],
    ["사용승인", "공사 뒤 사용승인 — 건축물대장 면적이 바뀐다", "건축법 제22조"],
  ],
  "용도변경": [
    ["업종 확인", "들어올 업종이 건축법상 어떤 용도인지(별표 1) — 면적에 따라 달라지기도 한다", "건축법 시행령 별표 1"],
    ["들어올 수 있나", "그 땅의 용도지역에서 그 용도가 되는지, 지구단위계획 지침이 막는지", "국토계획법 · 도시계획 조례"],
    ["건축물대장 확인", "그 층의 지금 용도, 「위반건축물」 표시", "건축물대장"],
    ["허가 · 신고 · 기재변경", "지금 용도와 바꿀 용도의 시설군으로 허가 / 신고 / 대장 기재변경이 갈린다", "건축법 제19조"],
    ["추가로 갖출 것", "주차 대수, 장애인 편의시설, 정화조 — 바뀐 용도 기준", "주차장법 · 편의증진법 · 하수도법"],
    ["공사 · 사용승인 · 영업신고", "필요하면 공사와 사용승인, 그다음 업종별 영업 허가·신고(예: 음식점은 식품위생법)", "건축법 제19조 · 업종별 법"],
  ],
};
const WHY = {
  "신축": "땅마다 지을 수 있는 용도와 크기가 법으로 정해져 있습니다. 설계를 시작하기 전에 이 땅에서 무엇을 얼마나 지을 수 있는지 확인해야 설계를 다시 하는 일이 없습니다.",
  "증축": "기존 건물이 이미 한도를 쓰고 있으면 늘릴 수 있는 면적이 적거나 없습니다. 늘어나는 면적만큼 주차·정화조를 더 갖춰야 할 수도 있습니다.",
  "용도변경": "계약하고 인테리어를 한 뒤에 영업 신고나 용도변경 허가가 안 되는 일이 생깁니다. 계약 전에 이 자리에 이 업종이 들어올 수 있는지, 주차·정화조·장애인 편의시설처럼 추가로 드는 것이 있는지 먼저 확인하는 것이 법규검토입니다.",
};
function renderFlow(w) {
  const host = $("#flow");
  if (!host || !FLOW[w]) return;
  host.innerHTML = `<h3 class="flow-title">${w} — 이렇게 진행됩니다</h3>
    <ol class="flow-steps">${FLOW[w].map(([t, d, law]) => `<li><b>${t}</b><span>${d}</span>${law ? `<small>${law}</small>` : ""}</li>`).join("")}</ol>
    <div class="flow-why"><b>왜 법규검토가 먼저인가요?</b><p>${WHY[w]}</p></div>`;
}
// ── 일시 점검(11-28 사용자 지시) — 건축물대장 서버가 응답하지 않으면 대장 없이 판정하지 않고 화면 전체를 점검 안내로 바꾼다.
//    서버가 몇 분(PublicStatus.Hold) 점검 상태를 기억한다 — 그동안 화면을 새로 열어도 점검 화면. 지난 기록 보기(?log=)는 막지 않는다.
function showMaintenance(message, until) {
  let box = $("#maint");
  if (!box) {
    box = document.createElement("section");
    box.id = "maint";
    box.className = "panel maint";
    document.querySelector("main.wrap").prepend(box);
  }
  box.innerHTML = `<div class="maint-icon">🛠</div><h2>잠시 점검 중입니다</h2>
    <p>${cardEsc(message || "외부 서버가 응답하지 않아 잠시 점검 중입니다.")}</p>
    ${until ? `<p class="maint-until">${cardEsc(until)}쯤 다시 열립니다.</p>` : ""}
    <p class="maint-sub">건축물대장 없이 판정하면 결과가 틀릴 수 있어 확인을 잠시 멈췄습니다. 급하시면 아래 연락처로 문의해 주세요.</p>
    <button class="go" id="maintRetry">다시 확인</button>`;
  box.hidden = false;
  document.querySelectorAll("main.wrap > section:not(#maint)").forEach((s) => { s.hidden = true; });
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

function startCheck(show = true) {
  if ($("#formBody")) $("#formBody").hidden = !show;
  if ($("#startCheck")) $("#startCheck").hidden = show;
  if (show) $("#address")?.focus();
}
$("#startCheck")?.addEventListener("click", () => startCheck(true));

function setWork(w) {
  work = w;
  document.querySelectorAll(".work").forEach((b) => b.classList.toggle("active", b.dataset.work === w));
  document.querySelectorAll("[data-only]").forEach((el) => { el.hidden = !el.dataset.only.split(" ").includes(w); });
  if ($("#useLabel")) $("#useLabel").textContent = LABELS[w].use;
  if ($("#areaLabel")) $("#areaLabel").textContent = LABELS[w].area;
  renderFlow(w);
}

document.querySelectorAll(".work").forEach((b) => b.addEventListener("click", () => setWork(b.dataset.work)));
if (entry === "owner") setWork(work);
else renderFlow("용도변경");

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
    if (!d.ok) { showMsg(d.message || "확인하지 못했습니다."); return; }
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
}

// ── 건축주 질의(6단계 6-E) — 주소 하나에 5회. 근거는 위 확인 결과에 실린 원문뿐(서버가 인용을 대조한다) ──
let askCtx = null;
async function askReady(d) {
  const box = $("#ask");
  if (!box || !d?.site?.address) return;
  askCtx = { address: d.site.address, work: d.work || work, cards: (d.cards || []).map((c) => ({
    title: c.title, result: c.result, verdict: c.verdict, calc: c.calc, basis: c.basis, excerpt: c.excerpt, law: c.law })) };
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
  $("#askGo").textContent = left === 0 ? "질문을 모두 쓰셨습니다 — 건축사에게 문의하세요" : "물어보기";
}
$("#askGo")?.addEventListener("click", async () => {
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

// ── 기록 보기(?log=ID) — 건축사 화면 사이드바 「건축주·중개사」에서 연다 ─────────
// 그때 입력과 그때 내보낸 결과를 그대로 보인다(다시 조회하지 않는다). 기록 API는 건축사 서버에만 있어
// 공개 서버에서는 이 주소로 열어도 아무것도 나오지 않는다.
const logId = new URLSearchParams(location.search).get("log");
if (logId) showLog(logId);

async function showLog(id) {
  let rec;
  try {
    const r = await fetch("/api/history/public/" + encodeURIComponent(id));
    if (!r.ok) { showMsg((await r.json().catch(() => null))?.message || "기록을 찾지 못했습니다."); return; }
    rec = await r.json();
  } catch { showMsg("기록을 읽지 못했습니다."); return; }
  const i = rec.input || {};
  if (entry === "owner" && LABELS[i.work]) setWork(i.work);
  for (const k of ["address", "dong", "floor", "ho", "use", "area", "floors", "floorsBelow", "buildingArea", "violation"]) {
    const el = document.getElementById(k);
    if (el) { el.value = i[k] ?? ""; el.disabled = true; }
  }
  document.querySelectorAll(".work").forEach((b) => { b.disabled = true; });
  startCheck(true);   // 기록 보기는 입력칸을 바로 보인다
  $("#go").hidden = true;
  document.querySelector(".save-note")?.remove();
  const banner = document.createElement("div");
  banner.className = "log-banner";
  banner.innerHTML = `기록 보기 — <b>${cardEsc(rec.at || "")}</b> ${cardEsc(rec.who || "")} 조회 · 그때 내보낸 결과입니다(다시 조회하지 않음)`;
  document.querySelector(".wrap").prepend(banner);
  document.title = `기록 — ${i.address || ""}`;
  const d = rec.response;
  if (!d?.ok) { showMsg("그때 결과: " + (d?.message || "확인하지 못함")); return; }
  showResult(d);
}

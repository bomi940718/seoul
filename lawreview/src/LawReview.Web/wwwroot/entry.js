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

function setWork(w) {
  work = w;
  document.querySelectorAll(".work").forEach((b) => b.classList.toggle("active", b.dataset.work === w));
  document.querySelectorAll("[data-only]").forEach((el) => { el.hidden = !el.dataset.only.split(" ").includes(w); });
  if ($("#useLabel")) $("#useLabel").textContent = LABELS[w].use;
  if ($("#areaLabel")) $("#areaLabel").textContent = LABELS[w].area;
}

document.querySelectorAll(".work").forEach((b) => b.addEventListener("click", () => setWork(b.dataset.work)));
if (entry === "owner") setWork(work);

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
  if (b?.exists)
    rows.push(["건축물대장", `${cardEsc(b.mainUse || "-")} · 연면적 ${fmt(b.grossFloorArea)}㎡${b.approvalDate ? ` · 사용승인 ${cardEsc(b.approvalDate)}` : ""}`]);
  else if (b) rows.push(["건축물대장", "건물 없음"]);
  else if (d.registerError) rows.push(["건축물대장", cardEsc(d.registerError)]);
  if ((d.unit || []).length)
    rows.push(["해당 층 대장 용도", d.unit.map((u) => `${cardEsc(u.dongName || "")} ${cardEsc(u.label)} ${cardEsc(u.use)} ${fmt(u.area)}㎡`.trim()).join("<br>")]);
  else if (work === "용도변경" && val("floor"))
    rows.push(["해당 층 대장 용도", "대장 층별 개요에서 찾지 못했습니다"]);
  $("#site").innerHTML = `<dl>${rows.map(([k, v]) => `<dt>${k}</dt><dd>${v}</dd>`).join("")}</dl>`;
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

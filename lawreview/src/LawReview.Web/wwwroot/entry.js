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
  document.querySelectorAll("[data-only]").forEach((el) => { el.hidden = el.dataset.only !== w; });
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
  btn.textContent = "확인하는 중… (법제처·건축물대장 조회)";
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
      }),
    });
    const d = await res.json();
    if (!d.ok) { showMsg(d.message || "확인하지 못했습니다."); return; }
    renderSite(d);
    // 면적 기준으로 용도가 바뀌었으면 맨 위에 알린다(별표 1 — 경고 후 자동 전환).
    const c = d.classification;
    $("#useWarn").hidden = !(c && c.switched);
    if (c && c.switched) $("#useWarn").innerHTML = `⚠ 용도가 바뀌었습니다 → <b>${cardEsc(c.result.label)}</b><br>${cardEsc(c.message)}`;
    renderCards($("#cards"), d.cards);
    $("#result").hidden = false;
    $("#result").scrollIntoView({ behavior: "smooth", block: "start" });
  } catch {
    showMsg("서버에 연결하지 못했습니다.");
  } finally {
    btn.disabled = false;
    btn.textContent = "확인하기";
  }
});

// 관리자 전용 — 개인·중개사 화면 오른쪽 「조회 기록」 사이드바(11-25 사용자 지시: "지금은 관리자 시점, 전부 우측 사이드바").
// NAS 조회 기록(/api/history/public)은 건축사 서버에만 있다 — 공개 서버에서는 404라 버튼이 아예 안 뜬다.
// 공개 배포 때는 이 파일과 owner·agent.html의 버튼·aside, entry.css의 "관리자 전용" 묶음을 덜어낸다(platform-plan.md "배포 때 바꿀 것").
(() => {
  const $ = (s) => document.querySelector(s);
  const here = document.body.dataset.entry;                 // owner | agent
  const WHO = { owner: "개인", agent: "중개사" };
  const SAME = { owner: ["개인", "건축주"], agent: ["중개사"] };   // 11-29 전 기록 CSV에는 개인이 "건축주"로 남아 있다
  const PAGE = { 개인: "owner", 건축주: "owner", 중개사: "agent" };
  const st = { src: "this", items: [], root: "", nasOnline: false, pending: 0 };
  const esc = (s) => String(s ?? "").replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" }[c]));
  const currentId = new URLSearchParams(location.search).get("log");

  function toggle(open) {
    $("#history").hidden = !open;
    document.body.classList.toggle("hist-open", open);
    try { localStorage.setItem("lawreview.entryHistoryOpen", open ? "1" : ""); } catch { /* 무시 */ }
    if (open) render();
  }

  const day = (stamp) => {
    const d = new Date(stamp.slice(0, 10) + "T00:00:00");
    const t = new Date(); t.setHours(0, 0, 0, 0);
    const diff = Math.round((t - d) / 86400000);
    return diff === 0 ? "오늘" : diff === 1 ? "어제" : `${d.getMonth() + 1}월 ${d.getDate()}일 (${"일월화수목금토"[d.getDay()]})`;
  };

  function render() {
    document.querySelectorAll(".hist-tab").forEach((b) => b.classList.toggle("active", b.dataset.src === st.src));
    const q = ($("#histSearch").value || "").trim().toLowerCase();
    const list = st.items
      .filter((x) => st.src === "all" || (SAME[here] || []).includes(x.who))
      .filter((x) => !q || [x.address, x.unit, x.use, x.work, x.outcome, x.who].join(" ").toLowerCase().includes(q));
    let html = "", d0 = "";
    for (const x of list) {
      const d = day(x.at);
      if (d !== d0) { html += `<div class="hist-day">${esc(d)}</div>`; d0 = d; }
      html += `<button class="hist-item${x.id === currentId ? " current" : ""}" data-id="${esc(x.id)}" data-who="${esc(x.who)}">
        <div class="hist-addr">${esc([x.address, x.unit].filter(Boolean).join(" "))}</div>
        <div class="hist-sub">${esc([x.who, x.work, [x.use, x.area && `${x.area}㎡`].filter(Boolean).join(" "), x.at.slice(11, 16)].filter(Boolean).join(" · "))}</div>
        ${x.outcome ? `<div class="hist-line">${esc(x.outcome)}</div>` : ""}</button>`;
    }
    $("#histList").innerHTML = html || `<p class="hist-empty">${q ? "찾는 조회가 없습니다." : "조회 기록이 아직 없습니다."}</p>`;
    $("#histFoot").textContent = (st.nasOnline ? `NAS 기록 ${list.length}건(최근 3달)` : `NAS 연결 안 됨 — 이 PC에 대기 중인 ${st.pending}건만`)
      + ` · 누르면 그때 입력·결과를 그대로 엽니다 · ${st.root}`;
  }

  async function load() {
    // 처음 화면에서 「사용자 보기」를 골랐으면 공개 화면처럼 관리자 칸을 띄우지 않는다(11-28).
    try { if (localStorage.getItem("lawreview.viewAs") === "user" && !currentId) return; } catch { /* 무시 */ }
    let p;
    try {
      const r = await fetch("/api/history/public");
      if (!r.ok) return;                                    // 공개 서버 — 관리자 기능 없음
      p = await r.json();
    } catch { return; }
    Object.assign(st, { items: p.items || [], root: p.root || "", nasOnline: !!p.nasOnline, pending: p.pending || 0 });
    $("#histTabThis").textContent = WHO[here] || "이 입구";
    $("#btnHistory").hidden = false;
    let open = !!currentId;
    try { open ||= !!localStorage.getItem("lawreview.entryHistoryOpen"); } catch { /* 무시 */ }
    toggle(open);
  }

  $("#btnHistory").addEventListener("click", () => toggle($("#history").hidden));
  $("#btnHistoryClose").addEventListener("click", () => toggle(false));
  $("#histSearch").addEventListener("input", render);
  document.querySelectorAll(".hist-tab").forEach((b) => b.addEventListener("click", () => { st.src = b.dataset.src; render(); }));
  $("#histList").addEventListener("click", (e) => {
    const item = e.target.closest(".hist-item");
    if (item) location.href = `/${PAGE[item.dataset.who] || here}.html?log=${encodeURIComponent(item.dataset.id)}`;
  });
  load();
})();

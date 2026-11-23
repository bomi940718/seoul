// 용도 고르기 — 건축법 시행령 [별표 1] 현행 원문의 호·목(서버 /api/uses). 세 입구가 같이 쓴다(3-B).
// 목록·면적 기준·바뀌는 목은 모두 서버가 원문에서 읽는다. 이 파일은 고르게 하고 결과를 보여 줄 뿐이다.
//
//   attachUsePicker(input, { area: () => 숫자|null })
//   → 고른 목 id는 input.dataset.useId 에 둔다(없으면 낱말로 서버가 찾는다).

function usesEsc(s) {
  return String(s ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
}

function usesLimit(l) {
  if (!l) return "";
  const v = Number(l.value).toLocaleString("ko-KR");
  return `<span class="use-limit">${v}㎡ ${usesEsc(l.relation)}${l.appliesTo ? ` · ${usesEsc(l.appliesTo)}에만` : ""}${l.more ? " · 다른 요건" : ""}</span>`;
}

function usesShort(t, n = 70) {
  const s = String(t || "");
  return s.length > n ? s.slice(0, n) + "…" : s;
}

function attachUsePicker(input, opts = {}) {
  const area = opts.area || (() => null);
  const wrap = document.createElement("div");
  wrap.className = "use-picker";
  wrap.innerHTML = `
    <div class="use-chosen" hidden></div>
    <div class="use-verdict" hidden></div>
    <div class="use-pick" hidden></div>
    <button type="button" class="use-browse">건축법 시행령 별표 1 목록에서 고르기</button>
    <div class="use-tree" hidden></div>`;
  (input.closest("label") || input).insertAdjacentElement("afterend", wrap);
  const chosenEl = wrap.querySelector(".use-chosen");
  const verdictEl = wrap.querySelector(".use-verdict");
  const pickEl = wrap.querySelector(".use-pick");
  const treeEl = wrap.querySelector(".use-tree");
  let timer = null;
  let seq = 0;

  function itemHtml(i) {
    return `<button type="button" class="use-item" data-id="${usesEsc(i.id)}" data-label="${usesEsc(i.label)}">
      <b>${usesEsc(i.label)}</b>${usesLimit(i.limit)}<span class="use-text">${usesEsc(usesShort(i.text))}</span></button>`;
  }

  function setChosen(id, label) {
    if (id) input.dataset.useId = id; else delete input.dataset.useId;
    chosenEl.hidden = !id;
    chosenEl.innerHTML = id ? `고른 목: <b>${usesEsc(label)}</b> <button type="button" class="use-clear" title="고르기 취소">✕</button>` : "";
  }

  function showVerdict(d) {
    verdictEl.hidden = !d;
    if (!d) return;
    const cls = d.result ? (d.switched ? "warn" : d.status === "조건부" ? "cond" : "ok") : "check";
    const head = d.result
      ? `${d.switched ? "⚠ 면적 기준으로 바뀝니다 → " : "→ "}<b>${usesEsc(d.result.label)}</b>`
      : `<b>${usesEsc(d.status)}</b>`;
    const notes = (d.notes || []).map((n) => `<div class="use-note">※ ${usesEsc(n)}</div>`).join("");
    verdictEl.className = `use-verdict use-${cls}`;
    verdictEl.innerHTML = `<div>${head}</div><div class="use-msg">${usesEsc(d.message)}</div>${notes}`;
  }

  async function refresh(openList) {
    const q = input.value.trim();
    const id = input.dataset.useId || "";
    const a = area();
    if (q.length < 2 && !id) { pickEl.hidden = true; showVerdict(null); return; }
    const my = ++seq;
    const params = new URLSearchParams();
    if (q) params.set("q", q);
    if (id) params.set("id", id);
    if (a) params.set("area", a);
    try {
      const res = await fetch(`/api/uses?${params}`);
      const d = await res.json();
      if (my !== seq) return;
      if (!d.ok) { showVerdict({ status: "확인 필요", message: d.message }); return; }
      showVerdict(d.decision);
      if (openList && !id) {
        const exact = d.exact || [];
        const partial = d.partial || [];
        pickEl.hidden = exact.length + partial.length === 0;
        pickEl.innerHTML =
          (exact.length ? `<div class="use-group">원문에 그대로 나오는 목</div>${exact.map(itemHtml).join("")}` : "") +
          (partial.length ? `<div class="use-group">낱말 일부로 나오는 목</div>${partial.map(itemHtml).join("")}` : "");
      }
    } catch {
      if (my === seq) showVerdict({ status: "확인 필요", message: "서버에 연결하지 못했습니다." });
    }
  }

  input.addEventListener("input", () => {
    setChosen(null);
    clearTimeout(timer);
    timer = setTimeout(() => refresh(true), 250);
  });
  input.addEventListener("keydown", (e) => { if (e.key === "Escape") pickEl.hidden = true; });

  wrap.addEventListener("click", async (e) => {
    const item = e.target.closest(".use-item");
    if (item) {
      setChosen(item.dataset.id, item.dataset.label);
      pickEl.hidden = true;
      treeEl.hidden = true;
      refresh(false);
      return;
    }
    if (e.target.closest(".use-clear")) { setChosen(null); refresh(true); return; }
    if (e.target.closest(".use-browse")) {
      if (!treeEl.hidden) { treeEl.hidden = true; return; }
      if (!treeEl.dataset.loaded) {
        treeEl.innerHTML = "불러오는 중…";
        treeEl.hidden = false;
        try {
          const d = await (await fetch("/api/uses")).json();
          if (!d.ok) { treeEl.textContent = d.message; return; }
          treeEl.innerHTML = `<div class="use-source">${usesEsc(d.source)} (시행 ${usesEsc(d.effective)})</div>` +
            d.classes.map((c) => `<details><summary>제${c.no}호 ${usesEsc(c.name)}</summary>${c.items.map(itemHtml).join("")}</details>`).join("");
          treeEl.dataset.loaded = "1";
        } catch { treeEl.textContent = "서버에 연결하지 못했습니다."; return; }
      }
      treeEl.hidden = false;
    }
  });

  return { refresh: () => refresh(false) };
}

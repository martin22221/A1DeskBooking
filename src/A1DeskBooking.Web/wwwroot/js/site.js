// A1 Office Desk Booking – малки подобрения върху сървърно рендерираните страници.
// Всички действия работят и без JavaScript; скриптът само ги прави по-удобни.
(function () {
  "use strict";
  const $ = (s, r = document) => r.querySelector(s);
  const $$ = (s, r = document) => Array.from(r.querySelectorAll(s));

  // ---------- Мобилна навигация ----------
  const topbar = $(".topbar");
  const toggle = $(".nav-toggle");
  if (topbar && toggle) {
    toggle.addEventListener("click", () => {
      const open = topbar.classList.toggle("open");
      toggle.setAttribute("aria-expanded", open ? "true" : "false");
    });
  }

  // ---------- Еднократно изпращане на формуляри ----------
  $$("form[data-once]").forEach(f => f.addEventListener("submit", () => {
    $$("button[type=submit]", f).forEach(b => { b.disabled = true; b.dataset.label = b.textContent; b.textContent = "Моля, изчакайте…"; });
  }));

  // ---------- Диалог за потвърждение (напр. анулиране) ----------
  const dlg = $("#confirm-dialog");
  if (dlg && typeof dlg.showModal === "function") {
    $$("[data-confirm-action]").forEach(el => el.addEventListener("click", e => {
      e.preventDefault();
      $("#confirm-title", dlg).textContent = el.dataset.confirmTitle || "Потвърждение";
      $("#confirm-text", dlg).textContent = el.dataset.confirmText || "Сигурни ли сте?";
      $("#confirm-submit", dlg).textContent = el.dataset.confirmButton || "Потвърди";
      const form = $("form", dlg);
      form.action = el.dataset.confirmAction;
      $("input[name=returnUrl]", form).value = el.dataset.returnUrl || location.pathname + location.search;
      dlg.showModal();
    }));
    $("#confirm-cancel", dlg).addEventListener("click", () => dlg.close());
  }

  // ---------- Стъпка 1: каскадни менюта, заетост, изчистване на филтри ----------
  const params = $("#booking-params");
  if (params) {
    const data = JSON.parse($("#offices-data").textContent);
    const office = $("#OfficeId", params), floor = $("#FloorId", params), zone = $("#ZoneId", params), date = $("#Date", params);
    const hours = $("#time-range", params);

    const fillFloors = keep => {
      const o = data.find(x => String(x.id) === office.value) || data[0];
      floor.innerHTML = o.floors.map(f => `<option value="${f.id}">${escapeHtml(f.name)} – ${escapeHtml(o.shortName)}</option>`).join("");
      if (keep && o.floors.some(f => String(f.id) === keep)) floor.value = keep;
      hours.innerHTML = `<option value="full">Цял работен ден (${escapeHtml(o.hours)})</option>`;
    };
    const fillZones = keep => {
      const o = data.find(x => String(x.id) === office.value) || data[0];
      const f = o.floors.find(x => String(x.id) === floor.value) || o.floors[0];
      zone.innerHTML = `<option value="">Всички зони</option>` + (f ? f.zones.map(z => `<option value="${z.id}">Зона ${escapeHtml(z.code)} – ${escapeHtml(z.name)}</option>`).join("") : "");
      if (keep && f && f.zones.some(z => String(z.id) === keep)) zone.value = keep;
    };
    office.addEventListener("change", () => { fillFloors(); fillZones(); refreshOccupancy(); });
    floor.addEventListener("change", () => { fillZones(); refreshOccupancy(); });
    date.addEventListener("change", refreshOccupancy);

    const clear = $("#clear-filters");
    if (clear) clear.addEventListener("click", e => { e.preventDefault(); $$("input[type=checkbox]", params).forEach(c => c.checked = false); });

    function refreshOccupancy() {
      const box = $("#occupancy-card");
      if (!box || !date.value || !floor.value) return;
      fetch(`/Booking/Occupancy?date=${encodeURIComponent(date.value)}&floorId=${encodeURIComponent(floor.value)}`, { headers: { "Accept": "application/json" } })
        .then(r => r.ok ? r.json() : null)
        .then(j => {
          if (!j) return;
          $("[data-occ=percent]", box).textContent = `${j.percent}% заето`;
          $("[data-occ=bar]", box).style.width = `${j.percent}%`;
          $("[data-occ=text]", box).textContent = `Свободни ${j.free} от ${j.bookable} места на ${j.floor} за ${j.date}.`;
          const err = $("#date-error");
          if (err) { err.textContent = j.dateError || ""; err.hidden = !j.dateError; }
        }).catch(() => { });
    }
  }

  // ---------- Стъпка 2: избор на бюро без презареждане и превключване карта/списък ----------
  const mapRoot = $("#desk-picker");
  if (mapRoot) {
    const panel = $("#selected-panel");
    const cont = $("#continue-link");
    const select = (id, push) => {
      const info = JSON.parse($(`#desk-info-${id}`).textContent);
      $$(".desk.selected", mapRoot).forEach(d => { d.classList.remove("selected"); d.classList.add("free"); setLabel(d, "Свободно"); d.setAttribute("aria-pressed", "false"); });
      $$(".desk-list tr.row-selected", mapRoot).forEach(r => r.classList.remove("row-selected"));
      const el = $(`.desk[data-desk-id="${id}"]`, mapRoot);
      if (el) { el.classList.remove("free"); el.classList.add("selected"); setLabel(el, "Избрано"); el.setAttribute("aria-pressed", "true"); }
      const row = $(`tr[data-desk-id="${id}"]`, mapRoot);
      if (row) row.classList.add("row-selected");

      $("[data-sel=title]", panel).textContent = `Бюро ${info.number}`;
      $("[data-sel=zone]", panel).textContent = info.zone;
      $("[data-sel=equip]", panel).textContent = info.equipment;
      $("[data-sel=empty]", panel).hidden = true;
      $("[data-sel=body]", panel).hidden = false;
      cont.href = info.detailsUrl;
      cont.textContent = `Продължи с Бюро ${info.number}`;
      cont.classList.remove("disabled");
      cont.removeAttribute("aria-disabled");
      if (push) history.replaceState(null, "", info.mapUrl);
      $("#sr-status").textContent = `Избрано е бюро ${info.number}.`;
    };
    const setLabel = (d, t) => { const s = $("small", d); if (s) s.textContent = t; };
    $$("a.desk, a[data-select-desk]", mapRoot).forEach(a => a.addEventListener("click", e => {
      e.preventDefault();
      select(a.dataset.deskId, true);
      if (a.matches("[data-select-desk]") && window.matchMedia("(max-width: 960px)").matches) panel.scrollIntoView({ behavior: "smooth", block: "start" });
    }));

    const buttons = $$(".view-toggle button", mapRoot);
    const setView = v => {
      buttons.forEach(b => b.setAttribute("aria-pressed", b.dataset.view === v ? "true" : "false"));
      $("#view-map").hidden = v !== "map";
      $("#view-list").hidden = v !== "list";
      try { localStorage.setItem("deskView", v); } catch { }
    };
    buttons.forEach(b => b.addEventListener("click", () => setView(b.dataset.view)));
    let initial = mapRoot.dataset.view;
    if (!initial) { try { initial = localStorage.getItem("deskView"); } catch { } }
    if (!initial) initial = window.matchMedia("(max-width: 640px)").matches ? "list" : "map";
    setView(initial);
  }

  // ---------- Профил: каскадни предпочитания етаж → зона → бюро ----------
  const pref = $("#prefs");
  if (pref) {
    const data = JSON.parse($("#offices-data").textContent);
    const desks = JSON.parse($("#desks-data").textContent);
    const floor = $("#FavoriteFloorId"), zone = $("#FavoriteZoneId"), desk = $("#FavoriteDeskId");
    const fillZones = keep => {
      const f = data.flatMap(o => o.floors).find(x => String(x.id) === floor.value);
      zone.innerHTML = `<option value="">Без предпочитание</option>` + (f ? f.zones.map(z => `<option value="${z.id}">Зона ${escapeHtml(z.code)} – ${escapeHtml(z.name)}</option>`).join("") : "");
      zone.value = keep && f && f.zones.some(z => String(z.id) === keep) ? keep : "";
    };
    const fillDesks = keep => {
      const list = desks.filter(d => String(d.zoneId) === zone.value);
      desk.innerHTML = `<option value="">Без предпочитание</option>` + list.map(d => `<option value="${d.id}">Бюро ${escapeHtml(d.number)} – ${escapeHtml(d.summary)}</option>`).join("");
      desk.value = keep && list.some(d => String(d.id) === keep) ? keep : "";
      desk.disabled = list.length === 0;
    };
    floor.addEventListener("change", () => { fillZones(); fillDesks(); });
    zone.addEventListener("change", () => fillDesks());
  }

  function escapeHtml(s) {
    return String(s).replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
  }
})();

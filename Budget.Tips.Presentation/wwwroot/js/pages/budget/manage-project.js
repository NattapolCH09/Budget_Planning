// ================================
// จัดการ Project — Budget Overview modal
// Creates Projects with DB-generated codes (SP_CREATE_PROJECT_WEBAPP) and lists existing
// Project-codes for the selected department + fiscal year (forced to 2027 this phase).
// Reuses window.apiUrl (defined for the page alongside overview.js).
// ================================
(function () {
    "use strict";

    const $ = (id) => document.getElementById(id);

    const modal   = $("mp-modal");
    const openBtn = $("bo-manage-project-btn");
    if (!modal || !openBtn) return;            // feature not on this page — no-op

    const closeBtn  = $("mp-close");
    const deptSel   = $("mp-dept");
    const searchBox = $("mp-search");
    const searchBtn = $("mp-search-btn");
    const tbody     = $("mp-tbody");
    const newName   = $("mp-new-name");
    const preview   = $("mp-preview");
    const createBtn = $("mp-create-btn");

    const mapId = () => (deptSel ? deptSel.value : "");

    // ── BAU shown in the SAME table as Projects ──
    // BAU has no project master, so it is the single BAU budget request per dept+year.
    // The Project list + a BAU row (if one exists) are merged into the shared table.
    const bauCreate = $("mp-bau-create");
    const fyValue   = () => (($("mp-year") && $("mp-year").value) || "2027");
    let   bauExists = false;   // a BAU budget already exists for the selected dept/year

    // Load the project list, then prepend the BAU row (if a BAU budget exists for dept+year).
    async function loadAll() {
        await loadList();
        await loadBauRow();
    }

    async function loadBauRow() {
        const id = mapId();
        if (!id) { bauExists = false; if (bauCreate) { bauCreate.disabled = false; bauCreate.title = ''; } return; }
        let guid = "";
        let bauDeletable = false;
        try {
            const q   = new URLSearchParams({ mapId: id, fiscalYear: fyValue(), budgetType: "BAU" });
            const res = await fetch(window.apiUrl(`api/budget/check-exists?${q}`));
            const d   = await res.json().catch(() => ({}));
            bauExists = !!(d && d.found);
            // Only a Draft BAU may be deleted here; once it is "To Account" (Pending) or beyond, no delete.
            bauDeletable = bauExists && String((d && d.status) || "").trim().toLowerCase() === "draft";
            if (bauCreate) {
                bauCreate.disabled = bauExists;
                bauCreate.title    = bauExists ? 'แผนกนี้มีงบ BAU ปีนี้แล้ว — แก้ไข/ลบ จากตารางด้านบน' : '';
            }
            if (bauExists) guid = esc(d.requestGuid || "");
        } catch (err) {
            console.error("manage-project loadBauRow error:", err);
            return;
        }
        if (!tbody) return;

        // Respect the search keyword — same case-insensitive "contains" match the server uses
        // for Project code/name (see OracleProjectManagementRepository.GetByMapAndYearAsync's
        // "%keyword%" LIKE). Without this, the BAU row ignored the search box entirely and
        // always showed up regardless of what was typed.
        const kw = (searchBox && searchBox.value || "").trim().toLowerCase();
        if (kw && !"bau".includes(kw)) return;

        // BAU always shows as one row per dept+year (like the Budget Overview). Created → can
        // edit/delete; not created yet → read-only "— ยังไม่สร้าง —" (use the สร้าง BAU button).
        const actions = bauExists
            ? `<a class="mp-link mp-rename" href="${window.apiUrl("Budget/Edit/" + guid)}">แก้ไข</a>` +
              (bauDeletable
                ? `<button type="button" class="mp-link mp-del" data-guid="${guid}">ลบ</button>`
                : `<span class="mp-lock" title="ส่งแล้ว — ลบไม่ได้"><i class="fa-solid fa-lock"></i></span>`)
            : `<span class="mp-muted">— ยังไม่สร้าง —</span>`;
        const tr = document.createElement("tr");
        tr.innerHTML = `<td>—</td><td>BAU</td><td>${fyValue()}</td><td class="mp-actions">${actions}</td>`;
        if (tbody.querySelector("td.mp-muted")) tbody.innerHTML = "";
        tbody.insertBefore(tr, tbody.firstChild);
    }

    // สร้าง BAU — create a header-only BAU draft (no lines; name fixed = "BAU", no code) so it
    // appears as a row in this table; the actual budget is filled in later via "แก้ไข".
    async function createBau() {
        const id = mapId();
        if (!id) { Swal.fire({ icon: "warning", title: "กรุณาเลือกแผนก" }); return; }
        // Disable immediately — prevents a rapid double-click from firing two POSTs
        // while the live check or the save request is still in flight.
        if (bauCreate) bauCreate.disabled = true;
        try {
            // Live re-check: the cached bauExists flag may be stale (another tab created it).
            const q      = new URLSearchParams({ mapId: id, fiscalYear: fyValue(), budgetType: "BAU" });
            const chkRes = await fetch(window.apiUrl(`api/budget/check-exists?${q}`));
            const chkData = await chkRes.json().catch(() => ({}));
            if (chkData && chkData.found) {
                bauExists = true;
                Swal.fire({ icon: "warning", title: "มีงบ BAU แล้ว",
                            text: "แผนกนี้มีงบ BAU ของปีนี้อยู่แล้ว — แก้ไข/ลบ ได้จากตารางด้านบน" });
                await loadAll();
                return;
            }
            const payload = {
                requestId: 0, mapId: Number(id), fiscalYear: parseInt(fyValue(), 10),
                budgetType: "BAU", projectCode: null, notes: null,
                totalBudget: 0, totalForecast: 0, status: "Draft", lines: []
            };
            const res = await fetch(window.apiUrl("api/budget/save"), {
                method: "POST", headers: { "Content-Type": "application/json" },
                body: JSON.stringify(payload)
            });
            if (!res.ok) {
                const t = await res.text();
                Swal.fire({ icon: "error", title: "สร้าง BAU ไม่สำเร็จ", text: t || "" });
                return;
            }
            Swal.fire({ toast: true, position: "top-end", icon: "success",
                        title: "สร้างงบ BAU แล้ว", timer: 1400, showConfirmButton: false });
            await loadAll();
            refreshOverview();
        } catch (err) {
            console.error("manage-project createBau error:", err);
            Swal.fire({ icon: "error", title: "เกิดข้อผิดพลาดในการสร้าง BAU" });
        } finally {
            if (bauCreate) bauCreate.disabled = bauExists;   // keep disabled if a BAU already exists
        }
    }

    async function cancelBau(guid) {
        const { isConfirmed } = await Swal.fire({
            icon: "warning",
            title: "ลบงบ BAU?",
            text: "งบ BAU นี้จะถูกยกเลิก (Cancel)",
            showCancelButton: true,
            confirmButtonText: "ลบ",
            cancelButtonText: "ยกเลิก",
            confirmButtonColor: "#dc2626"
        });
        if (!isConfirmed) return;
        try {
            const res = await fetch(window.apiUrl(`api/budget/${encodeURIComponent(guid)}/cancel`), {
                method:  "POST",
                headers: { "Content-Type": "application/json" },
                body:    JSON.stringify({ reason: "ลบจากหน้าเพิ่มงบประมาณ" })
            });
            if (res.ok) {
                await Swal.fire({ icon: "success", title: "ลบแล้ว", timer: 1400, showConfirmButton: false });
            } else {
                const e = await res.json().catch(() => ({}));
                Swal.fire({ icon: "error", title: "ลบไม่ได้", text: e.error || "" });
            }
            await loadAll();
            refreshOverview();
        } catch (err) {
            console.error("manage-project cancelBau error:", err);
            Swal.fire({ icon: "error", title: "เกิดข้อผิดพลาดในการลบ" });
        }
    }

    function esc(s) {
        return String(s ?? "").replace(/[&<>"']/g, (c) => (
            { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]
        ));
    }

    // Reload the Budget Overview table + KPI cards behind the modal. overview.js exposes
    // applyFilters() as a page-global; guarded so it's a no-op if that script isn't present.
    function refreshOverview() {
        if (typeof window.applyFilters === "function") window.applyFilters();
    }

    function openModal()  { modal.style.display = "flex"; loadPreview(); loadAll(); }
    function closeModal() { modal.style.display = "none"; }

    // ── list ──
    async function loadList() {
        const id = mapId();
        if (!id) { renderRows([]); return; }
        const kw = (searchBox && searchBox.value || "").trim();
        const q  = new URLSearchParams({ mapId: id });
        if (kw) q.set("keyword", kw);
        try {
            const res  = await fetch(window.apiUrl(`api/projects/manage?${q}`));
            const data = await res.json();
            renderRows(Array.isArray(data) ? data : []);
        } catch (err) {
            console.error("manage-project list error:", err);
            renderRows([]);
        }
    }

    function renderRows(items) {
        if (!tbody) return;
        tbody.innerHTML = "";
        if (!items.length) {
            tbody.innerHTML = `<tr><td colspan="4" class="mp-muted">— ไม่พบ Project —</td></tr>`;
            return;
        }
        items.forEach((p) => {
            const code = esc(p.projectCode);
            const name = esc(p.projectName || "");
            // Only master-created projects can be renamed/deleted. Activity-derived (orphan)
            // rows — same legacy data shown in the overview — are read-only. Budgeted master
            // projects are locked (server also enforces this with a 409).
            let actions;
            if (!p.isMaster) {
                actions = `<span class="mp-muted">ข้อมูลเดิม</span>`;
            } else if (p.inUse) {
                actions = `<span class="mp-lock" title="ส่งงบประมาณแล้ว แก้ไข/ลบไม่ได้"><i class="fa-solid fa-lock"></i> ล็อก</span>`;
            } else {
                actions = `<button type="button" class="mp-link mp-rename" data-code="${code}" data-name="${name}">เปลี่ยนชื่อ</button>` +
                          `<button type="button" class="mp-link mp-del" data-code="${code}">ลบ</button>`;
            }
            const tr = document.createElement("tr");
            tr.innerHTML = `<td>${code}</td><td>${name}</td><td>${fyValue()}</td><td class="mp-actions">${actions}</td>`;
            tbody.appendChild(tr);
        });
    }

    // ── rename / delete via SweetAlert (reuse existing endpoints; server 409 if budgeted) ──
    async function renameProject(code, currentName) {
        const { value, isConfirmed } = await Swal.fire({
            title: "เปลี่ยนชื่อ Project",
            html: `<div style="text-align:left;font-size:13px;color:#6b7280;margin-bottom:6px">รหัส: <b>${esc(code)}</b></div>`,
            input: "text",
            inputValue: currentName || "",
            inputPlaceholder: "ชื่อ Project ใหม่",
            showCancelButton: true,
            confirmButtonText: "บันทึก",
            cancelButtonText: "ยกเลิก",
            inputValidator: (v) => (!v || !v.trim()) ? "กรุณาระบุชื่อ Project" : undefined
        });
        if (!isConfirmed) return;
        try {
            const res = await fetch(window.apiUrl(`api/projects/${encodeURIComponent(code)}`), {
                method:  "PUT",
                headers: { "Content-Type": "application/json" },
                body:    JSON.stringify({ projectName: value.trim() })
            });
            if (res.ok) {
                await Swal.fire({ icon: "success", title: "บันทึกแล้ว", timer: 1400, showConfirmButton: false });
            } else {
                const e = await res.json().catch(() => ({}));
                Swal.fire({ icon: "error", title: "แก้ไขไม่ได้", text: e.error || "เกิดข้อผิดพลาด" }); // 409 = "ส่งงบประมาณแล้ว…"
            }
            await loadAll();
            refreshOverview();
        } catch (err) {
            console.error("manage-project rename error:", err);
            Swal.fire({ icon: "error", title: "เกิดข้อผิดพลาดในการเปลี่ยนชื่อ" });
        }
    }

    async function deleteProject(code) {
        const { isConfirmed } = await Swal.fire({
            icon: "warning",
            title: "ลบ Project?",
            html: `ลบโปรเจกต์ <b>${esc(code)}</b>? ข้อมูลงบประมาณ (Draft) ที่กรอกไว้จะถูกลบไปด้วย และกู้คืนไม่ได้`,
            showCancelButton: true,
            confirmButtonText: "ลบ",
            cancelButtonText: "ยกเลิก",
            confirmButtonColor: "#dc2626"
        });
        if (!isConfirmed) return;
        try {
            const res = await fetch(window.apiUrl(`api/projects/${encodeURIComponent(code)}`), { method: "DELETE" });
            if (res.ok) {
                await Swal.fire({ icon: "success", title: "ลบแล้ว", timer: 1400, showConfirmButton: false });
                await loadPreview();
            } else {
                const e = await res.json().catch(() => ({}));
                Swal.fire({ icon: "error", title: "ลบไม่ได้", text: e.error || "" });
            }
            await loadAll();
            refreshOverview();
        } catch (err) {
            console.error("manage-project delete error:", err);
            Swal.fire({ icon: "error", title: "เกิดข้อผิดพลาดในการลบ" });
        }
    }

    // ── preview ──
    async function loadPreview() {
        const id = mapId();
        if (!preview) return;
        if (!id) { preview.value = ""; return; }
        try {
            const res  = await fetch(window.apiUrl(`api/projects/preview-code?mapId=${encodeURIComponent(id)}`));
            const data = await res.json().catch(() => ({}));
            preview.value = (res.ok && data && data.code) ? data.code : "—";
        } catch {
            preview.value = "—";
        }
    }

    // ── create ──
    async function createProject() {
        const id   = mapId();
        const name = (newName && newName.value || "").trim();
        if (!id)   { Swal.fire({ icon: "warning", title: "กรุณาเลือกแผนก" }); return; }
        if (!name) { Swal.fire({ icon: "warning", title: "กรุณากรอกชื่อ Project" }); return; }

        if (createBtn) createBtn.disabled = true;
        try {
            const res  = await fetch(window.apiUrl("api/projects/auto"), {
                method:  "POST",
                headers: { "Content-Type": "application/json" },
                body:    JSON.stringify({ mapId: Number(id), projectName: name })
            });
            const data = await res.json().catch(() => ({}));
            if (!res.ok) {
                Swal.fire({ icon: "error", title: "สร้าง Project ไม่สำเร็จ", text: data.error || "" });
                return;
            }
            Swal.fire({ toast: true, position: "top-end", icon: "success",
                        title: `สร้างสำเร็จ: ${data.projectCode}`, timer: 1600, showConfirmButton: false });
            if (newName) newName.value = "";
            await loadAll();
            await loadPreview();
            refreshOverview();
        } catch (err) {
            console.error("manage-project create error:", err);
            Swal.fire({ icon: "error", title: "เกิดข้อผิดพลาดในการสร้าง Project" });
        } finally {
            if (createBtn) createBtn.disabled = false;
        }
    }

    // ── events ──
    openBtn.addEventListener("click", openModal);
    if (closeBtn)  closeBtn.addEventListener("click", closeModal);
    if (bauCreate) bauCreate.addEventListener("click", createBau);
    modal.addEventListener("click", (e) => { if (e.target === modal) closeModal(); });
    if (searchBtn) searchBtn.addEventListener("click", loadList);
    if (searchBox) searchBox.addEventListener("keydown", (e) => { if (e.key === "Enter") { e.preventDefault(); loadAll(); } });
    if (searchBox) {
        let _mpSearchDebounce = null;
        searchBox.addEventListener("input", () => {
            clearTimeout(_mpSearchDebounce);
            _mpSearchDebounce = setTimeout(loadAll, 350);
        });
    }
    if (deptSel)   deptSel.addEventListener("change", () => { loadPreview(); loadAll(); });
    if (newName)   newName.addEventListener("blur", loadPreview);
    if (createBtn) createBtn.addEventListener("click", createProject);
    // Shared table: Project rows carry data-code; the BAU row's delete carries data-guid.
    if (tbody) tbody.addEventListener("click", (e) => {
        const bauDel = e.target.closest(".mp-del[data-guid]");
        if (bauDel) { cancelBau(bauDel.dataset.guid); return; }
        const renameBtn = e.target.closest(".mp-rename[data-code]");
        if (renameBtn) { renameProject(renameBtn.dataset.code, renameBtn.dataset.name); return; }
        const delBtn = e.target.closest(".mp-del[data-code]");
        if (delBtn) { deleteProject(delBtn.dataset.code); return; }
        // BAU edit is a plain <a> (.mp-rename, no data-code) → navigates itself.
    });
})();

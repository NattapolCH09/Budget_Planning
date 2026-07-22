// ================================
// STATE
// ================================

const state = {
    page:     1,
    pageSize: 5,
    filters: {
        dept:   "",
        year:   "",
        type:   "",
        status: ""
    },
    search: ""
};


// ================================
// API FETCH
// ================================

async function loadBudgetList(filters = {}) {
    const params = new URLSearchParams({
        page:     filters.page     ?? state.page,
        pageSize: filters.pageSize ?? state.pageSize,
        ...(filters.type            && { type:            filters.type }),
        ...(filters.year            && { year:            filters.year }),
        ...(filters.keyword         && { keyword:         filters.keyword }),
        ...(filters.status          && { status:          filters.status }),
        ...(filters.dept            && { departmentMapId: filters.dept })
    });

    try {
        const res  = await fetch(`${btApi.budget.overview()}?${params}`);
        const data = await res.json();
        const total      = data.total    || 0;
        const pageNum    = data.page     || state.page;
        const pageSize   = data.pageSize || state.pageSize;
        renderTable(data.items || []);
        renderPager(total, pageNum, pageSize);
        renderPageInfo(total, pageNum, pageSize);
        renderSummary(data.summary);
    } catch (err) {
        console.error("loadBudgetList error:", err);
        renderTable([]);
        renderPager(0, 1, state.pageSize);
        renderPageInfo(0, 1, state.pageSize);
        renderSummary(null);
    }
}

// ================================
// PAGE INFO (showing X-Y of Z)
// ================================
function renderPageInfo(total, page, pageSize) {
    const startEl = document.getElementById("pageStart");
    const endEl   = document.getElementById("pageEnd");
    const totalEl = document.getElementById("pageTotal");
    if (!startEl || !endEl || !totalEl) return;
    const start = total === 0 ? 0 : (page - 1) * pageSize + 1;
    const end   = Math.min(page * pageSize, total);
    startEl.textContent = String(start);
    endEl.textContent   = String(end);
    totalEl.textContent = String(total);
}


// ================================
// KPI SUMMARY CARDS
// ================================
/**
 * Counts reflect the dept/year/type/keyword-scoped set (status excluded)
 * returned by the API alongside the page, so the cards track the Department
 * + Fiscal Year filters. They remain clickable as status filters.
 */
function renderSummary(summary) {
    const s = summary || {};
    const set = (cls, val) => {
        const el = document.querySelector(`.bo-summary-card.${cls} .bo-summary-value`);
        if (el) el.textContent = String(val ?? 0);
    };
    set("summary-total",    s.total);
    set("summary-waiting",  s.waiting);
    set("summary-draft",    s.draft);
    // To Account = ส่งบัญชีแล้ว = Pending + Editing (cumulative; Editing ยังนับเป็น To Account)
    set("summary-review",   (s.inReview || 0) + (s.editing || 0));

    // Editing — pill (ต่างจากการ์ด KPI): อัปเดตตัวเลข + ซ่อนเมื่อไม่มี
    const _edStrip = document.getElementById("editingStrip");
    const _edCount = document.querySelector("#editingStrip .bo-editing-count");
    const _ed = s.editing || 0;
    if (_edCount) _edCount.textContent = String(_ed);
    if (_edStrip) _edStrip.style.display = _ed > 0 ? "" : "none";

    // ขอแก้ไข (Revise) — pill next to Editing, all roles (Drafter's summary from the API is
    // already dept-scoped, so they only ever see their own counts). The element itself is
    // absent from the DOM entirely for a Drafter (server-side role gate in Index.cshtml), so
    // these lookups are safely no-ops there — same pattern as the Editing pill above.
    const _rvStrip = document.getElementById("reviseStrip");
    const _rvCount = document.querySelector("#reviseStrip .bo-editing-count");
    const _rv = s.revise || 0;
    if (_rvCount) _rvCount.textContent = String(_rv);
    if (_rvStrip) _rvStrip.style.display = _rv > 0 ? "" : "none";

    // Send/Update to Account button (Drafter only — element absent for other roles)
    updateSendToAccountButton(s);
}

// ================================
// SEND / UPDATE TO ACCOUNT (Drafter bulk submit)
// ================================
/**
 * Label + visibility derive from the (dept+FY-scoped) KPI counts:
 *   draft > 0            → "Send to Account"   (sends all Draft → To Account)
 *   draft = 0, editing>0 → "Update to Account" (sends all Editing → To Account)
 *   draft = 0, editing=0 → hidden
 * When both exist the button stays "Send to Account"; after drafts go it
 * relabels to Update.
 */
function updateSendToAccountButton(s) {
    const btn = document.getElementById("btnSendToAccount");
    if (!btn) return;                       // not a Drafter → button not rendered
    const draft   = s.draft   || 0;
    const editing = s.editing || 0;
    const waiting = s.waiting || 0;

    // A drafter with more than one ROLEDEPT-assigned department must pick one specific
    // department in the filter first — bulk-submit always targets exactly one department
    // server-side, so "All" here would be ambiguous.
    if (window.BT_MULTI_DEPT_DRAFTER && !state.filters.dept) {
        btn.style.display = "none";
        return;
    }

    if (draft === 0 && editing === 0) { btn.style.display = "none"; return; }
    btn.style.display = "";

    const mode = draft > 0 ? "draft" : "editing";
    btn.dataset.mode    = mode;
    btn.dataset.waiting = String(waiting);
    btn.dataset.draft   = String(draft);
    btn.dataset.editing = String(editing);

    const label = btn.querySelector(".bo-send-label");
    if (label) label.textContent = mode === "draft" ? "Submit" : "Sent to Update";
}

async function onSendToAccount() {
    const btn = document.getElementById("btnSendToAccount");
    if (!btn) return;
    const mode    = btn.dataset.mode    || "draft";
    const waiting = parseInt(btn.dataset.waiting || "0", 10);
    const draft   = parseInt(btn.dataset.draft   || "0", 10);
    const editing = parseInt(btn.dataset.editing || "0", 10);
    const year    = document.getElementById("filterYear")?.value || state.filters.year;

    // WAITING gate (Send only): query the REAL dept+FY waiting set (no type/keyword filter),
    // otherwise filtering the list until the WAITING card shows 0 bypasses this gate.
    if (mode === "draft") {
        let waitingItems = [];
        try {
            const p = new URLSearchParams({ year, status: "WAITING", page: 1, pageSize: 999 });
            if (state.filters.dept) p.set("departmentMapId", state.filters.dept);
            const res  = await fetch(`${btApi.budget.overview()}?${p}`);
            const data = await res.json();
            waitingItems = data.items || [];
        } catch {
            // network error → best-effort fall back to the (filtered) dataset count
            if (waiting > 0) waitingItems = [{}];
        }
        if (waitingItems.length > 0) {
            const names = waitingItems.map(r =>
                r.projectName || r.projectCode
                || (r.type === "BAU" ? `${r.departmentName || ""} (BAU)`.trim() : "")
                || r.budgetRef || "(ไม่มีชื่อ)");
            const list = names.length
                ? `<ul style="text-align:left;margin:8px 0 0;padding-left:20px">${names.map(n => `<li>${n}</li>`).join("")}</ul>`
                : "";
            Swal.fire({
                icon: "warning",
                title: `ยังมี ${waitingItems.length} รายการที่ยังไม่ได้ทำงบ`,
                html: `กรุณาทำงบ (Save as Draft) ให้ครบก่อนส่งเข้าบัญชี${list}`,
                confirmButtonText: "ตกลง"
            });
            return;
        }
    }

    const isUpdate = mode === "editing";
    const confirm = await Swal.fire({
        icon: "question",
        title: isUpdate ? "ส่งการแก้ไขเข้าบัญชี?" : "ส่งงบทั้งหมดเข้าบัญชี?",
        text: isUpdate
            ? `จะส่งรายการที่กำลังแก้ไข ${editing} รายการ ไปยังฝ่ายบัญชี`
            : `จะส่ง Draft ทั้งหมด ${draft} รายการ ไปยังฝ่ายบัญชี`,
        showCancelButton:  true,
        confirmButtonText: "ยืนยัน",
        cancelButtonText:  "ยกเลิก"
    });
    if (!confirm.isConfirmed) return;

    btn.disabled = true;
    try {
        const res = await fetch(btApi.budget.sendToAccount(), {
            method:  "POST",
            headers: { "Content-Type": "application/json" },
            body:    JSON.stringify({
                year: parseInt(year, 10),
                mode,
                // Only meaningful for a multi-department drafter; ignored/defaulted
                // server-side for a single-department drafter.
                departmentMapId: state.filters.dept ? parseInt(state.filters.dept, 10) : null
            })
        });
        if (!res.ok) throw new Error(await res.text() || res.statusText);
        const data = await res.json();
        await Swal.fire({
            icon: "success",
            title: "ส่งเข้าบัญชีแล้ว",
            text: `จำนวน ${data.submitted ?? 0} รายการ`,
            timer: 1600,
            showConfirmButton: false
        });
        applyFilters();   // reload list + KPI counts (button re-evaluates)
    } catch (err) {
        Swal.fire({ icon: "error", title: "เกิดข้อผิดพลาด", text: String(err.message || err) });
    } finally {
        btn.disabled = false;
    }
}


// ================================
// FILTER
// ================================

function applyFilters() {
    state.page = 1;
    loadBudgetList({
        page:     1,
        pageSize: state.pageSize,
        dept:     state.filters.dept,   // loadBudgetList maps dept → departmentMapId
        type:     state.filters.type,
        year:     state.filters.year,
        keyword:  state.search,
        status:   state.filters.status
    });
}

function resetFilters() {
    const d = document;
    const v = (id, val = "") => { const el = d.getElementById(id); if (el && !el.disabled) el.value = val; };
    v("filterType"); v("filterStatus"); v("searchBox");   // filterDept handled separately below

    // Fiscal Year has no "All" option — restore the server-selected default (2027).
    const fy = d.getElementById("filterYear");
    if (fy) {
        const def = fy.querySelector("option[selected]") || fy.options[0];
        if (def) fy.value = def.value;
    }

    // Department: reset to the FIRST option — "All" for Admin/Reviewer, first own dept for a Drafter
    // (a Drafter has no "All"). Read the value back so state matches the control.
    const deptEl = d.getElementById("filterDept");
    if (deptEl) deptEl.selectedIndex = 0;

    state.filters = {
        dept:   deptEl ? deptEl.value : "",
        year:   fy ? fy.value : "",
        type:   "",
        status: ""
    };
    state.search  = "";
    state.page    = 1;
    applyFilters();
}


// ================================
// TABLE RENDER
// ================================

/**
 * Waiting rows have no request yet → "สร้างงบประมาณ" deep-links to the Create
 * wizard pre-scoped to this dept/FY/type/project. Created rows →
 * "ตรวจสอบข้อมูล" (Detail). The create action only shows for departments the
 * user may create for (matches the server-side Create restriction, via the
 * window.BO_CREATE_SCOPE_MAPIDS bootstrap global): null scope = any dept
 * (Admin); an array = own dept(s) only (Drafter/Reviewer) — so Reviewers
 * can't create for other departments.
 */
function renderTable(items) {
    const tbody = document.getElementById("overviewTableBody");
    tbody.innerHTML = "";

    if (!items || items.length === 0) {
        const tr = document.createElement("tr");
        tr.innerHTML = `
            <td colspan="9" class="text-muted" style="padding:14px; text-align:center;">
                ไม่พบข้อมูลตามเงื่อนไข
            </td>`;
        tbody.appendChild(tr);
        return;
    }

    items.forEach(r => {
        const tr = document.createElement("tr");

        const _scope    = window.BO_CREATE_SCOPE_MAPIDS;
        const canCreate = (_scope === null || _scope === undefined)
                       || _scope.map(String).includes(String(r.departmentMapId));
        const action = r.isWaiting
            ? (canCreate
                ? `<a href="${btApi.pages.budgetCreate() + buildCreateQuery(r)}" class="bo-action-btn bo-action-create">
                       <span>สร้างงบประมาณ</span>
                   </a>`
                : `<span style="color:#94a3b8;font-size:12px;">ยังไม่จัดทำ</span>`)
            : `<a href="${btApi.pages.budgetDetail(r.detailKey || '')}" class="bo-action-btn bo-action-view">
                   <span>ตรวจสอบข้อมูล</span>
               </a>`;

        tr.innerHTML = `
            <td>${r.budgetRef || ""}</td>
            <td>${r.departmentName || ""}</td>
            <td>${r.fiscalYear ?? ""}</td>
            <td>${r.type || ""}</td>
            <td>${r.projectCode || ""}</td>
            <td>${r.projectName || ""}</td>
            <td style="text-align:right">${r.total != null ? r.total.toLocaleString('th-TH') : '—'}</td>
            <td>${renderStatus(r.status)}</td>
            <td style="text-align:center">
                <div class="bo-row-actions">${action}</div>
            </td>`;
        tbody.appendChild(tr);
    });
}

/** Build the Create deep-link query for a Waiting row (dept/FY/type/project prefill). */
function buildCreateQuery(r) {
    const p = new URLSearchParams();
    if (r.departmentMapId) p.set("mapId", r.departmentMapId);
    if (r.fiscalYear)      p.set("fy", r.fiscalYear);
    if (r.type)            p.set("type", r.type);
    if (r.projectCode)     p.set("projectCode", r.projectCode);
    if (r.projectName)     p.set("projectName", r.projectName);
    const s = p.toString();
    return s ? ("?" + s) : "";
}


// ================================
// STATUS STYLE
// ================================

/**
 * Single source of truth for status → display.
 * `group` mirrors BudgetStatusGroup on the server (5 buckets).
 * `raw` is the underlying DB status — surfaced as the `title` tooltip so
 * power users can still hover to see the precise sub-status without
 * cluttering the cell.
 */
const STATUS_META = {
    waiting:     { group: "waiting",  raw: "Waiting" },
    draft:       { group: "draft",    raw: "Draft" },
    revise:      { group: "revise",   raw: "Revise" },
    pending:     { group: "review",   raw: "Pending" },
    waitapprove: { group: "review",   raw: "Wait Approve" },
    editing:     { group: "editing",  raw: "Editing" },
    confirmed:   { group: "approved", raw: "Confirmed" },
    approved:    { group: "approved", raw: "Approved" },
    // BudgetStatus.Fail = Oracle "Rejected" wire value (see BudgetRequestStatusOracle).
    fail:        { group: "rejected", raw: "Rejected" },
    rejected:    { group: "rejected", raw: "Rejected" },
    cancelled:   { group: "rejected", raw: "Cancelled" }
};

/**
 * Same UPPERCASE labels the Status dropdown + KPI cards use, so the user
 * sees exactly ONE of these five strings everywhere on the page.
 */
const STATUS_GROUP_LABEL = {
    waiting:  "WAITING",
    draft:    "DRAFT",
    review:   "SUBMIT",
    editing:  "EDITING",
    revise:   "ขอแก้ไข",
    approved: "APPROVED",
    rejected: "REJECTED",
};

function renderStatus(status) {
    const s    = (status || "").toLowerCase();
    const meta = STATUS_META[s];
    if (!meta) return `<span class="bo-status">${status || ""}</span>`;
    const groupLabel = STATUS_GROUP_LABEL[meta.group] || meta.raw;
    return `<span class="bo-status bo-status--${meta.group}" title="${meta.raw}">${groupLabel}</span>`;
}


// ================================
// PAGINATION
// ================================

function renderPager(total, page, pageSize) {
    const pages = Math.ceil(total / pageSize);
    const container = document.getElementById("pagination");
    container.innerHTML = "";

    if (pages <= 1) return;

    function btn(label, targetPage, disabled = false, active = false) {
        const b = document.createElement("button");
        b.textContent = label;
        b.className   = "bo-page-btn";
        if (active)   b.classList.add("active");
        if (disabled) b.classList.add("disabled");
        b.onclick = () => {
            if (disabled) return;
            state.page = targetPage;
            loadBudgetList({
                page:     targetPage,
                pageSize: state.pageSize,
                type:     state.filters.type,
                year:     state.filters.year,
                keyword:  state.search,
                status:   state.filters.status,
                dept:     state.filters.dept
            });
        };
        container.appendChild(b);
    }

    btn("«", 1, page === 1);
    btn("‹", page - 1, page === 1);

    let start = Math.max(1, page - 2);
    let end   = Math.min(pages, page + 2);

    if (start > 1) {
        btn("1", 1);
        if (start > 2) {
            const dots = document.createElement("span");
            dots.textContent = "...";
            container.appendChild(dots);
        }
    }

    for (let i = start; i <= end; i++) {
        btn(i, i, false, i === page);
    }

    if (end < pages) {
        if (end < pages - 1) {
            const dots = document.createElement("span");
            dots.textContent = "...";
            container.appendChild(dots);
        }
        btn(pages, pages);
    }

    btn("›", page + 1, page === pages);
    btn("»", pages,    page === pages);
}


// ================================
// EVENTS
// ================================

// Search — debounce 400 ms so the API isn't hammered while the user types.
// Filter dropdowns/radios fire `applyFilters` immediately on change because
// users expect a single discrete pick to feel responsive.
let _searchDebounce = null;
document.getElementById("searchBox").addEventListener("input", () => {
    clearTimeout(_searchDebounce);
    _searchDebounce = setTimeout(() => {
        state.search = document.getElementById("searchBox").value;
        applyFilters();
    }, 400);
});

document.getElementById("filterDept").addEventListener("change", e => {
    state.filters.dept = e.target.value;
    applyFilters();
});

document.getElementById("filterYear").addEventListener("change", e => {
    state.filters.year = e.target.value;
    applyFilters();
});

document.getElementById("filterType").addEventListener("change", e => {
    state.filters.type = e.target.value;
    applyFilters();
});

document.getElementById("filterStatus").addEventListener("change", e => {
    // Value is now a group key (DRAFT / IN_REVIEW / EDITING / APPROVED / REJECTED)
    // or "" for ALL. BudgetStatusGroup.Resolve on the server expands it to the
    // underlying status list.
    state.filters.status = e.target.value;
    applyFilters();
});

/**
 * KPI card / Editing pill → status filter. Clicking a summary card (or the
 * Editing pill) sets the Status dropdown to its data-status-group and
 * re-fires the filter. The Total card has an empty group → clear.
 */
document.querySelectorAll(".bo-summary-card[data-status-group], .bo-editing-pill[data-status-group]").forEach(card => {
    card.style.cursor = "pointer";
    card.addEventListener("click", () => {
        const group = card.dataset.statusGroup || "";
        const sel   = document.getElementById("filterStatus");
        // EDITING (pill) has no dropdown option — reflect it as ALL in the
        // select so it doesn't show a stale value; state still drives the filter.
        if (sel) sel.value = sel.querySelector('option[value="' + group + '"]') ? group : "";
        state.filters.status = group;
        applyFilters();
    });
});

document.getElementById("pageSize").addEventListener("change", e => {
    state.pageSize = parseInt(e.target.value);
    state.page     = 1;
    applyFilters();
});

// Drafter bulk submit (button only present for the Drafter role)
document.getElementById("btnSendToAccount")?.addEventListener("click", onSendToAccount);


// ================================
// INIT
// ================================

// Seed filter state from the controls (Fiscal Year = the only/selected option, 2027),
// then load through applyFilters so the default is applied and dept is forwarded.
state.filters.dept   = document.getElementById("filterDept")?.value   || "";
state.filters.year   = document.getElementById("filterYear")?.value   || "";
state.filters.type   = document.getElementById("filterType")?.value   || "";
state.filters.status = document.getElementById("filterStatus")?.value || "";
applyFilters();

// ================================
// TEMPDATA TOAST NOTIFICATIONS
// ================================
// Bounced back from Edit (BudgetController.Edit / IEditLockService) or from
// Detail/Edit for an out-of-scope department (BudgetController.CanAccessDept).
// Bootstrap values (window.__budgetEditLockMsg / __budgetAccessMsg) are set
// inline by Index.cshtml only when the corresponding TempData key is present.
// Deferred to DOMContentLoaded because these bootstrap <script> blocks render
// before the SweetAlert2 CDN <script> lower in the page.
if (window.__budgetEditLockMsg) {
    document.addEventListener('DOMContentLoaded', function () {
        Swal.fire({
            toast: true,
            position: 'top-end',
            icon: 'warning',
            title: window.__budgetEditLockMsg,
            showConfirmButton: false,
            timer: 5000,
        });
    });
}
if (window.__budgetAccessMsg) {
    document.addEventListener('DOMContentLoaded', function () {
        Swal.fire({
            toast: true,
            position: 'top-end',
            icon: 'warning',
            title: window.__budgetAccessMsg,
            showConfirmButton: false,
            timer: 5000,
        });
    });
}

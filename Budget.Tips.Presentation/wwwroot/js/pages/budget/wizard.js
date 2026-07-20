/* ============================================================
   wizard.js — Budget Planning Wizard JavaScript (UPDATED)
   Notes:
   - Group row (GROUP_TYPE): "ค่าใช้จ่าย", "ทรัพย์สินทั่วไป" = ไม่ย่อ/ขยาย
   - Account row (ACCOUNT_CODE - ACCOUNT_NAME) = ย่อ/ขยาย 12 เดือน
   - Month rows อยู่ "ตารางหลัก" (ไม่ใช้ตารางซ้อน) เพื่อให้คอลัมน์ตรงกับหัวตาราง
   ============================================================ */

/* Smart "back" navigation — uses the browser history if there is somewhere
   to go back to, otherwise falls through to the Budget Overview list.
   Wired to every wizard "ย้อนกลับ" button in Create.cshtml + Edit.cshtml so
   users who accidentally clicked Create / Edit can return to wherever they
   came from (which is /Budget for most paths, but might be /Dashboard if
   they followed a dashboard tile, etc.). */
window.btSmartBack = function () {
    if (window.history.length > 1) {
        window.history.back();
    } else {
        window.location.href = (window.appBase || '/') + 'Budget';
    }
};

/* ──────────────────────────────────────────────────────────────────────
   AUTOSAVE ENGINE — Phase 1 (debounced POST + indicator + Ctrl+S) +
                     Phase 2 (localStorage backup as network-fail safety).
   ──────────────────────────────────────────────────────────────────────
   Trailing debounce: every input event resets a 3-second timer. The save
   only fires when the user has been idle for 3 sec — so a 10-second burst
   of typing produces ONE POST, not 10. Matches Google Docs / Notion UX.

   States the indicator can show (cycled via btAutosaveUpdateIndicator):
     pending  — user just edited; debounce armed              ⏳ รอบันทึก…
     saving   — POST in flight                                💾 กำลังบันทึก…
     saved    — POST succeeded; timestamp persists           ✓ บันทึกแล้ว HH:MM
     failed   — POST errored or network down; show retry     ⚠️ บันทึกไม่สำเร็จ

   Phase 2 fallback: every schedule call also stages the current payload
   into localStorage under AUTOSAVE_LS_KEY. If the network is down when
   the debounce fires, the backup survives the page reload — Phase 3 (not
   in this commit) can recover from it on next page load. For now the
   backup just gives a panic button: even if every POST fails, the
   user's typing isn't lost.
   ──────────────────────────────────────────────────────────────────── */

const AUTOSAVE_DEBOUNCE_MS = 3000;
const AUTOSAVE_LS_KEY      = 'btAutosaveBackup_v1';

// Edit-lock heartbeat interval — must stay well under the server's 60s TTL
// (IEditLockService) so a normal page session never lets the lock expire under it.
const LOCK_HEARTBEAT_MS = 20000;

let _autosaveTimer        = null;
let _autosaveInflight     = false;
let _autosaveLastSavedAt  = null;     // Date — the last successful save's clock time
let _autosaveSuspended    = false;    // disabled while explicit Save Draft is running

/* Pick the right "in-progress" status for the current page.
   - Create page: status starts as 'Draft' and stays 'Draft' for the entire
     wizard session, even after the first autosave bootstraps a REQUEST_ID.
   - Edit page: status is 'Editing' — entering the Edit page means the row
     already exists in some submitted/revise/editing state, and we must not
     let an autosave tick downgrade it back to 'Draft'.

   Discriminator: Edit.cshtml injects a full payload (mapId + fiscalYear +
   budgetType + …). Create-mode autosave bootstrap only sets requestId on
   _editPayload, leaving mapId undefined. Presence of mapId on _editPayload
   is therefore a reliable "started on Edit page" signal. */
function btDraftStatus() {
    return (window._editPayload && window._editPayload.mapId)
        ? 'Editing'
        : 'Draft';
}

// Shows a persistent banner when the server rejects a create with 409 Conflict
// (duplicate request). Suspending autosave prevents endless retry loops.
function btShowDuplicateBanner(data) {
    var msg  = data.message || 'มีคำขอนี้อยู่แล้ว — กรุณาแก้ไขรายการเดิม';
    var guid = data.requestGuid;
    var bannerId = 'btDuplicateBanner';
    var banner = document.getElementById(bannerId);
    if (!banner) {
        banner = document.createElement('div');
        banner.id = bannerId;
        banner.style.cssText =
            'position:fixed;top:70px;left:50%;transform:translateX(-50%);z-index:9999;' +
            'background:#fef2f2;border:1px solid #fecaca;color:#991b1b;border-radius:8px;' +
            'padding:1rem 1.5rem;box-shadow:0 4px 14px rgba(0,0,0,.18);max-width:480px;' +
            'text-align:center;font-size:.95rem;';
        document.body.appendChild(banner);
    }
    var safeMsg = String(msg).replace(/&/g, '&amp;').replace(/</g, '&lt;');
    var editLink = guid
        ? '<br><a href="' + window.apiUrl('Budget/Edit/' + encodeURIComponent(guid)) +
          '" style="color:#1d4ed8;font-weight:600;text-decoration:underline;' +
          'display:inline-block;margin-top:.5rem">แก้ไขรายการเดิม →</a>'
        : '';
    banner.innerHTML = '<strong>คำขอซ้ำ</strong><br>' + safeMsg + editLink;
    banner.style.display = 'block';
    // Auto-dismiss after 20 s so a stale banner does not confuse the next page.
    setTimeout(function () { if (banner) banner.style.display = 'none'; }, 20000);
}

function btAutosaveSchedule() {
    console.debug('[autosave] schedule fired'); // TEMP autosave debug
    if (_autosaveSuspended) return;
    if (_autosaveTimer) clearTimeout(_autosaveTimer);
    btAutosaveUpdateIndicator('pending');

    // Phase 2 backup — stage immediately so network failure doesn't lose typing.
    try {
        const payload = (typeof collectWizardPayload === 'function')
            ? collectWizardPayload(btDraftStatus())
            : null;
        if (payload && payload.mapId) {
            localStorage.setItem(AUTOSAVE_LS_KEY, JSON.stringify({
                ts:        new Date().toISOString(),
                requestId: payload.requestId || 0,
                payload:   payload,
            }));
        }
    } catch (e) { /* localStorage may be full / disabled — non-fatal */ }

    _autosaveTimer = setTimeout(btAutosavePerform, AUTOSAVE_DEBOUNCE_MS);
}

async function btAutosavePerform() {
    if (_autosaveInflight) return;
    if (_autosaveTimer) { clearTimeout(_autosaveTimer); _autosaveTimer = null; }
    if (_autosaveSuspended) return;
    if (typeof collectWizardPayload !== 'function') return;

    let payload;
    try { payload = collectWizardPayload(btDraftStatus()); }
    catch (e) { btAutosaveUpdateIndicator('failed'); return; }

    // Need at least a department selection to save anything meaningful — the
    // /api/budget/save endpoint rejects mapId=0 / null. Stay quiet (indicator
    // resets to idle) instead of flashing "failed" while the user is still
    // filling Step 1.
    if (!payload.mapId) { console.warn('[autosave] BAIL empty mapId', payload); btAutosaveUpdateIndicator('idle'); return; } // TEMP autosave debug

    _autosaveInflight = true;
    btAutosaveUpdateIndicator('saving');

    try {
        const res = await fetch(window.apiUrl('api/budget/save'), {
            method:  'POST',
            headers: { 'Content-Type': 'application/json' },
            body:    JSON.stringify(payload),
        });
        if (res.status === 409) {
            var dupData = {};
            try { dupData = await res.json(); } catch (_e) {}
            _autosaveSuspended = true;
            btAutosaveUpdateIndicator('failed');
            btShowDuplicateBanner(dupData);
            return;
        }
        if (!res.ok) throw new Error(`HTTP ${res.status}`);
        const data = await res.json();

        // Bootstrap-capture: Create mode's first save returns the freshly-
        // allocated REQUEST_ID. Stash it on window._editPayload so every
        // subsequent save sends it as an update instead of creating a new
        // row. Edit mode already has it from the server-rendered model.
        if (data.requestId) {
            if (!window._editPayload) window._editPayload = {};
            window._editPayload.requestId = data.requestId;
        }

        _autosaveLastSavedAt = new Date();
        btAutosaveUpdateIndicator('saved');

        try { localStorage.removeItem(AUTOSAVE_LS_KEY); } catch (e) {}
    } catch (err) {
        btAutosaveUpdateIndicator('failed');
    } finally {
        _autosaveInflight = false;
    }
}

function btAutosaveUpdateIndicator(state) {
    console.debug('[autosave] indicator', state, 'root?', !!document.getElementById('btAutosaveIndicator')); // TEMP autosave debug
    const root = document.getElementById('btAutosaveIndicator');
    if (!root) return;
    const icon  = root.querySelector('.bt-autosave-icon');
    const text  = root.querySelector('.bt-autosave-text');
    const retry = root.querySelector('.bt-autosave-retry');

    root.classList.remove('pending', 'saving', 'saved', 'failed', 'idle');
    if (retry) retry.style.display = 'none';

    switch (state) {
        case 'pending':
            root.classList.add('pending');
            if (icon) icon.textContent = '⏳';
            if (text) text.textContent = 'รอบันทึก…';
            root.style.display = '';
            break;
        case 'saving':
            root.classList.add('saving');
            if (icon) icon.textContent = '💾';
            if (text) text.textContent = 'กำลังบันทึก…';
            root.style.display = '';
            break;
        case 'saved': {
            root.classList.add('saved');
            if (icon) icon.textContent = '✓';
            const ts = _autosaveLastSavedAt || new Date();
            const hh = String(ts.getHours()).padStart(2, '0');
            const mm = String(ts.getMinutes()).padStart(2, '0');
            if (text) text.textContent = `บันทึกแล้ว ${hh}:${mm}`;
            root.style.display = '';
            break;
        }
        case 'failed':
            root.classList.add('failed');
            if (icon) icon.textContent = '⚠️';
            if (text) text.textContent = 'บันทึกไม่สำเร็จ';
            if (retry) retry.style.display = '';
            root.style.display = '';
            break;
        case 'idle':
        default:
            root.classList.add('idle');
            root.style.display = 'none';
            break;
    }
}

/* Wire input listeners across Step 1 form + Step 2 grid + Brain/Asset
   panels. Uses delegated input events on tbody elements so dynamically
   built rows are covered without rebinding after initTable(). */
function btAutosaveSetupListeners() {
    console.debug('[autosave] setup listeners'); // TEMP autosave debug
    // Step 1 form fields — change event (selects, segmented buttons)
    ['f-dept', 'f-fy', 'f-proj', 'f-project-code', 'f-notes'].forEach(id => {
        const el = document.getElementById(id);
        if (!el) return;
        el.addEventListener('change', btAutosaveSchedule);
        if (el.tagName === 'TEXTAREA' || el.tagName === 'INPUT') {
            el.addEventListener('input', btAutosaveSchedule);
        }
    });
    document.querySelectorAll('.seg-btn').forEach(b =>
        b.addEventListener('click', () => setTimeout(btAutosaveSchedule, 50)));

    // Step 2 main grid — delegated so injected rows are covered.
    ['tableBody', 'brainTableBody', 'assetTableBody'].forEach(id => {
        const tb = document.getElementById(id);
        if (!tb) return;
        tb.addEventListener('input', function (e) {
            const t = e.target;
            if (!t || !t.matches) return;
            // Only fire on actual budget input elements — not on icon-btn
            // clicks or chevron toggles.
            if (t.matches('input.budget-inp, input.field-actual, ' +
                           'input.field-forecast, input.field-Y1, ' +
                           'input.field-Y2, input.field-Y3, ' +
                           'input[class*="field-asset-"], input[class*="field-brain-"]')) {
                btAutosaveSchedule();
            }
        });
    });

    // Retry button on the failed indicator (no debounce — fire immediately).
    const retry = document.querySelector('#btAutosaveIndicator .bt-autosave-retry');
    if (retry) retry.addEventListener('click', () => btAutosavePerform());
}

/* Ctrl+S / Cmd+S — force-save immediately (bypasses the 3-sec debounce).
   Only intercepts on pages that have the indicator; other pages keep
   browser-default "Save Page" behaviour. */
document.addEventListener('keydown', function (e) {
    if (!(e.ctrlKey || e.metaKey)) return;
    if ((e.key || '').toLowerCase() !== 's') return;
    if (!document.getElementById('btAutosaveIndicator')) return;
    e.preventDefault();
    btAutosavePerform();
});

/* Guard explicit Save-as-Draft / Post Budget against autosave races.
   When the user clicks the manual save button, we don't want a concurrent
   debounced autosave firing the same payload twice — wrap `saveBudget`
   so it suspends autosave for the duration. Defined as a post-load
   monkey-patch so the original `saveBudget` is invoked. */
(function wrapSaveBudgetForAutosaveSafety() {
    document.addEventListener('DOMContentLoaded', function () {
        const original = window.saveBudget;
        if (typeof original !== 'function') return;
        window.saveBudget = async function (status) {
            _autosaveSuspended = true;
            if (_autosaveTimer) { clearTimeout(_autosaveTimer); _autosaveTimer = null; }
            try {
                const result = await original.call(this, status);
                // Treat explicit save as a successful autosave too — update timestamp.
                _autosaveLastSavedAt = new Date();
                btAutosaveUpdateIndicator('saved');
                return result;
            } finally {
                _autosaveSuspended = false;
            }
        };
    });
})();

/* ──────────────────────────────────────────────────────────────────────
   Expanded-row sticky observer registry — Phase 1 freeze panes.
   Each entry: stickyRow → IntersectionObserver watching the row's
   "zone end" (the last visible descendant; e.g. ธ.ค. for an item or
   the last item-row for a group). When the zone-end's bottom edge
   crosses above the sticky line, we add `.below-zone` to the sticky
   row so its CSS sticky styles release; when it returns, we remove
   the class so sticky resumes.

   Public API:
     window.btStickyAttach(row, getZoneEnd)  — start tracking
     window.btStickyDetach(row)              — stop tracking + remove
                                               .expanded + .below-zone
   ────────────────────────────────────────────────────────────────────── */
(function () {
    const observers = new WeakMap();   // row → IntersectionObserver
    const targets   = new WeakMap();   // row → currently-observed element

    function currentZoneEnd(row, getZoneEnd) {
        // Re-resolve every check — child expand/collapse can shift the last
        // visible descendant (e.g. user expands an item *inside* an asset group).
        try { return getZoneEnd(); } catch (_) { return null; }
    }

    function tickle(row, getZoneEnd) {
        // The scroll container is `.table-scroll` (overflow:auto with max-height).
        // For IntersectionObserver `root`, we want that container so the rootMargin
        // / threshold are measured against its viewport, not the window.
        const root = row.closest('.table-scroll') || null;

        const zoneEnd = currentZoneEnd(row, getZoneEnd);
        if (!zoneEnd) {
            // Nothing to observe (collapsed item or empty group). Just keep
            // sticky on — natural CSS sticky behaviour handles it.
            row.classList.remove('below-zone');
            return;
        }

        // Recreate observer when the target changes (re-resolve on toggles).
        const prevTarget = targets.get(row);
        if (prevTarget !== zoneEnd) {
            const prev = observers.get(row);
            if (prev) prev.disconnect();

            // rootMargin top = negative thead height + group-row height (Layer 2
            // case) so the "intersection edge" sits right at the sticky line.
            // Using -72px conservatively covers thead alone; for Layer 2 the
            // sticky still releases at thead bottom which is close enough — the
            // visible result is the row scrolls away naturally once zone-end
            // passes the thead bottom.
            // Pull --bt-thead-h from the live computed style so the observer's
            // release threshold stays in sync with the CSS variable. Falls back
            // to 80 if the variable can't be parsed (e.g. server-rendered HTML
            // before the stylesheet attaches).
            const theadVar = getComputedStyle(document.documentElement)
                .getPropertyValue('--bt-thead-h').trim();
            const theadH = parseInt(theadVar, 10) || 80;
            const obs = new IntersectionObserver(function (entries) {
                entries.forEach(function (entry) {
                    // entry.target = zoneEnd. When its bottom edge is above the
                    // thead line, isIntersecting = false AND boundingClientRect.top < 0.
                    // When still in viewport OR below: keep sticky.
                    const rect = entry.boundingClientRect;
                    const rootRect = entry.rootBounds;
                    const threshold = rootRect ? rootRect.top : 0;
                    const aboveLine = rect.bottom <= threshold;
                    row.classList.toggle('below-zone', aboveLine);
                });
            }, {
                root: root,
                rootMargin: `-${theadH}px 0px 0px 0px`,
                threshold: [0, 1],
            });
            obs.observe(zoneEnd);
            observers.set(row, obs);
            targets.set(row, zoneEnd);
        }
    }

    /**
     * Mark `row` as expanded (sticky-eligible) and start watching its zone-end.
     * @param {HTMLElement} row       — the <tr> that should freeze
     * @param {() => HTMLElement|null} getZoneEnd — returns the last
     *        visible descendant whose bottom edge defines the zone end.
     */
    window.btStickyAttach = function (row, getZoneEnd) {
        if (!row || typeof IntersectionObserver === 'undefined') return;
        row.classList.add('expanded');
        row.classList.remove('below-zone');
        tickle(row, getZoneEnd);

        // Re-resolve zone-end on every scroll of the container — cheap and
        // catches the case where the user expands / collapses a sibling
        // while this row is already sticky.
        const root = row.closest('.table-scroll');
        if (root && !row._btStickyScrollHooked) {
            row._btStickyScrollHooked = true;
            row._btStickyTickle = () => tickle(row, getZoneEnd);
            root.addEventListener('scroll', row._btStickyTickle, { passive: true });
        }
    };

    /**
     * Stop watching `row` and remove all sticky-related classes.
     */
    window.btStickyDetach = function (row) {
        if (!row) return;
        const obs = observers.get(row);
        if (obs) obs.disconnect();
        observers.delete(row);
        targets.delete(row);
        row.classList.remove('expanded', 'below-zone');

        const root = row.closest('.table-scroll');
        if (root && row._btStickyTickle) {
            root.removeEventListener('scroll', row._btStickyTickle);
            row._btStickyTickle = null;
            row._btStickyScrollHooked = false;
        }
    };
})();

// ── DATA ─────────────────────────────────────────────────────
//const months = [
//    'January', 'February', 'March', 'April', 'May', 'June',
//    'July', 'August', 'September', 'October', 'November', 'December'
//];

// ── BRAIN CONTRACT TYPES (runtime-mutable UI state) ──────────
let brainContractTypes = [
    { id: 'CT1', name: 'ค่าเช่าบริการระบบงาน, อุปกรณ์คอมพิวเตอร์, เครือข่ายและค่าติดตั้ง', items: [] },
    { id: 'CT2', name: 'ค่าบำรุงรักษาระบบด้าน IT (MA) - Software', items: [] },
    { id: 'CT3', name: 'ค่าบำรุงรักษาระบบด้าน IT (MA) - Hardware', items: [] },
    { id: 'CT4', name: 'Software Subscription & Annual Services', items: [] }
];
const months = [
    'มกราคม',
    'กุมภาพันธ์',
    'มีนาคม',
    'เมษายน',
    'พฤษภาคม',
    'มิถุนายน',
    'กรกฎาคม',
    'สิงหาคม',
    'กันยายน',
    'ตุลาคม',
    'พฤศจิกายน',
    'ธันวาคม'
];

const CLOSE_MONTH = 6;

const BRAIN_ACCOUNT_CODE = '60207001';
const ASSET_ACCOUNT_CODES = new Set([
    '10604001','10605001','10606001',
    '10607001','10608001','10701001'
]);

// ── PAGE DATA (injected by Razor via #budget-wizard data attributes) ──────────
const _wizardWrap = document.getElementById('budget-wizard');
const fiscalYear = _wizardWrap ? parseInt(_wizardWrap.dataset.fiscalYear) : 2569;
// departments is {mapId: number, departmentName: string}[] — populated by Razor server-side;
// kept here in case client-side code needs to look up a name by mapId.
const departments = _wizardWrap ? JSON.parse(_wizardWrap.dataset.departments || '[]') : [];

// ── FISCAL-YEAR HELPER ──────────────────────────────────────────────────────
// Returns the currently-selected FY in Christian Era (ค.ศ.) as an integer.
// Resolution order:
//   1. Whatever the user picked in #f-fy
//   2. Page-load value injected via #budget-wizard[data-fiscal-year]
//   3. window.btConfig.defaultFiscalYear (server-side FiscalCalendarOptions)
function currentFiscalYear() {
    const el = document.getElementById('f-fy');
    if (el && el.value) return parseInt(el.value, 10);
    if (fiscalYear) return fiscalYear;   // page-load CE fallback
    return (window.btConfig && window.btConfig.defaultFiscalYear) || new Date().getFullYear();
}

/* ──────────────────────────────────────────────────────────────────────────
   getYearContext(fy)
   Single source of truth for derived years in the wizard. Use this anywhere
   you need a "current year" / "filing year" — never reach for
   `new Date().getFullYear()` in budget context.

   Rule (locked in — see prompt 2026-06):
     - fiscalYear   = the year the budget is FOR (what user picks)
     - filingYear   = year the request is FILED in (FY - 1) — this is the
                      user's "ปีปัจจุบัน" / current calendar year reference.
                      Use this when you want to label / show the year the
                      user is sitting in right now (e.g. "Actuals for 2026").
     - y1 / y2 / y3 = forecast targets beyond the FY itself (FY+1/+2/+3).

   Example: user picks FY=2027 (the budget being created)
     ctx.fiscalYear  = 2027   ← the budget year (highlighted in the grid)
     ctx.filingYear  = 2026   ← "ปีปัจจุบัน" — show actuals/forecasts here
     ctx.y1 / y2 / y3 = 2028 / 2029 / 2030

   The Step-2 grid currently labels its CY column with `fiscalYear` because
   that IS the budget year (the focal point of the wizard). The filingYear
   is reserved for future read-only reference rows that surface FY-1 actuals
   to compare against the proposed FY budget.
   ────────────────────────────────────────────────────────────────────────── */
function getYearContext(fy) {
    const v = fy | 0;   // coerce string → int safely
    return Object.freeze({
        fiscalYear: v,
        filingYear: v - 1,
        y1:         v + 1,
        y2:         v + 2,
        y3:         v + 3,
    });
}

// Master constants
const IT_MASTER_TOPIC = "ค่าใช้จ่ายสมองกล";

// Decimal-only formatters — no ฿ prefix. Column headers / context already
// imply currency, and the symbol clutters small cells in the wizard grid.
const fmt = new Intl.NumberFormat('th-TH', {
    style: 'decimal', minimumFractionDigits: 2, maximumFractionDigits: 2
});

const fmtShort = v => new Intl.NumberFormat('th-TH', {
    style: 'decimal', maximumFractionDigits: 0
}).format(v);

function formatNumberInput(value) {
    if (!value) return '0.00';

    const num = parseFloat(value.toString().replace(/,/g, ''));
    if (isNaN(num)) return '0.00';

    return num.toLocaleString('en-US', {
        minimumFractionDigits: 2,
        maximumFractionDigits: 2
    });
}

// Zero-aware cell value: returns '' when the number is 0 or NaN so the input's
// placeholder "0.00" shows through; negatives render (formatted, with sign) so
// they aren't mistaken for missing data. Single source of truth for the main
// grid + both panels (asset/brain).
function cellValue(v) {
    const n = parseFloat(String(v ?? '').replace(/,/g, ''));
    return n ? formatNumberInput(String(n)) : '';
}

function unformatNumber(value) {
    return value.replace(/,/g, '');
}

// Live caret-preserving thousand-separator formatter — used by every
// budget / forecast input cell so the user sees commas appear as they
// type without the cursor jumping to the end. Strips non-numeric chars
// (numbers + decimal point only), collapses extra decimal points, and
// clamps the fractional part to 2 digits. Mirrors the formatAmount
// function in preBudgetModal / assetEditModal.
function formatBudgetInputLive(el) {
    if (!el) return;
    const caret = el.selectionStart;
    const oldLen = el.value.length;
    let raw = el.value.replace(/[^\d.]/g, '');
    const parts = raw.split('.');
    if (parts.length > 2) raw = parts[0] + '.' + parts.slice(1).join('');
    const [intRaw, decRaw] = raw.split('.');
    const decTrim = decRaw !== undefined ? decRaw.slice(0, 2) : undefined;
    const intFmt = (intRaw || '').replace(/\B(?=(\d{3})+(?!\d))/g, ',');
    el.value = decTrim !== undefined ? `${intFmt}.${decTrim}` : intFmt;
    const newLen = el.value.length;
    const newCaret = Math.max(0, caret + (newLen - oldLen));
    try { el.setSelectionRange(newCaret, newCaret); } catch (e) { /* ignore */ }
}
function escHtml(s) {
    return String(s ?? '')
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;')
        .replace(/'/g, '&#39;');
}

function isClosedMonth(monthIndex0) {
    return (monthIndex0 + 1) <= CLOSE_MONTH;
}

// ── ACCOUNT MASTER (populated async from /api/budget/accounts) ────────────────
let groups = [];
let accountsFlat = [];

async function loadAccountMaster(mapId) {
    const container = document.getElementById('tableBody');
    if (container) {
        container.innerHTML =
            '<tr><td colspan="8" class="bt-loading" style="padding:20px;text-align:center;color:var(--muted,#888)">' +
            'กำลังโหลดข้อมูลบัญชี...</td></tr>';
    }

    const url = mapId
        ? window.apiUrl('api/budget/accounts') + '?mapId=' + encodeURIComponent(mapId)
        : window.apiUrl('api/budget/accounts');
    const res = await fetch(url);
    const accounts = await res.json();

    // rebuild editPolicy from API data
    window._editPolicy = Object.fromEntries(
        accounts.filter(a => a.editHint).map(a => [a.code, a.editHint])
    );

    // map API format to legacy format expected by buildGroupsFromAccountMaster
    window._accountMaster = accounts.map(a => ({
        GROUP_TYPE: a.group,
        ACCOUNT_CODE: a.code,
        ACCOUNT_NAME: a.name,
        ACCOUNT_INDEX: a.sortIndex,
        EDIT_SOURCE: a.isEditable ? 'WIZARD' : (a.group === 'ทรัพย์สินทั่วไป' ? 'ASSET_DETAIL' : 'IT_DETAIL'),
        EDIT_HINT: a.editHint || '',
        LOCKED: !a.isEditable
    }));

    return accounts;
}

let brainEditState = {
    contractTypeId: null,
    itemId: null
};

// ── BUILD VIEW MODEL ─────────────────────────────────────────


// Seeds each account's current-year Budget/Actual/Forecast to 0 until populateMainGrid
// overlays real data from GET_BUDGET_DETAIL_WEBAPP. Previously seeded synthetic values
// (base = 50000 + idx*1750, …) that stayed on screen — identical across every project —
// whenever the proc returned no main rows (populateMainGrid bails at !mainRows.length).
function _mockAmountsByIndex(idx) {
    return { base: 0, act: 0, fore: 0 };
}

function buildGroupsFromAccountMaster(master) {
    const map = new Map();

    master.forEach(a => {
        const groupName = a.GROUP_TYPE || "ไม่ระบุหมวด";
        if (!map.has(groupName)) map.set(groupName, []);

        const idx = a.ACCOUNT_INDEX ?? 0;
        const m = _mockAmountsByIndex(idx);

        //map.get(groupName).push({
        //    id: `acc_${a.ACCOUNT_CODE}`,
        //    groupName,
        //    code: a.ACCOUNT_CODE,
        //    name: a.ACCOUNT_NAME,
        //    base: m.base,
        //    act: m.act,
        //    fore: m.fore
        //});

        map.get(groupName).push({
            id: `acc_${a.ACCOUNT_CODE}`,
            groupName,
            code: a.ACCOUNT_CODE,
            name: a.ACCOUNT_NAME,
            base: m.base,
            act: m.act,
            fore: m.fore,

            locked: a.LOCKED,
            editHint: a.EDIT_HINT,
            editSource: a.EDIT_SOURCE
        });

    });

    // จัดลำดับ group ตามที่ต้องการ
    const groupOrder = ["ทรัพย์สินทั่วไป", "ค่าใช้จ่าย"];
    const groups = Array.from(map.entries())
        .sort((a, b) => (groupOrder.indexOf(a[0]) + 99) - (groupOrder.indexOf(b[0]) + 99))
        .map(([groupName, accounts]) => ({
            groupName,
            //accounts
            accounts: accounts.sort((a, b) =>
                a.code.localeCompare(b.code, 'th', { numeric: true })
            )
        }));

    return groups;
}

// groups and accountsFlat are populated in initWizard() after loadAccountMaster()

// ── TABLE INIT ────────────────────────────────────────────────
function initTable() {
    const tbody = document.getElementById('tableBody');
    tbody.innerHTML = '';

    groups.forEach(g => {
        // ── Group row (ไม่ย่อ/ขยาย)
        const gr = document.createElement('tr');
        gr.className = 'group-row';
        gr.dataset.group = g.groupName;
        gr.innerHTML = `
          <td class="td-sticky group-cell" colspan="8">
            ${g.groupName}
          </td>
        `;
        tbody.appendChild(gr);

        // ── Account row (ย่อ/ขยายได้)
        g.accounts.forEach(acc => {
            const tr = document.createElement('tr');
            tr.className = 'cat-row';
            tr.dataset.acc = acc.id;

            // Depreciation lines (ค่าเสื่อมราคา…) are hidden on the main grid
            // per user request — they stay in the data structure (groups[],
            // accountsFlat[]) so saving / aggregation / inheritance all keep
            // working, only the DOM rows are hidden via .bt-row-depreciation
            // (see site.css). To re-enable: remove that CSS rule. To delete
            // them outright: filter g.accounts upstream in
            // buildGroupsFromAccountMaster — but the user explicitly said
            // "ซ้อนไว้" (hide), not "ลบ" (delete).
            const isDepreciation = /ค่าเสื่อมราคา/.test(acc.name || '');
            if (isDepreciation) tr.classList.add('bt-row-depreciation');

            // ✅ เก็บ "Budget ทั้งปี" ไว้ที่นี่
            // NOTE: จาก mock เดิม acc.base คือ base ต่อเดือน
            // ถ้าคุณต้องการ "งบทั้งปี" ให้คูณ 12
            const yearlyBudget = acc.base * 12;
            tr.dataset.yearbudget = String(yearlyBudget);

            tr.innerHTML = `
                <td class="td-sticky">
                  <span class="chevron" id="chev-${acc.id}">›</span>
                  <strong>${acc.code}</strong> — ${acc.name}
                </td>
                <td class="cell-now"                                                id="cs-budget-${acc.id}"></td>
                <td class="cell-now" style="border-left:1px solid var(--primary-08)" id="cs-actual-${acc.id}"></td>
                <td class="cell-now" style="border-left:1px solid var(--primary-08)" id="cs-forecast-${acc.id}"></td>
                <td class="cell-now" style="border-left:1px solid var(--primary-08)" id="cs-remain-${acc.id}"></td>
                <td class="cell-next"                                               id="cs-Y1-${acc.id}"></td>
                <td class="cell-next" style="border-left:1px solid var(--primary-08)" id="cs-Y2-${acc.id}"></td>
                <td class="cell-next" style="border-left:1px solid var(--primary-08)" id="cs-Y3-${acc.id}"></td>
            `;
            tr.addEventListener('click', () => toggleBreakdown(acc.id));
            tbody.appendChild(tr);

            // ── Month rows (อยู่ตารางหลัก)
            months.forEach((month, mi) => {

                const mr = document.createElement('tr');
                mr.className = 'month-row';
                if (isDepreciation) mr.classList.add('bt-row-depreciation');
                mr.dataset.parent = acc.id;
                mr.dataset.monthIndex = String(mi);
                mr.style.display = 'none';

                const closed = isClosedMonth(mi);
                const disableAF = acc.locked || closed;

                const monthNo = mi + 1;

                const isClosedPeriod = monthNo <= CLOSE_MONTH;
                const isOpenPeriod = monthNo > CLOSE_MONTH;

                // ค่า
                const actualValue = isOpenPeriod ? 0 : acc.act;
                const forecastValue = isClosedPeriod ? 0 : acc.fore;

                // disable logic
                const disableActual   = true;                         // Actual ห้ามกรอกทุกเดือน
                const isPanelDriven   = acc.code === BRAIN_ACCOUNT_CODE || ASSET_ACCOUNT_CODES.has(acc.code);
                const disableForecast = acc.locked || isClosedPeriod || isPanelDriven;
                const disableY1Y2Y3   = isPanelDriven;
                const panelTitle      = acc.code === BRAIN_ACCOUNT_CODE
                    ? 'กรอกผ่านหน้ารายละเอียดสมองกล'
                    : ASSET_ACCOUNT_CODES.has(acc.code)
                        ? 'กรอกผ่านหน้ารายละเอียดทรัพย์สิน'
                        : '';


                // ✅ Budget รายเดือน: "ไม่แสดง" และ "ไม่เป็น 0"
                // -> ใส่เป็น dash และไม่มี input field-budget
                mr.innerHTML = `
                  <td class="td-sticky" style="width:280px;padding:6px 20px 6px 40px;position:relative">
                    <div class="v-line"></div>${month}
                  </td>

                  <td class="cell-now"></td>

                  <!-- zeroAsBlank: shows "" when underlying value is 0 so
                       the placeholder "0.00" reveals through, saving the
                       user a "delete-before-typing" step. -->
                  <td class="cell-now" style="border-left:1px solid var(--primary-08)">
                    <input
                      class="budget-inp field-actual ${disableActual ? 'locked-field' : ''}"
                      inputmode="decimal" placeholder="0.00"
                      value="${(+actualValue) ? (+actualValue).toFixed(2) : ''}"
                      data-cat="${acc.id}"
                      ${disableActual ? 'disabled' : ''}>
                  </td>

                  <td class="cell-now" style="border-left:1px solid var(--primary-08)">
                    <input
                      class="budget-inp field-forecast ${disableForecast ? 'locked-field' : ''}"
                      inputmode="decimal" placeholder="0.00"
                      value="${(+forecastValue) ? (+forecastValue).toFixed(2) : ''}"
                      data-cat="${acc.id}"
                      ${disableForecast ? 'disabled' : ''}
                      ${isPanelDriven ? `title="${panelTitle}"` : ''}>
                  </td>

                  <td class="cell-now" style="border-left:1px solid var(--primary-08)"></td>

                  <td class="cell-next">
                    <input class="budget-inp field-Y1 ${disableY1Y2Y3 ? 'locked-field' : ''}" inputmode="decimal" placeholder="0.00" value="" data-cat="${acc.id}" ${disableY1Y2Y3 ? 'disabled' : ''} ${isPanelDriven ? `title="${panelTitle}"` : ''}>
                  </td>

                  <td class="cell-next" style="border-left:1px solid var(--primary-08)">
                    <input class="budget-inp field-Y2 ${disableY1Y2Y3 ? 'locked-field' : ''}" inputmode="decimal" placeholder="0.00" value="" data-cat="${acc.id}" ${disableY1Y2Y3 ? 'disabled' : ''} ${isPanelDriven ? `title="${panelTitle}"` : ''}>
                  </td>

                  <td class="cell-next" style="border-left:1px solid var(--primary-08)">
                    <input class="budget-inp field-Y3 ${disableY1Y2Y3 ? 'locked-field' : ''}" inputmode="decimal" placeholder="0.00" value="" data-cat="${acc.id}" ${disableY1Y2Y3 ? 'disabled' : ''} ${isPanelDriven ? `title="${panelTitle}"` : ''}>
                  </td>
                `;
                tbody.appendChild(mr);
            });
        });

        // ── Group subtotal row
        const gsub = document.createElement('tr');
        gsub.className = 'group-subtotal-row';
        gsub.dataset.group = g.groupName;

        const gkey = toIdKey(g.groupName);

        gsub.innerHTML = `
          <td class="td-sticky-subtotal">รวม</td>
          <td class="cell-total" id="gsub-budget-${gkey}"></td>
          <td class="cell-total" style="border-left:1px solid var(--primary-08)" id="gsub-actual-${gkey}"></td>
          <td class="cell-total" style="border-left:1px solid var(--primary-08)" id="gsub-forecast-${gkey}"></td>
          <td class="cell-total" style="border-left:1px solid var(--primary-08)" id="gsub-remain-${gkey}"></td>
          <td class="cell-total" id="gsub-Y1-${gkey}"></td>
          <td class="cell-total" style="border-left:1px solid var(--primary-08)" id="gsub-Y2-${gkey}"></td>
          <td class="cell-total" style="border-left:1px solid var(--primary-08)" id="gsub-Y3-${gkey}"></td>
        `;
        tbody.appendChild(gsub);
    });

    _bindInputs();
    formatAllBudgetInputs();
    recalc();

    bindFilterUI();
}

function formatAllBudgetInputs() {
    document.querySelectorAll('.budget-inp').forEach(inp => {
        const raw = (inp.value || '').toString().replace(/,/g, '');
        if (raw === '') return;

        // อนุญาตตัวเลข/ทศนิยมเท่านั้น ถ้าไม่ใช่ก็ข้าม
        if (!/^\d*\.?\d*$/.test(raw)) return;

        // Zero → clear the cell so the placeholder "0.00" shows through.
        // Anything else gets the standard "1,234.56" formatting.
        const num = parseFloat(raw);
        if (!isNaN(num) && num > 0) {
            inp.value = formatNumberInput(String(num));
        } else {
            inp.value = '';
        }
    });
}

function _bindInputs() {
    document.querySelectorAll('.budget-inp').forEach(inp => {

        // Live caret-preserving thousand-separator format. Strips
        // non-numeric chars + collapses decimal points (formatBudgetInputLive
        // handles all of that), so the user sees "1,234.56" form as they
        // type. The caret jumps back to its correct spot via the
        // setSelectionRange call in the helper.
        inp.addEventListener('input', e => {
            formatBudgetInputLive(e.target);

            // Once the user types, the value is no longer inherited.
            if (e.target.classList.contains('inherited-inp')) {
                e.target.classList.remove('inherited-inp');
                e.target.classList.add('user-edited');
                e.target.title = '';
            }

            recalc();
        });

        inp.addEventListener('blur', e => {
            // On blur: if the value is empty / non-numeric / zero, clear
            // the cell so the "0.00" placeholder surfaces. Otherwise
            // re-format the canonical value to "1,234.00".
            const raw = e.target.value.replace(/,/g, '').trim();
            const num = parseFloat(raw);
            if (!raw || isNaN(num) || num <= 0) {
                e.target.value = '';
            } else {
                e.target.value = formatNumberInput(String(num));
            }
            recalc();
        });

        // เวลากด Enter ไปช่องถัดไป
        inp.addEventListener('keydown', e => {
            if (e.key === 'Enter') {
                e.preventDefault();
                const all = [...document.querySelectorAll('.budget-inp')];
                const i = all.indexOf(inp);
                if (i < all.length - 1) all[i + 1].focus();
            }
        });

    });
}

// ── BRAIN ANNUAL BUDGET HELPER ────────────────────────────────
// Current-year (2026) budget contribution of a brain item. userAdded contracts are
// forward-looking — their value is distributed into the 2027-2029 (Y1/Y2/Y3) columns,
// so they contribute 0 to the 2026 Budget. Legacy (Oracle) items keep their
// FORECAST_BUDGET, which IS the real current-year budget.
function brainCurrentYearBudget(item) {
    return (item && item.userAdded === true) ? 0 : (parseFloat(item?.forecastBudget ?? 0) || 0);
}

// ── BRAIN PER-ITEM RECALC ─────────────────────────────────────
function recalcBrainItem(itemId, ctId) {
    let totF0 = 0, totActual = 0, totY1 = 0, totY2 = 0, totY3 = 0;
    document.querySelectorAll(`tr.month-row[data-parent="${itemId}"]`).forEach(row => {
        totF0  += parseFloat(unformatNumber(row.querySelector('.field-brain-f0')?.value    || '0')) || 0;
        totActual += parseFloat(unformatNumber(row.querySelector('.field-brain-actual')?.value || '0')) || 0;
        totY1  += parseFloat(unformatNumber(row.querySelector('.field-brain-y1')?.value    || '0')) || 0;
        totY2  += parseFloat(unformatNumber(row.querySelector('.field-brain-y2')?.value    || '0')) || 0;
        totY3  += parseFloat(unformatNumber(row.querySelector('.field-brain-y3')?.value    || '0')) || 0;
    });

    // Budget Y0 = this contract's own FORECAST_BUDGET (0 for userAdded/forward contracts — their
    // value lives in Y1-Y3 instead). Now that the baseline is FILE_ID-filtered, FORECAST_BUDGET
    // equals the real BUDGETDETAIL total, so per-item/group/total sums agree with each other and
    // with the main grid's brain row. Actual now rolls up the same way, from each item's monthly
    // .field-brain-actual inputs.
    // (Inline lookup, not the shared findBrainItem() — this file has a same-named duplicate
    // declared later that returns {ct, item} instead of the item itself; safer not to touch it.)
    let item = null;
    for (const ct of brainContractTypes) {
        item = ct.items.find(i => i.id === itemId);
        if (item) break;
    }
    const budget = brainCurrentYearBudget(item);
    const actual = totActual;
    const remain = budget - actual - totF0;

    const s = (id, val) => { const e = document.getElementById(id); if (e) e.textContent = fmt.format(val); };
    s(`brain-budget-${itemId}`,   budget);
    s(`brain-actual-${itemId}`,   actual);
    s(`brain-forecast-${itemId}`, totF0);
    s(`brain-remain-${itemId}`,   remain);
    s(`brain-Y1-${itemId}`, totY1);
    s(`brain-Y2-${itemId}`, totY2);
    s(`brain-Y3-${itemId}`, totY3);

    // ctId is passed by the inline month inputs; fall back to a DOM lookup for
    // callers that only have the itemId (openBrainPanel / delete / populate).
    const resolvedCt = ctId
        || document.querySelector(`tr.cat-row[data-acc="${itemId}"]`)?.dataset.ct;
    if (resolvedCt) recalcBrainGroupSubtotal(resolvedCt);
    recalcBrainTfoot();
    syncBrainToMainGrid();
    hidePlaceholderBrainItems();
}

// Aggregates a contract type's items into its parent brain-group-row cells (brain-grp-* ids).
// Mirrors recalcAssetGroupSubtotal. Budget Y0 = Σ each item's FORECAST_BUDGET (see
// recalcBrainItem) — now that the baseline is FILE_ID-filtered this agrees with the per-item
// and brain-TOTAL figures. Actual rolls up the same way, from each item's monthly
// .field-brain-actual inputs.
function recalcBrainGroupSubtotal(ctId) {
    const ct = brainContractTypes.find(c => c.id === ctId);
    if (!ct) return;
    let totBudget = 0, totActual = 0, totF0 = 0, totY1 = 0, totY2 = 0, totY3 = 0;
    ct.items.forEach(item => {
        totBudget += brainCurrentYearBudget(item);
        document.querySelectorAll(`tr.month-row[data-parent="${item.id}"]`).forEach(row => {
            totF0  += parseFloat(unformatNumber(row.querySelector('.field-brain-f0')?.value    || '0')) || 0;
            totActual += parseFloat(unformatNumber(row.querySelector('.field-brain-actual')?.value || '0')) || 0;
            totY1  += parseFloat(unformatNumber(row.querySelector('.field-brain-y1')?.value    || '0')) || 0;
            totY2  += parseFloat(unformatNumber(row.querySelector('.field-brain-y2')?.value    || '0')) || 0;
            totY3  += parseFloat(unformatNumber(row.querySelector('.field-brain-y3')?.value    || '0')) || 0;
        });
    });
    const totRemain = totBudget - totActual - totF0;
    const s = (id, val) => { const e = document.getElementById(id); if (e) e.textContent = fmt.format(val); };
    s(`brain-grp-budget-${ctId}`,   totBudget);
    s(`brain-grp-actual-${ctId}`,   totActual);
    s(`brain-grp-forecast-${ctId}`, totF0);
    s(`brain-grp-remain-${ctId}`,   totRemain);
    s(`brain-grp-Y1-${ctId}`, totY1);
    s(`brain-grp-Y2-${ctId}`, totY2);
    s(`brain-grp-Y3-${ctId}`, totY3);
}

function syncBrainInputsToData() {
    document.querySelectorAll('#brainTableBody tr.month-row[data-parent]').forEach(tr => {
        const itemId  = tr.dataset.parent;
        const monthNo = parseInt(tr.dataset.monthNo ?? '0', 10);
        if (!monthNo) return;
        let item = null;
        for (const ct of brainContractTypes) {
            item = ct.items.find(i => i.id === itemId);
            if (item) break;
        }
        if (!item) return;
        if (!item.months[monthNo]) {
            item.months[monthNo] = { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
        }
        const act = tr.querySelector('.field-brain-actual');
        const f0  = tr.querySelector('.field-brain-f0');
        const y1  = tr.querySelector('.field-brain-y1');
        const y2  = tr.querySelector('.field-brain-y2');
        const y3  = tr.querySelector('.field-brain-y3');
        if (act) item.months[monthNo].actual = unformatNumber(act.value || '0');
        if (f0)  item.months[monthNo].f0 = unformatNumber(f0.value || '0');
        if (y1)  item.months[monthNo].f1 = unformatNumber(y1.value || '0');
        if (y2)  item.months[monthNo].f2 = unformatNumber(y2.value || '0');
        if (y3)  item.months[monthNo].f3 = unformatNumber(y3.value || '0');
    });
}

function findBrainItem(itemId) {
    for (const ct of brainContractTypes) {
        const it = ct.items.find(i => i.id === itemId);
        if (it) return it;
    }
    return null;
}

// Toggle the items (cat-row) under a brain contract-type group. Mirrors
// assetToggleGroup: clicking the group row shows/hides its item rows, and
// closing also collapses any open month rows + resets each item chevron.
function brainToggleGroup(ctId) {
    const items     = document.querySelectorAll(`#brainTableBody tr.cat-row[data-acc][data-group="${ctId}"]`);
    const monthRows = document.querySelectorAll(`#brainTableBody tr.month-row[data-group="${ctId}"]`);
    const chev      = document.getElementById(`brain-grp-chev-${ctId}`);
    const isOpen    = items.length > 0 && items[0].style.display !== 'none';

    items.forEach(r => { r.style.display = isOpen ? 'none' : ''; });

    if (isOpen) {
        monthRows.forEach(r => { r.style.display = 'none'; });
        items.forEach(it => {
            const c = document.getElementById(`brain-chev-${it.dataset.acc}`);
            if (c) c.textContent = '›';
            // Detach Layer-2 sticky on items inside the group being closed.
            window.btStickyDetach?.(it);
        });
    }
    if (chev) chev.textContent = isOpen ? '›' : '⌄';

    // Phase 1 freeze panes — group-level (Layer 1) sticky for brain panel.
    const groupRow = document.querySelector(`#brainTableBody tr.brain-group-row[data-group="${ctId}"]`);
    if (!groupRow) return;
    if (isOpen) {
        window.btStickyDetach?.(groupRow);
    } else {
        window.btStickyAttach?.(groupRow, function () {
            const all = document.querySelectorAll(`#brainTableBody tr[data-group="${ctId}"]`);
            for (let i = all.length - 1; i >= 0; i--) {
                if (all[i].offsetParent !== null) return all[i];
            }
            return null;
        });
    }

    // Expanding just force-showed every item row above — re-hide any empty "(ระบุ)"
    // placeholder so it doesn't reappear on expand.
    hidePlaceholderBrainItems();
}

function initBrainTable() {
    const tbody = document.getElementById('brainTableBody');
    if (!tbody) return;
    tbody.innerHTML = '';

    // 8-column layout mirrors the asset panel / main grid:
    //   1 sticky | CURRENT(4): Budget·Actual·Forecast·Remaining | REQUESTED(1) | PROJECTION(2)
    // 3-level hierarchy (same as the asset panel):
    //   brain-group-row (contract type, aggregated data, click to toggle items)
    //     └─ cat-row     (individual item, click to toggle months)
    //          └─ month-row (Jan..Dec, locked CURRENT months, editable rest)
    // Subtotal rows removed — aggregated data lives on the group row itself and
    // the tfoot "Total Gross" covers the grand total. Items start collapsed.
    brainContractTypes.forEach(ct => {
        const gr = document.createElement('tr');
        gr.className = 'cat-row brain-group-row';
        gr.dataset.group = ct.id;
        gr.dataset.level = 'group';
        gr.innerHTML = `
            <td class="td-sticky">
              <span class="chevron" id="brain-grp-chev-${ct.id}">›</span>
              ${escHtml(ct.name)}
            </td>
            <td class="cell-now"                                                   id="brain-grp-budget-${ct.id}"></td>
            <td class="cell-now" style="border-left:1px solid var(--primary-08)"   id="brain-grp-actual-${ct.id}"></td>
            <td class="cell-now" style="border-left:1px solid var(--primary-08)"   id="brain-grp-forecast-${ct.id}"></td>
            <td class="cell-now" style="border-left:1px solid var(--primary-08)"   id="brain-grp-remain-${ct.id}"></td>
            <td class="cell-requested"                                              id="brain-grp-Y1-${ct.id}"></td>
            <td class="cell-next" style="border-left:1px solid var(--primary-08)"  id="brain-grp-Y2-${ct.id}"></td>
            <td class="cell-next" style="border-left:1px solid var(--primary-08)"  id="brain-grp-Y3-${ct.id}"></td>
        `;
        gr.addEventListener('click', () => brainToggleGroup(ct.id));
        tbody.appendChild(gr);

        // Group items by name (preserve first-seen order); each group renders as ONE cat-row.
        const nameGroups = [];
        const _nameSeen  = Object.create(null);
        ct.items.forEach(item => {
            if (!_nameSeen[item.name]) {
                _nameSeen[item.name] = true;
                nameGroups.push({ name: item.name, siblings: [] });
            }
            nameGroups.find(g => g.name === item.name).siblings.push(item);
        });

        nameGroups.forEach(({ name, siblings }) => {
            // Representative: prefer a userAdded sibling so the edit modal opens writable;
            // fall back to the first sibling for legacy-only groups.
            const rep = siblings.find(s => s.userAdded === true) || siblings[0];
            // Delete button only when ALL siblings are user-added (none is Oracle-origin).
            const allUserAdded = siblings.every(s => s.userAdded === true);

            const tr = document.createElement('tr');
            tr.className = 'cat-row';
            tr.dataset.acc = rep.id;
            tr.dataset.group = ct.id;
            tr.dataset.ct = ct.id;
            tr.style.display = 'none';   // collapsed by default — parent group toggles

            const editBtn = `<button class="icon-btn" type="button"
                          onclick="event.stopPropagation(); openBrainEditModal('${rep.id}')"
                          title="แก้ไขรายการ" aria-label="แก้ไขรายการ">
                     <i class="fa-solid fa-pen"></i>
                   </button>`;
            const itemActions = allUserAdded
                ? editBtn + `<button class="icon-btn" type="button"
                          onclick="event.stopPropagation(); brainDeleteItem('${ct.id}','${rep.id}')"
                          title="ลบรายการ" aria-label="ลบรายการ">
                     <i class="fa-solid fa-trash"></i>
                   </button>`
                : editBtn;

            tr.innerHTML = `
                <td class="td-sticky">
                  <span class="chevron" id="brain-chev-${rep.id}">›</span>
                  ${escHtml(rep.name)}
                  <span style="float:right;display:inline-flex;gap:10px;align-items:center">
                    ${itemActions}
                  </span>
                </td>
                <td class="cell-now"                                                   id="brain-budget-${rep.id}"></td>
                <td class="cell-now" style="border-left:1px solid var(--primary-08)"   id="brain-actual-${rep.id}"></td>
                <td class="cell-now" style="border-left:1px solid var(--primary-08)"   id="brain-forecast-${rep.id}"></td>
                <td class="cell-now" style="border-left:1px solid var(--primary-08)"   id="brain-remain-${rep.id}"></td>
                <td class="cell-requested"                                              id="brain-Y1-${rep.id}"></td>
                <td class="cell-next" style="border-left:1px solid var(--primary-08)"  id="brain-Y2-${rep.id}"></td>
                <td class="cell-next" style="border-left:1px solid var(--primary-08)"  id="brain-Y3-${rep.id}"></td>
            `;
            tr.addEventListener('click', () => brainToggleBreakdown(rep.id));
            tbody.appendChild(tr);

            months.forEach((month, mi) => {
                const monthNo = mi + 1;
                // Sum this month's values across ALL siblings (display-only aggregation).
                let f0Sum = 0, y1Sum = 0, y2Sum = 0, y3Sum = 0, actualSum = 0;
                siblings.forEach(sib => {
                    const md = sib.months ? sib.months[monthNo] : null;
                    f0Sum     += parseFloat(md?.f0     ?? 0) || 0;
                    y1Sum     += parseFloat(md?.f1     ?? 0) || 0;
                    y2Sum     += parseFloat(md?.f2     ?? 0) || 0;
                    y3Sum     += parseFloat(md?.f3     ?? 0) || 0;
                    actualSum += parseFloat(md?.actual ?? 0) || 0;
                });
                const f0Val     = cellValue(f0Sum);
                const y1Val     = cellValue(y1Sum);
                const y2Val     = cellValue(y2Sum);
                const y3Val     = cellValue(y3Sum);
                const actualVal = cellValue(actualSum);

                const f0Input = `<input class="budget-inp field-brain-f0 locked-field" type="text"
                     inputmode="decimal"
                     value="${f0Val}" placeholder="0.00"
                     data-brain-item="${rep.id}" data-month-no="${monthNo}" disabled />`;

                const yInput = (cls, val) =>
                    `<input class="budget-inp ${cls} locked-field" type="text"
                       value="${val}" placeholder="0.00"
                       data-brain-item="${rep.id}" data-month-no="${monthNo}" disabled />`;

                const mr = document.createElement('tr');
                mr.className = 'month-row';
                mr.dataset.parent = rep.id;
                mr.dataset.group = ct.id;
                mr.dataset.monthIndex = String(mi);
                mr.dataset.monthNo = String(monthNo);
                mr.style.display = 'none';
                mr.innerHTML = `
                    <td class="td-sticky" style="padding-left:40px;position:relative">
                      <div class="v-line"></div>${month}
                    </td>
                    <td class="cell-now"></td>
                    <td class="cell-now" style="border-left:1px solid var(--primary-08)">
                      <input class="budget-inp field-brain-actual locked-field" type="text"
                             value="${actualVal}" placeholder="0.00"
                             data-brain-item="${rep.id}" data-month-no="${monthNo}" disabled />
                    </td>
                    <td class="cell-now" style="border-left:1px solid var(--primary-08)">${f0Input}</td>
                    <td class="cell-now" style="border-left:1px solid var(--primary-08)"></td>
                    <td class="cell-requested">${yInput('field-brain-y1', y1Val)}</td>
                    <td class="cell-next" style="border-left:1px solid var(--primary-08)">${yInput('field-brain-y2', y2Val)}</td>
                    <td class="cell-next" style="border-left:1px solid var(--primary-08)">${yInput('field-brain-y3', y3Val)}</td>
                `;
                tbody.appendChild(mr);
            });
        });
    });

    // Fill EVERY group row's subtotal cells. recalcBrainGroupSubtotal otherwise
    // only runs per-item (via recalcBrainItem), so a contract-type group with no
    // (real) items never fills its cells and renders blank instead of 0.00.
    brainContractTypes.forEach(ct => recalcBrainGroupSubtotal(ct.id));

    recalcBrainTfoot();
    hideEmptyBrainSubtotals();
    hidePlaceholderBrainItems();
    btScheduleNegColor();
}

function brainToggleBreakdown(itemId) {
    const rows = document.querySelectorAll(`tr.month-row[data-parent="${itemId}"]`);
    const chev = document.getElementById(`brain-chev-${itemId}`);

    const isOpen = rows.length > 0 && rows[0].style.display !== 'none';
    rows.forEach(r => r.style.display = isOpen ? 'none' : '');

    if (chev) chev.textContent = isOpen ? '›' : '⌄';

    // Phase 1 freeze panes — item-level (Layer 2) sticky.
    const catRow = document.querySelector(`#brainTableBody tr.cat-row[data-acc="${itemId}"]:not(.brain-group-row)`);
    if (!catRow) return;
    if (!isOpen) {
        window.btStickyAttach?.(catRow, function () {
            const m = document.querySelectorAll(`#brainTableBody tr.month-row[data-parent="${itemId}"]`);
            return m.length ? m[m.length - 1] : null;
        });
    } else {
        window.btStickyDetach?.(catRow);
    }
}

function brainDeleteItem(contractTypeId, itemId) {
    syncBrainInputsToData();
    const ct = brainContractTypes.find(x => x.id === contractTypeId);
    if (!ct) return;

    // Snapshot which groups/items are currently expanded (from the live DOM).
    const openGroups = new Set();
    document.querySelectorAll('#brainTableBody tr.cat-row[data-acc][data-group]').forEach(row => {
        if (row.style.display !== 'none') openGroups.add(row.dataset.group);
    });
    const openItems = new Set();
    document.querySelectorAll('#brainTableBody tr.month-row[data-parent]').forEach(row => {
        if (row.style.display !== 'none') openItems.add(row.dataset.parent);
    });

    const clickedName = ct.items.find(i => i.id === itemId)?.name;
    ct.items = clickedName !== undefined
        ? ct.items.filter(i => i.name !== clickedName)
        : ct.items.filter(i => i.id !== itemId);

    initBrainTable();
    hideEmptyBrainSubtotals();
    brainContractTypes.forEach(c => c.items.forEach(item => recalcBrainItem(item.id, c.id)));

    // Restore expansion (groups first so item rows exist, then items). The deleted
    // item's id is simply absent now, so its toggle is a harmless no-op.
    openGroups.forEach(code => brainToggleGroup(code));
    openItems.forEach(id => brainToggleBreakdown(id));
}

// ── COLLAPSE / EXPAND (ACCOUNT ONLY) ─────────────────────────
function toggleBreakdown(id) {
    const chev = document.getElementById(`chev-${id}`);
    const rows = document.querySelectorAll(`tr[data-parent="${id}"]`);

    const hidden = rows.length ? rows[0].style.display === 'none' : true;
    rows.forEach(r => (r.style.display = hidden ? '' : 'none'));

    if (chev) chev.classList.toggle('open', hidden);

    // Phase 1 freeze panes — attach sticky when expanding, detach when
    // collapsing. The zone-end is the LAST month-row of this account.
    const catRow = document.querySelector(`#tableBody tr.cat-row[data-acc="${id}"]`);
    if (!catRow) return;
    if (hidden) {
        window.btStickyAttach?.(catRow, function () {
            const m = document.querySelectorAll(`#tableBody tr.month-row[data-parent="${id}"]`);
            return m.length ? m[m.length - 1] : null;
        });
    } else {
        window.btStickyDetach?.(catRow);
    }
}

function recalc() {
    let totB = 0, totA = 0, totF = 0,
        totY1 = 0, totY2 = 0, totY3 = 0;

    const groupSums = {};

    accountsFlat.forEach(acc => {
        // ✅ yearlyBudget อ่านจาก dataset ของ cat-row
        const catRow = document.querySelector(`tr.cat-row[data-acc="${acc.id}"]`);
        const yearlyBudget = +(catRow?.dataset.yearbudget || 0);

        let a = 0, f = 0, v1 = 0, v2 = 0, v3 = 0;

        let runningUsed = 0; // Actual+Forecast สะสมสำหรับ remaining รายเดือน

        document.querySelectorAll(`tr.month-row[data-parent="${acc.id}"]`).forEach(row => {
            const av = +unformatNumber(row.querySelector('.field-actual')?.value || '0');
            const fv = +unformatNumber(row.querySelector('.field-forecast')?.value || '0');

            const r1 = +unformatNumber(row.querySelector('.field-Y1')?.value || '0');
            const r2 = +unformatNumber(row.querySelector('.field-Y2')?.value || '0');
            const r3 = +unformatNumber(row.querySelector('.field-Y3')?.value || '0');

            a += av;
            f += fv;
            v1 += r1; v2 += r2; v3 += r3;

            runningUsed += (av + fv);

            // ✅ Remaining รายเดือน = Budget ทั้งปี - (Actual+Forecast สะสม)
            const remMonth = yearlyBudget - runningUsed;

            const span = row.querySelector('.field-remaining');
            if (span) {
                span.textContent = fmt.format(remMonth);
                span.className = remMonth < 0
                    ? 'remain-neg field-remaining'
                    : 'remain-pos field-remaining';
            }
        });

        // ✅ Remaining subtotal/account summary
        const rem = yearlyBudget - (a + f);

        // Group sums init
        if (!groupSums[acc.groupName]) {
            groupSums[acc.groupName] = { b: 0, a: 0, f: 0, r: 0, vy1: 0, vy2: 0, vy3: 0 };
        }
        groupSums[acc.groupName].b += yearlyBudget;
        groupSums[acc.groupName].a += a;
        groupSums[acc.groupName].f += f;
        groupSums[acc.groupName].r += rem;
        groupSums[acc.groupName].vy1 += v1;
        groupSums[acc.groupName].vy2 += v2;
        groupSums[acc.groupName].vy3 += v3;

        // ✅ Account summary row
        setText(`cs-budget-${acc.id}`, fmt.format(yearlyBudget));
        setText(`cs-actual-${acc.id}`, fmt.format(a));
        setText(`cs-forecast-${acc.id}`, fmt.format(f));
        setRemain(`cs-remain-${acc.id}`, rem);
        setText(`cs-Y1-${acc.id}`, fmt.format(v1));
        setText(`cs-Y2-${acc.id}`, fmt.format(v2));
        setText(`cs-Y3-${acc.id}`, fmt.format(v3));

        totB += yearlyBudget;
        totA += a;
        totF += f;
        totY1 += v1; totY2 += v2; totY3 += v3;
    });

    // ✅ Group subtotal rows
    Object.keys(groupSums).forEach(gname => {
        const s = groupSums[gname];
        const gkey = toIdKey(gname);

        setText(`gsub-budget-${gkey}`, fmt.format(s.b));
        setText(`gsub-actual-${gkey}`, fmt.format(s.a));
        setText(`gsub-forecast-${gkey}`, fmt.format(s.f));
        setRemain(`gsub-remain-${gkey}`, s.r);

        setText(`gsub-Y1-${gkey}`, fmt.format(s.vy1));
        setText(`gsub-Y2-${gkey}`, fmt.format(s.vy2));
        setText(`gsub-Y3-${gkey}`, fmt.format(s.vy3));
    });

    // ✅ Total footer (ถ้าคุณมี element id เหล่านี้)
    const totRem = totB - (totA + totF);

    setText('t-budget', fmt.format(totB));
    setText('t-actual', fmt.format(totA));
    setText('t-forecast', fmt.format(totF));

    const el = document.getElementById('t-remain');
    if (el) {
        el.textContent = fmt.format(totRem);
        el.style.color = totRem < 0 ? 'var(--error)' : '#fff';
    }

    setText('t-Y1', fmt.format(totY1));
    setText('t-Y2', fmt.format(totY2));
    setText('t-Y3', fmt.format(totY3));

    // Store for summary step
    window._totals = { totB, totA, totF, totRem, totY1, totY2, totY3 };
    btScheduleNegColor();
}

// Retired (Part 1): the brain budget banner + monthly KPI table were removed
// from the panel markup. The brain → main-grid forecast sync now lives entirely
// in syncBrainToMainGrid(); this stub stays so any stale caller is a safe no-op.
function updateBrainBudgetBanner() { /* no-op — banner removed */ }


// ── WIZARD DETAIL — real Oracle data for Step 2 ───────────────────────────────

/**
 * Fetch /api/budget/wizard/detail and populate the main grid with real numbers.
 * Brain / Asset panels are wired in Phase 2C — skipped here intentionally.
 */
async function loadWizardDetail() {
    const mapId = document.getElementById('f-dept')?.value ?? '';
    const projCode = document.getElementById('f-project-code')?.value ?? '';
    const periodYear = currentFiscalYear();

    if (!mapId || !projCode) return;     // guard: nothing to load yet

    const url = window.apiUrl(`api/budget/wizard/detail?mapId=${encodeURIComponent(mapId)}&projectCode=${encodeURIComponent(projCode)}&periodYear=${periodYear}`);

    const res = await fetch(url);
    if (!res.ok) {
        const msg = await res.text().catch(() => res.statusText);
        throw new Error(`GET_BUDGET_DETAIL_WEBAPP HTTP ${res.status}: ${msg}`);
    }

    const vm = await res.json();   // { main: [], brain: [], asset: [] }
    populateMainGrid(vm.main ?? []);
    populateBrainPanel(vm.brain ?? []);
    populateAssetPanel(vm.asset ?? []);
    updateAssetBannerCurrent();
}

/**
 * Write real Oracle amounts into the already-rendered Step 2 table.
 * @param {Array} mainRows  — array of MainRowVm objects from the API
 *   Each row: { accountCode, periodMonth (1-12), budget, actual, f0, f1, f2, f3 }
 */
function populateMainGrid(mainRows) {
    if (!mainRows.length) return;

    // Build lookup:  "acc_60101001" → Map<monthIndex0, row>
    // monthIndex0 = periodMonth - 1  (API is 1-based, DOM data-month-index is 0-based)
    const lookup = new Map();   // accId → Map<monthIndex0, rowVm>
    const budgetByAcc = new Map();  // accId → sum of monthly budget amounts

    for (const row of mainRows) {
        const accId = `acc_${row.accountCode}`;
        const mi0 = row.periodMonth - 1;      // convert 1-based → 0-based

        if (!lookup.has(accId)) lookup.set(accId, new Map());
        const cell = lookup.get(accId);
        // BUDGETDETAIL can have multiple rows for the same (account, month) — sum them
        // instead of letting the last one win, so the cell matches budgetByAcc's total below.
        const prev = cell.get(mi0);
        if (prev) {
            prev.budget = (prev.budget ?? 0) + (row.budget ?? 0);
            prev.actual = (prev.actual ?? 0) + (row.actual ?? 0);
            prev.f0 = (prev.f0 ?? 0) + (row.f0 ?? 0);
            prev.f1 = (prev.f1 ?? 0) + (row.f1 ?? 0);
            prev.f2 = (prev.f2 ?? 0) + (row.f2 ?? 0);
            prev.f3 = (prev.f3 ?? 0) + (row.f3 ?? 0);
        } else {
            cell.set(mi0, { ...row });   // clone so we don't mutate the source array
        }

        budgetByAcc.set(accId, (budgetByAcc.get(accId) ?? 0) + (row.budget ?? 0));
    }

    // 1. Update cat-row.dataset.yearbudget with the real annual budget sum
    for (const [accId, yearlyBudget] of budgetByAcc) {
        const catRow = document.querySelector(`tr.cat-row[data-acc="${accId}"]`);
        if (catRow) catRow.dataset.yearbudget = String(yearlyBudget);
    }

    // 2. Populate each month-row with real amounts
    document.querySelectorAll('tr.month-row[data-parent]').forEach(row => {
        const accId = row.dataset.parent;
        const mi0 = parseInt(row.dataset.monthIndex ?? '-1', 10);
        if (!lookup.has(accId)) return;

        const data = lookup.get(accId).get(mi0);
        if (!data) return;

        const setVal = (cls, val) => {
            const inp = row.querySelector(cls);
            if (inp) inp.value = cellValue(val);
        };

        const monthNo = mi0 + 1;
        if (monthNo <= CLOSE_MONTH) {
            setVal('.field-actual', data.actual ?? 0);
        }
        const isPanelDriven = accId === 'acc_' + BRAIN_ACCOUNT_CODE
                           || ASSET_ACCOUNT_CODES.has(accId.slice(4));
        if (!isPanelDriven) {
            if (monthNo > CLOSE_MONTH) {
                setVal('.field-forecast', data.f0 ?? 0);
            }
            const setInheritedVal = (cls, val, isInherited) => {
                const inp = row.querySelector(cls);
                if (!inp) return;
                inp.value = cellValue(val);
                if (isInherited && parseFloat(String(val ?? '').replace(/,/g, '')) > 0) {
                    inp.classList.add('inherited-inp');
                    inp.title = 'ค่าที่รับมาจากปีก่อน (ยังไม่ได้กรอกในปีนี้)';
                } else {
                    inp.classList.remove('inherited-inp');
                    inp.title = '';
                }
            };
            setInheritedVal('.field-Y1', data.f1 ?? 0, data.f1Inherited);
            setInheritedVal('.field-Y2', data.f2 ?? 0, data.f2Inherited);
            setInheritedVal('.field-Y3', data.f3 ?? 0, data.f3Inherited);
        }
    });

    // Re-aggregate totals and summary cells
    recalc();
}

/**
 * Fetch rolled-forward Y1/Y2 values from FORECASTDETAIL and apply them
 * to Step 2 cells that currently show 0.
 *
 * Data source:
 *   Y1 ← FORECAST_TYPE=2, PERIOD_YEAR=fy+1
 *   Y2 ← FORECAST_TYPE=3, PERIOD_YEAR=fy+2
 *   Y3 ← no source; always stays 0
 *
 * Non-fatal: if the API fails or returns nothing, grid keeps existing values.
 */
async function loadRollForward() {
    const mapId      = document.getElementById('f-dept')?.value ?? '';
    const projCode   = document.getElementById('f-project-code')?.value ?? 'BAU';
    const fy         = currentFiscalYear();
    const budgetType = document.querySelector('.seg-btn.active')?.textContent?.trim() ?? 'BAU';

    if (!mapId || mapId === '0') return;

    const url = window.apiUrl(`api/budget/rollforward?mapId=${encodeURIComponent(mapId)}`
              + `&fy=${fy}`
              + `&budgetType=${encodeURIComponent(budgetType)}`
              + `&projectCode=${encodeURIComponent(projCode)}`);

    let data;
    try {
        const res = await fetch(url);
        if (!res.ok) return;
        data = await res.json();
    } catch {
        return;
    }

    if (!data?.items?.length) return;

    for (const item of data.items) {
        // Panel-driven accounts (brain + asset) manage their own Y1/Y2/Y3 via
        // syncBrainToMainGrid / recalcAssetItem. Roll-forward must never touch them.
        if (item.accountCode === BRAIN_ACCOUNT_CODE) continue;
        if (ASSET_ACCOUNT_CODES.has(item.accountCode)) continue;

        const rowSel = `#tableBody tr.month-row[data-parent="acc_${item.accountCode}"][data-month-index="${item.month - 1}"]`;
        const row = document.querySelector(rowSel);
        if (!row) continue;

        // Duplicate of the setInheritedVal closure in populateMainGrid
        // — that function is local scope; we cannot call it from here.
        const applyInherited = (cls, val) => {
            if (!val || val === 0) return;
            const inp = row.querySelector(cls);
            if (!inp) return;
            const current = parseFloat(inp.value?.replace(/,/g, '') || '0') || 0;
            if (current !== 0) return;   // Oracle data or user edit already present; never overwrite
            inp.value = cellValue(val);
            inp.classList.add('inherited-inp');
            inp.title = 'ค่าที่รับมาจากปีก่อน (ยังไม่ได้กรอกในปีนี้)';
        };

        applyInherited('.field-Y1', item.y1);
        applyInherited('.field-Y2', item.y2);
        // .field-Y3 intentionally skipped — no roll-forward source
    }

    recalc();   // update multi-year summary cards
}

/**
 * Show a loading banner over the Step 2 table, fetch real data, hide the banner.
 * Called by goStep when navigating to step 2.
 */
async function _loadAndPopulateGrid() {
    resetStep2State();

    // Create or reuse a loading overlay
    let banner = document.getElementById('_wizardLoadBanner');
    const wrap = document.getElementById('tableBody')?.closest('table') ?? document.getElementById('tableBody');

    if (!banner && wrap) {
        banner = document.createElement('div');
        banner.id = '_wizardLoadBanner';
        banner.style.cssText =
            'position:absolute;inset:0;background:rgba(255,255,255,0.75);' +
            'display:flex;align-items:center;justify-content:center;' +
            'z-index:100;font-size:14px;color:var(--primary,#001866);border-radius:4px';
        banner.textContent = 'กำลังโหลดข้อมูลงบประมาณ...';

        // Wrap needs relative positioning for the absolute banner to be contained
        const parent = wrap.parentElement;
        if (parent && getComputedStyle(parent).position === 'static')
            parent.style.position = 'relative';
        if (parent) parent.appendChild(banner);
    } else if (banner) {
        banner.style.display = 'flex';
    }

    // Full-page overlay — blocks every button on the page so the user
    // can't click "Send for Approval" / Add Asset / etc. while the grid
    // is still fetching. Ref-counted in _Layout.cshtml so nested fetches
    // (loadProjects, etc.) all unwind cleanly.
    if (typeof window.btShowPageLoading === 'function')
        window.btShowPageLoading('กำลังโหลดข้อมูลงบประมาณ...');

    try {
        // Reload the account master filtered for the active department. This ensures Create mode
        // (where the dept is not known at DOMContentLoaded) gets the correct account visibility
        // once the user has selected a department and navigated to Step 2.
        const _activeMapId = parseInt(document.getElementById('f-dept')?.value || '0') || null;
        await loadAccountMaster(_activeMapId);
        initWizard();   // rebuild groups / accountsFlat / DOM rows with filtered accounts

        await loadWizardDetail();
        await loadEditLines();      // overlay saved forecast amounts on top of Oracle read data
        await loadRollForward();    // fill Y1/Y2 cells that are still 0 with rolled-forward values
    } catch (err) {
        console.error('loadWizardDetail error:', err);
        // Grid keeps mock data — not a hard failure for the user
    } finally {
        if (banner) banner.style.display = 'none';
        if (typeof window.btHidePageLoading === 'function')
            window.btHidePageLoading();
    }
}

function updateTableHeaders() {
    // FY = ปีที่ user "ของบ" (future, e.g. 2027 — the year the budget is FOR).
    // CURRENT = FY - 1 (the year the user is filing in).
    // REQUESTED = FY (the focal column — highlighted green via CSS).
    // Y+1 / Y+2 = forward projections.
    const fy = currentFiscalYear();
    const layout = getYearContext(fy);

    // Main budgetTable
    const h  = document.getElementById('hdr-cy');
    if (h)  h.textContent  = `${layout.filingYear} (CURRENT)`;
    // No "(REQUESTED)" label — indigo column tint already marks the focal year.
    const h1 = document.getElementById('hdr-y1');
    if (h1) h1.textContent = String(layout.fiscalYear);
    const h2 = document.getElementById('hdr-y2');
    if (h2) h2.textContent = String(layout.y1);
    const h3 = document.getElementById('hdr-y3');
    if (h3) h3.textContent = String(layout.y2);

    // Brain table (BAU IT panel). 5-column layout, but shift labels by -1 too
    // so CURRENT/REQUESTED naming stays consistent with the main grid.
    const bh  = document.getElementById('bhdr-cy');
    if (bh)  bh.textContent  = `${layout.filingYear} (CURRENT)`;
    const bh1 = document.getElementById('bhdr-y1');
    if (bh1) bh1.textContent = String(layout.fiscalYear);
    const bh2 = document.getElementById('bhdr-y2');
    if (bh2) bh2.textContent = String(layout.y1);
    const bh3 = document.getElementById('bhdr-y3');
    if (bh3) bh3.textContent = String(layout.y2);
}

function showStep2Header() {
    const deptName   = document.querySelector('#f-dept option:checked')?.textContent?.trim() ?? '';
    const activeType = document.querySelector('.seg-btn.active')?.textContent?.trim() ?? 'BAU';
    const isBau      = activeType === 'BAU';
    const projCode   = document.getElementById('f-project-code')?.value ?? '';
    const projName   = document.querySelector('#f-proj option:checked')?.dataset.name?.trim() ?? '';

    setText('hdr-dept-name',  deptName);
    setText('hdr-period-year', String(currentFiscalYear()));

    const bauBadge  = document.getElementById('hdr-badge-bau');
    const projBadge = document.getElementById('hdr-badge-project');
    if (bauBadge)  bauBadge.style.display  = isBau ? '' : 'none';
    if (projBadge) projBadge.style.display = isBau ? 'none' : '';

    const projSection = document.getElementById('hdr-project-section');
    if (projSection) projSection.style.display = isBau ? 'none' : '';

    if (!isBau) {
        setText('hdr-project-code', projCode);
        setText('hdr-project-name', projName);
    }

    const banner = document.getElementById('step2HeaderBanner');
    if (banner) banner.style.display = '';
}

function resetStep2State() {
    // Clear Brain panel data and re-render
    brainContractTypes.forEach(ct => { ct.items = []; });
    initBrainTable();

    // Clear Asset panel data and re-render
    assetGroups.forEach(g => { g.items = []; });
    initAssetTable();

    // Clear main grid input values
    document.querySelectorAll(
        'tr.month-row .field-actual, tr.month-row .field-forecast, ' +
        'tr.month-row .field-Y1, tr.month-row .field-Y2, tr.month-row .field-Y3'
    ).forEach(inp => { inp.value = ''; });

    // Clear year-budget attributes on cat-rows
    document.querySelectorAll('tr.cat-row[data-yearbudget]')
        .forEach(row => { row.dataset.yearbudget = '0'; });

    // Reset main grid filter UI
    const filterSearch = document.getElementById('filterSearch');
    if (filterSearch) filterSearch.value = '';
    const allStatus = document.querySelector('input[name="filterStatus"][value="all"]');
    if (allStatus) allStatus.checked = true;

    // Reset Brain panel filter UI
    const brainFilterSearch = document.getElementById('brainFilterSearch');
    if (brainFilterSearch) brainFilterSearch.value = '';
    const allBrainType = document.querySelector('input[name="brainFilterType"][value="all"]');
    if (allBrainType) allBrainType.checked = true;

    // Reset Asset panel filter UI
    const assetFilterSearch = document.getElementById('assetFilterSearch');
    if (assetFilterSearch) assetFilterSearch.value = '';
    const allAssetAccount = document.querySelector('input[name="assetFilterAccount"][value="all"]');
    if (allAssetAccount) allAssetAccount.checked = true;

    // Re-apply cleared filters so any pre-existing rows are shown correctly
    applyFilters();

    // Recalculate footer totals to reflect cleared state
    recalc();
}

async function goStep(n) {
    const isEdit = !!(window._editPayload && window._editPayload.requestId);

    // Create only: confirm + wipe when leaving a dirty Step 2 back to Setup.
    // In Edit, Step 1 is Notes-only (it can't invalidate Step 2) and the loaded
    // data always reads as "dirty" — so skip the prompt and keep Step 2 intact.
    if (n === 1 && !isEdit && isStep2Dirty()) {
        const result = await Swal.fire({
            title: 'ย้อนกลับ Setup?',
            text: 'ข้อมูลที่กรอกไว้ใน Budget Input ทั้งหมดจะถูกล้าง',
            icon: 'warning',
            showCancelButton: true,
            confirmButtonText: 'ย้อนกลับ',
            cancelButtonText: 'ยกเลิก',
            confirmButtonColor: '#001866',
            cancelButtonColor: '#6b7280',
            reverseButtons: true
        });
        if (!result.isConfirmed) return;
    }

    [1, 2, 3].forEach(i => {
        document.getElementById(`page${i}`).classList.toggle('active', i === n);

        const sc = document.getElementById(`sc${i}`);
        const st = document.getElementById(`st${i}`);

        if (i < n) {
            sc.className = 'step-circle done';
            sc.innerHTML = '<i class="fa-solid fa-check"></i>';
            st.className = 'step-title done';
        } else if (i === n) {
            sc.className = 'step-circle active';
            sc.textContent = i;
            st.className = 'step-title active';
        } else {
            sc.className = 'step-circle inactive';
            sc.textContent = i;
            st.className = 'step-title inactive';
        }
    });

    document.getElementById('sl1').style.width = n > 1 ? '100%' : '0%';
    document.getElementById('sl2').style.width = n > 2 ? '100%' : '0%';
    const _main = document.getElementById('mainArea');
    if (_main) _main.scrollTop = 0;          // mainArea not present in current layout — no-op

    // Create only: going back to Setup wipes Step 2 (already confirmed via the
    // isStep2Dirty prompt) and clears the loaded-key so the next Step-2 entry
    // reloads fresh. In Edit, Step 1 can't invalidate Step 2 (Notes-only), and
    // clearing the key would force a reload that wipes the user's edits — so
    // leave both Step 2 state and the key intact.
    if (n === 1 && !isEdit) { resetStep2State(); window._step2LoadedKey = null; }

    if (n === 2) {
        // Belt-and-suspenders: the Step 2 action buttons now live inside #step2HeaderBanner
        // (which starts display:none in the markup so it never flashes empty before the dept
        // name is filled in). showStep2Header() below already unhides it — this is a redundant
        // safeguard so the buttons can never end up stuck hidden if that call is ever skipped
        // or reordered by a future change.
        const step2Banner = document.getElementById('step2HeaderBanner');
        if (step2Banner) step2Banner.style.display = '';

        showStep2Header();
        updateTableHeaders();

        // Autosave bootstrap — Create mode, Step 1 → 2 transition.
        // Allocate a REQUEST_ID server-side BEFORE the user can edit any
        // Step 2 cells, so the very first autosave fires as an UPDATE
        // (not a CREATE-with-empty-payload race). Edit mode already has
        // a RequestId from the server-rendered model, so skip.
        if (!isEdit && !window._editPayload?.requestId &&
            typeof btAutosavePerform === 'function') {
            try { await btAutosavePerform(); }
            catch (e) { /* indicator shows failure; user can hit Save manually */ }
        }

        // Load from Oracle only on first entry or when the Step-1 setup changed.
        const key = [
            document.getElementById('f-dept')?.value ?? '',
            document.getElementById('f-project-code')?.value ?? '',
            currentFiscalYear()
        ].join('|');
        if (window._step2LoadedKey !== key) {
            await _loadAndPopulateGrid();   // resets + fetches (first time / setup changed)
            window._step2LoadedKey = key;
        }
        // else: returning from Step 3 with the same setup → keep what the user entered
    }

    if (n === 3) buildSummary();
}

// ── BUILD SUMMARY (Step 3) ────────────────────────────────────
// ── BUILD SUMMARY (Step 3) ────────────────────────────────────
function buildSummary() {
    const setText = (id, v) => { const e = document.getElementById(id); if (e) e.textContent = v; };

    // ── Step 1 form values ────────────────────────────────────
    const fy         = document.getElementById('f-fy')?.value ?? String(currentFiscalYear());
    const fyCE       = parseInt(fy);
    const deptEl     = document.getElementById('f-dept');
    const deptName   = deptEl?.selectedOptions[0]?.text ?? '';
    const notes      = document.getElementById('f-notes')?.value || '';
    const activeType = document.querySelector('.seg-btn.active')?.textContent?.trim() ?? 'BAU';
    const isBau      = activeType === 'BAU';
    const projEl     = document.getElementById('f-proj');
    const projName   = (!isBau && projEl && projEl.value)
                       ? (projEl.selectedOptions[0]?.text ?? '') : '';

    // ── Category Breakdown year-group headers (dynamic from the selected FY) ──
    setText('sumHdrCy', `${fyCE - 1} (CURRENT)`);
    setText('sumHdrY1', String(fyCE));        // focal year (2027)
    setText('sumHdrY2', String(fyCE + 1));
    setText('sumHdrY3', String(fyCE + 2));

    // ── Budget Details panel ──────────────────────────────────
    setText('dFY',    fyCE);
    setText('dType',  activeType);
    setText('dDept',  deptName || '—');
    setText('dNotes', notes    || '—');

    document.querySelector('.summary-hero-stats')?.classList.toggle('is-project', !isBau);

    const projRow = document.getElementById('dProjectRow');
    if (isBau) {
        if (projRow) projRow.style.display = 'none';
        setText('dProject', '—');
    } else {
        if (projRow) projRow.style.display = '';
        setText('dProject', projName || '—');
    }

    // ── Multi-Year cards ──────────────────────────────────────
    // Values + growth are set AFTER the Category Breakdown loop below (they must exclude
    // 'ทรัพย์สินทั่วไป' the same way the breakdown footer does, and the loop is what computes
    // those expense-only totals) — only the year labels are set here.
    setText('sumY1Year', String(fyCE));       // 2027 — Y1 = the FY budget (values are 2027/28/29)
    setText('sumY2Year', String(fyCE + 1));   // 2028
    setText('sumY3Year', String(fyCE + 2));   // 2029

    const growthPct = (curr, prev) => {
        if (!prev || prev === 0) return '—';
        const p = ((curr - prev) / Math.abs(prev) * 100).toFixed(1);
        return (parseFloat(p) >= 0 ? '+' : '') + p + '% vs prior year';
    };

    // ── Category Breakdown + Validation ──────────────────────
    const tbody = document.getElementById('sumTableBody');
    if (!tbody) return;
    tbody.innerHTML = '';
    let totB = 0, totA = 0, totF = 0, totY1 = 0, totY2 = 0, totY3 = 0, totR = 0;
    const warnings = [];

    groups.forEach(g => {
        let b = 0, a = 0, f = 0, y1 = 0, y2 = 0, y3 = 0;

        g.accounts.forEach(acc => {
            const catRow = document.querySelector(`tr.cat-row[data-acc="${acc.id}"]`);
            b += +(catRow?.dataset.yearbudget ?? 0);

            document.querySelectorAll(`tr.month-row[data-parent="${acc.id}"]`).forEach(r => {
                a  += +unformatNumber(r.querySelector('.field-actual')?.value   || '0') || 0;
                f  += +unformatNumber(r.querySelector('.field-forecast')?.value || '0') || 0;
                y1 += +unformatNumber(r.querySelector('.field-Y1')?.value       || '0') || 0;
                y2 += +unformatNumber(r.querySelector('.field-Y2')?.value       || '0') || 0;
                y3 += +unformatNumber(r.querySelector('.field-Y3')?.value       || '0') || 0;
            });
        });

        const rem = b - (a + f);
        // Category Breakdown Total + Multi-Year Projection count expenses only —
        // 'ทรัพย์สินทั่วไป' (assets) is still rendered as its own row below, just excluded
        // from every rolled-up total. 'ค่าใช้จ่าย' (incl. สมองกล) still counts.
        if (g.groupName !== 'ทรัพย์สินทั่วไป') {
            totB += b; totA += a; totF += f; totY1 += y1; totY2 += y2; totY3 += y3; totR += rem;
        }

        if (b > 0 && f > b) {
            warnings.push(`<strong>${g.groupName}</strong>: Forecast (${fmtShort(f)}) exceeds Budget (${fmtShort(b)})`);
        }

        const tr = document.createElement('tr');
        tr.innerHTML = `
            <td>${g.groupName}</td>
            <td>${fmtShort(b)}</td>
            <td>${fmtShort(a)}</td>
            <td>${fmtShort(f)}</td>
            <td class="${rem < 0 ? 'td-neg' : ''}">${fmtShort(rem)}</td>
            <td class="sum-focal">${fmtShort(y1)}</td>
            <td>${fmtShort(y2)}</td>
            <td>${fmtShort(y3)}</td>
        `;
        tbody.appendChild(tr);
    });

    // Multi-Year Projection cards — expense-only totals (see the loop above).
    setText('sumY1', fmtShort(totY1));
    setText('sumY2', fmtShort(totY2));
    setText('sumY3', fmtShort(totY3));
    setText('sumY1Growth', growthPct(totY1, totB));
    setText('sumY2Growth', growthPct(totY2, totY1));
    setText('sumY3Growth', growthPct(totY3, totY2));

    setText('sumFootBudget',   fmtShort(totB));
    setText('sumFootActual',   fmtShort(totA));
    setText('sumFootForecast', fmtShort(totF));
    const remFootEl = document.getElementById('sumFootRemain');
    if (remFootEl) {
        remFootEl.textContent = fmtShort(totR);
        remFootEl.className   = 'td-total ' + (totR < 0 ? 'td-neg' : 'td-pos');
    }
    setText('sumFootY1',       fmtShort(totY1));
    setText('sumFootY2',       fmtShort(totY2));
    setText('sumFootY3',       fmtShort(totY3));

    // ── Validation (footer-info) ──────────────────────────
    const valEl = document.getElementById('sumValidation');
    if (valEl) {
        const ok      = warnings.length === 0;
        const icon    = ok ? 'check_circle' : 'warning';
        const color   = ok ? 'var(--success,#22c55e)' : 'var(--warning,#f59e0b)';
        const message = ok
            ? 'All checks passed — ready to submit.'
            : warnings.map(w => w.replace(/<[^>]+>/g, '')).join('  ·  ');
        valEl.innerHTML = `
            <span class="material-symbols-outlined"
                  style="font-size:14px;color:${color}" aria-hidden="true">${icon}</span>
            <span style="font-weight:600;color:${color}">${message}</span>`;
    }
}

// ── COLLECT PAYLOAD FROM WIZARD DOM ──────────────────────────
function collectWizardPayload(status) {
    const fy = parseInt(document.getElementById('f-fy')?.value || '0') || (window._editPayload?.fiscalYear ?? currentFiscalYear());
    const mapId = parseInt(document.getElementById('f-dept')?.value || '0') || (window._editPayload?.mapId ?? 0);
    const activeType = document.querySelector('.seg-btn.active')?.textContent?.trim() || window._editPayload?.budgetType || 'BAU';
    const projectCode = activeType === 'BAU'
        ? null
        : (document.getElementById('f-project-code')?.value || window._editPayload?.projectCode || null);
    const notes = document.getElementById('f-notes')?.value?.trim() || null;

    // Panel-driven accounts go directly into `lines` with itemName — skip them from main grid
    const panelDrivenCodes = new Set([BRAIN_ACCOUNT_CODE, ...ASSET_ACCOUNT_CODES]);

    const lines = [];

    // ── Main grid: OPEX accounts only (exclude panel-driven accounts to avoid double-counting) ──
    document.querySelectorAll('tr.month-row[data-parent]').forEach(row => {
        const accId  = row.dataset.parent;                        // "acc_60101001"
        const accCode = accId.startsWith('acc_') ? accId.slice(4) : accId;
        if (panelDrivenCodes.has(accCode)) return;               // handled below with itemName
        const pm     = parseInt(row.dataset.monthIndex ?? '-1') + 1;  // 1-based
        if (pm < 1 || pm > 12) return;

        const f = (cls) => {
            const inp = row.querySelector(cls);
            // Skip untouched inherited / roll-forward suggestions (still flagged
            // 'inherited-inp'). They are hints ("ยังไม่ได้กรอกในปีนี้"), not committed data —
            // persisting them would record phantom changes on a no-op save. The flag is
            // cleared the moment the user types (see _bindInputs) or when a real saved
            // value is loaded (see loadEditLines).
            if (!inp || inp.classList.contains('inherited-inp')) return 0;
            return parseFloat(unformatNumber(inp.value || '0')) || 0;
        };

        const f0 = f('.field-forecast');
        const f1 = f('.field-Y1');
        const f2 = f('.field-Y2');
        const f3 = f('.field-Y3');

        if (f0 !== 0) lines.push({ accountCode: accCode, periodMonth: pm, forecastType: 0, forecastAmount: f0 });
        if (f1 !== 0) lines.push({ accountCode: accCode, periodMonth: pm, forecastType: 1, forecastAmount: f1 });
        if (f2 !== 0) lines.push({ accountCode: accCode, periodMonth: pm, forecastType: 2, forecastAmount: f2 });
        if (f3 !== 0) lines.push({ accountCode: accCode, periodMonth: pm, forecastType: 3, forecastAmount: f3 });
    });

    // Per-item running number so same-named brain/asset items (e.g. several "(ระบุ)")
    // persist as distinct rows (matches REQUEST_DETAIL.ITEM_SEQ + UX_BSREP_REQ_DETAIL).
    // Shared counter across brain + asset; OPEX lines stay 0 (field omitted → server default 0).
    // qty is per-sub-row metadata (REQUEST_DETAIL.ITEM_QTY); NULL on the wire when 0/missing.
    let _itemSeq = 0;

    // ── Brain items → lines with itemName (f0 for months 7-12, f1/f2/f3 for all months) ──
    brainContractTypes.forEach(ct => {
        ct.items.forEach(item => {
            const seq = ++_itemSeq;
            const qty = (parseInt(item.qty, 10) > 0) ? parseInt(item.qty, 10) : 1;
            for (let m = 1; m <= 12; m++) {
                const mm = item.months[m];
                if (!mm) continue;
                const f0 = parseFloat(mm.f0) || 0;
                const f1 = parseFloat(mm.f1) || 0;
                const f2 = parseFloat(mm.f2) || 0;
                const f3 = parseFloat(mm.f3) || 0;
                if (f0 !== 0 && m >= 7) lines.push({ accountCode: BRAIN_ACCOUNT_CODE, periodMonth: m, forecastType: 0, forecastAmount: f0, itemName: item.name, contractType: ct.name, itemSeq: seq, qty: qty });
                if (f1 !== 0) lines.push({ accountCode: BRAIN_ACCOUNT_CODE, periodMonth: m, forecastType: 1, forecastAmount: f1, itemName: item.name, contractType: ct.name, itemSeq: seq, qty: qty });
                if (f2 !== 0) lines.push({ accountCode: BRAIN_ACCOUNT_CODE, periodMonth: m, forecastType: 2, forecastAmount: f2, itemName: item.name, contractType: ct.name, itemSeq: seq, qty: qty });
                if (f3 !== 0) lines.push({ accountCode: BRAIN_ACCOUNT_CODE, periodMonth: m, forecastType: 3, forecastAmount: f3, itemName: item.name, contractType: ct.name, itemSeq: seq, qty: qty });
            }
        });
    });

    // ── Asset items → lines with itemName (f0 for months 7-12, f1/f2/f3 for all months) ──
    assetGroups.forEach(g => {
        g.items.forEach(item => {
            const seq = ++_itemSeq;
            const qty = (parseInt(item.qty, 10) > 0) ? parseInt(item.qty, 10) : 1;
            const dur = (item.lifespan && item.lifespan > 0) ? item.lifespan : null;
            const gl  = item.goLiveByFt || {};
            for (let m = 1; m <= 12; m++) {
                const mm = item.months[m];
                if (!mm) continue;
                const f0 = parseFloat(mm.f0) || 0;
                const f1 = parseFloat(mm.f1) || 0;
                const f2 = parseFloat(mm.f2) || 0;
                const f3 = parseFloat(mm.f3) || 0;
                if (f0 !== 0 && m >= 7) lines.push({ accountCode: g.accountCode, periodMonth: m, forecastType: 0, forecastAmount: f0, itemName: item.name, itemSeq: seq, qty: qty, durationY: dur, goLiveDate: null });
                if (f1 !== 0) lines.push({ accountCode: g.accountCode, periodMonth: m, forecastType: 1, forecastAmount: f1, itemName: item.name, itemSeq: seq, qty: qty, durationY: dur, goLiveDate: gl[1] || null });
                if (f2 !== 0) lines.push({ accountCode: g.accountCode, periodMonth: m, forecastType: 2, forecastAmount: f2, itemName: item.name, itemSeq: seq, qty: qty, durationY: dur, goLiveDate: gl[2] || null });
                if (f3 !== 0) lines.push({ accountCode: g.accountCode, periodMonth: m, forecastType: 3, forecastAmount: f3, itemName: item.name, itemSeq: seq, qty: qty, durationY: dur, goLiveDate: gl[3] || null });
            }
        });
    });

    // Header totals from the serialized lines: forecast = Σ FT0 (current-year
    // forecast), budget = Σ FT1 (the FY budget) — not the main-grid 2026 columns.
    const sumFt = (ft) => lines.reduce((s, l) => l.forecastType === ft ? s + l.forecastAmount : s, 0);

    return {
        requestId:     window._editPayload?.requestId ?? 0,
        mapId,
        fiscalYear:    fy,
        budgetType:    activeType,
        projectCode,
        notes,
        totalBudget:   sumFt(1),
        totalForecast: sumFt(0),
        status,
        lines,
    };
}

// ── SAVE / POST HANDLER ───────────────────────────────────────
async function saveBudget(status) {
    syncBrainInputsToData(); syncBrainToMainGrid();
    syncAssetInputsToData(); syncAssetToMainGrid();
    const btn = status === 'Pending'
        ? document.getElementById('btnPostBudget')
        : document.getElementById('btnSaveDraft');
    if (btn) { btn.disabled = true; btn.textContent = 'Saving...'; }

    try {
        const payload = collectWizardPayload(status);
        if (!payload.mapId) {
            showToast('กรุณาเลือก Department ก่อน Post Budget', 'warning');
            return;
        }
        if (payload.lines.length === 0 && status === 'Pending') {
            showToast('กรุณากรอกข้อมูล Forecast ก่อนส่งขออนุมัติ', 'warning');
            return;
        }

        const res = await fetch(window.apiUrl('api/budget/save'), {
            method:  'POST',
            headers: { 'Content-Type': 'application/json' },
            body:    JSON.stringify(payload),
        });

        if (res.status === 409) {
            var dupData = {};
            try { dupData = await res.json(); } catch (_e) {}
            btShowDuplicateBanner(dupData);
            return;
        }
        if (!res.ok) {
            const err = await res.text();
            throw new Error(err || res.statusText);
        }

        const data = await res.json();
        const isPending = status === 'Pending';
        // Release the edit lock early on a successful Submit rather than waiting for
        // beforeunload/TTL — window._releaseEditLock is only defined on the Edit page
        // (see initEditMode). No-op today: nothing currently calls saveBudget('Pending')
        // (Submit moved to the bulk "Send to Account" flow on Budget Overview — see
        // initEditMode's footer-label comment) — kept for if/when that changes.
        if (isPending && window._releaseEditLock) window._releaseEditLock();
        // ── Show success modal ────────────────────────────────
        const modal   = document.getElementById('saveSuccessModal');
        const icon    = document.getElementById('saveSuccessIcon');
        const title   = document.getElementById('saveSuccessTitle');
        const msg     = document.getElementById('saveSuccessMsg');
        const btnEdit   = document.getElementById('saveSuccessBtnEdit');
        const btnDetail = document.getElementById('saveSuccessBtnDetail');
        if (modal) {
            icon.textContent  = isPending ? '📤' : '✅';
            title.textContent = isPending ? 'ส่งขออนุมัติเรียบร้อยแล้ว' : 'บันทึก Draft เรียบร้อยแล้ว';
            msg.textContent   = `Request #${data.requestId} · ${isPending ? 'สถานะ: รออนุมัติ' : 'สถานะ: Draft — สามารถแก้ไขได้ในภายหลัง'}`;
            // ถ้า Post Budget แล้วให้ซ่อนปุ่ม "แก้ไขต่อ" (Pending ไม่ควรแก้ต่อ)
            if (btnEdit) btnEdit.style.display = isPending ? 'none' : '';
            if (btnDetail) {
                btnDetail.onclick = function () {
                    // Prefer the human-readable REQUEST_CODE; fall back to GUID for legacy rows.
                    var detailKey = data.requestCode || data.requestGuid;
                    window.location.href = window.apiUrl('Budget/Detail/' + detailKey);
                };
            }
            modal.style.display = 'flex';
        }
    } catch (err) {
        showToast(`เกิดข้อผิดพลาด: ${err.message}`, 'warning');
    } finally {
        if (btn) {
            btn.disabled = false;
            if (status === 'Pending') {
                btn.textContent = 'Post Budget';
            } else {
                // ใน Edit mode คงชื่อปุ่มเป็น "บันทึกการแก้ไข"
                btn.textContent = window._editPayload?.requestId
                    ? 'บันทึกการแก้ไข'
                    : 'Save as Draft';
            }
        }
    }
}

// ── UI HELPERS ────────────────────────────────────────────────
function toggleSidebar() {
    document.getElementById('shell').classList.toggle('collapsed');
}

function setType(btn, type) {
    document.querySelectorAll('.seg-btn').forEach(b => b.classList.remove('active'));
    btn.classList.add('active');
    document.getElementById('dType').textContent = type;
    const deptEl = document.getElementById('f-dept');
    loadProjects(deptEl ? deptEl.value : '', type, currentFiscalYear());
    syncNextBtn();
}

// ── PROJECT CASCADE ────────────────────────────────────────────
async function loadProjects(mapId, budgetType, periodYear) {
    const projEl = document.getElementById('f-proj');
    const codeEl = document.getElementById('f-project-code');
    if (!projEl) return;

    const reset = (html, disabled = true) => {
        projEl.innerHTML = html;
        projEl.disabled = disabled;
        if (codeEl) codeEl.value = '';
    };

    if (!mapId || isNaN(periodYear)) {
        reset('<option value="">Search for existing project...</option>');
        updateSummaryProject('—');
        syncNextBtn();
        return;
    }

    if (budgetType === 'BAU') {
        reset('<option value="BAU">BAU</option>');
        if (codeEl) codeEl.value = 'BAU';
        updateSummaryProject('BAU');
        syncNextBtn();
        return;
    }

    // budgetType === 'Project' — fetch from API
    reset('<option value="">Loading...</option>');
    updateSummaryProject('—');

    try {
        const res = await fetch(window.apiUrl(`api/budget/projects?mapId=${encodeURIComponent(mapId)}&budgetType=Project&periodYear=${periodYear}`));
        if (!res.ok) throw new Error(`HTTP ${res.status}`);
        const list = await res.json();

        if (!list.length) {
            reset('<option value="">ไม่มีโครงการในแผนกนี้</option>');
        } else {
            projEl.innerHTML = list
                .map(p => {
                    const name  = p.projectName || '';
                    const label = name ? `${p.projectCode} : ${name}` : p.projectCode;
                    return `<option value="${p.projectCode}" data-name="${name}">${label}</option>`;
                })
                .join('');
            projEl.disabled = false;
            if (codeEl) codeEl.value = projEl.value;
            updateSummaryProject(projEl.selectedOptions[0]?.text ?? '—');
        }
    } catch (err) {
        console.error('loadProjects error:', err);
        reset('<option value="">Failed to load projects</option>');
    }
    syncNextBtn();
}

function updateSummaryProject(name) {
    const el = document.getElementById('dProject');
    if (el) el.textContent = name;
}

function canProceedToStep2() {
    const deptVal = document.getElementById('f-dept')?.value ?? '';
    if (!deptVal) return false;

    const activeType = document.querySelector('.seg-btn.active')?.textContent?.trim() ?? 'BAU';
    if (activeType === 'BAU') return true;
    const projEl = document.getElementById('f-proj');
    return projEl != null && projEl.value !== '';
}

function syncNextBtn() {
    const btn = document.getElementById('btnNextStep2');
    if (!btn) return;
    const ok = canProceedToStep2();
    btn.disabled = !ok;
    btn.style.opacity = ok ? '' : '0.4';
    btn.style.cursor  = ok ? '' : 'not-allowed';
}

function debounce(fn, ms = 200) {
    let t;
    return (...args) => {
        clearTimeout(t);
        t = setTimeout(() => fn(...args), ms);
    };
}

// Re-colors negative Budget/Actual/Forecast/Remaining cells after a table repaint
// (recalc / initBrainTable / initAssetTable). Debounced so a burst of edits doesn't
// re-scan the whole table on every keystroke.
const btScheduleNegColor = debounce(function () {
    if (typeof window.btColorizeNegatives !== 'function') return;
    ['tableBody', 'brainTableBody', 'assetTableBody'].forEach(function (id) {
        const el = document.getElementById(id);
        if (el) window.btColorizeNegatives(el.closest('table') || el);
    });
}, 150);

function isAccountFilled(accId) {
    const rows = document.querySelectorAll(`tr.month-row[data-parent="${accId}"]`);
    for (const row of rows) {
        const inputs = row.querySelectorAll(
            '.field-actual, .field-forecast, .field-Y1, .field-Y2, .field-Y3'
        );

        for (const inp of inputs) {
            const v = parseFloat((inp.value || '').replace(/,/g, '')) || 0;
            if (v !== 0) return true;
        }
    }
    return false;
}

function isStep2Dirty() {
    if (brainContractTypes.some(ct => ct.items.length > 0)) return true;
    if (assetGroups.some(g => g.items.length > 0)) return true;
    if (accountsFlat.some(acc => isAccountFilled(acc.id))) return true;
    return false;
}

function applyFilters() {
    const q = (document.getElementById('filterSearch')?.value || '').trim().toLowerCase();
    const status = document.querySelector('input[name="filterStatus"]:checked')?.value || 'all';
    const budgetMode = document.querySelector('input[name="filterBudget"]:checked')?.value || 'all';

    // เก็บว่ากลุ่มไหนมีรายการเหลืออยู่ เพื่อซ่อน group-row / group-subtotal-row ถ้าจำเป็น
    const groupVisible = new Map(); // groupName -> boolean

    accountsFlat.forEach(acc => {
        const code = String(acc.code || '').toLowerCase();
        const name = String(acc.name || '').toLowerCase();
        const gname = String(acc.groupName || '');

        const matchText = !q || code.includes(q) || name.includes(q) || gname.toLowerCase().includes(q);

        const filled = isAccountFilled(acc.id);
        const matchStatus =
            status === 'all' ? true :
                status === 'filled' ? filled :
                    status === 'empty' ? !filled :
                        true;

        // cat-row queried here so we can read dataset.yearbudget for the budget filter
        const catRow = document.querySelector(`tr.cat-row[data-acc="${acc.id}"]`);
        const y0Budget = parseFloat(catRow?.dataset.yearbudget || '0') || 0;
        const matchBudget = budgetMode === 'all' ? true
                          : budgetMode === 'has'  ? y0Budget > 0
                          : y0Budget <= 0;

        const showAcc = matchText && matchStatus && matchBudget;

        if (catRow) catRow.style.display = showAcc ? '' : 'none';

        // month + subtotal rows (ถ้า account ถูกซ่อน ต้องซ่อนลูกทั้งหมดด้วย)
        const childRows = document.querySelectorAll(`tr.month-row[data-parent="${acc.id}"], tr.subtotal-row[data-parent="${acc.id}"]`);
        childRows.forEach(r => {
            if (!showAcc) r.style.display = 'none';
            // ถ้า showAcc = true เรา "ไม่บังคับ" เปิดเดือน เพราะต้องเคารพสถานะ expand/collapse เดิม
            // (เดือนจะถูกเปิดโดย toggleBreakdown เอง)
        });

        if (showAcc) groupVisible.set(gname, true);
        else if (!groupVisible.has(gname)) groupVisible.set(gname, false);
    });

    // ซ่อน/แสดง group-row และ group-subtotal-row ตามว่ามี account ในกลุ่มนั้นเหลือไหม
    // หมายเหตุ: group-row ของคุณไม่ได้มี data-group จึงต้องใช้วิธีวิ่งตาม DOM แบบง่าย:
    // - ถ้าคุณเพิ่ม data-group ให้ group-row/group-subtotal-row จะ robust กว่า
    // ที่นี่ให้ทำแบบ "แนะนำให้เพิ่ม data-group" ด้านล่าง
    refreshGroupRowsVisibility(groupVisible);

    // หลัง filter อาจทำให้ตัวเลขรวมอยาก recalculated ก็เรียก recalc() ได้ (optional)
    //recalc();
}

function refreshGroupRowsVisibility(groupVisibleMap) {
    document.querySelectorAll('tr.group-row[data-group]').forEach(row => {
        const gname = row.dataset.group;
        row.style.display = groupVisibleMap.get(gname) ? '' : 'none';
    });

    document.querySelectorAll('tr.group-subtotal-row[data-group]').forEach(row => {
        const gname = row.dataset.group;
        row.style.display = groupVisibleMap.get(gname) ? '' : 'none';
    });
}

function bindFilterUI() {
    const searchEl = document.getElementById('filterSearch');
    if (searchEl) {
        searchEl.addEventListener('input', debounce(applyFilters, 150));
    }

    document.querySelectorAll('input[name="filterStatus"]').forEach(r => {
        r.addEventListener('change', applyFilters);
    });

    document.querySelectorAll('input[name="filterBudget"]').forEach(r => {
        r.addEventListener('change', applyFilters);
    });
}
//function openDrawer() { document.getElementById('filterDrawer').classList.add('open'); }
//function closeDrawer() { document.getElementById('filterDrawer').classList.remove('open'); }

function hideEmptyBrainSubtotals() {
    brainContractTypes.forEach(ct => {
        const headerRow = document.querySelector(`#brainTableBody tr.brain-group-row[data-group="${ct.id}"]`);
        // Empty contract-type groups stay visible so users can add to any (matches asset panel).
        if (headerRow) headerRow.style.display = '';
    });
}

function findBrainCatRow(itemId) {
    return [...document.querySelectorAll('#brainTableBody tr.cat-row')]
        .find(tr => tr.dataset.acc === itemId) || null;
}

function hidePlaceholderBrainItems() {
    brainContractTypes.forEach(ct => {
        ct.items.forEach(item => {
            const isPlaceholder = item.name.trim() === '(ระบุ)';
            if (!isPlaceholder) return;

            const hasValue = Object.values(item.months || {})
                .some(m => (parseFloat(m.f0) || 0) !== 0 || (parseFloat(m.f1) || 0) !== 0
                        || (parseFloat(m.f2) || 0) !== 0 || (parseFloat(m.f3) || 0) !== 0);

            const catRow   = findBrainCatRow(item.id);
            const monthRows = [...document.querySelectorAll('#brainTableBody tr.month-row')]
                .filter(tr => tr.dataset.parent === item.id);

            const shouldHide = !hasValue;
            if (catRow) catRow.style.display = shouldHide ? 'none' : '';
            monthRows.forEach(r => { r.style.display = shouldHide ? 'none' : ''; });
        });
    });
}

function hideEmptyAssetSubtotals() {
    assetGroups.forEach(g => {
        const isEmpty = g.items.length === 0;
        // Group rows switched from bd-section-row to asset-group-row when
        // the panel became 3-level collapsible — keep the empty-hide guard
        // pointing at the new class. The legacy subtotal row no longer
        // exists; its querySelector returns null and the line is harmless.
        const headerRow   = document.querySelector(`#assetTableBody tr.asset-group-row[data-group="${g.accountCode}"]`);
        const subtotalRow = document.querySelector(`#assetTableBody tr.group-subtotal-row[data-group="${g.accountCode}"]`);
        // Empty asset categories must stay visible so users can add to any (matches brain panel).
        if (headerRow)   headerRow.style.display   = '';
        if (subtotalRow) subtotalRow.style.display = isEmpty ? 'none' : '';
    });
}

// Mirrors hidePlaceholderBrainItems: an unnamed ("(ระบุ)") item with no amount in any
// month/forecast-type is hidden (not deleted) — it naturally contributes 0 to every
// subtotal/total already, so no separate accumulation change is needed.
function hidePlaceholderAssetItems() {
    assetGroups.forEach(g => {
        g.items.forEach(item => {
            const isPlaceholder = (item.name || '').trim() === '(ระบุ)';
            if (!isPlaceholder) return;

            const hasValue = Object.values(item.months || {})
                .some(m => (parseFloat(m.f0) || 0) !== 0 || (parseFloat(m.f1) || 0) !== 0
                        || (parseFloat(m.f2) || 0) !== 0 || (parseFloat(m.f3) || 0) !== 0);

            const catRow    = document.querySelector(`#assetTableBody tr.cat-row[data-acc="${item.id}"]:not(.asset-group-row)`);
            const monthRows = [...document.querySelectorAll('#assetTableBody tr.month-row')]
                .filter(tr => tr.dataset.parent === item.id);

            const shouldHide = !hasValue;
            if (catRow) catRow.style.display = shouldHide ? 'none' : '';
            monthRows.forEach(r => { r.style.display = shouldHide ? 'none' : ''; });
        });
    });
}

function applyBrainFilters() {
    const searchText   = (document.getElementById('brainFilterSearch')?.value || '').trim().toLowerCase();
    const selectedType = document.querySelector('input[name="brainFilterType"]:checked')?.value || 'all';
    const filterIsActive = searchText !== '' || selectedType !== 'all';

    // No active filter → respect the panel's natural collapsed state from
    // initBrainTable (item rows display:none, group rows visible). Without this
    // guard the filter would force every item row visible on first open.
    if (!filterIsActive) {
        document.querySelectorAll('#brainTableBody tr.brain-group-row[data-group]').forEach(row => {
            row.style.display = '';
        });
        hidePlaceholderBrainItems();
        return;
    }

    const groupHasVisible = new Map();

    document.querySelectorAll('#brainTableBody tr.cat-row[data-acc]').forEach(row => {
        const itemId = row.dataset.acc;
        const ctId   = row.dataset.ct;
        const ct     = brainContractTypes.find(x => x.id === ctId);
        const item   = ct?.items.find(x => x.id === itemId);
        if (!item) return;
        const name   = item.name ?? '';

        const matchText = !searchText || name.toLowerCase().includes(searchText);
        const matchType = selectedType === 'all' || ctId === selectedType;
        const show = matchText && matchType;

        row.style.display = show ? '' : 'none';
        document.querySelectorAll(`tr.month-row[data-parent="${itemId}"]`).forEach(r => {
            if (!show) r.style.display = 'none';
        });

        if (!groupHasVisible.has(ctId)) groupHasVisible.set(ctId, false);
        if (show) groupHasVisible.set(ctId, true);
    });

    document.querySelectorAll('#brainTableBody tr.brain-group-row[data-group]').forEach(row => {
        const ctId = row.dataset.group;
        row.style.display = groupHasVisible.get(ctId) ? '' : 'none';
    });
    hidePlaceholderBrainItems();
}

function applyAssetFilters() {
    const searchText      = (document.getElementById('assetFilterSearch')?.value || '').trim().toLowerCase();
    const selectedAccount = document.querySelector('input[name="assetFilterAccount"]:checked')?.value || 'all';
    const filterIsActive  = searchText !== '' || selectedAccount !== 'all';

    // No active filter → respect the panel's natural collapsed state from
    // initAssetTable (all item rows display:none, all group rows visible).
    // openAssetPanel calls this at the end of its init sequence, so without
    // this guard the filter would re-show every item row on first open.
    if (!filterIsActive) {
        document.querySelectorAll('#assetTableBody tr.asset-group-row[data-group]').forEach(row => {
            row.style.display = '';
        });
        return;
    }

    const groupHasVisible = new Map();

    document.querySelectorAll('#assetTableBody tr.cat-row[data-acc]').forEach(row => {
        const itemId = row.dataset.acc;
        let group = null, itemName = '';
        for (const g of assetGroups) {
            const it = g.items.find(x => x.id === itemId);
            if (it) { group = g; itemName = it.name; break; }
        }
        if (!group) return;

        const matchText    = !searchText || itemName.toLowerCase().includes(searchText);
        const matchAccount = selectedAccount === 'all' || group.accountCode === selectedAccount;
        const show = matchText && matchAccount;

        row.style.display = show ? '' : 'none';
        document.querySelectorAll(`tr.month-row[data-parent="${itemId}"]`).forEach(r => {
            if (!show) r.style.display = 'none';
        });

        if (!groupHasVisible.has(group.accountCode)) groupHasVisible.set(group.accountCode, false);
        if (show) groupHasVisible.set(group.accountCode, true);
    });

    document.querySelectorAll('#assetTableBody tr.asset-group-row[data-group]').forEach(row => {
        const ac = row.dataset.group;
        row.style.display = groupHasVisible.get(ac) ? '' : 'none';
    });
}

// ── BRAIN PANEL DATA WIRING ───────────────────────────────────────────────────

/**
 * Maps Oracle brain rows (from vm.brain) into brainContractTypes and re-renders.
 * Prefix number in CONTRACT_TYPE determines the CT group: "1."→CT1 … "4."→CT4.
 */
function populateBrainPanel(brainRows) {
    if (!brainRows.length) return;

    const ctPrefixMap = { '1': 'CT1', '2': 'CT2', '3': 'CT3', '4': 'CT4' };

    // Reset items — preserve group definitions
    brainContractTypes.forEach(ct => { ct.items = []; });

    const itemMap = new Map(); // key: "CT1|subTypeName" → item object

    for (const row of brainRows) {
        const prefix = (row.contractType || '').charAt(0);
        const ctId = ctPrefixMap[prefix] || 'CT1';   // null/unknown CONTRACT_TYPE → first group (§9 convention)

        const subType = row.contractSubType || '';
        const key = `${ctId}|${subType}`;

        if (!itemMap.has(key)) {
            const itemId = `BRAIN-${ctId}-${Date.now()}-${itemMap.size}`;
            const toDateStr = v => v ? new Date(v).toISOString().slice(0, 10) : null;
            itemMap.set(key, {
                id: itemId,
                ctId,
                name: subType,
                meta: {
                    start: toDateStr(row.contractStartDate),
                    end: toDateStr(row.contractEndDate),
                    years: row.contractDurationY || null,
                    total: row.contractTotalValue || null
                },
                base: 0, act: 0, fore: 0, locked: false,
                forecastBudget: 0,
                months: {}
            });
        }

        const item = itemMap.get(key);
        const mm = item.months[row.periodMonth]
            ?? { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
        if (row.forecastType === 0) {
            // FORECAST_BUDGET is the annual budget header per sub-type — store once at item level
            if (!item.forecastBudget) item.forecastBudget = row.forecastBudget ?? 0;
            // FORECAST_AMOUNT: months 1-6 = Actual zone, months 7-12 = Forecast zone
            if (row.periodMonth <= 6) {
                mm.actual = row.forecastAmount ?? 0;
            } else {
                mm.f0 = row.forecastAmount ?? 0;
            }
        } else if (row.forecastType >= 1 && row.forecastType <= 3) {
            mm[`f${row.forecastType}`] = row.forecastAmount ?? 0;
        }
        item.months[row.periodMonth] = mm;
    }

    for (const [, item] of itemMap) {
        const ct = brainContractTypes.find(x => x.id === item.ctId);
        if (ct) ct.items.push(item);
    }

    initBrainTable();
    brainContractTypes.forEach(ct => {
        ct.items.forEach(item => recalcBrainItem(item.id));
    });

    populateBrainFilterOptions();
    applyBrainFilters();
    hideEmptyBrainSubtotals();
    hidePlaceholderBrainItems();
    updateBrainCtBudgetCards();
}

function populateBrainFilterOptions() {
    const group = document.getElementById('brainFilterTypeGroup');
    if (!group) return;
    group.querySelectorAll('label:not(:first-child)').forEach(l => l.remove());
    brainContractTypes.forEach(ct => {
        const lbl = document.createElement('label');
        lbl.className = 'drawer-radio';
        lbl.innerHTML = `<input type="radio" name="brainFilterType" value="${ct.id}"><span>${escHtml(ct.name)}</span>`;
        lbl.querySelector('input').addEventListener('change', applyBrainFilters);
        group.appendChild(lbl);
    });
}

function populateAssetFilterOptions() {
    const group = document.getElementById('assetFilterAccountGroup');
    if (!group) return;
    group.querySelectorAll('label:not(:first-child)').forEach(l => l.remove());
    assetGroups.forEach(g => {
        const lbl = document.createElement('label');
        lbl.className = 'drawer-radio';
        lbl.innerHTML = `<input type="radio" name="assetFilterAccount" value="${g.accountCode}"><span>${escHtml(g.accountCode)} — ${escHtml(g.accountName)}</span>`;
        lbl.querySelector('input').addEventListener('change', applyAssetFilters);
        group.appendChild(lbl);
    });
}

// ── BRAIN TFOOT RECALC ────────────────────────────────────────

function recalcBrainTfoot() {
    let totF0 = 0, totActual = 0, totY1 = 0, totY2 = 0, totY3 = 0;

    document.querySelectorAll('#brainTableBody tr.month-row').forEach(row => {
        totF0  += parseFloat(unformatNumber(row.querySelector('.field-brain-f0')?.value    || '0')) || 0;
        totActual += parseFloat(unformatNumber(row.querySelector('.field-brain-actual')?.value || '0')) || 0;
        totY1  += parseFloat(unformatNumber(row.querySelector('.field-brain-y1')?.value    || '0')) || 0;
        totY2  += parseFloat(unformatNumber(row.querySelector('.field-brain-y2')?.value    || '0')) || 0;
        totY3  += parseFloat(unformatNumber(row.querySelector('.field-brain-y3')?.value    || '0')) || 0;
    });

    // Budget Y0 = Σ each item's current-year contract contribution (see brainCurrentYearBudget).
    // Now that the baseline is FILE_ID-filtered, FORECAST_BUDGET equals the real BUDGETDETAIL
    // total, so this sum agrees with the per-item/per-group figures above and with the main
    // grid's brain row — the earlier "mirror the main grid DOM" workaround is no longer needed.
    let totBudget = 0;
    brainContractTypes.forEach(ct => ct.items.forEach(it => { totBudget += brainCurrentYearBudget(it); }));

    const s = (id, val) => { const e = document.getElementById(id); if (e) e.textContent = fmt.format(val); };
    s('bt-budget',   totBudget);
    s('bt-actual',   totActual);
    s('bt-forecast', totF0);
    s('bt-remain',   totBudget - totActual - totF0);
    s('bt-Y1', totY1);
    s('bt-Y2', totY2);
    s('bt-Y3', totY3);
}

function syncBrainToMainGrid() {
    for (let monthNo = 7; monthNo <= 12; monthNo++) {
        let total = 0;
        document.querySelectorAll(`#brainTableBody tr.month-row[data-month-no="${monthNo}"]`).forEach(row => {
            total += parseFloat(unformatNumber(row.querySelector('.field-brain-f0')?.value || '0')) || 0;
        });
        const mainRow = document.querySelector(
            `tr.month-row[data-parent="acc_${BRAIN_ACCOUNT_CODE}"][data-month-index="${monthNo - 1}"]`
        );
        const inp = mainRow?.querySelector('.field-forecast');
        if (inp) inp.value = cellValue(total);
    }
    for (let monthNo = 1; monthNo <= 12; monthNo++) {
        let totY1 = 0, totY2 = 0, totY3 = 0;
        document.querySelectorAll(`#brainTableBody tr.month-row[data-month-no="${monthNo}"]`).forEach(row => {
            totY1 += parseFloat(unformatNumber(row.querySelector('.field-brain-y1')?.value || '0')) || 0;
            totY2 += parseFloat(unformatNumber(row.querySelector('.field-brain-y2')?.value || '0')) || 0;
            totY3 += parseFloat(unformatNumber(row.querySelector('.field-brain-y3')?.value || '0')) || 0;
        });
        const mainRow = document.querySelector(
            `tr.month-row[data-parent="acc_${BRAIN_ACCOUNT_CODE}"][data-month-index="${monthNo - 1}"]`
        );
        if (mainRow) {
            const setVal = (cls, val) => { const i = mainRow.querySelector(cls); if (i) i.value = cellValue(val); };
            setVal('.field-Y1', totY1);
            setVal('.field-Y2', totY2);
            setVal('.field-Y3', totY3);
        }
    }
    recalc();
}

function updateBrainCtBudgetCards() {
    const fmt = new Intl.NumberFormat('th-TH', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    let grandTotal = 0;
    for (const ct of brainContractTypes) {
        const total = ct.items.reduce((sum, item) => sum + (item.forecastBudget ?? 0), 0);
        grandTotal += total;
        const el = document.getElementById(`brain-ct-budget-${ct.id}`);
        if (el) el.textContent = fmt.format(total);
    }
    const totalEl = document.getElementById('brainBudgetTotal');
    if (totalEl) totalEl.textContent = fmt.format(grandTotal);

    // Do NOT write dataset.yearbudget here — that's the main grid's real Y0 budget
    // (BUDGETDETAIL, set by populateMainGrid). grandTotal is contract forecast, a different
    // figure; overwriting it here clobbered the real value with the forecast total.
    recalc();
}

// ── BRAIN OVERFLOW VALIDATION ─────────────────────────────────

function getBrainMonthTotal(monthNo) {
    let total = 0;
    document.querySelectorAll(
        `#brainTableBody tr.month-row .field-brain-f0[data-month-no="${monthNo}"]`
    ).forEach(inp => {
        if (!inp.disabled) {
            total += parseFloat(unformatNumber(inp.value || '0')) || 0;
        }
    });
    return total;
}

function checkBrainOverflow(monthNo) {
    // Disabled: main grid forecast for brain account is now driven by the brain panel
}

function _showBrainWarning(msg) {
    let el = document.getElementById('brainWarningBanner');
    if (!el) {
        el = document.createElement('div');
        el.id = 'brainWarningBanner';
        el.style.cssText =
            'background:var(--warning,#f59e0b);color:#fff;padding:8px 16px;' +
            'font-size:13px;font-weight:600;border-radius:var(--radius,4px);' +
            'margin-bottom:8px;flex-shrink:0';
        const body = document.getElementById('brainPanel')?.querySelector('.brain-body');
        if (body) body.prepend(el);
    }
    el.textContent = msg;
    el.style.display = '';
}

function _clearBrainWarning() {
    const el = document.getElementById('brainWarningBanner');
    if (el) el.style.display = 'none';
}

function checkAssetOverflow(monthNo, accountCode) {
    const g = assetGroups.find(x => x.accountCode === accountCode);
    if (!g) return;
    let assetTotal = 0;
    g.items.forEach(item => {
        const inp = document.querySelector(
            `#assetTableBody tr.month-row[data-parent="${item.id}"] .field-asset-f0[data-month-no="${monthNo}"]`
        );
        if (inp) assetTotal += parseFloat(unformatNumber(inp.value || '0')) || 0;
    });

    const mainRow = document.querySelector(
        `tr.month-row[data-parent="acc_${accountCode}"][data-month-index="${monthNo - 1}"]`
    );
    const mainAmt = parseFloat(
        unformatNumber(mainRow?.querySelector('.field-forecast')?.value || '0')
    ) || 0;

    if (mainAmt > 0 && assetTotal > mainAmt) {
        _showAssetWarning(
            `เดือน ${months[monthNo - 1]}: ยอดรวม Asset (${fmt.format(assetTotal)}) เกินยอด Forecast ที่มี (${fmt.format(mainAmt)})`
        );
    } else {
        _clearAssetWarning();
    }
}

function _showAssetWarning(msg) {
    let el = document.getElementById('assetWarningBanner');
    if (!el) {
        el = document.createElement('div');
        el.id = 'assetWarningBanner';
        el.style.cssText =
            'background:var(--warning,#f59e0b);color:#fff;padding:8px 16px;' +
            'font-size:13px;font-weight:600;border-radius:var(--radius,4px);' +
            'margin-bottom:8px;flex-shrink:0';
        const body = document.getElementById('assetPanel')
                       ?.querySelector('.brain-body');
        if (body) body.prepend(el);
    }
    el.textContent = msg;
    el.style.display = '';
}

function _clearAssetWarning() {
    const el = document.getElementById('assetWarningBanner');
    if (el) el.style.display = 'none';
}

// ── SAVE-TIME VALIDATION ──────────────────────────────────────

function showToast(msg, type = 'info') {
    let toast = document.getElementById('_wizardToast');
    if (!toast) {
        toast = document.createElement('div');
        toast.id = '_wizardToast';
        toast.style.cssText =
            'position:fixed;bottom:24px;left:50%;transform:translateX(-50%);' +
            'padding:12px 24px;border-radius:var(--radius,4px);' +
            'font-size:13px;font-weight:600;z-index:9999;' +
            'max-width:480px;text-align:center;' +
            'box-shadow:0 4px 16px rgba(0,0,0,0.18);color:#fff';
        document.body.appendChild(toast);
    }
    toast.style.background = type === 'warning' ? 'var(--warning,#f59e0b)' : 'var(--primary,#001866)';
    toast.textContent = msg;
    toast.style.display = 'block';
    setTimeout(() => { toast.style.display = 'none'; }, 4000);
}

// ── CHECK-EXISTS (Step 1 duplicate guard) ─────────────────────
async function checkBudgetExists() {
    // In edit mode the record already exists — skip the duplicate guard entirely
    if (window._editPayload?.requestId) return;
    const mapId      = document.getElementById('f-dept')?.value || '';
    const fy         = document.getElementById('f-fy')?.value   || '';
    const activeType = document.querySelector('.seg-btn.active')?.textContent?.trim() ?? 'BAU';
    const projCode   = document.getElementById('f-project-code')?.value || '';
    if (!mapId || mapId === '0' || !fy) { hideExistsBanner(); return; }
    try {
        const params = new URLSearchParams({ mapId, fiscalYear: fy, budgetType: activeType });
        if (activeType !== 'BAU' && projCode) params.set('projectCode', projCode);
        const res  = await fetch(window.apiUrl(`api/budget/check-exists?${params}`));
        if (!res.ok) return;
        const data = await res.json();
        if (!data.found) { hideExistsBanner(); return; }

        const banner  = document.getElementById('existsBanner');
        const titleEl = document.getElementById('existsBannerTitle');
        const msgEl   = document.getElementById('existsBannerMsg');
        const nextBtn = document.getElementById('btnNextStep2');

        if (data.isLocked) {
            // Pending / WaitApprove
            titleEl.textContent = 'มีคำขออยู่ระหว่างพิจารณา';
            msgEl.textContent   = `คำของบประมาณสถานะ "${data.status}" — ` +
                'ไม่สามารถสร้างหรือแก้ไขได้จนกว่ากระบวนการอนุมัติจะเสร็จสิ้น';
            if (nextBtn) {
                nextBtn.disabled    = true;
                nextBtn.textContent = `🔒 สถานะ ${data.status}`;
                nextBtn.onclick     = null;
            }
        } else if (data.isApproved) {
            // Approved / Confirmed — locked, no action available
            titleEl.textContent = `งบประมาณนี้ได้รับการ${data.status}แล้ว`;
            msgEl.textContent   = `Request #${data.requestId} — ` +
                'ไม่สามารถสร้างคำขอใหม่ได้สำหรับรายการที่ได้รับการอนุมัติแล้ว';
            if (nextBtn) {
                nextBtn.disabled    = true;
                nextBtn.textContent = `✅ ${data.status} แล้ว`;
                nextBtn.onclick     = null;
            }
        } else {
            // Draft / Revise / Rejected — can edit
            const labelMap = { Draft: 'Draft', Revise: 'รอแก้ไข (Revise)', Rejected: 'ถูกตีกลับ' };
            const statusLabel = labelMap[data.status] ?? data.status;
            titleEl.textContent = `มีคำขอสถานะ "${statusLabel}" อยู่แล้ว`;
            msgEl.textContent   = `Request #${data.requestId} — ` +
                'คุณสามารถแก้ไขรายการเดิมได้ หรือเปลี่ยนข้อมูลในขั้นตอนที่ 1';
            if (nextBtn) {
                nextBtn.disabled  = false;
                nextBtn.innerHTML = '<i class="fa-solid fa-pen"></i> แก้ไขรายการเดิม';
                nextBtn.onclick   = (e) => {
                    e.preventDefault();
                    window.location.href = window.apiUrl(`Budget/Edit/${data.requestGuid}`);
                };
            }
        }

        if (banner) banner.style.display = 'block';
    } catch {
        // network error — silent, don't block UX
    }
}

function hideExistsBanner() {
    const banner  = document.getElementById('existsBanner');
    const nextBtn = document.getElementById('btnNextStep2');
    if (banner) banner.style.display = 'none';
    if (nextBtn) {
        nextBtn.disabled  = false;
        nextBtn.innerHTML = 'Next: Budget Input <i class="fa-solid fa-arrow-right"></i>';
        nextBtn.onclick   = () => goStep(2);
    }
}

function clearExistsBanner() {
    hideExistsBanner();
}

function validateBrainBeforeSave() {
    const underfilled = [];
    for (let m = 1; m <= 12; m++) {
        const brainTotal = getBrainMonthTotal(m);
        if (brainTotal === 0) continue;
        const parentRow = document.querySelector(
            `tr.month-row[data-parent="acc_60207001"][data-month-index="${m - 1}"]`
        );
        const parentAmt = parseFloat(
            unformatNumber(parentRow?.querySelector('.field-forecast')?.value || '0')
        ) || 0;
        if (parentAmt > 0 && brainTotal < parentAmt) {
            underfilled.push(months[m - 1]);
        }
    }
    if (underfilled.length) {
        showToast(`ยอดรายละเอียดสมองกลยังไม่ครบในเดือน: ${underfilled.join(', ')}`, 'warning');
    }
    return true; // non-blocking
}

function validateAssetBeforeSave() {
    return true; // non-blocking placeholder
}

// ── ASSET PANEL ───────────────────────────────────────────────

let assetGroups = []; // { accountCode, accountName, items: [] }
let assetEditState = { itemId: null };
let abbActiveAccount = null;

function buildAssetGroups() {
    const prevItems = new Map(assetGroups.map(g => [g.accountCode, g.items]));
    const ASSET_CODES = new Set([
        '10604001','10605001','10606001',
        '10607001','10608001','10701001'
    ]);
    const assetAccounts = accountsFlat.filter(a => ASSET_CODES.has(a.code));
    assetGroups = assetAccounts.map(a => ({
        accountCode: a.code,
        accountName: a.name,
        items: prevItems.get(a.code) ?? []
    }));
    populateAssetFilterOptions();
}

// Monotonic counter + timestamp — same collision-avoidance reasoning as genBrainItemId().
let _assetItemIdSeq = 0;
function genAssetItemId() {
    _assetItemIdSeq += 1;
    return `ASSET-ITEM-${Date.now()}-${_assetItemIdSeq}`;
}

// ── ASSET ANNUAL BUDGET HELPER ────────────────────────────────
function getAssetAnnualBudget(accountCode) {
    return parseFloat(
        document.querySelector(`#tableBody tr.cat-row[data-acc="acc_${accountCode}"]`)?.dataset.yearbudget || '0'
    ) || 0;
}

// ── ASSET BANNER ──────────────────────────────────────────────

function initAssetBannerTabs() {
    const container = document.getElementById('abbTabs');
    if (!container) return;
    container.innerHTML = '';

    assetGroups.forEach((g, i) => {
        const btn = document.createElement('button');
        btn.className = 'abb-tab';
        btn.dataset.accountCode = g.accountCode;
        btn.dataset.accountName = g.accountName;
        btn.textContent = g.accountName;
        btn.addEventListener('click', () => {
            abbActiveAccount = g.accountCode;
            updateAssetBannerForAccount(g.accountCode);
            container.querySelectorAll('.abb-tab').forEach(b =>
                b.classList.toggle('active', b.dataset.accountCode === g.accountCode)
            );
        });
        if (i === 0) {
            btn.classList.add('active');
            abbActiveAccount = g.accountCode;
        }
        container.appendChild(btn);
    });

    refreshAssetTabOverflowFlags();
    if (abbActiveAccount) {
        updateAssetBannerForAccount(abbActiveAccount);
    }
}

function refreshAssetTabOverflowFlags() {
    const container = document.getElementById('abbTabs');
    if (!container) return;
    container.querySelectorAll('.abb-tab').forEach(btn => {
        const code = btn.dataset.accountCode;
        let hasOverflow = false;
        for (let m = 1; m <= 12; m++) {
            const mainVal  = getAssetMainForecastMonth(code, m);
            const assetVal = getAssetMonthTotal(code, m);
            if (mainVal > 0 && assetVal > mainVal) { hasOverflow = true; break; }
        }
        const baseName = btn.dataset.accountName || code;
        btn.textContent = hasOverflow ? `${baseName} ⚠️` : baseName;
        btn.classList.toggle('overflow', hasOverflow);
    });
}

function getAssetMainForecastMonth(accountCode, monthNo) {
    const row = document.querySelector(
        `#tableBody tr.month-row[data-parent="acc_${accountCode}"][data-month-index="${monthNo - 1}"]`
    );
    const inp = row?.querySelector('.field-forecast');
    return parseFloat(unformatNumber(inp?.value || '0')) || 0;
}

function getAssetMonthTotal(accountCode, monthNo) {
    const g = assetGroups.find(x => x.accountCode === accountCode);
    if (!g) return 0;
    let total = 0;
    g.items.forEach(item => {
        const inp = document.querySelector(
            `#assetTableBody tr.month-row[data-parent="${item.id}"] .field-asset-f0[data-month-no="${monthNo}"]`
        );
        if (inp) total += parseFloat(unformatNumber(inp.value || '0')) || 0;
    });
    return total;
}

function getAssetMainActualTotal(accountCode) {
    let total = 0;
    for (let m = 0; m < 12; m++) {
        const row = document.querySelector(
            `#tableBody tr.month-row[data-parent="acc_${accountCode}"][data-month-index="${m}"]`
        );
        total += parseFloat(
            unformatNumber(row?.querySelector('.field-actual')?.value || '0')
        ) || 0;
    }
    return total;
}

function getAssetMainRemainingTotal(accountCode) {
    // Option B: Budget − Actual − Forecast (direct calculation, no text-parse needed)
    const budget = getAssetAnnualBudget(accountCode);
    const actual = getAssetMainActualTotal(accountCode);
    let forecast = 0;
    for (let m = 0; m < 12; m++) {
        const row = document.querySelector(
            `#tableBody tr.month-row[data-parent="acc_${accountCode}"][data-month-index="${m}"]`
        );
        forecast += parseFloat(
            unformatNumber(row?.querySelector('.field-forecast')?.value || '0')
        ) || 0;
    }
    return budget - actual - forecast;
}

function updateAssetBannerForAccount(accountCode) {
    const g = assetGroups.find(x => x.accountCode === accountCode);
    if (!g) return;

    const annualBudget = getAssetAnnualBudget(accountCode);
    const labelEl = document.getElementById('abbAccountLabel');
    if (labelEl) labelEl.textContent = `งบประมาณรวม (${accountCode})`;

    const fmt2 = v => v === 0 ? '0' : formatNumberInput(String(Math.abs(v)));

    let mainTotal = 0, actualRunTotal = 0;
    for (let m = 1; m <= 12; m++) {
        const mainVal  = getAssetMainForecastMonth(accountCode, m);
        mainTotal  += mainVal;

        const mainCell  = document.getElementById(`abb-main-${m}`);

        if (mainCell)  mainCell.textContent  = fmt2(mainVal);

        // Actual per month — reference row, no overflow highlighting
        const actualRow = document.querySelector(
            `#tableBody tr.month-row[data-parent="acc_${accountCode}"][data-month-index="${m - 1}"]`
        );
        const actualVal = parseFloat(
            unformatNumber(actualRow?.querySelector('.field-actual')?.value || '0')
        ) || 0;
        actualRunTotal += actualVal;

        const actualCell = document.getElementById(`abb-actual-${m}`);
        if (actualCell) {
            actualCell.textContent = actualVal === 0
                ? '0' : formatNumberInput(String(Math.abs(actualVal)));
            actualCell.style.color = actualVal < 0 ? 'var(--error, #dc2626)' : '';
            actualCell.style.fontWeight = actualVal !== 0 ? '600' : '';
        }
    }

    // Total column
    const actTotalEl = document.getElementById('abb-actual-total');
    if (actTotalEl) {
        actTotalEl.textContent = fmt2(actualRunTotal);
        actTotalEl.style.color = actualRunTotal < 0 ? 'var(--error, #dc2626)' : '';
    }
    const mainTotalEl = document.getElementById('abb-main-total');
    if (mainTotalEl) mainTotalEl.textContent = fmt2(mainTotal);

    setText('abbBudgetTotal', fmt.format(annualBudget));

    refreshAssetTabOverflowFlags();
}

function updateAssetBannerCurrent() {
    if (!abbActiveAccount) return;
    updateAssetBannerForAccount(abbActiveAccount);
}

// ── ASSET PER-ITEM RECALC ─────────────────────────────────────
function recalcAssetItem(itemId, accountCode) {
    let totAct = 0, totF0 = 0, totY1 = 0, totY2 = 0, totY3 = 0;
    document.querySelectorAll(`tr.month-row[data-parent="${itemId}"]`).forEach(row => {
        totAct += parseFloat(unformatNumber(row.querySelector('.field-asset-actual')?.value || '0')) || 0;
        totF0  += parseFloat(unformatNumber(row.querySelector('.field-asset-f0')?.value  || '0')) || 0;
        totY1  += parseFloat(unformatNumber(row.querySelector('.field-asset-y1')?.value  || '0')) || 0;
        totY2  += parseFloat(unformatNumber(row.querySelector('.field-asset-y2')?.value  || '0')) || 0;
        totY3  += parseFloat(unformatNumber(row.querySelector('.field-asset-y3')?.value  || '0')) || 0;
    });

    const annualBudget = getAssetAnnualBudget(accountCode);
    const remaining = annualBudget - totF0;

    // Cat-row summary cells
    const s = (id, val) => { const e = document.getElementById(id); if (e) e.textContent = fmt.format(val); };
    s(`asset-actual-${itemId}`,   totAct);
    s(`asset-forecast-${itemId}`, totF0);
    s(`asset-Y1-${itemId}`, totY1);
    s(`asset-Y2-${itemId}`, totY2);
    s(`asset-Y3-${itemId}`, totY3);

    recalcAssetGroupSubtotal(accountCode);
    recalcAssetTfoot();
    syncAssetToMainGrid();
    updateAssetBannerCurrent();
}

// Aggregates an asset group's items into the parent group row (asset-grp-*
// cells). Renamed semantics: this function used to write to gsub-* cells
// belonging to the legacy subtotal row; those rows are gone, the targets
// are now the collapsible group-row data cells defined in initAssetTable.
// Caller chain remains the same — recalcAssetItem still triggers it whenever
// any month input changes — so the parent row updates live.
function recalcAssetGroupSubtotal(accountCode) {
    const g = assetGroups.find(x => x.accountCode === accountCode);
    if (!g) return;
    let totAct = 0, totF0 = 0, totY1 = 0, totY2 = 0, totY3 = 0;
    g.items.forEach(item => {
        document.querySelectorAll(`tr.month-row[data-parent="${item.id}"]`).forEach(row => {
            totAct += parseFloat(unformatNumber(row.querySelector('.field-asset-actual')?.value || '0')) || 0;
            totF0  += parseFloat(unformatNumber(row.querySelector('.field-asset-f0')?.value  || '0')) || 0;
            totY1  += parseFloat(unformatNumber(row.querySelector('.field-asset-y1')?.value  || '0')) || 0;
            totY2  += parseFloat(unformatNumber(row.querySelector('.field-asset-y2')?.value  || '0')) || 0;
            totY3  += parseFloat(unformatNumber(row.querySelector('.field-asset-y3')?.value  || '0')) || 0;
        });
    });

    // Group-level Budget is the account-code's annual budget (no per-item
    // budget in the data model). Remaining mirrors the main-grid formula.
    const annualBudget = typeof getAssetAnnualBudget === 'function'
        ? (parseFloat(getAssetAnnualBudget(accountCode) || 0) || 0)
        : 0;
    const remain = annualBudget - totAct - totF0;

    const s = (id, val) => { const e = document.getElementById(id); if (e) e.textContent = fmt.format(val); };
    s(`asset-grp-budget-${accountCode}`,   annualBudget);
    s(`asset-grp-actual-${accountCode}`,   totAct);
    s(`asset-grp-forecast-${accountCode}`, totF0);
    s(`asset-grp-remain-${accountCode}`,   remain);
    s(`asset-grp-Y1-${accountCode}`, totY1);
    s(`asset-grp-Y2-${accountCode}`, totY2);
    s(`asset-grp-Y3-${accountCode}`, totY3);
}

function syncAssetInputsToData() {
    document.querySelectorAll('#assetTableBody tr.month-row[data-parent]').forEach(tr => {
        const itemId  = tr.dataset.parent;
        const monthNo = parseInt(tr.dataset.monthNo ?? '0', 10);
        if (!monthNo) return;
        let item = null;
        for (const g of assetGroups) {
            item = g.items.find(i => i.id === itemId);
            if (item) break;
        }
        if (!item) return;
        if (!item.months[monthNo]) {
            item.months[monthNo] = { f0: 0, f1: 0, f2: 0, f3: 0 };
        }
        const f0 = tr.querySelector('.field-asset-f0');
        const y1 = tr.querySelector('.field-asset-y1');
        const y2 = tr.querySelector('.field-asset-y2');
        const y3 = tr.querySelector('.field-asset-y3');
        if (f0) item.months[monthNo].f0 = unformatNumber(f0.value || '0');
        if (y1) item.months[monthNo].f1 = unformatNumber(y1.value || '0');
        if (y2) item.months[monthNo].f2 = unformatNumber(y2.value || '0');
        if (y3) item.months[monthNo].f3 = unformatNumber(y3.value || '0');
    });
}

function initAssetTable() {
    const tbody = document.getElementById('assetTableBody');
    if (!tbody) return;
    tbody.innerHTML = '';

    // 8-column layout mirrors the main grid:
    //   1 sticky | CURRENT(4): Budget · Actual · Forecast · Remaining |
    //   REQUESTED(1) | PROJECTION(2)
    //
    // 3-level hierarchy (matches main grid behaviour):
    //   asset-group-row   (account-code, aggregated data, click to toggle items)
    //     └─ cat-row      (individual asset item, click to toggle months)
    //          └─ month-row (Jan..Dec, locked CURRENT month, editable rest)
    //
    // Group subtotal rows have been removed — the aggregated data is on
    // the asset-group-row itself now. Items start collapsed (display:none);
    // user expands by clicking the parent group row.
    assetGroups.forEach(g => {
        const gr = document.createElement('tr');
        gr.className = 'cat-row asset-group-row';
        gr.dataset.group = g.accountCode;
        gr.dataset.level = 'group';
        gr.innerHTML = `
            <td class="td-sticky">
              <span class="chevron" id="asset-grp-chev-${g.accountCode}">›</span>
              ${escHtml(g.accountCode)} — ${escHtml(g.accountName)}
            </td>
            <td class="cell-now"                                                   id="asset-grp-budget-${g.accountCode}"></td>
            <td class="cell-now" style="border-left:1px solid var(--primary-08)"   id="asset-grp-actual-${g.accountCode}"></td>
            <td class="cell-now" style="border-left:1px solid var(--primary-08)"   id="asset-grp-forecast-${g.accountCode}"></td>
            <td class="cell-now" style="border-left:1px solid var(--primary-08)"   id="asset-grp-remain-${g.accountCode}"></td>
            <td class="cell-requested"                                              id="asset-grp-Y1-${g.accountCode}"></td>
            <td class="cell-next" style="border-left:1px solid var(--primary-08)"  id="asset-grp-Y2-${g.accountCode}"></td>
            <td class="cell-next" style="border-left:1px solid var(--primary-08)"  id="asset-grp-Y3-${g.accountCode}"></td>
        `;
        gr.addEventListener('click', () => assetToggleGroup(g.accountCode));
        tbody.appendChild(gr);

        g.items.forEach(item => {
            const tr = document.createElement('tr');
            tr.className = 'cat-row';
            tr.dataset.acc = item.id;
            tr.dataset.group = g.accountCode;
            tr.style.display = 'none';   // collapsed by default — parent group row toggles

            // Action buttons:
            //   • userAdded items get edit + delete (full control — they
            //     were created in this session).
            //   • Legacy items get edit-only (delete is still blocked
            //     because system data must not vanish). The edit modal
            //     is the ONLY way to change Budget on legacy rows since
            //     f1/f2/f3 are now read-only inline.
            // userAdded (new this session) → full edit + delete.
            // Legacy (Oracle-loaded) → edit-only (opens forecast-only modal), no delete.
            const editBtn = `<button class="icon-btn" type="button"
                          onclick="event.stopPropagation(); openAssetEditModal('${item.id}')"
                          title="แก้ไขรายการ" aria-label="แก้ไขรายการ">
                     <i class="fa-solid fa-pen"></i>
                   </button>`;
            const itemActions = item.userAdded
                ? editBtn + `<button class="icon-btn" type="button"
                          onclick="event.stopPropagation(); assetDeleteItem('${g.accountCode}','${item.id}')"
                          title="ลบรายการ" aria-label="ลบรายการ">
                     <i class="fa-solid fa-trash"></i>
                   </button>`
                : editBtn;

            tr.innerHTML = `
                <td class="td-sticky">
                  <span class="chevron" id="asset-chev-${item.id}">›</span>
                  ${escHtml(item.name)}
                  <span style="float:right;display:inline-flex;gap:10px;align-items:center">
                    ${itemActions}
                  </span>
                </td>
                <td class="cell-now"                                                   id="asset-budget-${item.id}"></td>
                <td class="cell-now" style="border-left:1px solid var(--primary-08)"   id="asset-actual-${item.id}"></td>
                <td class="cell-now" style="border-left:1px solid var(--primary-08)"   id="asset-forecast-${item.id}"></td>
                <td class="cell-now" style="border-left:1px solid var(--primary-08)"   id="asset-remain-${item.id}"></td>
                <td class="cell-requested"                                              id="asset-Y1-${item.id}"></td>
                <td class="cell-next" style="border-left:1px solid var(--primary-08)"  id="asset-Y2-${item.id}"></td>
                <td class="cell-next" style="border-left:1px solid var(--primary-08)"  id="asset-Y3-${item.id}"></td>
            `;
            tr.addEventListener('click', () => assetToggleBreakdown(item.id));
            tbody.appendChild(tr);

            // Month rows — 8-column, same lock logic as brain/main grid.
            //
            // Editability rules (per the "Asset table edit policy"):
            //   • userAdded items (added via preBudgetModal) — ALL month
            //     cells are read-only. To change them the user must go
            //     through the assetEditModal (which has the same fields
            //     as preBudgetModal).
            //   • Legacy / Oracle-loaded items — f0 (FORECAST under
            //     CURRENT year) is the ONLY inline-editable cell, and
            //     only when monthNo > CLOSE_MONTH. Budget columns
            //     (f1/f2/f3) are read-only and require the edit modal.
            //
            // Budget / Remaining columns stay blank at the month level
            // (no per-month budget granularity in the data model).
            // Helper — show '' instead of '0.00' when the underlying
            // value is zero, so the placeholder "0.00" surfaces as a
            // ghost hint. User can type straight into the cell without
            // first deleting the "0.00" that was previously rendered.
            // unformatNumber('') and parseFloat('') both treat empty as
            // 0 downstream, so saves still see the right value. Uses the
            // shared cellValue helper (same as the main grid + brain panel).
            months.forEach((month, mi) => {
                const monthNo = mi + 1;
                const md = item.months ? item.months[monthNo] : null;
                const f0Val = cellValue(md?.f0 ?? 0);
                const y1Val = cellValue(md?.f1 ?? 0);
                const y2Val = cellValue(md?.f2 ?? 0);
                const y3Val = cellValue(md?.f3 ?? 0);
                const actualVal = cellValue(md?.actual ?? 0);
                const isLocked    = monthNo <= CLOSE_MONTH;
                const isUserAdded = item.userAdded === true;

                // f0 (Forecast / current year): always read-only in the panel — edit via modal.
                const f0Input = `<input class="budget-inp field-asset-f0 locked-field" type="text"
                     inputmode="decimal"
                     value="${f0Val}" placeholder="0.00"
                     data-asset-item="${item.id}" data-month-no="${monthNo}" disabled />`;

                // y1/y2/y3 (BUDGET columns) — always read-only now. Both
                // userAdded and legacy rows must use the edit modal to
                // change Budget values.
                const yInput = (cls, val) =>
                    `<input class="budget-inp ${cls} locked-field" type="text"
                       value="${val}" placeholder="0.00"
                       data-asset-item="${item.id}" data-month-no="${monthNo}" disabled />`;

                const mr = document.createElement('tr');
                mr.className = 'month-row';
                mr.dataset.parent = item.id;
                mr.dataset.group = g.accountCode;
                mr.dataset.monthIndex = String(mi);
                mr.dataset.monthNo = String(monthNo);
                mr.style.display = 'none';
                mr.innerHTML = `
                    <td class="td-sticky" style="padding-left:40px;position:relative">
                      <div class="v-line"></div>${month}
                    </td>
                    <td class="cell-now"></td>
                    <td class="cell-now" style="border-left:1px solid var(--primary-08)">
                      <input class="budget-inp field-asset-actual locked-field"
                             type="text" value="${actualVal}" placeholder="0.00"
                             data-asset-item="${item.id}"
                             data-month-no="${monthNo}"
                             disabled />
                    </td>
                    <td class="cell-now" style="border-left:1px solid var(--primary-08)">${f0Input}</td>
                    <td class="cell-now" style="border-left:1px solid var(--primary-08)"></td>
                    <td class="cell-requested">${yInput('field-asset-y1', y1Val)}</td>
                    <td class="cell-next" style="border-left:1px solid var(--primary-08)">${yInput('field-asset-y2', y2Val)}</td>
                    <td class="cell-next" style="border-left:1px solid var(--primary-08)">${yInput('field-asset-y3', y3Val)}</td>
                `;
                tbody.appendChild(mr);
            });
        });

        // Group subtotal row removed — Total Gross in tfoot covers aggregation.
        // recalcAssetGroupSubtotal() is still called by other paths but becomes
        // a no-op when its target cells don't exist (it null-checks each).
    });

    // Fill EVERY group row's subtotal cells. recalcAssetGroupSubtotal otherwise
    // only runs per-item (via recalcAssetItem), so an account group with no
    // (real) items never fills its cells and renders blank instead of 0.00.
    assetGroups.forEach(g => recalcAssetGroupSubtotal(g.accountCode));

    recalcAssetTfoot();
    hideEmptyAssetSubtotals();
    hidePlaceholderAssetItems();
    btScheduleNegColor();
}

function assetToggleBreakdown(itemId) {
    const rows = document.querySelectorAll(`tr.month-row[data-parent="${itemId}"]`);
    const chev = document.getElementById(`asset-chev-${itemId}`);
    const isOpen = rows.length > 0 && rows[0].style.display !== 'none';
    rows.forEach(r => { r.style.display = isOpen ? 'none' : ''; });
    if (chev) chev.textContent = isOpen ? '›' : '⌄';

    // Phase 1 freeze panes — item-level (Layer 2) sticky.
    const catRow = document.querySelector(`#assetTableBody tr.cat-row[data-acc="${itemId}"]:not(.asset-group-row)`);
    if (!catRow) return;
    if (!isOpen) {
        // We just transitioned hidden → visible: attach sticky.
        window.btStickyAttach?.(catRow, function () {
            const m = document.querySelectorAll(`#assetTableBody tr.month-row[data-parent="${itemId}"]`);
            return m.length ? m[m.length - 1] : null;
        });
    } else {
        window.btStickyDetach?.(catRow);
    }
}

// Toggle the items (cat-row) under a given asset account-code group.
// When closing, also collapse any open month-rows beneath those items so
// the panel returns to its tidy parent-only state — mirrors how the main
// grid's group rows behave.
function assetToggleGroup(accountCode) {
    const items  = document.querySelectorAll(`#assetTableBody tr.cat-row[data-acc][data-group="${accountCode}"]`);
    const months = document.querySelectorAll(`#assetTableBody tr.month-row[data-group="${accountCode}"]`);
    const chev   = document.getElementById(`asset-grp-chev-${accountCode}`);
    const isOpen = items.length > 0 && items[0].style.display !== 'none';

    items.forEach(r => { r.style.display = isOpen ? 'none' : ''; });

    if (isOpen) {
        // Cascade close: hide all month rows and reset each item chevron.
        months.forEach(r => { r.style.display = 'none'; });
        items.forEach(it => {
            const c = document.getElementById(`asset-chev-${it.dataset.acc}`);
            if (c) c.textContent = '›';
            // Also detach Layer-2 sticky on items inside the group being closed.
            window.btStickyDetach?.(it);
        });
    }
    if (chev) chev.textContent = isOpen ? '›' : '⌄';

    // Phase 1 freeze panes — group-level (Layer 1) sticky.
    const groupRow = document.querySelector(`#assetTableBody tr.asset-group-row[data-group="${accountCode}"]`);
    if (!groupRow) return;
    if (isOpen) {
        // Group just closed → detach its sticky.
        window.btStickyDetach?.(groupRow);
    } else {
        // Group just opened → attach. Zone-end = last VISIBLE row tagged with
        // data-group (= last item-row, or last month-row of last expanded item).
        window.btStickyAttach?.(groupRow, function () {
            const all = document.querySelectorAll(`#assetTableBody tr[data-group="${accountCode}"]`);
            for (let i = all.length - 1; i >= 0; i--) {
                if (all[i].offsetParent !== null) return all[i];
            }
            return null;
        });
    }

    // Expanding just force-showed every item row above — re-hide any empty "(ระบุ)"
    // placeholder so it doesn't reappear on expand.
    hidePlaceholderAssetItems();
}

function assetDeleteItem(accountCode, itemId) {
    syncAssetInputsToData();
    const g = assetGroups.find(x => x.accountCode === accountCode);
    if (!g) return;
    // Same belt-and-braces guard as openAssetEditModal — system-loaded items
    // (Oracle / REQUEST_DETAIL) cannot be removed from this session.
    const target = g.items.find(i => i.id === itemId);
    if (!target || !target.userAdded) return;   // keep the system-item guard

    // Snapshot which groups/items are currently expanded (from the live DOM).
    const openGroups = new Set();
    document.querySelectorAll('#assetTableBody tr.cat-row[data-acc][data-group]').forEach(row => {
        if (row.style.display !== 'none') openGroups.add(row.dataset.group);
    });
    const openItems = new Set();
    document.querySelectorAll('#assetTableBody tr.month-row[data-parent]').forEach(row => {
        if (row.style.display !== 'none') openItems.add(row.dataset.parent);
    });

    g.items = g.items.filter(i => i.id !== itemId);

    initAssetTable();
    hideEmptyAssetSubtotals();
    hidePlaceholderAssetItems();
    assetGroups.forEach(grp => grp.items.forEach(item => recalcAssetItem(item.id, grp.accountCode)));
    updateAssetBannerCurrent();

    // Restore expansion (groups first so item rows exist, then items).
    openGroups.forEach(code => assetToggleGroup(code));
    openItems.forEach(id => assetToggleBreakdown(id));
}

function recalcAssetTfoot() {
    let totAct = 0, totF0 = 0, totY1 = 0, totY2 = 0, totY3 = 0;

    document.querySelectorAll('#assetTableBody tr.month-row').forEach(row => {
        totAct += parseFloat(unformatNumber(row.querySelector('.field-asset-actual')?.value || '0')) || 0;
        totF0  += parseFloat(unformatNumber(row.querySelector('.field-asset-f0')?.value  || '0')) || 0;
        totY1  += parseFloat(unformatNumber(row.querySelector('.field-asset-y1')?.value  || '0')) || 0;
        totY2  += parseFloat(unformatNumber(row.querySelector('.field-asset-y2')?.value  || '0')) || 0;
        totY3  += parseFloat(unformatNumber(row.querySelector('.field-asset-y3')?.value  || '0')) || 0;
    });

    // Budget total = sum of each asset group's annual budget. The data model
    // tracks budgets only at the account-code group level (not per-item or
    // per-month), so we aggregate at this layer. Remaining mirrors the main
    // grid formula: Budget − Actual − Forecast (no Y+1/Y+2 in the subtract).
    let totBudget = 0;
    if (typeof getAssetAnnualBudget === 'function' && Array.isArray(assetGroups)) {
        assetGroups.forEach(g => {
            totBudget += parseFloat(getAssetAnnualBudget(g.accountCode) || 0) || 0;
        });
    }
    const totRemain = totBudget - totAct - totF0;

    const s = (id, val) => { const e = document.getElementById(id); if (e) e.textContent = fmt.format(val); };
    s('at-budget',   totBudget);
    s('at-actual',   totAct);
    s('at-forecast', totF0);
    s('at-remain',   totRemain);
    s('at-Y1', totY1);
    s('at-Y2', totY2);
    s('at-Y3', totY3);
    updateAssetBannerCurrent();
}

function syncAssetToMainGrid() {
    assetGroups.forEach(g => {
        for (let monthNo = 7; monthNo <= 12; monthNo++) {
            let totF0 = 0;
            g.items.forEach(item => {
                const row = document.querySelector(
                    `#assetTableBody tr.month-row[data-parent="${item.id}"][data-month-no="${monthNo}"]`
                );
                totF0 += parseFloat(unformatNumber(row?.querySelector('.field-asset-f0')?.value || '0')) || 0;
            });
            const mainRow = document.querySelector(
                `tr.month-row[data-parent="acc_${g.accountCode}"][data-month-index="${monthNo - 1}"]`
            );
            const inp = mainRow?.querySelector('.field-forecast');
            if (inp) inp.value = cellValue(totF0);
        }
        for (let monthNo = 1; monthNo <= 12; monthNo++) {
            let totY1 = 0, totY2 = 0, totY3 = 0;
            g.items.forEach(item => {
                const row = document.querySelector(
                    `#assetTableBody tr.month-row[data-parent="${item.id}"][data-month-no="${monthNo}"]`
                );
                totY1 += parseFloat(unformatNumber(row?.querySelector('.field-asset-y1')?.value || '0')) || 0;
                totY2 += parseFloat(unformatNumber(row?.querySelector('.field-asset-y2')?.value || '0')) || 0;
                totY3 += parseFloat(unformatNumber(row?.querySelector('.field-asset-y3')?.value || '0')) || 0;
            });
            const mainRow = document.querySelector(
                `tr.month-row[data-parent="acc_${g.accountCode}"][data-month-index="${monthNo - 1}"]`
            );
            if (mainRow) {
                const setVal = (cls, val) => { const i = mainRow.querySelector(cls); if (i) i.value = cellValue(val); };
                setVal('.field-Y1', totY1);
                setVal('.field-Y2', totY2);
                setVal('.field-Y3', totY3);
            }
        }
    });
    recalc();
}

function openAssetPanel() {
    buildAssetGroups();
    const panel = document.getElementById('assetPanel');
    const overlay = document.getElementById('assetOverlay');
    if (!panel || !overlay) return;
    updateAssetHeaders();
    initAssetTable();
    assetGroups.forEach(g => {
        g.items.forEach(item => recalcAssetItem(item.id, g.accountCode));
    });
    initAssetBannerTabs();
    setTimeout(() => {
        if (abbActiveAccount) {
            updateAssetBannerForAccount(abbActiveAccount);
        } else if (assetGroups.length > 0) {
            abbActiveAccount = assetGroups[0].accountCode;
            updateAssetBannerForAccount(abbActiveAccount);
        }
    }, 150);
    panel.classList.add('open');
    overlay.classList.add('show');
    panel.setAttribute('aria-hidden', 'false');
    applyAssetFilters();
}

function closeAssetPanel() {
    syncAssetInputsToData();
    syncAssetToMainGrid();
    _clearAssetWarning();
    const aDrawer  = document.getElementById('assetFilterDrawer');
    const aOverlay = document.getElementById('assetDrawerOverlay');
    if (aDrawer?.classList.contains('open')) {
        aDrawer.classList.remove('open');
        aOverlay?.classList.remove('show');
    }

    const panel = document.getElementById('assetPanel');
    const overlay = document.getElementById('assetOverlay');
    if (!panel || !overlay) return;
    panel.classList.remove('open');
    overlay.classList.remove('show');
    panel.setAttribute('aria-hidden', 'true');
}

function updateAssetHeaders() {
    // Same year semantics as updateTableHeaders — see comment block there.
    // Bug fix: previous code had `cy + 546` for Y3 (a Buddhist-era leftover);
    // now derives Y+2 cleanly via getYearContext.
    const fy = currentFiscalYear();
    const layout = getYearContext(fy);
    const h  = document.getElementById('ahdr-cy');
    if (h)  h.textContent  = `${layout.filingYear} (CURRENT)`;
    const h1 = document.getElementById('ahdr-y1');
    if (h1) h1.textContent = String(layout.fiscalYear);
    const h2 = document.getElementById('ahdr-y2');
    if (h2) h2.textContent = String(layout.y1);
    const h3 = document.getElementById('ahdr-y3');
    if (h3) h3.textContent = String(layout.y2);
}

function fillAssetAccountOptions() {
    const el = document.getElementById('assetAddAccount');
    if (!el) return;
    el.innerHTML = '';
    assetGroups.forEach(g => {
        const opt = document.createElement('option');
        opt.value = g.accountCode;
        opt.textContent = `${g.accountCode} — ${g.accountName}`;
        el.appendChild(opt);
    });
}

function openAssetAddModal() {
    buildAssetGroups();
    fillAssetAccountOptions();
    ['assetAddName', 'assetAddLifespan', 'assetAddAmount'].forEach(id => {
        const el = document.getElementById(id);
        if (el) el.value = '';
    });
    document.getElementById('assetAddOverlay').classList.add('show');
    const modal = document.getElementById('assetAddModal');
    modal.classList.add('show');
    modal.setAttribute('aria-hidden', 'false');
    setTimeout(() => { document.getElementById('assetAddName')?.focus(); }, 0);
}

function closeAssetAddModal() {
    document.getElementById('assetAddOverlay').classList.remove('show');
    const modal = document.getElementById('assetAddModal');
    modal.classList.remove('show');
    modal.setAttribute('aria-hidden', 'true');
}

function saveAssetAddModal() {
    syncAssetInputsToData();
    const accCode = document.getElementById('assetAddAccount')?.value ?? '';
    const name = (document.getElementById('assetAddName')?.value || '').trim();
    const lifespanRaw = document.getElementById('assetAddLifespan')?.value ?? '';
    const amtRaw = document.getElementById('assetAddAmount')?.value ?? '';

    if (!name) { alert('กรุณากรอกชื่อรายการ'); return; }

    const g = assetGroups.find(x => x.accountCode === accCode);
    if (!g) return;

    const lifespan = lifespanRaw === '' ? null : Number(lifespanRaw);
    const forecastAmt = amtRaw === '' ? 0 : Number(amtRaw);

    const itemId = genAssetItemId();
    const initMonths = {};
    for (let m = 1; m <= 12; m++) {
        initMonths[m] = { actual: 0, f0: forecastAmt, f1: 0, f2: 0, f3: 0 };
    }

    g.items.push({
        id: itemId,
        name,
        lifespan: (lifespan === null || isNaN(lifespan)) ? null : lifespan,
        locked: false,
        months: initMonths,
        // Flag set here ONLY — every other code path that pushes to g.items
        // (Oracle ASSETDETAIL loader, REQUEST_DETAIL rebuild at line ~3534)
        // leaves this absent / falsy. The cat-row renderer in initAssetTable
        // shows the edit + trash buttons only when this flag is truthy.
        userAdded: true
    });

    // Snapshot which groups / items the user has expanded BEFORE the rebuild.
    // initAssetTable() wipes the tbody and re-creates every row with the
    // default collapsed state — without this snapshot, every group the user
    // had open snaps shut after they add an item, which is jarring (they
    // can't even see the row they just added). We restore the state after
    // the rebuild via assetToggleGroup / assetToggleBreakdown.
    const openGroups = new Set();
    document.querySelectorAll('#assetTableBody tr.cat-row[data-acc][data-group]').forEach(row => {
        if (row.style.display !== 'none') openGroups.add(row.dataset.group);
    });
    const openItems = new Set();
    document.querySelectorAll('#assetTableBody tr.month-row[data-parent]').forEach(row => {
        if (row.style.display !== 'none') openItems.add(row.dataset.parent);
    });
    // Force the target account-code group open so the new item (and its
    // siblings) are visible after the rebuild, even if that group wasn't
    // already expanded when the user opened the modal.
    openGroups.add(accCode);

    closeAssetAddModal();
    initAssetTable();
    hideEmptyAssetSubtotals();
    hidePlaceholderAssetItems();
    assetGroups.forEach(grp => {
        grp.items.forEach(item => recalcAssetItem(item.id, grp.accountCode));
    });

    // Re-expand whatever was open before the rebuild. The toggle functions
    // are idempotent against the rebuilt DOM (cat-rows / month-rows all
    // start hidden, so toggling them once opens them). If a group's items
    // had a month breakdown open, restore that too.
    openGroups.forEach(code => assetToggleGroup(code));
    openItems.forEach(id => assetToggleBreakdown(id));

    updateAssetBannerCurrent();
}

// Duration-by-category mapping (mirrors preBudgetModal's DURATION_BY_CATEGORY
// — see Create.cshtml / Edit.cshtml inline script for the canonical copy).
// Kept here so the assetEditModal stays decoupled from those inline scripts.
const ASSET_EDIT_DURATION_BY_CAT = {
    '10604001': [5, 6, 7, 8, 9, 10],
    '10605001': [5, 6, 7, 8, 9, 10],
    '10606001': [3, 4, 5],
    '10607001': [5, 6, 7, 8, 9, 10],
    '10608001': [10],
    '10701001': [3, 4, 5, 6, 7, 8, 9, 10],
};
// FY 2027 cycle — update when FY rolls to 2028.
const ASSET_EDIT_FILING_YEAR = 2026;

function assetEditPopulateDuration() {
    const cat = document.getElementById('assetEditCategory').value;
    const dur = document.getElementById('assetEditDuration');
    const years = ASSET_EDIT_DURATION_BY_CAT[cat] || [];
    const placeholder = cat
        ? '<option value="">— เลือก —</option>'
        : '<option value="">— เลือกหมวดก่อน —</option>';
    const prev = dur.value;
    dur.innerHTML = placeholder +
        years.map(y => `<option value="${y}">${y} ปี</option>`).join('');
    if (years.includes(parseInt(prev, 10))) dur.value = prev;
}

function assetEditUpdateEndDate() {
    const s = document.getElementById('assetEditStart').value;
    const d = parseInt(document.getElementById('assetEditDuration').value, 10);
    const endEl = document.getElementById('assetEditEnd');
    if (!s || !d) { endEl.value = ''; return; }
    const start = new Date(s);
    const end = new Date(start.getFullYear() + d, start.getMonth(), start.getDate());
    const pad = n => String(n).padStart(2, '0');
    endEl.value = `${pad(end.getDate())}/${pad(end.getMonth() + 1)}/${end.getFullYear()}`;
}

// Auto thousand-separator on assetEditAmount — same logic as preBudgetModal.
function assetEditFormatAmount() {
    const el = document.getElementById('assetEditAmount');
    const caret = el.selectionStart;
    const oldLen = el.value.length;
    let raw = el.value.replace(/[^\d.]/g, '');
    const parts = raw.split('.');
    if (parts.length > 2) raw = parts[0] + '.' + parts.slice(1).join('');
    const [intRaw, decRaw] = raw.split('.');
    const decTrim = decRaw !== undefined ? decRaw.slice(0, 2) : undefined;
    const intFmt = (intRaw || '').replace(/\B(?=(\d{3})+(?!\d))/g, ',');
    const formatted = decTrim !== undefined ? `${intFmt}.${decTrim}` : intFmt;
    el.value = formatted;
    const newLen = formatted.length;
    const newCaret = Math.max(0, caret + (newLen - oldLen));
    try { el.setSelectionRange(newCaret, newCaret); } catch (e) { /* ignore */ }
}

// One-time event wiring (idempotent — checks a flag so re-entry doesn't
// stack multiple listeners). Called from openAssetEditModal.
let _assetEditWired = false;
function wireAssetEditModalEvents() {
    if (_assetEditWired) return;
    document.getElementById('assetEditCategory').addEventListener('change', () => {
        assetEditPopulateDuration();
        assetEditUpdateEndDate();
    });
    document.getElementById('assetEditStart').addEventListener('change', assetEditUpdateEndDate);
    document.getElementById('assetEditDuration').addEventListener('change', assetEditUpdateEndDate);
    document.getElementById('assetEditAmount').addEventListener('input', assetEditFormatAmount);
    _assetEditWired = true;
}

function openAssetEditModal(itemId) {
    let foundItem = null;
    let foundGroup = null;
    for (const g of assetGroups) {
        const it = g.items.find(x => x.id === itemId);
        if (it) { foundItem = it; foundGroup = g; break; }
    }
    if (!foundItem) return;

    wireAssetEditModalEvents();
    assetEditState.itemId = itemId;

    // Editability policy:
    //   • Legacy item (userAdded !== true) — only the NAME can be changed.
    //     Category, start date, duration, and amount stay disabled because
    //     those fields are derived from system data (Oracle ASSETDETAIL).
    //     The user can still edit Forecast (f0) inline in the table.
    //   • userAdded item — every field is editable.
    const isLegacy = foundItem.userAdded !== true;

    // Category — read from group; always disabled in this modal (changing
    // category means moving between groups — out of scope).
    const catEl = document.getElementById('assetEditCategory');
    catEl.value = foundGroup.accountCode;

    // Name — always editable (legacy can rename).
    document.getElementById('assetEditName').value = foundItem.name || '';

    // Derive amount + start (month, year) from months[] data. The new
    // allocation puts the amount in exactly one (month, fXX) cell, so
    // scan for the first non-zero f1/f2/f3 cell. Falls back to month 1
    // / FY+1 if nothing found.
    let foundMonth = null, foundField = null, foundAmount = 0;
    if (foundItem.months) {
        for (let m = 1; m <= 12; m++) {
            const md = foundItem.months[m];
            if (!md) continue;
            ['f1', 'f2', 'f3'].forEach(fld => {
                const v = parseFloat(md[fld] || 0);
                if (v > foundAmount) { foundMonth = m; foundField = fld; foundAmount = v; }
            });
        }
    }
    if (!foundMonth) { foundMonth = 1; foundField = 'f1'; foundAmount = 0; }
    const startYear = ASSET_EDIT_FILING_YEAR + parseInt(foundField.slice(1), 10);
    const pad = n => String(n).padStart(2, '0');
    // Flatpickr-aware bind so the visible altInput shows the date.
    bindDateInputValue('assetEditStart', `${startYear}-${pad(foundMonth)}-01`);

    // Duration dropdown — populate based on category, then preselect
    // current lifespan if it's in the allowed list.
    assetEditPopulateDuration();
    const dur = parseInt(foundItem.lifespan ?? 0, 10);
    if (dur) document.getElementById('assetEditDuration').value = String(dur);

    // End date (auto) + amount formatted with commas.
    assetEditUpdateEndDate();
    const amtEl = document.getElementById('assetEditAmount');
    amtEl.value = foundAmount > 0 ? foundAmount.toFixed(2) : '';
    assetEditFormatAmount();

    // Toggle disabled state on every field except name based on legacy
    // flag. Category dropdown is permanently disabled regardless (see
    // markup), so we leave it alone.
    document.getElementById('assetEditStart').disabled    = isLegacy;
    document.getElementById('assetEditDuration').disabled = isLegacy;
    document.getElementById('assetEditAmount').disabled   = isLegacy;
    // Visual hint — borrow .pb-readonly so disabled fields look like the
    // read-only end-date field instead of greyed-out inputs.
    ['assetEditStart', 'assetEditDuration', 'assetEditAmount'].forEach(id => {
        document.getElementById(id).classList.toggle('pb-readonly', isLegacy);
    });

    document.getElementById('assetEditOverlay').classList.add('show');
    const modal = document.getElementById('assetEditModal');
    modal.classList.add('show');
    modal.setAttribute('aria-hidden', 'false');
}

function closeAssetEditModal() {
    assetEditState.itemId = null;
    document.getElementById('assetEditOverlay').classList.remove('show');
    const modal = document.getElementById('assetEditModal');
    modal.classList.remove('show');
    modal.setAttribute('aria-hidden', 'true');
}

function saveAssetEditModal() {
    syncAssetInputsToData();
    if (!assetEditState.itemId) return;
    let foundItem = null;
    for (const g of assetGroups) {
        const it = g.items.find(x => x.id === assetEditState.itemId);
        if (it) { foundItem = it; break; }
    }
    if (!foundItem) return;

    const name = (document.getElementById('assetEditName').value || '').trim() || '(ระบุ)';

    // Legacy items: only the name can change. Skip all the date / duration
    // / amount fields — they were disabled in the UI but a stale handler
    // could still try to read them, so we guard here too.
    const isLegacy = foundItem.userAdded !== true;
    if (isLegacy) {
        foundItem.name = name;
        closeAssetEditModal();
        initAssetTable();
        hideEmptyAssetSubtotals();
        hidePlaceholderAssetItems();
        assetGroups.forEach(grp => {
            grp.items.forEach(item => recalcAssetItem(item.id, grp.accountCode));
        });
        updateAssetBannerCurrent();
        return;
    }

    // userAdded items: full edit — read everything, recompute the
    // months[] allocation per Model A (mirror of preBudgetModal save).
    const start  = document.getElementById('assetEditStart').value;
    const dur    = parseInt(document.getElementById('assetEditDuration').value, 10);
    const amount = parseFloat(
        (document.getElementById('assetEditAmount').value || '').replace(/,/g, '')
    );

    if (!start)                  { alert('กรุณาเลือกวันเริ่ม'); return; }
    if (!dur)                    { alert('กรุณาเลือกระยะเวลา'); return; }
    if (!amount || amount <= 0)  { alert('จำนวนเงินต้องมากกว่า 0'); return; }

    const startDate   = new Date(start);
    const startMonth  = startDate.getMonth() + 1;
    const yearOffset  = startDate.getFullYear() - ASSET_EDIT_FILING_YEAR;
    const targetField = `f${yearOffset}`;

    const initMonths = {};
    for (let m = 1; m <= 12; m++) {
        const prev = foundItem.months && foundItem.months[m];
        initMonths[m] = {
            actual: prev ? (parseFloat(prev.actual) || 0) : 0,
            f0: 0, f1: 0, f2: 0, f3: 0,
        };
        if (m === startMonth) initMonths[m][targetField] = amount;
    }

    foundItem.name     = name;
    foundItem.lifespan = dur;
    foundItem.months   = initMonths;

    closeAssetEditModal();
    initAssetTable();
    hideEmptyAssetSubtotals();
    hidePlaceholderAssetItems();
    assetGroups.forEach(grp => {
        grp.items.forEach(item => recalcAssetItem(item.id, grp.accountCode));
    });
    updateAssetBannerCurrent();
}

function populateAssetPanel(assetRows) {
    // Ensure assetGroups is populated from accountsFlat before processing rows
    buildAssetGroups();
    // 1. Reset items for all asset groups (preserve group definitions)
    assetGroups.forEach(g => { g.items = []; });

    // 2. Build items from Oracle rows
    const itemMap = new Map(); // key: "accountCode|assetSubType" → item object

    for (const row of assetRows) {
        const g = assetGroups.find(x => x.accountCode === row.accountCode);
        if (!g) continue;

        const key = `${row.accountCode}|${row.assetSubType}`;
        if (!itemMap.has(key)) {
            const item = {
                id: genAssetItemId(),
                name: row.assetSubType,
                lifespan: row.assetLifespanY || null,
                locked: false,
                months: {}
            };
            itemMap.set(key, item);
            g.items.push(item);
        }

        const item = itemMap.get(key);
        const mm = item.months[row.periodMonth] ?? { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };

        if (row.forecastType === 0) {
            if (row.periodMonth <= 6) mm.actual = row.forecastAmount ?? 0;
            else                       mm.f0     = row.forecastAmount ?? 0;
        } else if (row.forecastType >= 1 && row.forecastType <= 3) {
            mm[`f${row.forecastType}`] = row.forecastAmount ?? 0;
        }

        item.months[row.periodMonth] = mm;
    }

    // 3. Always render regardless of panel open/closed state
    initAssetTable();

    // 4. Sync each item to the main grid via recalcAssetItem
    assetGroups.forEach(g => {
        g.items.forEach(item => recalcAssetItem(item.id, g.accountCode));
    });

    // 5. Update filter UI
    populateAssetFilterOptions();
    applyAssetFilters();
    hideEmptyAssetSubtotals();
    hidePlaceholderAssetItems();
}

function openBrainPanel() {
    const panel = document.getElementById('brainPanel');
    const overlay = document.getElementById('brainOverlay');

    if (!panel || !overlay) return;

    panel.classList.add('open');
    overlay.classList.add('show');
    panel.setAttribute('aria-hidden', 'false');

    // render เมื่อเปิด
    updateTableHeaders();
    initBrainTable();
    // Populate cat-row summary cells (Actual / Y1 / Y2 / Y3) from rendered month row inputs
    brainContractTypes.forEach(ct => {
        ct.items.forEach(item => recalcBrainItem(item.id));
    });
    applyBrainFilters();
}

function closeBrainPanel() {
    syncBrainInputsToData();
    syncBrainToMainGrid();

    const bDrawer  = document.getElementById('brainFilterDrawer');
    const bOverlay = document.getElementById('brainDrawerOverlay');
    if (bDrawer?.classList.contains('open')) {
        bDrawer.classList.remove('open');
        bOverlay?.classList.remove('show');
    }

    const panel = document.getElementById('brainPanel');
    const overlay = document.getElementById('brainOverlay');

    if (!panel || !overlay) return;

    panel.classList.remove('open');
    overlay.classList.remove('show');
    panel.setAttribute('aria-hidden', 'true');
}


function openDrawer() {
    document.getElementById('filterDrawer').classList.add('open');
    document.getElementById('drawerOverlay').classList.add('show');
}

function closeDrawer() {
    document.getElementById('filterDrawer').classList.remove('open');
    document.getElementById('drawerOverlay').classList.remove('show');
}

function togglePanelFilter(panel) {
    if (panel === 'brain') {
        const drawer  = document.getElementById('brainFilterDrawer');
        const overlay = document.getElementById('brainDrawerOverlay');
        if (!drawer) return;
        const isOpen = drawer.classList.toggle('open');
        overlay?.classList.toggle('show', isOpen);
    } else if (panel === 'asset') {
        const drawer  = document.getElementById('assetFilterDrawer');
        const overlay = document.getElementById('assetDrawerOverlay');
        if (!drawer) return;
        const isOpen = drawer.classList.toggle('open');
        overlay?.classList.toggle('show', isOpen);
    }
}

//function setText(id, v) {
//    const e = document.getElementById(id);
//    if (e) e.textContent = v;
//}

function setText(id, text) {
    const el = document.getElementById(id);
    if (!el) {
        console.warn('Missing element id:', id);
        return;
    }
    el.textContent = text;
}

function resetFilters() {
    const s = document.getElementById('filterSearch');
    if (s) s.value = '';

    const all = document.querySelector('input[name="filterStatus"][value="all"]');
    if (all) all.checked = true;

    const allBudget = document.querySelector('input[name="filterBudget"][value="all"]');
    if (allBudget) allBudget.checked = true;

    applyFilters();
}

function resetBrainFilters() {
    const s = document.getElementById('brainFilterSearch');
    if (s) s.value = '';
    const all = document.querySelector('input[name="brainFilterType"][value="all"]');
    if (all) all.checked = true;
    applyBrainFilters();
}

function resetAssetFilters() {
    const s = document.getElementById('assetFilterSearch');
    if (s) s.value = '';
    const all = document.querySelector('input[name="assetFilterAccount"][value="all"]');
    if (all) all.checked = true;
    applyAssetFilters();
}

function toIdKey(text) {
    return String(text).trim().replace(/\s+/g, '_').replace(/[^\wก-๙-]/g, '');
}

function setRemain(id, rem) {
    const e = document.getElementById(id);
    if (!e) return;
    e.textContent = fmt.format(rem);
    e.style.color = rem < 0 ? 'var(--error)' : 'var(--success)';
}

function findBrainItem(itemId) {
    for (const ct of brainContractTypes) {
        const it = ct.items.find(x => x.id === itemId);
        if (it) return { ct, item: it };
    }
    return null;
}

// ── BRAIN EDIT MODAL — error helpers (brainEditErr* spans) ────
function clearBrainEditErrors() {
    ['brainEditErrName', 'brainEditErrStart', 'brainEditErrEnd',
     'brainEditErrTotal'].forEach(id => {
        const e = document.getElementById(id);
        if (e) { e.textContent = ''; e.style.display = 'none'; }
    });
    const g = document.getElementById('brainEditErrGlobal');
    if (g) { g.textContent = ''; g.style.display = 'none'; }
}
function showBrainEditErr(id, msg) {
    const e = document.getElementById(id);
    if (e) { e.textContent = msg; e.style.display = 'block'; }
}

// Reconstruct a yyyy-MM-dd end date from a saved item's meta (start + month
// duration). Fallback for the edit modal when meta.endRaw isn't present.
function brainEndRawFromMeta(meta) {
    if (!meta || !meta.start || !meta.duration) return '';
    const d   = new Date(meta.start);
    const idx = d.getMonth() + (parseInt(meta.duration, 10) - 1);
    const y   = d.getFullYear() + Math.floor(idx / 12);
    const m   = (idx % 12) + 1;
    const last = new Date(y, m, 0).getDate();
    const pad = (n) => String(n).padStart(2, '0');
    return `${y}-${pad(m)}-${pad(last)}`;
}

/**
 * Bind an ISO yyyy-MM-dd value to a <input type="date"> that flatpickr
 * may have replaced with an altInput. Setting `.value` directly is not
 * enough — flatpickr's visible altInput does not auto-update from the
 * hidden original input. Without this helper the edit modals showed
 * EMPTY date pickers even when item.meta.start was populated.
 *
 * Pass empty string to clear (used by openBrainAddModal / openAssetAddModal
 * reset paths so a prior value doesn't linger when the modal reopens).
 *
 * @param {string} elId       — id of the underlying date input
 * @param {string} isoValue   — yyyy-MM-dd or '' to clear
 */
function bindDateInputValue(elId, isoValue) {
    const el = document.getElementById(elId);
    if (!el) return;
    const v = isoValue || '';
    el.value = v;
    if (el._flatpickr) {
        // 2nd arg false → don't fire change handlers; we manage preview manually.
        el._flatpickr.setDate(v, false);
    }
}

// Edit modal mirrors the Add modal (วันเริ่ม + วันสิ้นสุด → monthly distribution).
// Only userAdded items reach here — legacy rows have no edit button. หมวด is
// display-only (changing category = moving groups, out of scope).
function openBrainEditModal(itemId) {
    const found = findBrainItem(itemId);
    if (!found) return;
    const { ct, item } = found;

    brainEditState.contractTypeId = ct.id;
    brainEditState.itemId = item.id;
    if (!item.meta) item.meta = { start: null, end: null, endRaw: null, total: null };

    fillBrainContractTypeOptions(ct.id, 'brainEditContractType');   // หมวด — disabled in markup
    document.getElementById('brainEditName').value  = item.name || '';
    // Date inputs are flatpickr-controlled — use the helper so the visible
    // altInput updates too. Bare `.value =` left the picker blank.
    bindDateInputValue('brainEditStart', item.meta.start || '');
    bindDateInputValue('brainEditEnd',   item.meta.endRaw || brainEndRawFromMeta(item.meta));
    document.getElementById('brainEditTotal').value =
        (item.meta.total != null && item.meta.total !== '') ? formatNumberInput(String(item.meta.total)) : '';

    updateBrainPaymentPreview('Edit');
    clearBrainEditErrors();

    document.getElementById('brainEditOverlay').classList.add('show');
    const modal = document.getElementById('brainEditModal');
    modal.classList.add('show');
    modal.setAttribute('aria-hidden', 'false');
}

function closeBrainEditModal() {
    brainEditState.contractTypeId = null;
    brainEditState.itemId = null;

    document.getElementById('brainEditOverlay').classList.remove('show');
    const modal = document.getElementById('brainEditModal');
    modal.classList.remove('show');
    modal.setAttribute('aria-hidden', 'true');
}

// calcYearsFromDates removed — the brain edit modal now uses the pattern-based
// distribution (computeBrainMonths / computeBrainEndDate); date-diff year
// estimation is no longer needed.

function saveBrainEditModal() {
    syncBrainInputsToData();
    if (!brainEditState.itemId) return;
    const found = findBrainItem(brainEditState.itemId);
    if (!found) return;
    const { item } = found;

    clearBrainEditErrors();

    // Mirrors saveBrainAddModal — user picks start + end dates; the monthly
    // distribution comes from the inclusive month span (implicit 'monthly').
    const name   = (document.getElementById('brainEditName').value || '').trim() || '(ระบุ)';
    const start  = document.getElementById('brainEditStart').value;
    const endVal = document.getElementById('brainEditEnd').value;
    const total  = parseFloat((document.getElementById('brainEditTotal').value || '').replace(/,/g, ''));

    let ok = true;
    if (!start)  { showBrainEditErr('brainEditErrStart', 'กรุณาเลือกวันเริ่มสัญญา');  ok = false; }
    if (!endVal) { showBrainEditErr('brainEditErrEnd',   'กรุณาเลือกวันสิ้นสุดสัญญา'); ok = false; }
    if (start && endVal && new Date(endVal) < new Date(start)) {
        showBrainEditErr('brainEditErrEnd', 'วันสิ้นสุดสัญญาต้องอยู่หลังวันเริ่มสัญญา'); ok = false;
    }
    // Closed-period guard mirrors saveBrainAddModal — Y0 month 1-6 blocked.
    if (start) {
        const y0 = currentFiscalYear() - 1;
        const minStart = new Date(`${y0}-07-01`);
        if (new Date(start) < minStart) {
            showBrainEditErr('brainEditErrStart',
                `วันเริ่มสัญญาต้องไม่เร็วกว่า 01/07/${y0} (เดือน 1-6 ปิดงวดแล้ว)`);
            ok = false;
        }
    }
    if (!total || isNaN(total) || total <= 0) {
        showBrainEditErr('brainEditErrTotal', 'จำนวนเงินต้องมากกว่า 0'); ok = false;
    }
    if (!ok) return;

    const startDate  = new Date(start);
    const endDate    = new Date(endVal);
    const startMonth = startDate.getMonth() + 1;
    const startYear  = startDate.getFullYear();
    const endMonth   = endDate.getMonth() + 1;
    const endYear    = endDate.getFullYear();
    if (endYear > 2029) {
        showBrainEditErr('brainEditErrEnd', 'วันสิ้นสุดสัญญาเกินช่วงปีงบ (ถึง ธ.ค. 2029)'); return;
    }

    const dur     = (endYear - startYear) * 12 + (endMonth - startMonth) + 1;
    const pattern = 'monthly';

    // Recompute the distribution, carrying forward any existing actual / f0
    // (like the asset edit carries `actual`).
    const newMonths = computeBrainMonths({ pattern, startMonth, startYear, dur, total });
    for (let m = 1; m <= 12; m++) {
        const prev = item.months && item.months[m];
        if (prev) {
            newMonths[m].actual = parseFloat(prev.actual) || 0;
            newMonths[m].f0     = parseFloat(prev.f0) || 0;
        }
    }

    item.name           = name;
    item.forecastBudget = total;
    item.meta = {
        start: start,
        end: computeBrainEndDate({ pattern, startMonth, startYear, dur }),
        endRaw: endVal,
        duration: dur,
        durationUnit: 'month',
        years: dur,
        total: total,
        pattern: pattern
    };
    item.months = newMonths;

    closeBrainEditModal();
    initBrainTable();
    hideEmptyBrainSubtotals();
    brainContractTypes.forEach(c => c.items.forEach(it => recalcBrainItem(it.id, c.id)));
    syncBrainToMainGrid();
}

// Monotonic counter + timestamp — NOT Math.random(): a random 1000-9999 pool has no
// collision check, and two distinct items sharing an id makes openBrainEditModal()/
// brainDeleteItem() (which look up purely by id) silently operate on the wrong item.
let _brainItemIdSeq = 0;
function genBrainItemId() {
    _brainItemIdSeq += 1;
    return `IT-ITEM-${Date.now()}-${_brainItemIdSeq}`;
}

function fillBrainContractTypeOptions(selectedId, elId) {
    const el = document.getElementById(elId || 'brainAddContractType');
    if (!el) return;

    // Start with an unselected placeholder (like the asset modal) so the user
    // must actively choose; only mark a real option when selectedId is given.
    el.innerHTML = '<option value="">— เลือกหมวด —</option>';

    brainContractTypes.forEach(ct => {
        const opt = document.createElement('option');
        opt.value = ct.id;
        opt.textContent = ct.name;
        if (selectedId && ct.id === selectedId) opt.selected = true;
        el.appendChild(opt);
    });
}


// ── BRAIN PAYMENT DISTRIBUTION — pure helpers (shared by the Add + Edit modals) ──
// Distribute `total` across the 12-month × 4-year (f0..f3) grid by pattern.
// f0=2026 (filing), f1=2027 (FY), f2=2028, f3=2029. Rounding drift is pushed into
// the LAST filled cell so each column's sum equals `total` exactly. Pure: no DOM.
function computeBrainMonths({ pattern, startMonth, startYear, dur, total }) {
    const FILING_YEAR = 2026;                              // = fiscalYear - 1
    const fieldFor = (year) => `f${year - FILING_YEAR}`;   // 2027→f1, 2028→f2, 2029→f3
    const round2   = (x) => Math.round(x * 100) / 100;
    const months   = {};
    for (let m = 1; m <= 12; m++) months[m] = { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };

    if (pattern === 'once') {
        months[startMonth][fieldFor(startYear)] = total;
    } else if (pattern === 'yearly') {
        const per = round2(total / dur);
        for (let k = 0; k < dur; k++) months[startMonth][fieldFor(startYear + k)] = per;
        months[startMonth][fieldFor(startYear + dur - 1)] = round2(total - per * (dur - 1));
    } else { // monthly — `dur` consecutive months from the start month, rolling across years
        const per = round2(total / dur);
        let y = startYear, mo = startMonth, lastM = startMonth, lastY = startYear;
        for (let i = 0; i < dur; i++) {
            months[mo][fieldFor(y)] = per;
            lastM = mo; lastY = y;
            mo++; if (mo > 12) { mo = 1; y++; }
        }
        months[lastM][fieldFor(lastY)] = round2(total - per * (dur - 1));
    }
    return months;
}

// Last-installment date as dd/MM/yyyy = last calendar day of the last-installment
// month. new Date(y, m, 0) → day 0 of the next month = last day of month m (m is
// 1-based here, so it points one month ahead, landing on the last intended day).
function computeBrainEndDate({ pattern, startMonth, startYear, dur }) {
    let lastY = startYear, lastM = startMonth;
    if (pattern === 'yearly')       { lastY = startYear + dur - 1; lastM = startMonth; }
    else if (pattern === 'monthly') { for (let i = 1; i < dur; i++) { lastM++; if (lastM > 12) { lastM = 1; lastY++; } } }
    // once → single month at the start
    const lastDay = new Date(lastY, lastM, 0).getDate();
    const pad = (n) => String(n).padStart(2, '0');
    return `${pad(lastDay)}/${pad(lastM)}/${lastY}`;
}

// Digits only, max 2 chars — blocks dots, decimals, letters, sign.
function sanitizeBrainDuration(el) {
    if (el) el.value = (el.value || '').replace(/\D/g, '').slice(0, 2);
}


// Live preview of the payment distribution + last-payment date. Mirrors the
// asset preBudgetModal pbPreview pill. Shows once start+pattern+years are set;
// the per-installment amount appears once a positive total is entered.
// Live preview for the modal identified by `scope` ('Add' | 'Edit' — default
// 'Add'). Writes brain${scope}End (dd/MM/yyyy via computeBrainEndDate) and
// brain${scope}PreviewText; shows once start+pattern(+duration) are set.
function updateBrainPaymentPreview(scope) {
    scope = scope || 'Add';
    const preview  = document.getElementById(`brain${scope}Preview`);
    const text     = document.getElementById(`brain${scope}PreviewText`);
    const startVal = document.getElementById(`brain${scope}Start`)?.value;
    const total    = parseFloat((document.getElementById(`brain${scope}Total`)?.value || '').replace(/,/g, ''));

    // Detect new (start+end date range) UI vs legacy (pattern + years).
    // The Add modal no longer has #brain{Add}Pattern; the Edit modal
    // still does. If pattern element is absent we take the new code path.
    const patternEl = document.getElementById(`brain${scope}Pattern`);
    if (!patternEl) {
        const endVal = document.getElementById(`brain${scope}End`)?.value;
        if (!startVal || !endVal) {
            if (preview) preview.style.display = 'none';
            return;
        }
        const startDate = new Date(startVal);
        const endDate   = new Date(endVal);
        if (endDate < startDate) {
            if (preview) preview.style.display = 'none';
            return;
        }
        const dur = (endDate.getFullYear() - startDate.getFullYear()) * 12
                  + (endDate.getMonth() - startDate.getMonth()) + 1;
        if (text) {
            let label = `รายเดือน · ${dur} งวด`;
            if (!isNaN(total) && total > 0) label += ` · งวดละ ${fmt.format(total / dur)}`;
            text.textContent = label;
        }
        if (preview) preview.style.display = 'flex';
        return;
    }

    // ── Legacy pattern + years path (Edit modal) ──
    const endEl    = document.getElementById(`brain${scope}End`);
    const pattern  = patternEl.value;
    const needsDur = pattern === 'monthly' || pattern === 'yearly';
    let   dur      = parseInt(document.getElementById(`brain${scope}Years`)?.value, 10);

    if (!startVal || !pattern || (needsDur && (!dur || isNaN(dur)))) {
        if (preview) preview.style.display = 'none';
        if (endEl) endEl.value = '';
        return;
    }
    if (pattern === 'once') dur = 1;

    const startDate  = new Date(startVal);
    const startMonth = startDate.getMonth() + 1;   // 1..12
    const startYear  = startDate.getFullYear();

    // Out-of-range duration (free-form input) → don't render a misleading
    // installment / end date; hide the preview until it's valid.
    if (needsDur) {
        const max = (pattern === 'monthly')
            ? (2029 - startYear) * 12 + (13 - startMonth)
            : (2029 - startYear + 1);
        if (dur > max) {
            if (endEl) endEl.value = '';
            if (preview) preview.style.display = 'none';
            return;
        }
    }

    if (endEl) endEl.value = computeBrainEndDate({ pattern, startMonth, startYear, dur });

    if (text) {
        let label;
        if (pattern === 'once') {
            label = `จ่ายครั้งเดียว ณ ${months[startMonth - 1]} ${startYear}`;
        } else if (pattern === 'yearly') {
            label = `รายปี · ${dur} งวด ณ ${months[startMonth - 1]}`;
            if (!isNaN(total) && total > 0) label += ` · งวดละ ${fmt.format(total / dur)}`;
        } else { // monthly
            label = `รายเดือน · ${dur} งวด`;
            if (!isNaN(total) && total > 0) label += ` · งวดละ ${fmt.format(total / dur)}`;
        }
        text.textContent = label;
    }
    if (preview) preview.style.display = 'flex';
}


// ── INIT ──────────────────────────────────────────────────────
function initWizard() {
    groups = buildGroupsFromAccountMaster(window._accountMaster || []);
    accountsFlat = groups.flatMap(g => g.accounts);
    initTable();
}

// ── EDIT MODE INIT ────────────────────────────────────────────
// Reads window._editPayload (injected by Edit.cshtml) and pre-populates
// Step 1 fields so the user sees the existing request values on load.
function initEditMode() {
    const p = window._editPayload;
    if (!p || !p.requestId) return;

    // ── Edit lock lifecycle — heartbeat while this page is open, release on
    // unload/submit. Guards the slot (dept/FY/type/project) against a concurrent
    // editor (see IEditLockService). No-ops if the slot fields aren't all present.
    if (p.mapId && p.fiscalYear && p.budgetType) {
        const lockSlot = {
            mapId:       p.mapId,
            fiscalYear:  p.fiscalYear,
            budgetType:  p.budgetType,
            projectCode: p.projectCode ?? null,
        };
        let lockHeartbeatTimer = setInterval(function () {
            fetch(window.apiUrl('api/budget/lock/heartbeat'), {
                method:  'POST',
                headers: { 'Content-Type': 'application/json' },
                body:    JSON.stringify(lockSlot),
            }).catch(() => {});   // best-effort — a missed beat just risks losing the lock at TTL
        }, LOCK_HEARTBEAT_MS);

        window.addEventListener('beforeunload', function () {
            if (lockHeartbeatTimer) clearInterval(lockHeartbeatTimer);
            var blob = new Blob([JSON.stringify(lockSlot)], { type: 'application/json' });
            navigator.sendBeacon(window.apiUrl('api/budget/lock/release'), blob);
        });

        // Exposed so saveBudget() can release early on a successful Submit — see there.
        window._releaseEditLock = function () {
            if (lockHeartbeatTimer) { clearInterval(lockHeartbeatTimer); lockHeartbeatTimer = null; }
            return fetch(window.apiUrl('api/budget/lock/release'), {
                method:  'POST',
                headers: { 'Content-Type': 'application/json' },
                body:    JSON.stringify(lockSlot),
            }).catch(() => {});
        };
    }

    // ── Pre-fill Step 1 fields ────────────────────────────────
    const deptEl     = document.getElementById('f-dept');
    const fyEl       = document.getElementById('f-fy');
    const notesEl    = document.getElementById('f-notes');
    const projCodeEl = document.getElementById('f-project-code');
    if (fyEl)       fyEl.value       = String(p.fiscalYear);
    if (deptEl)     deptEl.value     = String(p.mapId);
    if (notesEl)    notesEl.value    = p.notes ?? '';
    if (projCodeEl) projCodeEl.value = p.projectCode ?? (p.budgetType === 'BAU' ? 'BAU' : '');

    // Set BAU / Project segment button
    document.querySelectorAll('.seg-btn').forEach(btn => {
        btn.classList.toggle('active', btn.textContent.trim() === p.budgetType);
    });

    // Show/hide project field
    const projRow = document.getElementById('projectRow');
    if (projRow) projRow.style.display = p.budgetType === 'BAU' ? 'none' : '';

    // ── Disable Step 1 fields (except Notes / Purpose) ───────
    ['f-fy', 'f-dept', 'f-proj'].forEach(id => {
        const el = document.getElementById(id);
        if (!el) return;
        el.disabled        = true;
        el.style.opacity   = '0.55';
        el.style.cursor    = 'not-allowed';
    });

    // Disable seg-btn clicks
    document.querySelectorAll('.seg-btn').forEach(btn => {
        btn.disabled       = true;
        btn.style.cursor   = 'default';
        btn.style.opacity  = '0.7';
    });

    // Disable project search icon/button if present
    document.querySelectorAll('#projectRow button, #projectRow .search-btn')
        .forEach(b => { b.disabled = true; });

    // ── Change footer button labels (Post Budget removed) ──────
    // Submission moved to the bulk "Send to Account" flow on Budget Overview;
    // Edit only saves the changes.
    const _editLabel = '<i class="fa-solid fa-floppy-disk" aria-hidden="true"></i> บันทึกการแก้ไข';
    const btnDraft = document.getElementById('btnSaveDraft');
    if (btnDraft) btnDraft.innerHTML = _editLabel;
    const btnDraftStep2 = document.getElementById('btnSaveDraftStep2');
    if (btnDraftStep2) btnDraftStep2.innerHTML = _editLabel;

    // ── Skip Step 1 → present as 2 steps, then open the grid ───
    enterTwoStepLayout();
    setTimeout(() => goStep(2), 150);
}

// ── CREATE-FROM-OVERVIEW PREFILL ──────────────────────────────
// When the user clicks "สร้างงบประมาณ" on a Waiting row in Budget Overview, the
// dept / FY / type / project are already chosen and arrive as query params. In that
// case Step 1 (Setup) is redundant: hide it, pre-fill the hidden Step-1 fields that
// drive the grid + read-only header, collapse the stepper to two steps (Budget Input
// → 1, Summary → 2), and jump straight to the grid.
// No params → ordinary Create (Step 1 shown). Edit mode wins (handled by initEditMode).
// Returns the prefill params when this is an overview "สร้างงบประมาณ" deep-link, else null.
// (No params → ordinary Create with Step 1; Edit mode is owned by initEditMode.)
function overviewPrefillParams() {
    if (window._editPayload && window._editPayload.requestId) return null;
    const p     = new URLSearchParams(window.location.search);
    const mapId = p.get('mapId'), fy = p.get('fy'), type = p.get('type');
    if (!mapId || !fy || !type) return null;
    return {
        mapId, fy, type,
        projectCode: p.get('projectCode') || '',
        projectName: p.get('projectName') || '',
    };
}

function initOverviewPrefill() {
    const pf = overviewPrefillParams();
    if (!pf) return;
    const { mapId, fy, type, projectCode, projectName } = pf;
    const isBau = type.trim().toUpperCase() === 'BAU';

    // Pre-fill the (now hidden) Step-1 fields. goStep(2) keys its grid load off
    // f-dept / f-project-code / f-fy, and showStep2Header reads them for the header.
    const deptEl = document.getElementById('f-dept');
    const fyEl   = document.getElementById('f-fy');
    const codeEl = document.getElementById('f-project-code');
    if (deptEl) deptEl.value = String(mapId);
    if (fyEl)   fyEl.value   = String(fy);
    if (codeEl) codeEl.value = isBau ? 'BAU' : projectCode;
    document.querySelectorAll('.seg-btn').forEach(b =>
        b.classList.toggle('active', b.textContent.trim().toUpperCase() === type.trim().toUpperCase()));

    // Inject the chosen project as the selected #f-proj option so the Step-2 header
    // can show its name (showStep2Header reads option:checked dataset.name).
    if (!isBau && projectCode) {
        const projEl = document.getElementById('f-proj');
        if (projEl) {
            const opt = document.createElement('option');
            opt.value          = projectCode;
            opt.textContent    = projectName || projectCode;
            opt.dataset.name   = projectName || projectCode;
            opt.selected       = true;
            projEl.appendChild(opt);
        }
    }

    // Skip Step 1 → present as 2 steps (hide Setup + Back, collapse the stepper).
    enterTwoStepLayout();

    // Open the grid immediately (no setTimeout). goStep(2) flips page1→page2 synchronously in
    // its forEach, so the old Setup page never flashes before the Budget Input grid appears.
    goStep(2);
}

// Hide Step 1 (Setup) and present the wizard as 2 steps — shared by Edit mode and the
// overview-prefill flow (both skip Setup and open straight on the Budget Input grid).
function enterTwoStepLayout() {
    document.getElementById('page1')?.classList.remove('active');
    document.getElementById('page2')?.classList.add('active');
    // No Step 1 to return to (Edit / overview-prefill open straight on the grid). Repurpose
    // the "Back" button to exit to the Budget Overview via btSmartBack() instead of hiding
    // it, so the user isn't stranded on the grid with no way back.
    const back = document.getElementById('btnBackStep1');
    if (back) {
        back.onclick   = function () { btSmartBack(); };   // overrides the inline goStep(1)
        back.innerHTML = '<i class="fa-solid fa-arrow-left" aria-hidden="true"></i> ย้อนกลับ';
        back.style.display = '';
    }
    collapseStepperToTwo();
}

// Hide the "Setup" step and renumber the remaining two on page2/page3's static steppers.
// With Setup gone, the two survivors keep flex:1 and drift to opposite edges with a very long
// connector — so center them with a short fixed line for a tighter 2-step look.
function collapseStepperToTwo() {
    ['page2', 'page3'].forEach(pid => {
        const page = document.getElementById(pid);
        if (!page) return;
        const stepper = page.querySelector('.stepper');
        const items = page.querySelectorAll('.stepper .step-item');
        const lines = page.querySelectorAll('.stepper .step-line');
        if (items[0]) items[0].style.display = 'none';   // hide "Setup"
        if (lines[0]) lines[0].style.display = 'none';   // hide its connector
        // Tighten the 2-step layout: center, shrink items to content, short connector.
        if (stepper)  stepper.style.justifyContent = 'center';
        if (items[1]) items[1].style.flex = '0 0 auto';
        if (items[2]) items[2].style.flex = '0 0 auto';
        if (lines[1]) { lines[1].style.flex = '0 0 auto'; lines[1].style.width = '140px'; }
        const c1 = items[1] && items[1].querySelector('.step-circle');
        const c2 = items[2] && items[2].querySelector('.step-circle');
        // Keep a done (✓) circle as-is; only relabel the numbered ones.
        if (c1 && !c1.querySelector('i')) c1.textContent = '1';   // Budget Input → 1
        if (c2 && !c2.querySelector('i')) c2.textContent = '2';   // Summary → 2
    });
}

// ── LOAD EDIT LINES ───────────────────────────────────────────
// Fetches the saved detail lines for the current request and overlays
// their forecast amounts onto the already-rendered Step 2 grid.
async function loadEditLines() {
    const p = window._editPayload;
    if (!p || !p.requestId) return;
    const guid = p.requestGuid;
    if (!guid) return;

    // Panel-driven codes are handled in Pass 2/3 — skip them in main-grid Pass 1
    const panelCodes = new Set([BRAIN_ACCOUNT_CODE, ...ASSET_ACCOUNT_CODES]);

    try {
        const res = await fetch(window.apiUrl(`api/budget/request-lines/${guid}`));
        if (!res.ok) return;
        const lines = await res.json();

        // ── Pass 1: write OPEX lines to main grid (skip panel-driven accounts) ──
        for (const line of lines) {
            if (panelCodes.has(line.accountCode)) continue;   // handled in Pass 2/3
            const accId = `acc_${line.accountCode}`;
            const mi    = line.periodMonth - 1;
            const row   = document.querySelector(
                `tr.month-row[data-parent="${accId}"][data-month-index="${mi}"]`
            );
            if (!row) continue;

            const clsMap = { 0: '.field-forecast', 1: '.field-Y1', 2: '.field-Y2', 3: '.field-Y3' };
            const cls = clsMap[line.forecastType];
            if (!cls) continue;

            const inp = row.querySelector(cls);
            if (inp && !inp.disabled) {
                inp.value = cellValue(line.forecastAmount);
                // A saved value is real data, not an inherited suggestion. Clear the flag
                // so collectWizardPayload persists it (keeps a no-op re-save a true no-op).
                inp.classList.remove('inherited-inp');
                inp.title = '';
            }
        }

        // ── Pass 2: overlay saved amounts onto asset panel items ─────────────
        // Group saved lines by accountCode for asset accounts
        const savedByAcc = {};
        for (const line of lines) {
            if (!ASSET_ACCOUNT_CODES.has(line.accountCode)) continue;
            if (!savedByAcc[line.accountCode]) savedByAcc[line.accountCode] = [];
            savedByAcc[line.accountCode].push(line);
        }

        let assetPanelDirty = false;
        for (const [accCode, accLines] of Object.entries(savedByAcc)) {
            const g = assetGroups.find(x => x.accountCode === accCode);
            if (!g) continue;

            // Snapshot Oracle-origin item IDs before loadEditLines creates any new items.
            // After all lines are applied, items not in this set are REQUEST_DETAIL-only (NEW tier).
            const oracleIds = new Set(g.items.map(i => i.id));

            // ITEM_SEQ-aware reload: saved lines may carry ITEM_SEQ (new format) so items that
            // share a name (e.g. several "(ระบุ)") stay distinct. Legacy rows (no seq) keep the
            // old name-based matching.
            const hasSeq = accLines.some(l => (l.itemSeq ?? 0) > 0);

            // If Oracle returned no ASSETDETAIL rows (new Draft, no approved history), g.items is
            // empty. For legacy data, rebuild from unique itemNames; the seq path builds items in
            // the match loop below (so duplicate names aren't collapsed).
            if (!hasSeq && g.items.length === 0) {
                const uniqueNames = [...new Set(accLines.map(l => l.itemName).filter(n => n))];
                if (uniqueNames.length === 0) {
                    // Old aggregated format — create one placeholder item
                    g.items.push({ id: genAssetItemId(), name: '(ระบุ)', lifespan: null, locked: false, months: {} });
                } else {
                    for (const n of uniqueNames) {
                        g.items.push({ id: genAssetItemId(), name: n, lifespan: null, locked: false, months: {} });
                    }
                }
            }

            // Zero forecast for ALL items in this group (keep Oracle actuals)
            g.items.forEach(item => {
                for (let m = 1; m <= 12; m++) {
                    const mm = item.months[m] ?? { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
                    mm.f0 = 0; mm.f1 = 0; mm.f2 = 0; mm.f3 = 0;
                    item.months[m] = mm;
                }
            });

            // Resolve each saved line to its item: by ITEM_SEQ when present (claim an Oracle item
            // once by name, else create a fresh item so duplicates don't collapse); by name for
            // legacy (no-seq) rows, falling back to the first item.
            const _claimedA = new Set();
            const _bySeqA   = new Map();
            const resolveAssetItem = (line) => {
                const seq = line.itemSeq ?? 0;
                if (seq > 0) {
                    let it = _bySeqA.get(seq);
                    if (it) return it;
                    it = g.items.find(x => x.seq === seq && !_claimedA.has(x))
                      || (line.itemName ? g.items.find(x => x.name === line.itemName && x.seq == null && !_claimedA.has(x)) : null);
                    if (!it) {
                        it = { id: genAssetItemId(), name: line.itemName || '(ระบุ)', seq, lifespan: null, locked: false, months: {} };
                        for (let m = 1; m <= 12; m++) it.months[m] = { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
                        g.items.push(it);
                    }
                    it.seq = seq; _claimedA.add(it); _bySeqA.set(seq, it);
                    return it;
                }
                return (line.itemName ? g.items.find(x => x.name === line.itemName) : null) || g.items[0];
            };

            for (const line of accLines) {
                const item = resolveAssetItem(line);
                if (!item) continue;
                if (line.qty > 0) item.qty = line.qty;
                if (line.durationY != null) item.lifespan = line.durationY;
                if (line.goLiveDate) {
                    item.goLiveByFt = item.goLiveByFt || {};
                    item.goLiveByFt[line.forecastType] = String(line.goLiveDate).slice(0, 10);
                }
                const mm = item.months[line.periodMonth]
                    ?? { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
                if      (line.forecastType === 0) mm.f0 = line.forecastAmount;
                else if (line.forecastType === 1) mm.f1 = line.forecastAmount;
                else if (line.forecastType === 2) mm.f2 = line.forecastAmount;
                else if (line.forecastType === 3) mm.f3 = line.forecastAmount;
                item.months[line.periodMonth] = mm;
            }
            // Tag items created by REQUEST_DETAIL (not Oracle-origin) as fully editable (NEW tier).
            g.items.forEach(it => { if (!oracleIds.has(it.id)) it.userAdded = true; });
            assetPanelDirty = true;
        }

        // Re-render asset table if any asset amounts were updated
        if (assetPanelDirty) {
            initAssetTable();
            assetGroups.forEach(g => {
                g.items.forEach(item => recalcAssetItem(item.id, g.accountCode));
            });
        }

        // ── Pass 3: overlay saved amounts onto brain panel items ─────────────
        const brainLines = lines.filter(l => l.accountCode === BRAIN_ACCOUNT_CODE);
        if (brainLines.length > 0) {
            // Snapshot Oracle-origin brain item IDs before loadEditLines creates any new items.
            const oracleBrainIds = new Set(brainContractTypes.flatMap(ct => ct.items).map(i => i.id));

            // Zero all brain items first
            brainContractTypes.forEach(ct => {
                ct.items.forEach(item => {
                    for (let m = 1; m <= 12; m++) {
                        const mm = item.months[m] ?? { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
                        mm.f0 = 0; mm.f1 = 0; mm.f2 = 0; mm.f3 = 0;
                        item.months[m] = mm;
                    }
                });
            });

            // All brain items flattened
            const allBrainItems = brainContractTypes.flatMap(ct => ct.items);

            // ITEM_SEQ-aware: resolve by seq when present (claim an Oracle item once by name, else
            // create in its CONTRACT_TYPE group) so duplicate-named items (e.g. several "(ระบุ)")
            // stay distinct. Legacy rows (no seq) keep the old name-based behaviour.
            const _claimedB = new Set();
            const _bySeqB   = new Map();
            const pickCt = (line) =>
                (line.contractType ? brainContractTypes.find(ct => ct.name === line.contractType) : null)
                || (brainContractTypes.length > 0 ? brainContractTypes[0] : null);
            const resolveBrainItem = (line) => {
                const seq = line.itemSeq ?? 0;
                if (seq > 0) {
                    let it = _bySeqB.get(seq);
                    if (it) return it;
                    it = allBrainItems.find(x => x.seq === seq && !_claimedB.has(x))
                      || (line.itemName ? allBrainItems.find(x => x.name === line.itemName && x.seq == null && !_claimedB.has(x)) : null);
                    if (!it) {
                        const targetCt = pickCt(line);
                        if (targetCt) {
                            it = { id: genBrainItemId(), name: line.itemName || '(ระบุ)', seq, months: {}, meta: { start: null, end: null, years: null, total: null } };
                            targetCt.items.push(it);
                            allBrainItems.push(it);
                        }
                    }
                    if (it) { it.seq = seq; _claimedB.add(it); _bySeqB.set(seq, it); }
                    return it;
                }
                // legacy (no seq): match by name, create in CONTRACT_TYPE group if missing
                let it = line.itemName ? allBrainItems.find(x => x.name === line.itemName) : null;
                if (!it && line.itemName) {
                    const targetCt = pickCt(line);
                    if (targetCt) {
                        it = { id: genBrainItemId(), name: line.itemName, months: {}, meta: { start: null, end: null, years: null, total: null } };
                        targetCt.items.push(it);
                        allBrainItems.push(it);
                    }
                }
                if (!it && allBrainItems.length > 0) it = allBrainItems[0];
                return it;
            };

            for (const line of brainLines) {
                const item = resolveBrainItem(line);
                if (!item) continue;
                if (line.qty > 0) item.qty = line.qty;
                const mm = item.months[line.periodMonth]
                    ?? { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
                if      (line.forecastType === 0) mm.f0 = line.forecastAmount;
                else if (line.forecastType === 1) mm.f1 = line.forecastAmount;
                else if (line.forecastType === 2) mm.f2 = line.forecastAmount;
                else if (line.forecastType === 3) mm.f3 = line.forecastAmount;
                item.months[line.periodMonth] = mm;
            }
            // Tag items created by REQUEST_DETAIL (not Oracle-origin) as fully editable (NEW tier).
            allBrainItems.forEach(it => { if (!oracleBrainIds.has(it.id)) it.userAdded = true; });

            // Re-render brain panel DOM from Oracle-loaded data, then sync to main grid.
            // Must NOT call syncBrainInputsToData() here — that reads the DOM (still showing
            // zeros from the pre-loadEditLines initBrainTable) and would overwrite the just-loaded
            // memory values. Pattern mirrors the asset panel refresh above.
            initBrainTable();
            if (typeof hideEmptyBrainSubtotals === 'function') hideEmptyBrainSubtotals();
            brainContractTypes.forEach(c => c.items.forEach(i => recalcBrainItem(i.id, c.id)));
        }

        recalc();
    } catch (err) {
        console.error('loadEditLines error:', err);
    }
}

document.addEventListener('DOMContentLoaded', async () => {
    // Edit mode OR overview-prefill deep-link → skip Step 1 up-front (before the async
    // account-master load below) so the old Setup page never shows while data loads.
    if (overviewPrefillParams() || (window._editPayload && window._editPayload.requestId)) {
        enterTwoStepLayout();
    }

    // Full-page overlay covers the entire viewport (sidebar + navbar + main)
    // so the user can't click Next / Send / Add Asset / etc. before the
    // initial data is ready. Ref-counted so the nested _loadAndPopulateGrid
    // call inside initOverviewPrefill stacks cleanly.
    if (typeof window.btShowPageLoading === 'function')
        window.btShowPageLoading('กำลังโหลดข้อมูล...');

    try {
        await loadAccountMaster(window._editPayload?.mapId ?? null);
        initWizard();
        initEditMode();   // pre-populate Step 1 fields when editing an existing request
        await initOverviewPrefill();   // skip Step 1 + prefill when arriving from a Budget Overview "สร้างงบประมาณ" row
        syncNextBtn();
    } catch (e) {
        console.error('wizard init error', e);
    } finally {
        if (typeof window.btHidePageLoading === 'function')
            window.btHidePageLoading();
    }

    // Wire dept change → reload projects for the currently active budget type
    const deptEl = document.getElementById('f-dept');
    if (deptEl) {
        deptEl.addEventListener('change', () => {
            const activeType = document.querySelector('.seg-btn.active')?.textContent?.trim() ?? 'BAU';
            loadProjects(deptEl.value, activeType, currentFiscalYear());
        });
    }

    // Mirror project selection into hidden f-project-code + update summary panel
    const projEl = document.getElementById('f-proj');
    if (projEl) {
        projEl.addEventListener('change', () => {
            const codeEl = document.getElementById('f-project-code');
            if (codeEl) codeEl.value = projEl.value;
            updateSummaryProject(projEl.selectedOptions[0]?.text ?? '—');
            syncNextBtn();
        });
    }

    // Wire fiscal-year change → re-fetch projects for current dept + type
    const fyEl = document.getElementById('f-fy');
    if (fyEl) {
        fyEl.addEventListener('change', () => {
            const deptVal = document.getElementById('f-dept')?.value ?? '';
            const activeType = document.querySelector('.seg-btn.active')?.textContent?.trim() ?? 'BAU';
            loadProjects(deptVal, activeType, currentFiscalYear());
        });
    }

    // Brain filter inputs
    document.getElementById('brainFilterSearch')
        ?.addEventListener('input', applyBrainFilters);
    document.querySelectorAll('input[name="brainFilterType"]')
        .forEach(r => r.addEventListener('change', applyBrainFilters));

    // Asset filter inputs
    document.getElementById('assetFilterSearch')
        ?.addEventListener('input', applyAssetFilters);
    document.querySelectorAll('input[name="assetFilterAccount"]')
        .forEach(r => r.addEventListener('change', applyAssetFilters));

    // Wire Step 3 save button — Draft only (Post Budget removed; submission is via
    // the bulk "Send to Account" flow on Budget Overview). The Step 2 footer
    // also exposes a secondary Save-as-Draft button (#btnSaveDraftStep2) so
    // the user can save mid-edit without navigating to Step 3 first; it
    // dispatches the same `saveBudget('Draft')` handler.
    document.getElementById('btnSaveDraft')
        ?.addEventListener('click', () => saveBudget(btDraftStatus()));
    document.getElementById('btnSaveDraftStep2')
        ?.addEventListener('click', () => saveBudget(btDraftStatus()));

    // ── Step 1: check for existing request when key fields change ──
    document.getElementById('f-dept')
        ?.addEventListener('change', checkBudgetExists);
    document.getElementById('f-fy')
        ?.addEventListener('change', checkBudgetExists);
    document.getElementById('f-proj')
        ?.addEventListener('change', checkBudgetExists);
    document.querySelectorAll('.seg-btn')
        .forEach(btn => btn.addEventListener('click',
            () => setTimeout(checkBudgetExists, 50)));

    // Autosave Phase 1 — wire all input listeners after the DOM is ready.
    if (typeof btAutosaveSetupListeners === 'function') {
        btAutosaveSetupListeners();
    }
});






























































// ══════════════════════════════════════════════════════════════════════════
// SUB-ROW MODAL MODULE (2026-06-22)
// Brain/Asset Add+Edit modals now hold N sub-rows under one parent
// (CT+name for brain; accountCode+name for asset). Each sub-row → its own
// REQUEST_DETAIL.ITEM_SEQ + ITEM_QTY. Backwards compatible: qty=1 produces
// identical wire numbers to the pre-refactor single-item flow.
// ══════════════════════════════════════════════════════════════════════════

window._btSubRowState = window._btSubRowState || {};

const BT_ASSET_DURATION = {
    '10604001': [5, 6, 7, 8, 9, 10],
    '10605001': [5, 6, 7, 8, 9, 10],
    '10606001': [3, 4, 5],
    '10607001': [5, 6, 7, 8, 9, 10],
    '10608001': [10],
    '10701001': [3, 4, 5, 6, 7, 8, 9, 10],
};

function btNewSubRowId() {
    return 'sr_' + Date.now() + '_' + Math.floor(Math.random() * 1e6);
}

function btBlankSubRow(kind, isForecast) {
    return {
        id: btNewSubRowId(),
        kind: kind,
        isForecast: !!isForecast,
        startDate: '',
        endDate: '',
        durationYears: '',
        perUnit: 0,
        qty: 1,
        total: 0,
        errors: {},
    };
}

function btComputeAssetEnd(startISO, years) {
    if (!startISO || !years) return '';
    const s = new Date(startISO);
    if (isNaN(s.getTime())) return '';
    const e = new Date(s.getFullYear() + parseInt(years, 10), s.getMonth(), s.getDate());
    e.setDate(e.getDate() - 1);
    const pad = n => String(n).padStart(2, '0');
    return `${e.getFullYear()}-${pad(e.getMonth() + 1)}-${pad(e.getDate())}`;
}

// Convert ISO YYYY-MM-DD to display dd/mm/yyyy. The underlying row.endDate stays ISO.
function btFmtDateDisplay(iso) {
    if (!iso) return '';
    const m = String(iso).match(/^(\d{4})-(\d{2})-(\d{2})$/);
    return m ? `${m[3]}/${m[2]}/${m[1]}` : String(iso);
}

function btRecalcSubRow(row) {
    const pu = parseFloat(String(row.perUnit || '').replace(/,/g, '')) || 0;
    const q  = parseInt(String(row.qty || '1'), 10) || 1;
    row.total = pu * q;
    if (row.kind === 'asset' && !row.isForecast) {
        row.endDate = btComputeAssetEnd(row.startDate, parseInt(row.durationYears, 10));
    }
}

function btValidateSubRow(row, fy, opts) {
    opts = opts || {};
    const errs = {};
    if (!row.isForecast) {
        if (!row.startDate) errs.startDate = 'กรุณาเลือกวันเริ่ม';
        if (row.kind === 'brain') {
            if (!row.endDate) errs.endDate = 'กรุณาเลือกวันสิ้นสุด';
            else if (row.startDate && new Date(row.endDate) < new Date(row.startDate)) {
                errs.endDate = 'วันสิ้นสุดต้องไม่ก่อนวันเริ่ม';
            }
        }
        if (row.kind === 'asset') {
            const cat = opts.assetCategoryCode;
            if (!row.durationYears) errs.durationYears = 'กรุณาเลือกระยะเวลา';
            else if (cat && BT_ASSET_DURATION[cat] && !BT_ASSET_DURATION[cat].includes(parseInt(row.durationYears, 10))) {
                errs.durationYears = `ระยะเวลาไม่อยู่ในช่วงที่อนุญาตของหมวด ${cat}`;
            }
        }
        if (row.startDate) {
            const minStart = new Date(`${fy}-01-01`);
            if (!isNaN(minStart.getTime()) && new Date(row.startDate) < minStart) {
                errs.startDate = `วันเริ่ม Budget ต้องไม่เร็วกว่า 01/01/${fy}`;
            }
        }
        if (row.endDate && new Date(row.endDate) < new Date(`${fy}-01-01`)) {
            errs.endDate = `วันสิ้นสุด Budget ต้องไม่เร็วกว่า 01/01/${fy}`;
        }
        // Budget rows: amount and qty must be positive.
        const pu = parseFloat(String(row.perUnit || '').replace(/,/g, '')) || 0;
        if (pu <= 0) errs.perUnit = 'จำนวนเงินต้องมากกว่า 0';
        const q = parseInt(String(row.qty || '0'), 10) || 0;
        if (q <= 0) errs.qty = 'จำนวนต้องมากกว่า 0';
    } else {
        // Forecast single row: amount ≥ 0 (0 = no-op, clears f0); dates required only when amount > 0.
        const pu = parseFloat(String(row.perUnit || '').replace(/,/g, '')) || 0;
        if (pu < 0) {
            errs.perUnit = 'จำนวนเงินต้องไม่ติดลบ';
        } else if (pu > 0) {
            const fcMinDate = new Date(`${fy - 1}-07-01`);
            const fcMaxDate = new Date(`${fy - 1}-12-31`);
            const y0 = fy - 1;
            if (!row.startDate) {
                errs.startDate = 'กรุณาเลือกวันเริ่ม';
            } else {
                const sd = new Date(row.startDate);
                if (sd < fcMinDate) errs.startDate = `วันเริ่ม Forecast ต้องไม่เร็วกว่า 01/07/${y0}`;
                else if (sd > fcMaxDate) errs.startDate = `วันที่ Forecast ต้องไม่เกิน 31/12/${y0}`;
            }
            if (!row.endDate) {
                errs.endDate = 'กรุณาเลือกวันสิ้นสุด';
            } else if (new Date(row.endDate) > fcMaxDate) {
                errs.endDate = `วันที่ Forecast ต้องไม่เกิน 31/12/${y0}`;
            }
            if (row.startDate && row.endDate && !errs.endDate && new Date(row.endDate) < new Date(row.startDate)) {
                errs.endDate = 'วันสิ้นสุดต้องไม่ก่อนวันเริ่ม';
            }
        }
    }
    row.errors = errs;
    return Object.keys(errs).length === 0;
}

function btDurationOptions(catCode, selected) {
    const list = BT_ASSET_DURATION[catCode] || [];
    const opts = ['<option value="">— เลือก —</option>'];
    const sel = parseInt(selected, 10);
    for (const y of list) {
        opts.push(`<option value="${y}"${sel === y ? ' selected' : ''}>${y} ปี</option>`);
    }
    return opts.join('');
}

function btFmtCell(v) {
    const n = parseFloat(v) || 0;
    return n > 0 ? formatNumberInput(n) : '0.00';
}

function btRenderSubRows(modalId, kind, isForecast) {
    const state = window._btSubRowState[modalId];
    if (!state) return;
    const bodyId = isForecast ? `${modalId}ForecastBody` : `${modalId}SubRowBody`;
    const body = document.getElementById(bodyId);
    if (!body) return;
    const rows = state.subRows.filter(r => !!r.isForecast === !!isForecast);
    if (rows.length === 0) {
        const colspan = kind === 'asset' ? (isForecast ? 3 : 7) : 6;
        const emptyMsg = isForecast ? 'ยังไม่มีข้อมูล Forecast' : 'ยังไม่มีรายการ — กด "+ เพิ่มรายการ" เพื่อเริ่ม';
        body.innerHTML = `<tr class="pb-subrow-empty"><td colspan="${colspan}" style="text-align:center;color:var(--muted,#888);padding:16px">${emptyMsg}</td></tr>`;
        return;
    }
    const errCls = (row, field) => row.errors && row.errors[field] ? ' pb-cell-err' : '';
    const errMsg = (row, field) => row.errors && row.errors[field]
        ? `<div class="pb-cell-err-msg">${escHtml(row.errors[field])}</div>` : '';
    const fy = currentFiscalYear();
    const fcMin = `${fy - 1}-07-01`, fcMax = `${fy - 1}-12-31`, budMin = `${fy}-01-01`;
    // All rows in a single render call share the same isForecast value (filtered above).
    const dateAttrs = isForecast ? `min="${fcMin}" max="${fcMax}"` : `min="${budMin}"`;
    let html = '';
    for (const row of rows) {
        if (kind === 'brain') {
            // Forecast rows have no action buttons; budget rows have Duplicate + Delete.
            const actionsCell = row.isForecast
                ? `<td></td>`
                : `<td><button type="button" class="pb-sr-dup" data-subrow-id="${row.id}" title="คัดลอกรายการ" aria-label="คัดลอกรายการ"><i class="fa-solid fa-copy"></i></button><button type="button" class="pb-sr-del" data-subrow-id="${row.id}" aria-label="ลบ"><i class="fa-solid fa-trash"></i></button></td>`;
            html += `<tr data-subrow-id="${row.id}">
                <td><input type="date" class="form-input pb-sr-input${errCls(row, 'startDate')}" data-field="startDate" value="${row.startDate || ''}" ${dateAttrs} />${errMsg(row, 'startDate')}</td>
                <td><input type="date" class="form-input pb-sr-input${errCls(row, 'endDate')}" data-field="endDate" value="${row.endDate || ''}" ${dateAttrs} />${errMsg(row, 'endDate')}</td>
                <td><input type="text" inputmode="decimal" class="form-input pb-sr-input${errCls(row, 'perUnit')}" data-field="perUnit" value="${row.perUnit ? formatNumberInput(row.perUnit) : ''}" placeholder="0.00" />${errMsg(row, 'perUnit')}</td>
                <td><input type="number" min="1" step="1" class="form-input pb-sr-input pb-sr-qty${errCls(row, 'qty')}" data-field="qty" value="${row.qty || 1}" />${errMsg(row, 'qty')}</td>
                <td class="pb-sr-total">${btFmtCell(row.total)}</td>
                ${actionsCell}
            </tr>`;
        } else {
            const catCode = (state.parentInfo && state.parentInfo.categoryCode) || '';
            if (row.isForecast) {
                // Asset forecast: 3 columns only — start | end | per-month amount.
                html += `<tr data-subrow-id="${row.id}">
                <td><input type="date" class="form-input pb-sr-input${errCls(row, 'startDate')}" data-field="startDate" value="${row.startDate || ''}" min="${fcMin}" max="${fcMax}" />${errMsg(row, 'startDate')}</td>
                <td><input type="date" class="form-input pb-sr-input${errCls(row, 'endDate')}" data-field="endDate" value="${row.endDate || ''}" min="${fcMin}" max="${fcMax}" />${errMsg(row, 'endDate')}</td>
                <td><input type="text" inputmode="decimal" class="form-input pb-sr-input${errCls(row, 'perUnit')}" data-field="perUnit" value="${row.perUnit ? formatNumberInput(row.perUnit) : ''}" placeholder="0.00" />${errMsg(row, 'perUnit')}</td>
            </tr>`;
            } else {
                // Asset budget: start date + duration select → computed วันสิ้นสุด (unchanged).
                html += `<tr data-subrow-id="${row.id}">
                <td><input type="date" class="form-input pb-sr-input${errCls(row, 'startDate')}" data-field="startDate" value="${row.startDate || ''}" min="${budMin}" />${errMsg(row, 'startDate')}</td>
                <td><select class="form-input pb-sr-input${errCls(row, 'durationYears')}" data-field="durationYears">${btDurationOptions(catCode, row.durationYears)}</select>${errMsg(row, 'durationYears')}</td>
                <td class="pb-sr-end">${row.endDate ? btFmtDateDisplay(row.endDate) : '—'}</td>
                <td><input type="text" inputmode="decimal" class="form-input pb-sr-input${errCls(row, 'perUnit')}" data-field="perUnit" value="${row.perUnit ? formatNumberInput(row.perUnit) : ''}" placeholder="0.00" />${errMsg(row, 'perUnit')}</td>
                <td><input type="number" min="1" step="1" class="form-input pb-sr-input pb-sr-qty${errCls(row, 'qty')}" data-field="qty" value="${row.qty || 1}" />${errMsg(row, 'qty')}</td>
                <td class="pb-sr-total">${btFmtCell(row.total)}</td>
                <td><button type="button" class="pb-sr-dup" data-subrow-id="${row.id}" title="คัดลอกรายการ" aria-label="คัดลอกรายการ"><i class="fa-solid fa-copy"></i></button><button type="button" class="pb-sr-del" data-subrow-id="${row.id}" aria-label="ลบ"><i class="fa-solid fa-trash"></i></button></td>
            </tr>`;
            }
        }
    }
    body.innerHTML = html;
    // Convert the freshly-rendered date inputs to flatpickr dd/mm/yyyy pickers.
    // btInitDateInputs is defined in _Layout.cshtml and guards against double-init.
    if (typeof window.btInitDateInputs === 'function') window.btInitDateInputs(body);
}

function btWireSubRowTables(modalId, kind) {
    const ids = [`${modalId}SubRowTable`, `${modalId}ForecastTable`];
    for (const tid of ids) {
        const tbl = document.getElementById(tid);
        if (!tbl || tbl._btWired) continue;
        tbl._btWired = true;
        tbl.addEventListener('input', (ev) => {
            const inp = ev.target.closest('.pb-sr-input');
            if (!inp) return;
            // flatpickr copies the source input's class list to its altInput; the altInput
            // does NOT carry data-field. Skip altInput keystrokes — flatpickr fires a
            // 'change' on the original input (with ISO value) once the date is confirmed.
            if (!inp.dataset.field) return;
            const tr = inp.closest('tr[data-subrow-id]');
            if (!tr) return;
            const subRowId = tr.dataset.subrowId;
            const field = inp.dataset.field;
            const state = window._btSubRowState[modalId];
            if (!state) return;
            const row = state.subRows.find(r => r.id === subRowId);
            if (!row) return;
            row[field] = inp.value;
            if (field === 'perUnit') formatBudgetInputLive(inp);
            btRecalcSubRow(row);
            const totalCell = tr.querySelector('.pb-sr-total');
            if (totalCell) totalCell.textContent = btFmtCell(row.total);
            const endCell = tr.querySelector('.pb-sr-end');
            if (endCell) endCell.textContent = row.endDate ? btFmtDateDisplay(row.endDate) : '—';
        });
        tbl.addEventListener('change', (ev) => {
            const inp = ev.target.closest('.pb-sr-input');
            if (!inp) return;
            const field = inp.dataset.field;
            // Handle durationYears (select) + startDate/endDate (flatpickr fires 'change'
            // on the original input with an ISO value after the user picks or types a date).
            if (field !== 'durationYears' && field !== 'startDate' && field !== 'endDate') return;
            const tr = inp.closest('tr[data-subrow-id]');
            if (!tr) return;
            const state = window._btSubRowState[modalId];
            if (!state) return;
            const row = state.subRows.find(r => r.id === tr.dataset.subrowId);
            if (!row) return;
            if (field === 'durationYears') row.durationYears = inp.value;
            if (field === 'startDate')     row.startDate     = inp.value;
            if (field === 'endDate')       row.endDate       = inp.value;
            btRecalcSubRow(row);
            const totalCell = tr.querySelector('.pb-sr-total');
            if (totalCell) totalCell.textContent = btFmtCell(row.total);
            const endCell = tr.querySelector('.pb-sr-end');
            if (endCell) endCell.textContent = row.endDate ? btFmtDateDisplay(row.endDate) : '—';
        });
        tbl.addEventListener('click', (ev) => {
            const dupBtn = ev.target.closest('.pb-sr-dup');
            if (dupBtn) { btDuplicateSubRow(modalId, kind, dupBtn.dataset.subrowId); return; }
            const btn = ev.target.closest('.pb-sr-del');
            if (!btn) return;
            btDeleteSubRow(modalId, kind, btn.dataset.subrowId);
        });
    }
    const sections = document.querySelectorAll(`[data-bt-modal="${modalId}"]`);
    sections.forEach(sec => {
        const btn = sec.querySelector('.pb-add-subrow');
        if (!btn || btn._btWired) return;
        btn._btWired = true;
        const isForecast = btn.dataset.btSection === 'forecast';
        btn.addEventListener('click', () => btAddSubRow(modalId, kind, isForecast));
    });
}

function btAddSubRow(modalId, kind, isForecast) {
    const state = window._btSubRowState[modalId];
    if (!state) return;
    state.subRows.push(btBlankSubRow(kind, isForecast));
    btRenderSubRows(modalId, kind, isForecast);
}

function btDeleteSubRow(modalId, kind, subRowId) {
    const state = window._btSubRowState[modalId];
    if (!state) return;
    const row = state.subRows.find(r => r.id === subRowId);
    if (!row) return;
    const isForecast = !!row.isForecast;
    state.subRows = state.subRows.filter(r => r.id !== subRowId);
    btRenderSubRows(modalId, kind, isForecast);
}

function btDuplicateSubRow(modalId, kind, subRowId) {
    const state = window._btSubRowState[modalId];
    if (!state) return;
    const idx = state.subRows.findIndex(r => r.id === subRowId);
    if (idx < 0) return;
    const src  = state.subRows[idx];
    const copy = { ...src, id: btNewSubRowId(), sourceItemId: null, errors: {} };
    state.subRows.splice(idx + 1, 0, copy);
    btRenderSubRows(modalId, kind, !!copy.isForecast);
}

function btInitSubRowState(modalId, parentInfo, subRows) {
    window._btSubRowState[modalId] = {
        parentInfo: parentInfo || {},
        subRows: subRows || [],
    };
}

function btSyncSubRowsFromDom(modalId) {
    const state = window._btSubRowState[modalId];
    if (!state) return;
    ['SubRowBody', 'ForecastBody'].forEach(suffix => {
        const body = document.getElementById(modalId + suffix);
        if (!body) return;
        body.querySelectorAll('tr[data-subrow-id]').forEach(tr => {
            const row = state.subRows.find(r => r.id === tr.dataset.subrowId);
            if (!row) return;
            tr.querySelectorAll('.pb-sr-input[data-field]').forEach(inp => {
                let val = inp.value;
                const fp = inp._flatpickr;
                if (fp && fp.selectedDates && fp.selectedDates.length) {
                    val = fp.formatDate(fp.selectedDates[0], 'Y-m-d');
                }
                row[inp.dataset.field] = val;
            });
            if (typeof btRecalcSubRow === 'function') btRecalcSubRow(row);
        });
    });
}

function btValidateAllSubRows(modalId, fy, opts) {
    const state = window._btSubRowState[modalId];
    if (!state) return { ok: true, errors: [] };
    const errors = [];
    let ok = true;
    state.subRows.forEach((row, i) => {
        if (row.isForecast) return; // forecast handled by 6-month grid — no date validation
        if (!btValidateSubRow(row, fy, opts)) {
            ok = false;
            Object.values(row.errors).forEach(m =>
                errors.push(`แถวที่ ${i + 1}: ${m}`));
        }
    });
    return { ok, errors };
}

function btComputeMonthsFromRange(startISO, endISO, total, fy) {
    const round2 = (x) => Math.round(x * 100) / 100;
    const months = {};
    for (let m = 1; m <= 12; m++) months[m] = { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
    if (!startISO || !endISO || !(total > 0)) return months;

    const parse = (iso) => { const [y, m, d] = String(iso).slice(0, 10).split('-').map(Number); return { y, m, d }; };
    const daysInMonth = (y, m) => new Date(y, m, 0).getDate();

    // Calc-only adjustment: +1 day on start, −1 day on end.
    const s = parse(startISO), e = parse(endISO);
    s.d += 1; if (s.d > daysInMonth(s.y, s.m)) { s.d = 1; s.m++; if (s.m > 12) { s.m = 1; s.y++; } }
    e.d -= 1; if (e.d < 1) { e.m--; if (e.m < 1) { e.m = 12; e.y--; } e.d = daysInMonth(e.y, e.m); }
    if (e.y < s.y || (e.y === s.y && (e.m < s.m || (e.m === s.m && e.d < s.d)))) return months;

    // In-window (f0..f3) cells with day-weight, chronological.
    const cells = [];
    let y = s.y, m = s.m;
    while (y < e.y || (y === e.y && m <= e.m)) {
        const dim     = daysInMonth(y, m);
        const fromDay = (y === s.y && m === s.m) ? s.d : 1;
        const toDay   = (y === e.y && m === e.m) ? e.d : dim;
        const ft = y - (fy - 1);
        if (ft >= 0 && ft <= 3 && months[m]) cells.push({ m, ft, weight: (toDay - fromDay + 1) / dim });
        m++; if (m > 12) { m = 1; y++; }
    }

    const totalWeight = cells.reduce((acc, c) => acc + c.weight, 0);
    if (totalWeight <= 0) return months;
    const R = total / totalWeight;   // amount per FULL month (weight 1)

    // Group by ft (= year / f-column). Same-ft cells are contiguous (cells are chronological).
    const groups = [];
    for (const c of cells) {
        if (!groups.length || groups[groups.length - 1].ft !== c.ft) groups.push({ ft: c.ft, cells: [] });
        groups[groups.length - 1].cells.push(c);
    }

    // Per-year balance: each year = round2(R × Σweights); LAST year absorbs the contract drift.
    // Within a year, the year's LAST month absorbs that year's drift → no cross-year leak.
    let yearRunning = 0;
    groups.forEach((g, gi) => {
        const groupWeight = g.cells.reduce((a, c) => a + c.weight, 0);
        const groupTotal  = (gi === groups.length - 1) ? round2(total - yearRunning)
                                                       : round2(R * groupWeight);
        yearRunning += groupTotal;
        let monthRunning = 0;
        g.cells.forEach((c, ci) => {
            const amt = (ci === g.cells.length - 1) ? round2(groupTotal - monthRunning)
                                                    : round2(R * c.weight);
            months[c.m][`f${c.ft}`] += amt;
            monthRunning += amt;
        });
    });
    return months;
}

// Recover a sub-row's ORIGINAL entered dates from its saved per-month amounts.
// cells = [{ year, month, amount }] chronological. Full middle months carry rate R (= max amount);
// first/last are day-prorated → days = round(amount/R × daysInMonth). ≥3 months needed to know R;
// fewer → month boundaries. Then undo the +1/−1 the calc applied.
function btBackcalcRangeFromCells(cells) {
    const pad = (n) => String(n).padStart(2, '0');
    const dim = (y, m) => new Date(y, m, 0).getDate();   // m = 1..12
    if (!cells.length) return { startISO: '', endISO: '' };
    const first = cells[0], last = cells[cells.length - 1];

    if (cells.length < 3) {   // can't recover R → whole-month boundaries (no +1/−1 undo)
        return {
            startISO: `${first.year}-${pad(first.month)}-01`,
            endISO:   `${last.year}-${pad(last.month)}-${pad(dim(last.year, last.month))}`,
        };
    }
    const R = Math.max(...cells.map(c => c.amount));     // full months = R (last-cell drift is negligible)
    const dF = dim(first.year, first.month), dL = dim(last.year, last.month);
    const clamp = (d, hi) => Math.min(Math.max(d, 1), hi);
    const firstDays = clamp(Math.round((first.amount / R) * dF), dF);
    const lastDays  = clamp(Math.round((last.amount  / R) * dL), dL);
    // effective endpoints → undo +1(start)/−1(end) → original dates (Date math rolls months/years)
    const addDays = (y, m, d, k) => { const t = new Date(y, m - 1, d + k); return { y: t.getFullYear(), m: t.getMonth() + 1, d: t.getDate() }; };
    const o0 = addDays(first.year, first.month, dF - firstDays + 1, -1);
    const o1 = addDays(last.year,  last.month,  lastDays,          +1);
    return { startISO: `${o0.y}-${pad(o0.m)}-${pad(o0.d)}`, endISO: `${o1.y}-${pad(o1.m)}-${pad(o1.d)}` };
}

// ── Brain Edit ────────────────────────────────────────────────────

/* ── Name combobox (Stage 2) ─────────────────────────────────────────── */

/* Module-level: close all open name lists on outside click or Escape. */
document.addEventListener('click', function (e) {
    if (!e.target.closest('.bt-namebox')) {
        document.querySelectorAll('.bt-namebox-list:not([hidden])').forEach(function (l) { l.hidden = true; });
    }
});
document.addEventListener('keydown', function (e) {
    if (e.key === 'Escape') {
        document.querySelectorAll('.bt-namebox-list:not([hidden])').forEach(function (l) { l.hidden = true; });
    }
});

/* Build the dropdown list of distinct names for the current category in modalId.
   modalId = 'assetEdit' | 'brainEdit' */
function btBuildNameList(modalId) {
    const listEl = document.getElementById(modalId + 'NameList');
    if (!listEl) return;
    listEl.innerHTML = '';

    const state = window._btSubRowState && window._btSubRowState[modalId];
    const names = [];

    if (modalId === 'assetEdit') {
        const acct = (state && state.parentInfo && state.parentInfo.accountCode)
                  || (document.getElementById('assetEditCategory') && document.getElementById('assetEditCategory').value)
                  || '';
        const grp = assetGroups.find(function (g) { return g.accountCode === acct; });
        if (grp) {
            const seen = new Set();
            grp.items.forEach(function (it) {
                if (!seen.has(it.name)) { seen.add(it.name); names.push({ name: it.name, itemId: it.id }); }
            });
        }
    } else {
        const ctId = (state && state.parentInfo && state.parentInfo.ctId)
                  || (document.getElementById('brainEditContractType') && document.getElementById('brainEditContractType').value)
                  || '';
        const ct = brainContractTypes.find(function (c) { return c.id === ctId; });
        if (ct) {
            const seen = new Set();
            ct.items.forEach(function (it) {
                if (!seen.has(it.name)) { seen.add(it.name); names.push({ name: it.name, itemId: it.id }); }
            });
        }
    }

    names.forEach(function (entry) {
        const li = document.createElement('li');
        li.setAttribute('role', 'option');
        li.dataset.itemId = entry.itemId;
        li.textContent = entry.name;
        listEl.appendChild(li);
    });

    const liNew = document.createElement('li');
    liNew.setAttribute('role', 'option');
    liNew.dataset.new = '1';
    liNew.textContent = '(ระบุ)';
    listEl.appendChild(liNew);
}

/* Wire the name combobox for modalId once (idempotent — guarded by data-btNameboxWired). */
function btWireNameCombobox(modalId) {
    const nameInp = document.getElementById(modalId + 'Name');
    const listEl  = document.getElementById(modalId + 'NameList');
    if (!nameInp || !listEl) return;
    if (nameInp.dataset.btNameboxWired) return;
    nameInp.dataset.btNameboxWired = '1';

    const box = nameInp.closest('.bt-namebox');
    const caret = box && box.querySelector('.bt-namebox-caret');

    function showList() {
        btBuildNameList(modalId);
        listEl.hidden = false;
    }

    if (caret) {
        caret.addEventListener('click', function (e) { e.stopPropagation(); showList(); });
    }
    nameInp.addEventListener('focus', showList);

    nameInp.addEventListener('input', function () {
        if (nameInp.readOnly) return;
        const q = nameInp.value.toLowerCase();
        listEl.querySelectorAll('li:not([data-new])').forEach(function (li) {
            li.style.display = li.textContent.toLowerCase().includes(q) ? '' : 'none';
        });
        if (listEl.hidden) showList();
    });

    listEl.addEventListener('click', function (e) {
        const li = e.target.closest('li');
        if (!li) return;
        listEl.hidden = true;
        if (li.dataset.itemId) {
            if (modalId === 'assetEdit') window.openAssetEditModal(li.dataset.itemId);
            else window.openBrainEditModal(li.dataset.itemId);
        } else if (li.dataset.new === '1') {
            const curState = window._btSubRowState && window._btSubRowState[modalId];
            const savedAcct = curState && curState.parentInfo && curState.parentInfo.accountCode || '';
            const savedCtId = curState && curState.parentInfo && curState.parentInfo.ctId || '';
            if (modalId === 'assetEdit') {
                window.openAssetAddNew();
                if (savedAcct) {
                    const sel = document.getElementById('assetEditCategory');
                    if (sel) sel.value = savedAcct;
                    const ns = window._btSubRowState && window._btSubRowState['assetEdit'];
                    if (ns) { ns.parentInfo.accountCode = savedAcct; ns.parentInfo.categoryCode = savedAcct; }
                    btApplyForecastGate('assetEdit', getAssetAnnualBudget(savedAcct));
                    btBuildNameList('assetEdit');
                    if (typeof btRenderSubRows === 'function') btRenderSubRows('assetEdit', 'asset', false);
                }
            } else {
                window.openBrainAddViaEdit();
                if (savedCtId) {
                    const sel = document.getElementById('brainEditContractType');
                    if (sel) sel.value = savedCtId;
                    const ns = window._btSubRowState && window._btSubRowState['brainEdit'];
                    if (ns) ns.parentInfo.ctId = savedCtId;
                    btApplyForecastGate('brainEdit', 0);
                    btBuildNameList('brainEdit');
                    if (typeof btRenderSubRows === 'function') btRenderSubRows('brainEdit', 'brain', false);
                }
            }
            const ni = document.getElementById(modalId + 'Name');
            if (ni) ni.value = '';
        }
    });
}

/* Shared Y0-budget gate for both Brain and Asset edit modals.
   Disables/enables all inputs in the Forecast body and shows/hides the hint. */
const _BT_FC_MONTHS = ['ก.ค.', 'ส.ค.', 'ก.ย.', 'ต.ค.', 'พ.ย.', 'ธ.ค.'];

function btRenderForecastGrid(modalId, f0ByMonth, opts) {
    const container = document.getElementById(modalId + 'ForecastGrid');
    if (!container) return;
    let cellsHtml = '';
    for (let i = 0; i < 6; i++) {
        const m = 7 + i;
        const v = parseFloat((f0ByMonth && f0ByMonth[m]) || 0) || 0;
        const label = _BT_FC_MONTHS[i];
        const filled = v > 0;
        const valStr = filled ? (typeof formatNumberInput === 'function' ? formatNumberInput(v) : v.toFixed(2)) : '';
        const accentStyle = filled
            ? 'border-color:var(--border-accent,#001866);background:var(--bg-accent,#eef1fb);color:var(--text-accent,#001866);font-weight:500;'
            : '';
        const labelStyle = filled ? 'color:var(--text-accent,#001866);font-weight:500;' : 'color:var(--muted,#888);';
        cellsHtml += '<div style="display:flex;flex-direction:column;align-items:center;gap:4px">' +
            '<span style="font-size:11px;' + labelStyle + '">' + label + '</span>' +
            '<input type="text" inputmode="decimal" data-fc-month="' + m + '" class="form-input bt-fc-month-inp"' +
            ' style="width:100%;text-align:right;' + accentStyle + '" value="' + valStr + '" placeholder="0" /></div>';
    }
    container.innerHTML =
        '<p class="pb-fc-hint" style="font-size:12px;color:var(--muted,#888);margin:0 0 10px">กรอกเฉพาะเดือนที่มี (ก.ค.–ธ.ค.) เว้นว่างถ้าไม่มี</p>' +
        '<div style="display:grid;grid-template-columns:repeat(6,1fr);gap:10px">' + cellsHtml + '</div>' +
        '<div style="display:flex;justify-content:space-between;align-items:center;margin-top:14px;padding-top:12px;border-top:1px solid var(--border,#e5e7eb)">' +
        '<span style="font-size:14px;color:var(--text-secondary,#667)">รวม</span>' +
        '<span id="' + modalId + 'FcGridTotal" style="font-size:18px;font-weight:500;color:var(--primary,#001866)">0.00</span>' +
        '</div>';
    container.querySelectorAll('.bt-fc-month-inp').forEach(function (inp) {
        inp.addEventListener('input', function () {
            formatBudgetInputLive(this);
            _btUpdateFcTotal(modalId);
        });
        inp.addEventListener('blur', function () {
            const raw = parseFloat(this.value.replace(/,/g, '')) || 0;
            this.value = raw > 0 ? (typeof formatNumberInput === 'function' ? formatNumberInput(raw) : raw.toFixed(2)) : '';
            const wasFilled = raw > 0;
            if (wasFilled) {
                this.style.borderColor = 'var(--border-accent,#001866)';
                this.style.background  = 'var(--bg-accent,#eef1fb)';
                this.style.color       = 'var(--text-accent,#001866)';
                this.style.fontWeight  = '500';
                const lbl = this.closest('div') && this.closest('div').querySelector('span');
                if (lbl) { lbl.style.color = 'var(--text-accent,#001866)'; lbl.style.fontWeight = '500'; }
            } else {
                this.style.borderColor = '';
                this.style.background  = '';
                this.style.color       = '';
                this.style.fontWeight  = '';
                const lbl = this.closest('div') && this.closest('div').querySelector('span');
                if (lbl) { lbl.style.color = 'var(--muted,#888)'; lbl.style.fontWeight = ''; }
            }
        });
        inp.addEventListener('focus', function () {
            const raw = parseFloat(this.value.replace(/,/g, '')) || 0;
            this.value = raw > 0 ? String(raw) : '';
        });
    });
    _btUpdateFcTotal(modalId);

    const head = container.closest('.pb-section')?.querySelector('.pb-subrow-head');
    if (head) {
        // .pb-section-title has class-level flex:1 (shared with the Budget section's
        // add-button header) — that alone pushes any sibling to the far right regardless
        // of the sibling's own margin. Neutralize it here (inline, this instance only) so
        // the badge's margin-right:auto is what pushes the gate message right instead.
        const titleEl = head.querySelector('.pb-section-title');
        if (titleEl) { titleEl.style.flex = '0 0 auto'; titleEl.style.lineHeight = '1'; titleEl.style.margin = '0'; }
        let b = head.querySelector('.pb-fc-year-badge');
        if (!b) {
            b = document.createElement('span');
            b.className = 'pb-fc-year-badge';
            b.style.cssText = 'margin-left:8px;margin-right:auto;font-size:12px;font-weight:500;line-height:1;background:var(--bg-accent,#eef1fb);color:var(--text-accent,#001866);padding:3px 10px;border-radius:6px;';
            head.appendChild(b);
        }
        const curYear = (opts && opts.fy ? opts.fy : currentFiscalYear()) - 1;   // ค.ศ. (CE) — matches the Budget matrix years
        b.textContent = 'ปีปัจจุบัน ' + curYear;
    }
}

function _btUpdateFcTotal(modalId) {
    const container = document.getElementById(modalId + 'ForecastGrid');
    if (!container) return;
    let total = 0;
    container.querySelectorAll('.bt-fc-month-inp').forEach(function (inp) {
        total += parseFloat(inp.value.replace(/,/g, '')) || 0;
    });
    const span = document.getElementById(modalId + 'FcGridTotal');
    if (span) span.textContent = (typeof formatNumberInput === 'function' ? formatNumberInput(total) : total.toFixed(2)) || '0.00';
}

function btApplyForecastGate(modalId, y0Budget) {
    // Y0-budget gate removed — Forecast is enterable regardless of current-year budget.
    // y0Budget is kept as a parameter so existing call sites don't need to change.
    const enabled = true;
    const fcGrid = document.getElementById(modalId + 'ForecastGrid');
    if (fcGrid) {
        fcGrid.querySelectorAll('input').forEach(function (el) { el.disabled = !enabled; });
        const fcHint = fcGrid.querySelector('.pb-fc-hint');
        if (fcHint) fcHint.style.display = enabled ? '' : 'none';
    }
    const fSec = document.getElementById(modalId + 'ForecastSection');
    const hintId = modalId + 'FcHint';
    let hint = document.getElementById(hintId);
    if (!hint && fSec) {
        hint = document.createElement('p');
        hint.id = hintId;
        // margin:0 + line-height:1 — this now lives inside .pb-subrow-head's flex row
        // (appended below), not below it as a standalone line; a stray top margin here
        // would push it off the row's vertical center relative to the title/badge.
        hint.style.cssText = 'font-size:.8rem;color:var(--danger,#c00);margin:0;line-height:1;';
        hint.textContent = 'ไม่มีงบประมาณปีปัจจุบัน — กรอก Forecast ไม่ได้';
        const fcHead = fSec.querySelector('.pb-subrow-head');
        if (fcHead) fcHead.appendChild(hint);
    }
    if (hint) hint.style.display = enabled ? 'none' : '';
}

/* ── Asset Budget matrix (Phase 1) ────────────────────────────────────────
   12 months x 3 budget years (fy / fy+1 / fy+2 → item.months[m].f1/f2/f3).
   Direct entry only — no distribution, no date ranges, no negative amounts
   (same numeric filter as the Forecast grid — see formatBudgetInputLive).
   Renders against a single item (the one the modal was opened for). Go-live
   dates are persisted per FT in ITEM_GO_LIVE_DATE (item.goLiveByFt in memory);
   each is constrained to its own budget year. */
const _BT_AM_MONTHS = ['มกราคม', 'กุมภาพันธ์', 'มีนาคม', 'เมษายน', 'พฤษภาคม', 'มิถุนายน',
                        'กรกฎาคม', 'สิงหาคม', 'กันยายน', 'ตุลาคม', 'พฤศจิกายน', 'ธันวาคม'];

function btRenderAssetBudgetMatrix(item, opts) {
    const container = document.getElementById('assetEditBudgetMatrix');
    if (!container) return;
    const fy = (opts && opts.fy) || currentFiscalYear();
    const budgetYears = [fy, fy + 1, fy + 2];   // → f1, f2, f3 — displayed in ค.ศ. (CE), matches the Forecast badge

    const months  = (item && item.months) || {};
    const goLive  = (item && item.goLiveByFt) || {};

    const amountCell = (m, ft) => {
        const v = parseFloat((months[m] && months[m]['f' + ft]) || 0) || 0;
        const filled = v !== 0;   // negatives count as filled — only exactly 0 renders blank
        const valStr = filled ? formatNumberInput(String(v)) : '';
        return '<input type="text" inputmode="decimal" class="form-input bt-am-inp"' +
            ' data-bud-month="' + m + '" data-bud-ft="' + ft + '"' +
            ' style="width:100%;text-align:right" value="' + valStr + '" placeholder="0.00" />';
    };

    let thead = '<tr><th>เดือน</th>';
    budgetYears.forEach(y => { thead += '<th>งบประมาณ ' + y + '</th>'; });
    thead += '</tr>';

    let rows = '<tr class="bt-am-golive-row"><td style="vertical-align:middle">วันเดือนปีที่ Go-live</td>';
    for (let ft = 1; ft <= 3; ft++) {
        const iso = goLive[ft] || '';
        rows += '<td><input type="date" class="form-input bt-am-golive" data-golive-ft="' + ft + '" value="' + iso + '" />' +
            '<div id="assetGoLiveErr' + ft + '" class="pb-cell-err-msg" style="display:none"></div></td>';
    }
    rows += '</tr>';

    for (let m = 1; m <= 12; m++) {
        rows += '<tr><td>' + _BT_AM_MONTHS[m - 1] + '</td>';
        for (let ft = 1; ft <= 3; ft++) rows += '<td>' + amountCell(m, ft) + '</td>';
        rows += '</tr>';
    }

    rows += '<tr class="bt-am-total-row"><td>รวม</td>' +
        '<td id="assetEditBudgetTotalF1"></td>' +
        '<td id="assetEditBudgetTotalF2"></td>' +
        '<td id="assetEditBudgetTotalF3"></td></tr>';

    container.innerHTML =
        '<div class="pb-subrow-table-wrap"><table class="pb-subrow-table pb-subrow-table-asset">' +
        '<thead>' + thead + '</thead><tbody>' + rows + '</tbody></table></div>';

    container.querySelectorAll('.bt-am-inp').forEach(inp => {
        inp.addEventListener('input', function () {
            formatBudgetInputLive(this);
            btUpdateAssetBudgetMatrixTotals();
        });
        inp.addEventListener('blur', function () {
            const raw = parseFloat(this.value.replace(/,/g, '')) || 0;
            this.value = raw !== 0 ? formatNumberInput(String(raw)) : '';
        });
        inp.addEventListener('focus', function () {
            const raw = parseFloat(this.value.replace(/,/g, '')) || 0;
            this.value = raw !== 0 ? String(raw) : '';
        });
    });

    btUpdateAssetBudgetMatrixTotals();

    // Go-live inputs become the app's flatpickr dd/mm/yyyy pickers, matching every other
    // date field. Only touches type="date" elements — amount inputs are type="text".
    if (typeof window.btInitDateInputs === 'function') window.btInitDateInputs(container);

    // Soft-validate each go-live date against its own budget year (ft → fy+(ft-1)). No hard
    // block on picking/typing any date — saveAssetEditModal is what actually blocks an
    // out-of-year save; this just gives live visual feedback (red border + inline message).
    container.querySelectorAll('[data-golive-ft]').forEach(function (inp) {
        inp.addEventListener('change', function () { btValidateAssetGoLive(container, fy); });
        inp.addEventListener('blur', function () { btValidateAssetGoLive(container, fy); });
    });
    btValidateAssetGoLive(container, fy);   // catch a stale mismatched value already on the item
}

// Each go-live column must fall within its own budget year (ft N → fyBase+(N-1)). Empty is
// valid (optional field). Returns overall validity; also updates the red-border + inline
// "ต้องอยู่ในปี …" message on each input as a side effect. Styles both the original
// (canonical-value) input and its flatpickr altInput, since altInput is the one the user
// actually sees and class/attribute changes on the source input aren't mirrored to it.
function btValidateAssetGoLive(container, fyBase) {
    let allValid = true;
    container.querySelectorAll('[data-golive-ft]').forEach(function (inp) {
        const ft = parseInt(inp.dataset.goliveFt, 10);
        const expectedYear = fyBase + (ft - 1);
        const errEl = document.getElementById('assetGoLiveErr' + ft);
        const altInp = inp._flatpickr && inp._flatpickr.altInput;

        // Go-live is REQUIRED only when this year (ft) has a budget amount.
        let ftTotal = 0;
        document.querySelectorAll('#assetEditBudgetMatrix .bt-am-inp[data-bud-ft="' + ft + '"]')
            .forEach(function (a) { ftTotal += parseFloat(String(a.value).replace(/,/g, '')) || 0; });
        const required = ftTotal > 0;

        let valid = true;
        let msg = '';
        if (inp.value) {                                   // entered → must be in its year
            const y = parseInt(String(inp.value).slice(0, 4), 10);
            valid = (y === expectedYear);
            if (!valid) msg = 'ต้องอยู่ในปี ' + expectedYear;
        } else if (required) {                             // empty but this year has budget → required
            valid = false;
            msg = 'กรุณาระบุวันที่ Go-live';
        }

        const borderColor = valid ? '' : 'var(--danger,#c00)';
        inp.style.borderColor = borderColor;
        if (altInp) altInp.style.borderColor = borderColor;
        if (errEl) {
            errEl.textContent = msg;
            errEl.style.display = valid ? 'none' : '';
        }
        if (!valid) allValid = false;
    });
    return allValid;
}

function btUpdateAssetBudgetMatrixTotals() {
    for (let ft = 1; ft <= 3; ft++) {
        let total = 0;
        document.querySelectorAll('#assetEditBudgetMatrix .bt-am-inp[data-bud-ft="' + ft + '"]').forEach(inp => {
            total += parseFloat(inp.value.replace(/,/g, '')) || 0;
        });
        const cell = document.getElementById('assetEditBudgetTotalF' + ft);
        if (cell) cell.textContent = formatNumberInput(String(total));
    }
}

window.openBrainEditModal = function (itemId) {
    let parentCt = null, parentName = null, foundBrainItem = null;
    for (const ct of brainContractTypes) {
        const found = ct.items.find(it => it.id === itemId);
        if (found) { parentCt = ct; parentName = found.name; foundBrainItem = found; break; }
    }
    if (!parentCt || parentName === null) return;
    // Restore title + disabled state in case the new-item mode changed them.
    const brainTitleEl = document.getElementById('brainEditTitle');
    if (brainTitleEl) brainTitleEl.textContent = 'แก้ไขรายการสมองกล';
    if (typeof fillBrainContractTypeOptions === 'function') fillBrainContractTypeOptions(parentCt.id, 'brainEditContractType');
    const ctSel = document.getElementById('brainEditContractType');
    if (ctSel) { ctSel.value = parentCt.id; ctSel.disabled = true; ctSel.onchange = null; }

    const forecastOnly = !foundBrainItem.userAdded;
    const nameInp = document.getElementById('brainEditName');
    if (nameInp) { nameInp.value = parentName; nameInp.readOnly = forecastOnly; }
    const budgetSec = document.getElementById('brainEditSubRowTable')?.closest('.pb-section');
    if (budgetSec) budgetSec.style.display = ''; // Always show — OLD items may add new budget rows.

    const siblings = parentCt.items.filter(it => it.name === parentName);
    const fy = currentFiscalYear();
    const pad = n => String(n).padStart(2, '0');
    const budgetRows = [];

    // Aggregate f0 by month (7–12 only) for the 6-month forecast grid.
    const f0ByMonth = {};
    for (const item of siblings) {
        if (!item.months) continue;
        for (let m = 7; m <= 12; m++) {
            const v = parseFloat((item.months[m] || {}).f0 || 0);
            if (v > 0) f0ByMonth[m] = (f0ByMonth[m] || 0) + v;
        }
    }

    // Budget rows per sibling: ONE row spanning its full range across f1/f2/f3.
    // A cross-year contract (e.g. 01/08/2027–31/12/2028) must not split into two rows.
    // Budget rows per sibling: build chronological cells across f1/f2/f3, back-calc real dates.
    const ftYear = { f1: fy, f2: fy + 1, f3: fy + 2 };
    for (const item of siblings) {
        const qty = parseInt(item.qty, 10) > 0 ? parseInt(item.qty, 10) : 1;
        const cells = [];
        let total = 0;
        for (const [fld, baseYear] of Object.entries(ftYear)) {
            for (let m = 1; m <= 12; m++) {
                const amt = parseFloat((item.months && item.months[m] && item.months[m][fld]) || 0);
                if (amt <= 0) continue;
                cells.push({ year: baseYear, month: m, amount: amt });
                total += amt;
            }
        }
        if (cells.length === 0) continue;
        const r = btBackcalcRangeFromCells(cells);
        budgetRows.push({
            id: btNewSubRowId(), kind: 'brain', isForecast: false,
            startDate: r.startISO, endDate: r.endISO,
            perUnit: qty > 0 ? total / qty : total,
            qty, total,
            sourceItemId: item.id, errors: {},
        });
    }

    // Y0 budget no longer gates Forecast entry — always enabled. brainY0Budget is still
    // computed (passed into btApplyForecastGate, which now ignores it for gating too).
    const brainY0Budget = siblings.reduce((sum, it) => sum + brainCurrentYearBudget(it), 0);
    const brainForecastEnabled = true;

    btInitSubRowState('brainEdit', { kind: 'brain', ctId: parentCt.id, parentName: parentName, forecastOnly: forecastOnly, forecastEnabled: brainForecastEnabled }, budgetRows);
    btWireSubRowTables('brainEdit', 'brain');
    const brainFSec = document.getElementById('brainEditForecastSection');
    if (brainFSec) brainFSec.style.display = '';
    btRenderSubRows('brainEdit', 'brain', false);
    btRenderForecastGrid('brainEdit', f0ByMonth, { fy: fy });

    btApplyForecastGate('brainEdit', brainY0Budget);
    btWireNameCombobox('brainEdit');
    btBuildNameList('brainEdit');

    document.getElementById('brainEditOverlay').classList.add('show');
    const m = document.getElementById('brainEditModal');
    if (m) { m.classList.add('show'); m.setAttribute('aria-hidden', 'false'); }
};

/* Open the brain EDIT modal in blank "new item" mode (Stage 1 temp entry point). */
window.openBrainAddViaEdit = function () {
    if (typeof fillBrainContractTypeOptions === 'function')
        fillBrainContractTypeOptions('', 'brainEditContractType');

    const titleEl = document.getElementById('brainEditTitle');
    if (titleEl) titleEl.textContent = 'เพิ่มรายการสมองกล';

    const ctSel = document.getElementById('brainEditContractType');
    if (ctSel) {
        ctSel.disabled = false;
        ctSel.value = '';
        ctSel.onchange = function () {
            const s = window._btSubRowState['brainEdit'];
            if (s) s.parentInfo.ctId = ctSel.value;
            btApplyForecastGate('brainEdit', 0); // new brain item → Y0 always 0
            btBuildNameList('brainEdit');
            const bNi = document.getElementById('brainEditName');
            if (bNi) bNi.value = '';
        };
    }

    const nameInp = document.getElementById('brainEditName');
    if (nameInp) { nameInp.value = ''; nameInp.readOnly = false; }

    const budgetSec = document.getElementById('brainEditSubRowTable')?.closest('.pb-section');
    if (budgetSec) budgetSec.style.display = '';

    btInitSubRowState('brainEdit', {
        kind: 'brain', ctId: '', parentName: '', forecastOnly: false, forecastEnabled: true,
    }, [btBlankSubRow('brain', false)]);

    btWireSubRowTables('brainEdit', 'brain');
    const brainFSec = document.getElementById('brainEditForecastSection');
    if (brainFSec) brainFSec.style.display = '';
    btRenderSubRows('brainEdit', 'brain', false);
    btRenderForecastGrid('brainEdit', {}, { fy: currentFiscalYear() });
    btApplyForecastGate('brainEdit', 0);
    btWireNameCombobox('brainEdit');
    btBuildNameList('brainEdit');

    document.getElementById('brainEditOverlay').classList.add('show');
    const nb = document.getElementById('brainEditModal');
    if (nb) { nb.classList.add('show'); nb.setAttribute('aria-hidden', 'false'); }
};

window.saveBrainEditModal = async function (keepOpen) {
    const state = window._btSubRowState['brainEdit'];
    if (!state) return;
    // New-item mode: ctId is '' until the user picks a contract type; fall back to DOM.
    const ctId = state.parentInfo.ctId
              || (document.getElementById('brainEditContractType')?.value || '');
    const oldName = state.parentInfo.parentName;
    const newName = (document.getElementById('brainEditName').value || '').trim() || '(ระบุ)';
    const errGlobal = document.getElementById('brainEditErrGlobal');
    if (errGlobal) { errGlobal.textContent = ''; errGlobal.style.display = 'none'; }
    if (!ctId) {
        if (errGlobal) { errGlobal.textContent = 'กรุณาเลือกหมวด'; errGlobal.style.display = 'block'; }
        return;
    }
    const ct = brainContractTypes.find(c => c.id === ctId);
    if (!ct) return;
    const fy = currentFiscalYear();
    const forecastEnabled = state.parentInfo.forecastEnabled !== false; // defensive gate from open()
    // Commit any date typed-but-not-blurred, then re-read all sub-row inputs from the DOM
    // so validation sees what the user actually entered (flatpickr 'change' can miss state).
    if (document.activeElement && typeof document.activeElement.blur === 'function') document.activeElement.blur();
    btSyncSubRowsFromDom('brainEdit');
    const v = btValidateAllSubRows('brainEdit', fy);
    if (!v.ok) {
        if (errGlobal) { errGlobal.textContent = v.errors.slice(0, 3).join(' · '); errGlobal.style.display = 'block'; }
        btRenderSubRows('brainEdit', 'brain', false);
        return;
    }
    // Read the 6-month forecast grid (months 7–12).
    const fcGridInpsBrain = document.querySelectorAll('#brainEditForecastGrid .bt-fc-month-inp');
    const fcByMonthBrain = {};
    let fcBrainTotal = 0;
    fcGridInpsBrain.forEach(function (inp) {
        const month = parseInt(inp.dataset.fcMonth, 10);
        const val   = parseFloat(inp.value.replace(/,/g, '')) || 0;
        fcByMonthBrain[month] = val;
        fcBrainTotal += val;
    });
    if (typeof window.btShowPageLoading === 'function') window.btShowPageLoading('กำลังบันทึก...');
    try {
    if (state.parentInfo.forecastOnly) {
        // OLD item: full in-place rebuild — zero ALL budget fields, then re-apply sub-rows + grid.
        const siblings = ct.items.filter(it => it.name === oldName);
        siblings.forEach(sib => {
            for (let m = 1; m <= 12; m++) {
                if (sib.months[m]) {
                    sib.months[m].f0 = 0;
                    sib.months[m].f1 = 0;
                    sib.months[m].f2 = 0;
                    sib.months[m].f3 = 0;
                }
            }
        });
        // Write f0 from grid into siblings[0].
        const fcBrainTarget = siblings[0];
        if (fcBrainTarget && forecastEnabled) {
            for (let m = 7; m <= 12; m++) {
                const v = fcByMonthBrain[m] || 0;
                if (v !== 0) {
                    if (!fcBrainTarget.months[m]) fcBrainTarget.months[m] = { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
                    fcBrainTarget.months[m].f0 = v;
                }
            }
        }
        // Re-apply budget sub-rows (f1/f2/f3 only).
        for (const sr of state.subRows) {
            const perUnit = parseFloat(String(sr.perUnit).replace(/,/g, '')) || 0;
            const qty     = parseInt(sr.qty, 10) || 1;
            const total   = perUnit * qty;
            const s = sr.startDate ? new Date(sr.startDate) : null;
            const e = sr.endDate   ? new Date(sr.endDate)   : null;
            if (!s || isNaN(s.getTime()) || !e || isNaN(e.getTime()) || total === 0) continue;
            const newMonths = btComputeMonthsFromRange(sr.startDate, sr.endDate, total, fy);
            const target = (sr.sourceItemId && siblings.find(si => si.id === sr.sourceItemId)) || siblings[0];
            if (!target) continue;
            for (let m = 1; m <= 12; m++) {
                if (!target.months[m]) target.months[m] = { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
                target.months[m].f1 += (newMonths[m]?.f1 || 0);
                target.months[m].f2 += (newMonths[m]?.f2 || 0);
                target.months[m].f3 += (newMonths[m]?.f3 || 0);
            }
        }
    } else {
        ct.items = ct.items.filter(it => it.name !== oldName);
        // Build new items from budget sub-rows.
        const newBrainItems = [];
        for (const sr of state.subRows) {
            const perUnit = parseFloat(String(sr.perUnit).replace(/,/g, '')) || 0;
            const qty     = parseInt(sr.qty, 10) || 1;
            const total   = perUnit * qty;
            const s = sr.startDate ? new Date(sr.startDate) : null;
            const e = sr.endDate   ? new Date(sr.endDate)   : null;
            if (!s || isNaN(s.getTime()) || !e || isNaN(e.getTime())) continue;
            const months = btComputeMonthsFromRange(sr.startDate, sr.endDate, total, fy);
            newBrainItems.push({
                id: (typeof genBrainItemId === 'function') ? genBrainItemId() : ('brain_' + Date.now() + '_' + Math.random()),
                ctId: ctId, name: newName, userAdded: true,
                qty: qty, perUnit: perUnit, forecastBudget: total,
                meta: { start: sr.startDate, endRaw: sr.endDate, end: sr.endDate, duration: ((e.getFullYear()-s.getFullYear())*12 + (e.getMonth()-s.getMonth()) + 1), total: total, pattern: 'monthly' },
                months: months,
            });
        }
        // Apply f0 from grid into first item (or a new item if none).
        if (forecastEnabled && fcBrainTotal > 0) {
            let fcBrainTgt = newBrainItems[0];
            if (!fcBrainTgt) {
                const fcMs = {};
                for (let m = 1; m <= 12; m++) fcMs[m] = { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
                fcBrainTgt = {
                    id: (typeof genBrainItemId === 'function') ? genBrainItemId() : ('brain_' + Date.now() + '_' + Math.random()),
                    ctId: ctId, name: newName, userAdded: true,
                    qty: 1, perUnit: fcBrainTotal, forecastBudget: fcBrainTotal,
                    meta: { start: null, endRaw: null, end: null, duration: null, total: fcBrainTotal, pattern: 'monthly' },
                    months: fcMs,
                };
                newBrainItems.push(fcBrainTgt);
            }
            for (let m = 7; m <= 12; m++) {
                const v = fcByMonthBrain[m] || 0;
                if (v !== 0) {
                    if (!fcBrainTgt.months[m]) fcBrainTgt.months[m] = { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
                    fcBrainTgt.months[m].f0 = v;
                }
            }
        }
        ct.items.push(...newBrainItems);
    }
    if (typeof initBrainTable === 'function') initBrainTable();
    if (typeof hideEmptyBrainSubtotals === 'function') hideEmptyBrainSubtotals();
    brainContractTypes.forEach(c => c.items.forEach(i => {
        if (typeof recalcBrainItem === 'function') recalcBrainItem(i.id, c.id);
    }));
    if (typeof btAutosavePerform === 'function') await btAutosavePerform();
    } finally {
        if (typeof window.btHidePageLoading === 'function') window.btHidePageLoading();
    }
    if (!keepOpen) {
        closeBrainEditModal();
        if (window.Swal) Swal.fire({ title: 'บันทึกสำเร็จ', icon: 'success', timer: 1500, showConfirmButton: false });
    } else {
        const _applyIt = brainContractTypes.find(c => c.id === ctId)?.items.find(i => i.name === newName);
        if (_applyIt && typeof openBrainEditModal === 'function') openBrainEditModal(_applyIt.id);
        showToast('บันทึกแล้ว');
    }
};

// ── Asset Edit ────────────────────────────────────────────────────
window.openAssetEditModal = function (itemId) {
    let foundItem = null, foundGroup = null;
    for (const g of assetGroups) {
        const it = g.items.find(x => x.id === itemId);
        if (it) { foundItem = it; foundGroup = g; break; }
    }
    if (!foundItem) return;
    const parentName = foundItem.name;
    // Restore title + disabled state in case the new-item mode changed them.
    const assetTitleEl = document.getElementById('assetEditTitle');
    if (assetTitleEl) assetTitleEl.textContent = 'แก้ไขรายการ Asset';
    const catSel = document.getElementById('assetEditCategory');
    if (catSel) { catSel.value = foundGroup.accountCode; catSel.disabled = true; catSel.onchange = null; }

    const forecastOnly = !foundItem.userAdded;
    const nameInp = document.getElementById('assetEditName');
    if (nameInp) { nameInp.value = parentName || ''; nameInp.readOnly = forecastOnly; }
    const budgetSec = document.getElementById('assetEditBudgetMatrix')?.closest('.pb-section');
    if (budgetSec) budgetSec.style.display = ''; // Always show — OLD items may still be edited.

    const siblings = foundGroup.items.filter(i => i.name === parentName);
    const fy = currentFiscalYear();

    // Aggregate f0 by month (7–12 only) for the 6-month forecast grid.
    const f0ByMonthAsset = {};
    for (const item of siblings) {
        if (!item.months) continue;
        for (let m = 7; m <= 12; m++) {
            const v = parseFloat((item.months[m] || {}).f0 || 0);
            if (v > 0) f0ByMonthAsset[m] = (f0ByMonthAsset[m] || 0) + v;
        }
    }

    // Y0 budget no longer gates Forecast entry — always enabled. assetY0Budget is still
    // computed (passed into btApplyForecastGate, which now ignores it for gating too).
    const assetY0Budget = parseFloat(getAssetAnnualBudget(foundGroup.accountCode)) || 0;
    const assetForecastEnabled = true;

    // itemId is tracked so save() writes the matrix back onto this exact item —
    // siblings sharing the same name are otherwise indistinguishable by name alone.
    btInitSubRowState('assetEdit', { kind: 'asset', accountCode: foundGroup.accountCode, categoryCode: foundGroup.accountCode, parentName: parentName, itemId: foundItem.id, forecastOnly: forecastOnly, forecastEnabled: assetForecastEnabled }, []);
    btWireSubRowTables('assetEdit', 'asset');
    const assetFSec = document.getElementById('assetEditForecastSection');
    if (assetFSec) assetFSec.style.display = '';
    btRenderAssetBudgetMatrix(foundItem, { fy: fy });
    btRenderForecastGrid('assetEdit', f0ByMonthAsset, { fy: fy });

    btApplyForecastGate('assetEdit', assetY0Budget);
    btWireNameCombobox('assetEdit');
    btBuildNameList('assetEdit');

    document.getElementById('assetEditOverlay').classList.add('show');
    const m = document.getElementById('assetEditModal');
    if (m) { m.classList.add('show'); m.setAttribute('aria-hidden', 'false'); }
};

/* Open the asset EDIT modal in blank "new item" mode (Stage 1 temp entry point). */
window.openAssetAddNew = function () {
    const titleEl = document.getElementById('assetEditTitle');
    if (titleEl) titleEl.textContent = 'เพิ่มรายการ Asset';

    const catSel = document.getElementById('assetEditCategory');
    if (catSel) {
        catSel.disabled = false;
        catSel.value = '';
        catSel.onchange = function () {
            const code = catSel.value;
            const s = window._btSubRowState['assetEdit'];
            if (s) { s.parentInfo.accountCode = code; s.parentInfo.categoryCode = code; }
            btApplyForecastGate('assetEdit', code ? getAssetAnnualBudget(code) : 0);
            btBuildNameList('assetEdit');
            btRenderAssetBudgetMatrix(null, { fy: currentFiscalYear() });
            const aNi = document.getElementById('assetEditName');
            if (aNi) aNi.value = '';
        };
    }

    const nameInp = document.getElementById('assetEditName');
    if (nameInp) { nameInp.value = ''; nameInp.readOnly = false; }

    const budgetSec = document.getElementById('assetEditBudgetMatrix')?.closest('.pb-section');
    if (budgetSec) budgetSec.style.display = '';

    btInitSubRowState('assetEdit', {
        kind: 'asset', accountCode: '', categoryCode: '',
        parentName: '', forecastOnly: false, forecastEnabled: true,
    }, []);

    btWireSubRowTables('assetEdit', 'asset');
    const assetFSec = document.getElementById('assetEditForecastSection');
    if (assetFSec) assetFSec.style.display = '';
    btRenderAssetBudgetMatrix(null, { fy: currentFiscalYear() });
    btRenderForecastGrid('assetEdit', {}, { fy: currentFiscalYear() });
    btApplyForecastGate('assetEdit', 0);
    btWireNameCombobox('assetEdit');
    btBuildNameList('assetEdit');

    document.getElementById('assetEditOverlay').classList.add('show');
    const na = document.getElementById('assetEditModal');
    if (na) { na.classList.add('show'); na.setAttribute('aria-hidden', 'false'); }
};

window.saveAssetEditModal = async function (keepOpen) {
    const state = window._btSubRowState['assetEdit'];
    if (!state) return;
    // New-item mode: accountCode is '' until user picks a category; fall back to DOM.
    const acct = state.parentInfo.accountCode
              || (document.getElementById('assetEditCategory')?.value || '');
    const oldName = state.parentInfo.parentName;
    const newName = (document.getElementById('assetEditName').value || '').trim() || '(ระบุ)';
    const errGlobal = document.getElementById('assetEditErrGlobal');
    if (errGlobal) { errGlobal.textContent = ''; errGlobal.style.display = 'none'; }
    if (!acct) {
        if (errGlobal) { errGlobal.textContent = 'กรุณาเลือกหมวด Asset'; errGlobal.style.display = 'block'; }
        return;
    }
    const grp = assetGroups.find(g => g.accountCode === acct);
    if (!grp) return;
    const fy = currentFiscalYear();
    // Commit any date typed-but-not-blurred (forecast-grid inputs only — the budget
    // matrix has no distribution/validation to trigger, it's read straight off the DOM below).
    if (document.activeElement && typeof document.activeElement.blur === 'function') document.activeElement.blur();
    const forecastEnabled = state.parentInfo.forecastEnabled !== false; // defensive gate from open()
    // Read the 6-month forecast grid (months 7–12).
    const fcGridInpsAsset = document.querySelectorAll('#assetEditForecastGrid .bt-fc-month-inp');
    const fcByMonthAsset = {};
    fcGridInpsAsset.forEach(function (inp) {
        const month = parseInt(inp.dataset.fcMonth, 10);
        const val   = parseFloat(inp.value.replace(/,/g, '')) || 0;
        fcByMonthAsset[month] = val;
    });
    // Read the 12x3 budget matrix (months 1–12 x f1/f2/f3) + the 3 go-live dates.
    // Direct entry — no distribution, no negative amounts.
    const budByMonthFt = {};   // budByMonthFt[m][ft] = amount
    document.querySelectorAll('#assetEditBudgetMatrix .bt-am-inp').forEach(function (inp) {
        const month = parseInt(inp.dataset.budMonth, 10);
        const ft    = parseInt(inp.dataset.budFt, 10);
        if (!budByMonthFt[month]) budByMonthFt[month] = {};
        budByMonthFt[month][ft] = parseFloat(inp.value.replace(/,/g, '')) || 0;
    });
    const goLiveByFt = {};   // keyed by ft (1/2/3); persisted to ITEM_GO_LIVE_DATE via goLiveDate on each line.
    document.querySelectorAll('#assetEditBudgetMatrix .bt-am-golive').forEach(function (inp) {
        goLiveByFt[parseInt(inp.dataset.goliveFt, 10)] = inp.value || null;
    });
    // Block save if any go-live date falls outside its own budget year (soft-validated live
    // in btRenderAssetBudgetMatrix; this is the actual enforcement point).
    const budgetMatrixEl = document.getElementById('assetEditBudgetMatrix');
    if (budgetMatrixEl && !btValidateAssetGoLive(budgetMatrixEl, fy)) {
        if (errGlobal) { errGlobal.textContent = 'กรุณาระบุวันที่ Go-live ให้ครบทุกปีที่มีงบ และให้อยู่ในปีงบประมาณของคอลัมน์นั้น'; errGlobal.style.display = 'block'; }
        return;
    }
    if (typeof window.btShowPageLoading === 'function') window.btShowPageLoading('กำลังบันทึก...');
    try {
    if (state.parentInfo.forecastOnly) {
        // OLD item: forecast (f0) still consolidates onto siblings[0] as before. Budget
        // (f1/f2/f3) + lifespan + go-live write onto the exact item the modal was opened
        // for (tracked via parentInfo.itemId — siblings share a name, not an identity).
        const siblings = grp.items.filter(i => i.name === oldName);
        siblings.forEach(sib => {
            for (let m = 1; m <= 12; m++) {
                if (sib.months[m]) sib.months[m].f0 = 0;
            }
        });
        const fcAssetTarget = siblings[0];
        if (fcAssetTarget && forecastEnabled) {
            for (let m = 7; m <= 12; m++) {
                const v = fcByMonthAsset[m] || 0;
                if (v !== 0) {
                    if (!fcAssetTarget.months[m]) fcAssetTarget.months[m] = { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
                    fcAssetTarget.months[m].f0 = v;
                }
            }
        }
        const budgetTarget = grp.items.find(i => i.id === state.parentInfo.itemId) || siblings[0];
        if (budgetTarget) {
            for (let m = 1; m <= 12; m++) {
                if (!budgetTarget.months[m]) budgetTarget.months[m] = { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
                for (let ft = 1; ft <= 3; ft++) budgetTarget.months[m]['f' + ft] = (budByMonthFt[m] && budByMonthFt[m][ft]) || 0;
            }
            budgetTarget.lifespan = 5;
            budgetTarget.goLiveByFt = goLiveByFt;
        }
    } else {
        grp.items = grp.items.filter(i => i.name !== oldName);
        // Build exactly ONE new item straight from the budget matrix + forecast grid —
        // Phase 1 is one item per asset name, no sub-row list.
        const monthsNew = {};
        for (let m = 1; m <= 12; m++) monthsNew[m] = { actual: 0, f0: 0, f1: 0, f2: 0, f3: 0 };
        let hasAnyData = false;
        for (let m = 1; m <= 12; m++) {
            for (let ft = 1; ft <= 3; ft++) {
                const amt = (budByMonthFt[m] && budByMonthFt[m][ft]) || 0;
                monthsNew[m]['f' + ft] = amt;
                if (amt !== 0) hasAnyData = true;
            }
        }
        if (forecastEnabled) {
            for (let m = 7; m <= 12; m++) {
                const v = fcByMonthAsset[m] || 0;
                monthsNew[m].f0 = v;
                if (v !== 0) hasAnyData = true;
            }
        }
        if (hasAnyData) {
            grp.items.push({
                id: (typeof genAssetItemId === 'function') ? genAssetItemId() : ('asset_' + Date.now() + '_' + Math.random()),
                name: newName,
                lifespan: 5,
                goLiveByFt: goLiveByFt,
                locked: false,
                months: monthsNew,
                userAdded: true,
                qty: 1,
                perUnit: 0,
            });
        }
    }
    if (typeof initAssetTable === 'function') initAssetTable();
    if (typeof hideEmptyAssetSubtotals === 'function') hideEmptyAssetSubtotals();
    if (typeof hidePlaceholderAssetItems === 'function') hidePlaceholderAssetItems();
    assetGroups.forEach(g => g.items.forEach(i => {
        if (typeof recalcAssetItem === 'function') recalcAssetItem(i.id, g.accountCode);
    }));
    if (typeof updateAssetBannerCurrent === 'function') updateAssetBannerCurrent();
    if (typeof btAutosavePerform === 'function') await btAutosavePerform();
    } finally {
        if (typeof window.btHidePageLoading === 'function') window.btHidePageLoading();
    }
    if (!keepOpen) {
        closeAssetEditModal();
        if (window.Swal) Swal.fire({ title: 'บันทึกสำเร็จ', icon: 'success', timer: 1500, showConfirmButton: false });
    } else {
        const _applyIt = assetGroups.find(g => g.accountCode === acct)?.items.find(i => i.name === newName);
        if (_applyIt && typeof openAssetEditModal === 'function') openAssetEditModal(_applyIt.id);
        showToast('บันทึกแล้ว');
    }
};

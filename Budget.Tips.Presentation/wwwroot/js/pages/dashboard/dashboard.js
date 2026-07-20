// ==============================
// Dashboard — Real Oracle data
// API: GET /api/dashboard/summary?fy=&mapId=&budgetType=&projectCode=
// ==============================

// ── State ───────────────────────────────────────────────────────────────────
var dashData = null;   // last API response cached here

// ── Helpers ─────────────────────────────────────────────────────────────────
function fmtMoney(n) {
    if (n === null || n === undefined || isNaN(Number(n))) return '—';
    return Number(n).toLocaleString('en-US', {
        minimumFractionDigits: 2, maximumFractionDigits: 2
    });
}

// ── Init ─────────────────────────────────────────────────────────────────────
document.addEventListener('DOMContentLoaded', function () {
    wireDashFilterEvents();

    var defaultFy = (window.btConfig && window.btConfig.defaultFiscalYear) || new Date().getFullYear();
    loadDashboard({ fy: defaultFy });
});

// ── Filter wiring ────────────────────────────────────────────────────────────
function wireDashFilterEvents() {
    ['fYear', 'fDept', 'fType', 'fProject', 'fStatus'].forEach(function (id) {
        var el = document.getElementById(id);
        if (!el) return;
        el.addEventListener('change', function () {
            var params = getFilterParams();
            loadDashboard(params);
        });
    });
}

function getFilterParams() {
    var fy         = document.getElementById('fYear').value;
    var mapIdRaw   = document.getElementById('fDept').value;
    var budgetType = document.getElementById('fType').value;
    var projCode   = document.getElementById('fProject').value;
    var status     = document.getElementById('fStatus').value;

    var params = { fy: fy };
    if (mapIdRaw && mapIdRaw !== 'ALL') params.mapId = mapIdRaw;
    if (budgetType && budgetType !== 'ALL') params.budgetType = budgetType;
    if (projCode && projCode !== 'ALL') params.projectCode = projCode;
    if (status && status !== 'ALL') params.status = status;
    return params;
}

// ── Main loader ───────────────────────────────────────────────────────────────
function loadDashboard(params) {
    var qs = Object.keys(params)
        .filter(function (k) { return params[k] !== undefined && params[k] !== null; })
        .map(function (k) { return encodeURIComponent(k) + '=' + encodeURIComponent(params[k]); })
        .join('&');

    fetch(window.apiUrl('api/dashboard/summary?' + qs))
        .then(function (r) {
            if (!r.ok) throw new Error('HTTP ' + r.status);
            return r.json();
        })
        .then(function (data) {
            dashData = data;
            applyDashData(data, params);
        })
        .catch(function (err) {
            console.error('Dashboard load failed:', err);
        });
}

// ── Apply API data to DOM ────────────────────────────────────────────────────
function applyDashData(data, params) {
    populateYearFilter(data.fiscalYears, params.fy);
    populateDeptFilter(data.departments, params.mapId);
    populateProjectFilter(data.projects, params.projectCode);
    renderKpis(data.kpi, document.getElementById('fYear').value);
    renderMultiYear(data.multiYear);
    renderDashTableHeaders(document.getElementById('fYear').value);
    renderDashTable(data.tableRows);
}

// ── Filter population ────────────────────────────────────────────────────────
function populateYearFilter(years, selectedFy) {
    var sel = document.getElementById('fYear');
    var prev = sel.value || selectedFy;
    sel.innerHTML = '';
    (years || []).forEach(function (y) {
        var opt = document.createElement('option');
        opt.value = y;
        opt.textContent = String(y);
        sel.appendChild(opt);
    });
    sel.value = prev || (years && years[0]);
}

function populateDeptFilter(depts, selectedMapId) {
    var sel = document.getElementById('fDept');
    var prev = sel.value;
    sel.innerHTML = '<option value="ALL">ทั้งหมด</option>';
    (depts || []).forEach(function (d) {
        var opt = document.createElement('option');
        opt.value = d.mapId;
        opt.textContent = d.name;
        sel.appendChild(opt);
    });
    // Restore previous selection if it still exists, else keep ALL
    if (prev && prev !== 'ALL') {
        var exists = Array.from(sel.options).some(function (o) { return o.value === prev; });
        sel.value = exists ? prev : 'ALL';
    } else {
        sel.value = selectedMapId || 'ALL';
    }
}

function populateProjectFilter(projects, selectedCode) {
    var sel = document.getElementById('fProject');
    sel.innerHTML = '<option value="ALL">ทั้งหมด</option>';
    (projects || []).forEach(function (p) {
        var opt = document.createElement('option');
        opt.value = p.code;
        opt.textContent = p.name;
        sel.appendChild(opt);
    });
    sel.value = selectedCode || 'ALL';
}

// ── KPI cards ────────────────────────────────────────────────────────────────
// All 4 cards represent the CURRENT year = selected ปีงบประมาณ − 1 (same P2 encoding
// as renderDashTableHeaders' "(y - 1) (CURRENT)" column) — the label year is computed
// client-side from the selected fy so it updates live when the filter changes.
function renderKpis(kpi, fy) {
    if (!kpi) return;
    document.getElementById('kpiBudget').textContent   = fmtMoney(kpi.totalBudget);
    document.getElementById('kpiActual').textContent   = fmtMoney(kpi.totalActual);
    document.getElementById('kpiForecast').textContent = fmtMoney(kpi.totalForecast);
    document.getElementById('kpiRemain').textContent   = fmtMoney(kpi.remaining);

    var y = parseInt(fy, 10);
    var kpiYearLabel = y ? ('· ' + (y - 1)) : '';
    ['kpiYearBudget', 'kpiYearActual', 'kpiYearForecast', 'kpiYearRemain'].forEach(function (id) {
        var el = document.getElementById(id);
        if (el) el.textContent = kpiYearLabel;
    });
}

// ── Multi-year cards ─────────────────────────────────────────────────────────
function renderMultiYear(items) {
    if (!items || !items.length) return;
    items.forEach(function (item, i) {
        var lbl = document.getElementById('myLabel' + i);
        var val = document.getElementById('myValue' + i);
        var sub = document.getElementById('mySub'   + i);
        if (lbl) lbl.textContent = item.label;
        if (val) val.textContent = fmtMoney(item.amount);
        if (sub) sub.textContent = item.sub;
    });
}

// ── Table headers — year labels follow the selected ปีงบประมาณ filter,
//    same CURRENT / +1 / +2 / +3 grouping convention as Create/Edit's Step 2 grid. ──
function renderDashTableHeaders(fy) {
    var y = parseInt(fy, 10);
    if (!y) return;

    var cy = document.getElementById('dashHdrCy');
    var y1 = document.getElementById('dashHdrY1');
    var y2 = document.getElementById('dashHdrY2');
    var y3 = document.getElementById('dashHdrY3');
    if (cy) cy.textContent = (y - 1) + ' (CURRENT)';
    if (y1) y1.textContent = String(y);
    if (y2) y2.textContent = String(y + 1);
    if (y3) y3.textContent = String(y + 2);
}

// ── Table ────────────────────────────────────────────────────────────────────
function renderDashTable(rows) {
    var tbody = document.getElementById('dashTableBody');
    tbody.innerHTML = '';

    (rows || []).forEach(function (r) {
        var isWaiting = r.status === 'Waiting';
        var rem = (r.budget || 0) - (r.actual || 0) - (r.forecast || 0);
        var isBau = String(r.budgetType || '').toUpperCase() === 'BAU';
        var typeBadge = isBau
            ? '<span class="badge-budget-bau">BAU</span>'
            : '<span class="badge-budget-project">' + escHtml(r.budgetType || 'Project') + '</span>';
        var dash = '<span class="text-muted">—</span>';
        var tr = document.createElement('tr');
        if (isWaiting) tr.classList.add('dash-row-waiting');
        tr.innerHTML =
            '<td class="td-sticky"><strong>' + escHtml(r.name || '') + '</strong>' +
            '<div class="muted">' + escHtml(r.deptName || '') + '</div></td>' +
            '<td style="text-align:center">' + typeBadge + '</td>' +
            '<td class="cell-now">' + fmtMoney(r.budget)   + '</td>' +
            '<td class="cell-now">' + fmtMoney(r.actual)   + '</td>' +
            '<td class="cell-now">' + fmtMoney(r.forecast) + '</td>' +
            '<td class="cell-now">' + fmtMoney(rem)        + '</td>' +
            '<td class="cell-requested">' + (isWaiting ? dash : fmtMoney(r.y1Budget)) + '</td>' +
            '<td class="cell-next">' + (isWaiting ? dash : fmtMoney(r.y2Budget)) + '</td>' +
            '<td class="cell-next">' + (isWaiting ? dash : fmtMoney(r.y3Budget)) + '</td>';
        tbody.appendChild(tr);
    });

    if (!rows || rows.length === 0) {
        var tr = document.createElement('tr');
        tr.innerHTML =
            '<td colspan="9" class="text-muted" style="padding:14px">ไม่พบข้อมูลตามเงื่อนไข</td>';
        tbody.appendChild(tr);
    }
}

// ── Actions ───────────────────────────────────────────────────────────────────
function resetDashFilters() {
    var defaultFy = (window.btConfig && window.btConfig.defaultFiscalYear) || new Date().getFullYear();
    document.getElementById('fYear').value = defaultFy;
    document.getElementById('fDept').value = 'ALL';
    document.getElementById('fType').value = 'ALL';
    loadDashboard({ fy: defaultFy });
}

function exportDash() {
    alert('Export ยังไม่รองรับในเวอร์ชันนี้');
}

// ── Utility ───────────────────────────────────────────────────────────────────
function escHtml(str) {
    return String(str)
        .replace(/&/g, '&amp;')
        .replace(/</g, '&lt;')
        .replace(/>/g, '&gt;')
        .replace(/"/g, '&quot;');
}

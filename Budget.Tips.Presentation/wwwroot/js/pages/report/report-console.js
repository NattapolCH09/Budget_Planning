(function () {
    'use strict';

    /**
     * Reviewer approval console — count KPIs + per-department checklist.
     * Reuses GET /api/budget/overview (role-scoped server-side: Reviewer/Admin → all departments).
     */

    var elChecklist = document.getElementById('rc-checklist');
    if (!elChecklist) return;   // not on the console page

    var elSkeleton = document.getElementById('rc-checklist-skeleton');
    var elEmpty    = document.getElementById('rc-empty');
    var elSearch   = document.getElementById('rc-search');
    var elStatus   = document.getElementById('rc-status-filter');
    var elYear     = document.getElementById('fiscalYear');

    var _all = [];   // all overview rows for the selected year

    /**
     * ⚠ ROLE-SCOPE NOTE: /api/dashboard/summary aggregates ALL departments regardless of the
     * caller's role. If non-Reviewer users can access /report, these Amount KPIs will expose
     * org-wide budget totals. Scope this to Reviewer/Admin only if that is not acceptable.
     */
    var fmtAmt = new Intl.NumberFormat('th-TH', { maximumFractionDigits: 0 });

    /**
     * Raw Oracle status → display group/label/badge class. Mirrors BudgetStatusGroup:
     * Revise counts as To account (In Review), not Draft.
     */
    var STATUS = {
        draft:       { group: 'DRAFT',     label: 'Draft',      cls: 'rc-bdg--draft' },
        revise:      { group: 'IN_REVIEW', label: 'To account', cls: 'rc-bdg--review' },
        pending:     { group: 'IN_REVIEW', label: 'To account', cls: 'rc-bdg--review' },
        waitapprove: { group: 'IN_REVIEW', label: 'To account', cls: 'rc-bdg--review' },
        editing:     { group: 'EDITING',   label: 'กำลังแก้ไข',  cls: 'rc-bdg--editing' },
        confirmed:   { group: 'APPROVED',  label: 'Approved',   cls: 'rc-bdg--approved' },
        approved:    { group: 'APPROVED',  label: 'Approved',   cls: 'rc-bdg--approved' },
        fail:        { group: 'REJECTED',  label: 'Rejected',   cls: 'rc-bdg--rejected' },
        rejected:    { group: 'REJECTED',  label: 'Rejected',   cls: 'rc-bdg--rejected' },
        cancelled:   { group: 'REJECTED',  label: 'Cancelled',  cls: 'rc-bdg--rejected' }
    };

    function metaFor(item) {
        if (item.isWaiting) return { group: 'WAITING', label: 'Waiting', cls: 'rc-bdg--waiting' };
        return STATUS[(item.status || '').toLowerCase()]
            || { group: '', label: item.status || '', cls: 'rc-bdg--draft' };
    }

    function esc(s) {
        return String(s == null ? '' : s)
            .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
    }

    function setText(id, v) {
        var e = document.getElementById(id);
        if (e) e.textContent = String(v == null ? 0 : v);
    }

    // ── KPI counts ──────────────────────────────────────────────────────────
    function renderCounts(s) {
        s = s || {};
        setText('rc-kpi-total',     s.total);
        setText('rc-kpi-waiting',   s.waiting);
        setText('rc-kpi-draft',     s.draft);
        /**
         * To account = In Review + Editing (cumulative — matches Budget Overview).
         */
        setText('rc-kpi-toaccount', (s.inReview || 0) + (s.editing || 0));

        var pill = document.getElementById('rc-editing-pill');
        var cnt  = document.getElementById('rc-editing-count');
        var ed   = s.editing || 0;
        if (cnt)  cnt.textContent = String(ed);
        if (pill) pill.style.display = ed > 0 ? '' : 'none';
    }

    // ── Checklist ───────────────────────────────────────────────────────────
    function applyFilters() {
        var kw = (elSearch && elSearch.value || '').trim().toLowerCase();
        var sf = (elStatus && elStatus.value) || '';
        return _all.filter(function (it) {
            if (sf && metaFor(it).group !== sf) return false;
            if (kw) {
                var hay = ((it.departmentName || '') + ' ' + (it.projectName || '') + ' ' +
                           (it.projectCode || '') + ' ' + (it.budgetRef || '')).toLowerCase();
                if (hay.indexOf(kw) === -1) return false;
            }
            return true;
        });
    }

    function renderChecklist() {
        var items = applyFilters();

        var groups = {}, order = [];
        items.forEach(function (it) {
            var k = it.departmentMapId;
            if (!groups[k]) { groups[k] = { name: it.departmentName || String(k), items: [] }; order.push(k); }
            groups[k].items.push(it);
        });

        if (!order.length) {
            elChecklist.innerHTML = '';
            elChecklist.style.display = 'none';
            if (elEmpty) elEmpty.style.display = '';
            return;
        }
        if (elEmpty) elEmpty.style.display = 'none';
        elChecklist.style.display = '';

        var html = '';
        order.forEach(function (k) {
            var g = groups[k];

            /**
             * Per-status counts, each rendered as a colored chip (reuses the rc-bdg-- colors).
             */
            var stat = {};
            g.items.forEach(function (it) {
                var m = metaFor(it);
                if (!stat[m.label]) stat[m.label] = { count: 0, cls: m.cls };
                stat[m.label].count++;
            });
            var chips = Object.keys(stat).map(function (l) {
                return '<span class="rc-dept-stat ' + stat[l].cls + '">' + esc(l) + ' ' + stat[l].count + '</span>';
            }).join('');

            var rows = g.items.map(function (it) {
                var m  = metaFor(it);
                var nm = it.type === 'BAU'
                    ? 'BAU'
                    : ('Project — ' + (it.projectName || it.projectCode || '(ไม่มีชื่อ)'));
                return '<div class="rc-proj"><span class="rc-proj-name">' + esc(nm) + '</span>' +
                       '<span class="rc-bdg ' + m.cls + '">' + esc(m.label) + '</span></div>';
            }).join('');

            html += '<div class="rc-dept">' +
                '<button type="button" class="rc-dept-head" data-dept="' + esc(k) + '">' +
                    '<span class="rc-dept-name"><i class="fa-solid fa-chevron-right rc-chev" aria-hidden="true"></i> ' + esc(g.name) + '</span>' +
                    '<span class="rc-dept-meta"><span class="rc-dept-sum">' + g.items.length + ' รายการ</span>' + chips + '</span>' +
                '</button>' +
                '<div class="rc-dept-body" data-body="' + esc(k) + '" style="display:none">' + rows + '</div>' +
            '</div>';
        });
        elChecklist.innerHTML = html;
    }

    /**
     * Expand / collapse a department (event-delegated).
     */
    elChecklist.addEventListener('click', function (e) {
        var head = e.target.closest('.rc-dept-head');
        if (!head) return;
        var body = head.parentNode.querySelector('.rc-dept-body');
        var chev = head.querySelector('.rc-chev');
        if (!body) return;
        var open = body.style.display !== 'none';
        body.style.display = open ? 'none' : '';
        if (chev) chev.style.transform = open ? '' : 'rotate(90deg)';
    });

    if (elSearch) elSearch.addEventListener('input', renderChecklist);
    if (elStatus) elStatus.addEventListener('change', renderChecklist);

    /**
     * Editing pill → filter the checklist to EDITING (mirrors Budget Overview).
     */
    var pill = document.getElementById('rc-editing-pill');
    if (pill) pill.addEventListener('click', function () {
        if (elStatus) elStatus.value = 'EDITING';
        renderChecklist();
    });

    // ── Amount KPIs (base year = selectedYear − 1) ──────────────────────────
    /**
     * All four cards come from a single call to the dashboard summary endpoint.
     * The SELECTED year is passed as `fy` (not year-1) because the summary endpoint's
     * GetDashboardSummaryQuery already internally computes its KPI cards at FiscalYear-1
     * (the "base year") — passing year-1 here would make the server compute at year-2.
     * `k.totalBudget` is already scoped to BudgetBaseline:FileIdMain and `k.totalActual`
     * is scoped to BudgetBaseline:FileIdActual (both resolved server-side), so no separate
     * legacy-budget-total fetch is needed.
     */
    function loadBaseYearKpis(year) {
        var base = year - 1;
        fetch(btApi.dashboard.summary() + '?fy=' + year, { credentials: 'same-origin' })
            .then(function (r) { return r.json(); })
            .then(function (d) {
                var k = d.kpi || {};
                setText('rc-amt-budget',    fmtAmt.format(k.totalBudget   || 0));
                setText('rc-amt-actual',    fmtAmt.format(k.totalActual   || 0));
                setText('rc-amt-forecast',  fmtAmt.format(k.totalForecast || 0));
                setText('rc-amt-remaining', fmtAmt.format(k.remaining     || 0));
                setText('rc-base-year', String(base));
            })
            .catch(function () {
                ['rc-amt-budget', 'rc-amt-actual', 'rc-amt-forecast', 'rc-amt-remaining'].forEach(function (id) {
                    var e = document.getElementById(id); if (e) e.textContent = '—';
                });
            });
    }

    // ── Multi-year (selectedYear, +1, +2) ───────────────────────────────────
    /**
     * The dashboard's multiYear array already starts at the fy you pass it (3 items:
     * fy, fy+1, fy+2), so query with the report's own selected year directly — not
     * selectedYear-1 like the base-year KPIs above.
     */
    function loadMultiYear(year) {
        fetch(btApi.dashboard.summary() + '?fy=' + year, { credentials: 'same-origin' })
            .then(function (r) { return r.json(); })
            .then(function (d) {
                var my = d.multiYear || [];
                var container = document.getElementById('rc-multiyear');
                if (container && my.length >= 3) {
                    var html = my.slice(0, 3).map(function (item, i) {
                        var cls = i === 0 ? 'rc-kpi--blue' : 'rc-kpi--slate';
                        var lbl = String(item.yearCe) + (i === 0 ? ' (ปีงบ)' : '');
                        return '<div class="rc-kpi ' + cls + '">' +
                               '<div class="rc-kpi-label">' + lbl + '</div>' +
                               '<div class="rc-kpi-value">' + fmtAmt.format(item.amount || 0) + '</div>' +
                               '</div>';
                    }).join('');
                    container.innerHTML = html;
                }
            })
            .catch(function () {
                var container = document.getElementById('rc-multiyear');
                if (container) {
                    container.innerHTML =
                        '<div class="rc-kpi rc-kpi--blue"><div class="rc-kpi-label">—</div><div class="rc-kpi-value">—</div></div>' +
                        '<div class="rc-kpi rc-kpi--slate"><div class="rc-kpi-label">—</div><div class="rc-kpi-value">—</div></div>' +
                        '<div class="rc-kpi rc-kpi--slate"><div class="rc-kpi-label">—</div><div class="rc-kpi-value">—</div></div>';
                }
            });
    }

    function loadAmounts(year) {
        loadBaseYearKpis(year);
        loadMultiYear(year);
    }

    // ── Load ────────────────────────────────────────────────────────────────
    function showSkeleton(on) {
        if (elSkeleton) elSkeleton.style.display = on ? '' : 'none';
        if (on) elChecklist.style.display = 'none';
    }

    function load() {
        var y = parseInt(elYear && elYear.value, 10);
        if (!y) return;
        loadAmounts(y);
        showSkeleton(true);
        fetch(btApi.budget.overview() + '?year=' + y + '&page=1&pageSize=9999',
              { credentials: 'same-origin' })
            .then(function (r) { return r.json(); })
            .then(function (data) {
                _all = data.items || [];
                renderCounts(data.summary);
                renderChecklist();
                showSkeleton(false);
            })
            .catch(function () {
                _all = [];
                renderCounts(null);
                renderChecklist();
                showSkeleton(false);
            });
    }

    if (elYear) elYear.addEventListener('change', load);
    load();
}());

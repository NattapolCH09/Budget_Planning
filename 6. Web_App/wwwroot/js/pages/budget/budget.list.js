(function () {
    const api = '/api/budget';
    const $ = (s, r = document) => r.querySelector(s);

    const el = {
        type: $('#fType'),
        year: $('#fYear'),
        q: $('#fQ'),
        btnSearch: $('#btnSearch'),
        btnClearQ: $('#btnClearQ'),
        tbody: $('#tbBody'),
        onlyIssue: $('#fOnlyIssue'),

        // header / sorting
        thead: $('#tbHead'),

        // banner
        banner: $('#reviewBanner'),
        bannerText: $('#reviewBannerText'),
        btnShowIssues: $('#btnShowIssues'),

        // pager
        pageInfo: $('#pageInfo'),
        btnFirst: $('#btnFirst'),
        btnPrev: $('#btnPrev'),
        btnNext: $('#btnNext'),
        btnLast: $('#btnLast'),
        pageNumbers: $('#pageNumbers'),
        pageSize: $('#pageSize'),
    };

    // ---------- cache & state ----------
    let cache = [];    // raw data from API
    let timer = null;  // debounce timer
    const state = {
        page: 1,
        pageSize: 10,
        filtered: [],
        onlyIssue: false, // Draft/Rejected/Has StatusNote
        sort: { key: 'createdAt', dir: 'desc' }, // default: ใหม่ -> เก่า
    };

    // ---------- helpers ----------
    function fillYears() {
        // Single source of truth — see FiscalCalendarOptions / window.btConfig.
        // Phase 1: AvailableFiscalYears is [2027] only.
        const cfg     = window.btConfig || {};
        const def     = cfg.defaultFiscalYear || new Date().getFullYear();
        const years   = (cfg.availableFiscalYears && cfg.availableFiscalYears.length)
                            ? cfg.availableFiscalYears
                            : [def];
        el.year.innerHTML = years
            .map(y => `<option value="${y}" ${y === def ? 'selected' : ''}>${y}</option>`)
            .join('');
    }

    const pick = (obj, keys) => keys.map(k => obj?.[k]).find(v => v !== undefined);

    const getId = x => pick(x, ['id', 'Id']);
    const getTitle = x => pick(x, ['title', 'Title']) || '';
    const getCenter = x => pick(x, ['center', 'Center']) || '';
    const getYear = x => pick(x, ['fiscalYear', 'FiscalYear']);
    const getTypeRaw = x => pick(x, ['type', 'Type']);
    const getStatusRaw = x => pick(x, ['status', 'Status']);
    const getReviewers = x => pick(x, ['reviewers', 'Reviewers']) || [];
    const getCreatedAt = x => pick(x, ['createdAt', 'CreatedAt']);
    const getStatusNote = x => pick(x, ['statusNote', 'StatusNote']) || '';

    const statusChip = s => {
        const map = {
            Draft: 'chip chip-draft',
            Reviewing: 'chip chip-review',
            Approved: 'chip chip-pass',
            Rejected: 'chip chip-fail'
        };
        const label = { Draft: 'ฉบับร่าง', Reviewing: 'กำลังตรวจสอบ', Approved: 'อนุมัติแล้ว', Rejected: 'ไม่อนุมัติ' }[s] || s;
        return `<span class="${map[s] || 'chip'}">${label}</span>`;
    };

    const getStatusText = (x) => {
        const raw = getStatusRaw(x);
        if (typeof raw === 'number') {
            return ['Draft', 'Reviewing', 'Approved', 'Rejected'][raw] || 'Draft';
        }
        return String(raw || 'Draft');
    };

    const typeLabel = (t) => {
        const v = typeof t === 'number' ? t : String(t || '').toLowerCase();
        if (v === 0 || v === 'bau') return 'BAU';
        if (v === 1 || v === 'project') return 'Project';
        return (t === 1 || t === 'BAU') ? 'BAU' : 'Project';
    };

    const fmtDate = s => new Date(s).toLocaleString('th-TH', { dateStyle: 'medium', timeStyle: 'short' });

    const escapeHtml = (str = '') =>
        String(str).replace(/[&<>"']/g, m => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[m]));

    const reviewersCellHtml = (x) => {
        const list = Array.isArray(getReviewers(x)) ? getReviewers(x) : [];
        if (list.length === 0) return `<span class="text-muted">-</span>`;
        const chips = list.slice(0, 2).map(n => `<span class="chip chip-reviewer">${String(n)}</span>`);
        const more = list.length > 2 ? `<span class="chip chip-more">+${list.length - 2}</span>` : '';
        return `<div class="bt-reviewers" style="display:flex;flex-wrap:wrap;gap:6px;align-items:center">${chips.join('')}${more}</div>`;
    };

    const noteCellHtml = (x) => {
        const raw = String(getStatusNote(x)).trim();
        if (!raw) return `<span class="text-muted">-</span>`;
        const full = escapeHtml(raw.replace(/\s+/g, ' ').trim());
        const short = full.length > 160 ? full.slice(0, 160) + '…' : full;
        return `<div class="text-muted" title="${full}" style="max-width:560px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;">${short}</div>`;
    };

    const isIssue = (x) => {
        const st = getStatusText(x);
        return st === 'Draft' || st === 'Rejected' || String(getStatusNote(x)).trim().length > 0;
    };

    // ---------- sorting ----------
    const collator = new Intl.Collator('th', { sensitivity: 'base', numeric: true });
    const statusOrder = { Draft: 0, Reviewing: 1, Approved: 2, Rejected: 3 };
    const typeOrder = { 'BAU': 0, 'Project': 1 };

    function sortValue(x, key) {
        switch (key) {
            case 'title': return getTitle(x) || '';
            case 'fiscalYear': return Number(getYear(x) ?? 0);
            case 'type': return typeOrder[typeLabel(getTypeRaw(x))] ?? 99;
            case 'status': return statusOrder[getStatusText(x)] ?? 99;
            case 'reviewers': return (Array.isArray(getReviewers(x)) ? getReviewers(x).join(' ') : '');
            case 'statusNote': return getStatusNote(x) || '';
            case 'createdAt': return new Date(getCreatedAt(x)).getTime() || 0;
            default: return '';
        }
    }

    function sortFiltered() {
        const { key, dir } = state.sort;
        const sign = dir === 'asc' ? 1 : -1;
        state.filtered = state.filtered
            .slice()
            .sort((a, b) => {
                const va = sortValue(a, key);
                const vb = sortValue(b, key);

                // number compare (year, createdAt, mapped orders)
                if (typeof va === 'number' && typeof vb === 'number') {
                    if (va === vb) {
                        // tie-breaker: createdAt desc
                        const ta = sortValue(a, 'createdAt');
                        const tb = sortValue(b, 'createdAt');
                        return (tb - ta);
                    }
                    return (va - vb) * sign;
                }

                // string compare
                const s = collator.compare(String(va ?? ''), String(vb ?? ''));
                if (s === 0) {
                    // tie-breaker: createdAt desc
                    const ta = sortValue(a, 'createdAt');
                    const tb = sortValue(b, 'createdAt');
                    return (tb - ta);
                }
                return s * sign;
            });
    }

    function updateSortIndicators() {
        if (!el.thead) return;
        const ths = Array.from(el.thead.querySelectorAll('th[data-sort]'));
        ths.forEach(th => {
            const key = th.getAttribute('data-sort');
            const span = th.querySelector('.sort-indicator');
            if (!key || !span) return;

            if (state.sort.key === key) {
                th.setAttribute('aria-sort', state.sort.dir === 'asc' ? 'ascending' : 'descending');
                span.textContent = state.sort.dir === 'asc' ? '▲' : '▼';
            } else {
                th.setAttribute('aria-sort', 'none');
                span.textContent = '';
            }
        });
    }

    function applySort({ resetPage = false } = {}) {
        sortFiltered();
        if (resetPage) state.page = 1;
        paginateAndRender();
        updateSortIndicators();
    }

    // ---------- row render ----------
    function row(x) {
        const statusText = getStatusText(x);
        const id = getId(x);
        return `<tr class="bt-row" data-href="${window.apiUrl('Budget/Detail/' + id)}">
        <td>
          <div style="font-weight:700">${escapeHtml(getTitle(x) || '')}</div>
          <div class="text-muted" style="font-size:12px">${escapeHtml(getCenter(x) || '')}</div>
        </td>
        <td>${getYear(x) ?? "—"}</td>
        <td>${typeLabel(getTypeRaw(x))}</td>
        <td>${statusChip(statusText)}</td>
        <td>${reviewersCellHtml(x)}</td>
        <td>${noteCellHtml(x)}</td>
        <td>${fmtDate(getCreatedAt(x))}</td>
    </tr>`;
    }

    function render(rows) {
        el.tbody.innerHTML = rows.length
            ? rows.map(row).join('')
            : `<tr><td colspan="7" class="text-muted">ไม่พบข้อมูล</td></tr>`;
    }

    // ---------- pagination UI ----------
    function updatePageInfo(total, start, end) {
        if (!el.pageInfo) return;
        if (total === 0) {
            el.pageInfo.textContent = 'แสดง 0–0 จาก 0 รายการ';
            return;
        }
        el.pageInfo.textContent = `แสดง ${start}–${end} จาก ${total} รายการ`;
    }

    function buildPageNumbers(totalPages, current) {
        if (!el.pageNumbers) return;
        const parts = [];
        const pageBtn = (p) => {
            const active = p === current ? ' class="bt-page-number is-active"' : ' class="bt-page-number"';
            return `<button${active} type="button" data-page="${p}">${p}</button>`;
        };

        if (totalPages <= 7) {
            for (let p = 1; p <= totalPages; p++) parts.push(pageBtn(p));
        } else {
            parts.push(pageBtn(1));
            if (current > 3) parts.push(`<span class="text-muted" style="padding:6px 8px">…</span>`);
            const start = Math.max(2, current - 1);
            const end = Math.min(totalPages - 1, current + 1);
            for (let p = start; p <= end; p++) parts.push(pageBtn(p));
            if (current < totalPages - 2) parts.push(`<span class="text-muted" style="padding:6px 8px">…</span>`);
            parts.push(pageBtn(totalPages));
        }
        el.pageNumbers.innerHTML = parts.join('');
    }

    function updatePagerControls(totalPages) {
        const { page } = state;
        const disableFirstPrev = page <= 1 || totalPages === 0;
        const disableNextLast = page >= totalPages || totalPages === 0;

        el.btnFirst && (el.btnFirst.disabled = disableFirstPrev);
        el.btnPrev && (el.btnPrev.disabled = disableFirstPrev);
        el.btnNext && (el.btnNext.disabled = disableNextLast);
        el.btnLast && (el.btnLast.disabled = disableNextLast);

        buildPageNumbers(totalPages, page);
    }

    function paginateAndRender() {
        const total = state.filtered.length;
        const totalPages = Math.max(1, Math.ceil(total / state.pageSize));
        if (total === 0) state.page = 1;
        else if (state.page > totalPages) state.page = totalPages;
        else if (state.page < 1) state.page = 1;

        const startIdx = (state.page - 1) * state.pageSize;
        const pageRows = state.filtered.slice(startIdx, startIdx + state.pageSize);

        render(pageRows);

        const shownStart = total === 0 ? 0 : startIdx + 1;
        const shownEnd = total === 0 ? 0 : startIdx + pageRows.length;
        updatePageInfo(total, shownStart, shownEnd);
        updatePagerControls(total === 0 ? 0 : totalPages);
    }

    function setPage(p) {
        state.page = p;
        paginateAndRender();
    }

    // ---------- banner summary ----------
    function updateBannerSummary() {
        if (!el.banner || !el.bannerText) return;

        const draft = cache.filter(x => getStatusText(x) === 'Draft').length;
        const reviewing = cache.filter(x => getStatusText(x) === 'Reviewing').length;
        const rejected = cache.filter(x => getStatusText(x) === 'Rejected').length;
        const hasNotes = cache.filter(x => (getStatusNote(x) || '').trim().length > 0).length;

        if (draft > 0 || reviewing > 0 || rejected > 0 || hasNotes > 0) {
            const parts = [];
            if (draft > 0) parts.push(`ฉบับร่าง <b>${draft}</b>`);
            if (reviewing > 0) parts.push(`กำลังตรวจสอบ <b>${reviewing}</b>`);
            if (rejected > 0) parts.push(`ไม่อนุมัติ <b>${rejected}</b>`);
            if (hasNotes > 0) parts.push(`มีหมายเหตุ <b>${hasNotes}</b>`);
            el.bannerText.innerHTML = parts.join(' • ') + ' รายการ';
            el.banner.style.display = '';
        } else {
            el.banner.style.display = 'none';
        }
    }

    // ---------- local filter ----------
    function applyLocalFilter() {
        const q = (el.q?.value || '').trim().toLowerCase();
        const onlyIssue = state.onlyIssue;

        if (!q && !onlyIssue) {
            state.filtered = cache.slice();
        } else {
            state.filtered = cache.filter(x => {
                const reviewers = (Array.isArray(getReviewers(x)) ? getReviewers(x) : []).join(' ');
                const hay = [
                    getTitle(x),
                    getCenter(x),
                    String(getYear(x)),
                    typeLabel(getTypeRaw(x)),
                    getStatusText(x),
                    reviewers,
                    getStatusNote(x)
                ].filter(Boolean).join(' ').toLowerCase();

                const matchQ = q ? hay.includes(q) : true;
                const matchIssue = onlyIssue ? isIssue(x) : true;
                return matchQ && matchIssue;
            });
        }
        applySort({ resetPage: true });
    }
    window.applyLocalFilter = applyLocalFilter;

    // ---------- server load ----------
    async function loadFromServer() {
        const qs = new URLSearchParams();
        if (el.type?.value) qs.set('type', el.type.value);
        if (el.year?.value) qs.set('year', el.year.value);

        const res = await fetch(`${api}?${qs.toString()}`);
        const data = await res.json();

        cache = Array.isArray(data) ? data : [];
        updateBannerSummary();
        applyLocalFilter(); // -> จะ sort + paginate ให้เอง
    }

    // ---------- navigation ----------
    function gotoRow(e) {
        const tr = e.target.closest('tr.bt-row');
        if (!tr) return;
        const href = tr.getAttribute('data-href');
        if (href) window.location.href = href;
    }

    // ---------- init ----------
    document.addEventListener('DOMContentLoaded', () => {
        fillYears();

        if (el.pageSize && el.pageSize.value) {
            const ps = parseInt(el.pageSize.value, 10);
            if (!Number.isNaN(ps)) state.pageSize = ps;
        }
        loadFromServer();

        // ค้นหาจาก server
        el.btnSearch?.addEventListener('click', loadFromServer);
        el.type?.addEventListener('change', loadFromServer);
        el.year?.addEventListener('change', loadFromServer);

        // live search + clear
        el.q?.addEventListener('input', () => {
            clearTimeout(timer);
            timer = setTimeout(applyLocalFilter, 150);
        });
        el.btnClearQ?.addEventListener('click', () => {
            if (!el.q) return;
            el.q.value = '';
            applyLocalFilter();
            el.q.focus();
        });

        // toggle เฉพาะที่ต้องแก้ไข
        el.onlyIssue?.addEventListener('change', () => {
            state.onlyIssue = !!el.onlyIssue.checked;
            applyLocalFilter();
        });
        el.btnShowIssues?.addEventListener('click', () => {
            state.onlyIssue = true;
            if (el.onlyIssue) el.onlyIssue.checked = true;
            applyLocalFilter();
        });

        // คลิกไปยังแถว
        el.tbody?.addEventListener('click', gotoRow);

        // pager events
        el.btnFirst?.addEventListener('click', () => setPage(1));
        el.btnPrev?.addEventListener('click', () => setPage(state.page - 1));
        el.btnNext?.addEventListener('click', () => setPage(state.page + 1));
        el.btnLast?.addEventListener('click', () => {
            const totalPages = Math.max(1, Math.ceil(state.filtered.length / state.pageSize));
            setPage(totalPages);
        });

        el.pageNumbers?.addEventListener('click', (e) => {
            const btn = e.target.closest('button[data-page]');
            if (!btn) return;
            const p = parseInt(btn.getAttribute('data-page'), 10);
            if (!Number.isNaN(p)) setPage(p);
        });

        el.pageSize?.addEventListener('change', () => {
            const ps = parseInt(el.pageSize.value, 10);
            state.pageSize = Number.isNaN(ps) ? 10 : ps;
            state.page = 1;
            paginateAndRender();
        });

        // ✅ sort: click/keyboard on header
        el.thead?.addEventListener('click', (e) => {
            const th = e.target.closest('th[data-sort]');
            if (!th) return;
            const key = th.getAttribute('data-sort');
            if (!key) return;

            if (state.sort.key === key) {
                state.sort.dir = (state.sort.dir === 'asc') ? 'desc' : 'asc';
            } else {
                state.sort.key = key;
                // ดีฟอลต์: วันที่ desc, อื่น ๆ asc
                state.sort.dir = (key === 'createdAt') ? 'desc' : 'asc';
            }
            applySort({ resetPage: true });
        });
        el.thead?.addEventListener('keydown', (e) => {
            if (e.key !== 'Enter' && e.key !== ' ') return;
            const th = e.target.closest('th[data-sort]');
            if (!th) return;
            e.preventDefault();
            th.click();
        });

        // แสดงไอคอนตาม sort เริ่มต้น
        updateSortIndicators();
    });
})();

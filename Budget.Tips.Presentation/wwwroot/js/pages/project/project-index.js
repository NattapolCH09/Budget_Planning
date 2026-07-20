// ================================
// PROJECT INDEX — project-index.js
// ================================

// ── State ────────────────────────────────────────────────────────────────────

let allItems = [];
let filtered = [];
let currentPage = 1;
let pageSize = 10;

// ── Data load ─────────────────────────────────────────────────────────────────

async function loadProjects() {
    try {
        const res  = await fetch(window.apiUrl('api/projects'));
        allItems   = await res.json();
        applyFilter();
    } catch (err) {
        console.error('loadProjects error:', err);
        allItems = [];
        renderTable();
    }
}

// ── Filter ────────────────────────────────────────────────────────────────────

function applyFilter() {
    const q = (document.getElementById('fQ').value || '').toLowerCase();
    filtered = allItems.filter(r =>
        !q ||
        (r.projectCode || '').toLowerCase().includes(q) ||
        (r.projectName || '').toLowerCase().includes(q)
    );
    currentPage = 1;
    renderTable();
    renderPager();
}

// ── Table render ──────────────────────────────────────────────────────────────

function renderTable() {
    const tbody = document.getElementById('tbBody');
    tbody.innerHTML = '';

    const start = (currentPage - 1) * pageSize;
    const slice = filtered.slice(start, start + pageSize);

    if (slice.length === 0) {
        tbody.innerHTML = `<tr><td colspan="5" style="text-align:center;color:#94a3b8;padding:20px">
            ไม่พบข้อมูล</td></tr>`;
        document.getElementById('pageInfo').textContent = '0 รายการ';
        return;
    }

    slice.forEach(r => {
        const isBau       = r.projectCode === 'BAU';
        const systemBadge = isBau
            ? `<span class="badge-system" title="รหัสระบบ — ใช้แทน 'งบที่ไม่ใช่ project'">ระบบ</span>`
            : '';
        const budgetBadge = isBau
            ? `<span class="badge-budget-bau">BAU</span>`
            : `<span class="badge-budget-project">${esc(r.budgetType || 'Project')}</span>`;

        const tr = document.createElement('tr');
        tr.innerHTML = `
            <td>${esc(r.projectCode)}${systemBadge}</td>
            <td>${esc(r.projectName || '—')}</td>
            <td style="text-align:center">${budgetBadge}</td>
            <td style="text-align:center"><span class="badge-count">${r.deptCount}</span></td>
            <td style="text-align:center">
                <a href="${window.apiUrl('Settings/Projects/' + encodeURIComponent(r.projectCode))}"
                   class="btn-view-detail">
                    <i class="fa-solid fa-eye"></i>
                    <span>ดูรายละเอียด</span>
                </a>
            </td>`;
        tbody.appendChild(tr);
    });

    const info = `${start + 1}–${Math.min(start + pageSize, filtered.length)} จาก ${filtered.length} รายการ`;
    document.getElementById('pageInfo').textContent = info;
}

function esc(s) {
    return String(s)
        .replace(/&/g, '&amp;').replace(/</g, '&lt;')
        .replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

// ── Pager ─────────────────────────────────────────────────────────────────────

function renderPager() {
    const totalPages = Math.ceil(filtered.length / pageSize) || 1;
    const nums = document.getElementById('pageNumbers');
    nums.innerHTML = '';

    const btnFirst  = document.getElementById('btnFirst');
    const btnPrev   = document.getElementById('btnPrev');
    const btnNext   = document.getElementById('btnNext');
    const btnLast   = document.getElementById('btnLast');

    btnFirst.disabled = currentPage === 1;
    btnPrev.disabled  = currentPage === 1;
    btnNext.disabled  = currentPage === totalPages;
    btnLast.disabled  = currentPage === totalPages;

    const start = Math.max(1, currentPage - 2);
    const end   = Math.min(totalPages, currentPage + 2);
    for (let i = start; i <= end; i++) {
        const b = document.createElement('button');
        b.textContent = i;
        b.className = 'bt-page-btn' + (i === currentPage ? ' active' : '');
        b.onclick = () => { currentPage = i; renderTable(); renderPager(); };
        nums.appendChild(b);
    }
}

// ── Modal: Add Project ────────────────────────────────────────────────────────

const modal   = document.getElementById('modalAddProject');
const overlay = document.getElementById('pmOverlay');

function openModal() {
    modal.hidden   = false;
    overlay.hidden = false;
    document.getElementById('aProjectCode').value = '';
    document.getElementById('aProjectName').value = '';
    document.getElementById('aMapId').value        = '';
    clearErrors();
    document.getElementById('aProjectCode').focus();
}

function closeModal() {
    modal.hidden   = true;
    overlay.hidden = true;
}

function clearErrors() {
    ['errACode','errAName','errADept','errAGlobal'].forEach(id => {
        const el = document.getElementById(id);
        if (el) { el.textContent = ''; el.hidden = true; }
    });
}

async function loadDeptOptions(selectId) {
    try {
        const res   = await fetch(window.apiUrl('Settings/GetActiveDepartments'));
        const items = await res.json();
        const sel   = document.getElementById(selectId);
        sel.innerHTML = '<option value="">— เลือกแผนก —</option>';
        items.forEach(d => {
            const opt = document.createElement('option');
            opt.value       = d.mapId;
            opt.textContent = d.label;
            sel.appendChild(opt);
        });
    } catch (err) {
        console.error('loadDeptOptions error:', err);
    }
}

async function saveProject() {
    clearErrors();
    const code  = document.getElementById('aProjectCode').value.trim();
    const name  = document.getElementById('aProjectName').value.trim();
    const mapId = parseInt(document.getElementById('aMapId').value);
    let valid = true;

    if (!code) {
        document.getElementById('errACode').textContent = 'กรุณาระบุ Project Code';
        valid = false;
    }
    if (!name) {
        document.getElementById('errAName').textContent = 'กรุณาระบุชื่อ Project';
        valid = false;
    }
    if (!mapId || isNaN(mapId)) {
        document.getElementById('errADept').textContent = 'กรุณาเลือกแผนก';
        valid = false;
    }
    if (!valid) return;

    const btn = document.getElementById('btnAddSave');
    btn.disabled = true;
    try {
        const res = await fetch(window.apiUrl('api/projects'), {
            method:  'POST',
            headers: { 'Content-Type': 'application/json' },
            body:    JSON.stringify({ projectCode: code, projectName: name, mapId }),
        });
        if (res.ok) {
            closeModal();
            await loadProjects();
        } else {
            const body = await res.json().catch(() => ({}));
            const errEl = document.getElementById('errAGlobal');
            errEl.textContent = body.error || 'เกิดข้อผิดพลาด';
            errEl.hidden = false;
        }
    } catch (ex) {
        const errEl = document.getElementById('errAGlobal');
        errEl.textContent = 'ไม่สามารถเชื่อมต่อเซิร์ฟเวอร์ได้';
        errEl.hidden = false;
    } finally {
        btn.disabled = false;
    }
}

// ── Events ────────────────────────────────────────────────────────────────────

document.getElementById('btnOpenAdd').addEventListener('click', () => {
    loadDeptOptions('aMapId');
    openModal();
});
document.getElementById('btnCloseAdd').addEventListener('click', closeModal);
document.getElementById('btnAddCancel').addEventListener('click', closeModal);
document.getElementById('btnAddSave').addEventListener('click', saveProject);
overlay.addEventListener('click', closeModal);

const searchBox  = document.getElementById('fQ');
const clearBtn   = document.getElementById('btnClearQ');
searchBox.addEventListener('input', () => {
    clearBtn.style.display = searchBox.value ? '' : 'none';
    applyFilter();
});
clearBtn.addEventListener('click', () => {
    searchBox.value = '';
    clearBtn.style.display = 'none';
    applyFilter();
});
clearBtn.style.display = 'none';

document.getElementById('btnFirst').addEventListener('click',  () => { currentPage = 1; renderTable(); renderPager(); });
document.getElementById('btnPrev').addEventListener('click',   () => { currentPage--; renderTable(); renderPager(); });
document.getElementById('btnNext').addEventListener('click',   () => { currentPage++; renderTable(); renderPager(); });
document.getElementById('btnLast').addEventListener('click',   () => {
    currentPage = Math.ceil(filtered.length / pageSize) || 1;
    renderTable(); renderPager();
});
document.getElementById('pageSize').addEventListener('change', e => {
    pageSize    = parseInt(e.target.value);
    currentPage = 1;
    renderTable(); renderPager();
});

// ── Init ──────────────────────────────────────────────────────────────────────

loadProjects();

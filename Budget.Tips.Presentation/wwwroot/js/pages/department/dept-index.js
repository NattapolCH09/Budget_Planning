/* dept-index.js — Department Management list page
 * Data: GET /api/departments
 * Add dept: 2-step modal
 *   Step 1 — choose type (Case A or Case B)
 *   Step 2A — brand-new dept   → POST /api/departments
 *   Step 2B — reorg existing   → POST /api/departments/{mapId}/codes
 */
(() => {
    'use strict';

    // ── State ──────────────────────────────────────────────────────────────
    let allRows  = [];
    let viewRows = [];
    let curPage  = 1;
    let pageSize = 10;

    const CODE_RE = /^[A-Za-z0-9]+$/;

    // ── DOM refs ───────────────────────────────────────────────────────────
    const qs = id => document.getElementById(id);

    const fStatus = () => document.querySelector('input[name="fStatus"]:checked')?.value ?? '';

    const elQ         = qs('fQ');
    const elBtnClearQ = qs('btnClearQ');
    const elTbBody    = qs('tbBody');
    const elPageInfo  = qs('pageInfo');
    const elPageNums  = qs('pageNumbers');
    const elBtnFirst  = qs('btnFirst');
    const elBtnPrev   = qs('btnPrev');
    const elBtnNext   = qs('btnNext');
    const elBtnLast   = qs('btnLast');
    const elPageSize  = qs('pageSize');

    // 2-step modal
    const elModalAdd   = qs('modalAddDept');
    const elOverlay    = qs('modalOverlay');
    const elBtnOpenAdd = qs('btnOpenAdd');
    const elBtnClose   = qs('btnCloseAdd');
    const elAddTitle   = qs('addModalTitle');

    const elStep1   = qs('addStep1');
    const elStep2a  = qs('addStep2a');
    const elStep2b  = qs('addStep2b');
    const elFoot    = qs('addModalFoot');

    const elChoiceNew   = qs('choiceNew');
    const elChoiceReorg = qs('choiceReorg');
    const elBtnBack     = qs('btnAddBack');
    const elBtnCancel   = qs('btnAddCancel');
    const elBtnSave     = qs('btnAddSave');

    // Step 2A fields
    const elAMapName  = qs('aMapName');
    const elADeptCode = qs('aDeptCode');
    const elErrAMap   = qs('errAMapName');
    const elErrACode  = qs('errADeptCode');
    const elErrAGlob  = qs('errAGlobal');

    // Step 2B fields
    const elBSelect     = qs('bSelectDept');
    const elBMapName    = qs('bMapName');
    const elBCode       = qs('bDeptCode');
    const elErrBSel     = qs('errBSelectDept');
    const elErrBMapName = qs('errBMapName');
    const elErrBCode    = qs('errBDeptCode');
    const elErrBGlob    = qs('errBGlobal');

    // ── Load data ──────────────────────────────────────────────────────────
    async function loadData() {
        try {
            const resp = await fetch(window.apiUrl('api/departments'),
                { headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            if (!resp.ok) throw new Error(`HTTP ${resp.status}`);
            allRows  = await resp.json();
            viewRows = [...allRows];
            applyFilters();
        } catch (err) {
            console.error('dept-index: failed to load', err);
            elTbBody.innerHTML =
                `<tr><td colspan="6" style="padding:24px;text-align:center;color:#dc2626">
                  โหลดข้อมูลไม่สำเร็จ: ${escHtml(err.message)}
                 </td></tr>`;
        }
    }

    // ── Filtering ──────────────────────────────────────────────────────────
    function applyFilters() {
        const q      = (elQ.value || '').trim().toLowerCase();
        const status = fStatus();
        let rows = [...allRows];
        if (status === 'active')   rows = rows.filter(r => r.isActive);
        if (status === 'inactive') rows = rows.filter(r => !r.isActive);
        if (q) rows = rows.filter(r =>
            (r.mapName        || '').toLowerCase().includes(q) ||
            (r.latestDeptCode || '').toLowerCase().includes(q));
        viewRows = rows;
        curPage  = 1;
        render();
    }

    // ── Table ──────────────────────────────────────────────────────────────
    function render() { renderTable(); renderPager(); }

    function renderTable() {
        const total    = viewRows.length;
        const totalPgs = Math.max(1, Math.ceil(total / pageSize));
        const pg       = Math.min(Math.max(1, curPage), totalPgs);
        const start    = (pg - 1) * pageSize;
        const end      = Math.min(start + pageSize, total);
        const slice    = viewRows.slice(start, end);

        elPageInfo.textContent = total === 0
            ? 'ไม่พบข้อมูล'
            : `แสดง ${start + 1}–${end} จาก ${total} รายการ`;

        if (!slice.length) {
            elTbBody.innerHTML =
                `<tr><td colspan="6" style="padding:24px;text-align:center;color:#94a3b8">
                  ไม่พบข้อมูล</td></tr>`;
            return;
        }

        elTbBody.innerHTML = slice.map(r => {
            const badge = r.isActive
                ? `<span class="badge-active">ใช้งาน</span>`
                : `<span class="badge-inactive">ปิดใช้งาน</span>`;
            const code  = r.latestDeptCode
                ? `<strong>${escHtml(r.latestDeptCode)}</strong>`
                : `<span style="color:#94a3b8">—</span>`;
            return `
              <tr class="bt-row" style="cursor:pointer" data-mapid="${r.mapId}">
                <td style="color:#94a3b8;font-size:.82rem">${r.mapId}</td>
                <td>${escHtml(r.mapName)}</td>
                <td>${code}</td>
                <td style="text-align:center">${badge}</td>
                <td style="text-align:center">${r.dtlCount}</td>
                <td style="text-align:center">
                  <a href="${window.apiUrl('Settings/Departments/' + r.mapId)}"
                     class="bt-btn-secondary"
                     style="font-size:.8rem;padding:3px 10px"
                     onclick="event.stopPropagation()">
                    ดูรายละเอียด
                  </a>
                </td>
              </tr>`;
        }).join('');

        elTbBody.querySelectorAll('tr.bt-row').forEach(tr => {
            tr.addEventListener('click',
                () => { location.href = window.apiUrl(`Settings/Departments/${tr.dataset.mapid}`); });
        });
    }

    // ── Pagination ─────────────────────────────────────────────────────────
    function renderPager() {
        const total    = viewRows.length;
        const totalPgs = Math.max(1, Math.ceil(total / pageSize));
        const pg       = Math.min(Math.max(1, curPage), totalPgs);
        elPageNums.innerHTML = '';
        const toShow = new Set([1, 2, totalPgs - 1, totalPgs, pg - 1, pg, pg + 1]);
        let last = 0;
        for (let p = 1; p <= totalPgs; p++) {
            if (!toShow.has(p)) continue;
            if (last && p - last > 1) {
                const sp = document.createElement('span');
                sp.className = 'bt-page-ellipsis'; sp.textContent = '…';
                elPageNums.appendChild(sp);
            }
            const btn = document.createElement('button');
            btn.className  = 'bt-page-number' + (p === pg ? ' is-active' : '');
            btn.type       = 'button';
            btn.textContent = String(p);
            btn.addEventListener('click', () => goTo(p));
            elPageNums.appendChild(btn);
            last = p;
        }
        elBtnFirst.disabled = pg <= 1;
        elBtnPrev.disabled  = pg <= 1;
        elBtnNext.disabled  = pg >= totalPgs;
        elBtnLast.disabled  = pg >= totalPgs;
    }

    function goTo(p) {
        const totalPgs = Math.max(1, Math.ceil(viewRows.length / pageSize));
        curPage = Math.min(Math.max(1, p), totalPgs);
        render();
    }

    // ── 2-step modal ────────────────────────────────────────────────────────
    let currentStep = 'step1';  // 'step1' | 'step2a' | 'step2b'

    function openModal() {
        showStep('step1');
        elModalAdd.hidden = false;
        elOverlay.hidden  = false;
    }

    function closeModal() {
        elModalAdd.hidden = true;
        elOverlay.hidden  = true;
    }

    function showStep(step) {
        currentStep = step;

        elStep1.hidden  = step !== 'step1';
        elStep2a.hidden = step !== 'step2a';
        elStep2b.hidden = step !== 'step2b';
        elFoot.hidden   = step === 'step1';

        if (step === 'step1')  elAddTitle.textContent = 'เพิ่มแผนก';
        if (step === 'step2a') { elAddTitle.textContent = 'แผนกใหม่'; clearA(); setTimeout(() => elAMapName.focus(), 50); }
        if (step === 'step2b') { elAddTitle.textContent = 'Reorg แผนกเดิม'; clearB(); }
    }

    // Step 2B — populate the existing-dept select
    async function populateReorgSelect() {
        elBSelect.innerHTML = `<option value="">— กำลังโหลด… —</option>`;
        try {
            const resp = await fetch(window.apiUrl('Settings/GetActiveDepartments'),
                { headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            if (!resp.ok) throw new Error(`HTTP ${resp.status}`);
            const data = await resp.json();
            if (!data.length) {
                elBSelect.innerHTML = `<option value="">ไม่มีแผนกที่ใช้งานอยู่</option>`;
                return;
            }
            elBSelect.innerHTML =
                `<option value="">— เลือกแผนก —</option>` +
                data.map(d => `<option value="${d.mapId}">${escHtml(d.label)}</option>`).join('');
        } catch (err) {
            elBSelect.innerHTML = `<option value="">โหลดไม่สำเร็จ: ${escHtml(err.message)}</option>`;
        }
    }

    // ── Step 2A clear / validate / submit ─────────────────────────────────
    function clearA() {
        elAMapName.value = ''; elADeptCode.value = '';
        elErrAMap.textContent = ''; elErrACode.textContent = '';
        elErrAGlob.hidden = true;
    }

    async function submitA() {
        elErrAMap.textContent = ''; elErrACode.textContent = '';
        elErrAGlob.hidden = true;
        const mapName  = (elAMapName.value  || '').trim();
        const deptCode = (elADeptCode.value || '').trim();
        let valid = true;
        if (!mapName)  { elErrAMap.textContent  = 'กรุณากรอกชื่อแผนก'; valid = false; }
        if (!deptCode) { elErrACode.textContent = 'กรุณากรอกรหัสแผนก'; valid = false; }
        else if (!CODE_RE.test(deptCode)) {
            elErrACode.textContent = 'รหัสต้องเป็น A–Z, a–z, 0–9 เท่านั้น';
            valid = false;
        }
        if (!valid) return;

        setBusy(true);
        try {
            const resp = await fetch(window.apiUrl('api/departments'), {
                method: 'POST',
                headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'XMLHttpRequest' },
                body: JSON.stringify({ mapName, deptCode })
            });
            const data = await resp.json();
            if (!resp.ok) {
                elErrAGlob.textContent = data.error || `เกิดข้อผิดพลาด (${resp.status})`;
                elErrAGlob.hidden = false;
                return;
            }
            location.href = window.apiUrl(`Settings/Departments/${data.mapId}`);
        } catch (err) {
            elErrAGlob.textContent = `เกิดข้อผิดพลาด: ${err.message}`;
            elErrAGlob.hidden = false;
        } finally { setBusy(false); }
    }

    // ── Step 2B clear / validate / submit ─────────────────────────────────
    function clearB() {
        elBMapName.value = '';
        elBCode.value    = '';
        elErrBSel.textContent = ''; elErrBMapName.textContent = '';
        elErrBCode.textContent = '';
        elErrBGlob.hidden = true;
        populateReorgSelect();
    }

    async function submitB() {
        elErrBSel.textContent = ''; elErrBMapName.textContent = '';
        elErrBCode.textContent = '';
        elErrBGlob.hidden = true;
        const mapId    = elBSelect.value;
        const mapName  = (elBMapName.value || '').trim();
        const deptCode = (elBCode.value    || '').trim();
        let valid = true;
        if (!mapId)   { elErrBSel.textContent     = 'กรุณาเลือกแผนก';    valid = false; }
        if (!mapName) { elErrBMapName.textContent  = 'กรุณากรอกชื่อแผนก'; valid = false; }
        if (!deptCode) { elErrBCode.textContent = 'กรุณากรอกรหัสแผนก'; valid = false; }
        else if (!CODE_RE.test(deptCode)) {
            elErrBCode.textContent = 'รหัสต้องเป็น A–Z, a–z, 0–9 เท่านั้น';
            valid = false;
        }
        if (!valid) return;

        setBusy(true);
        try {
            const resp = await fetch(window.apiUrl(`api/departments/${mapId}/codes`), {
                method: 'POST',
                headers: { 'Content-Type': 'application/json', 'X-Requested-With': 'XMLHttpRequest' },
                body: JSON.stringify({ deptCode, mapName })
            });
            const data = await resp.json();
            if (!resp.ok) {
                elErrBGlob.textContent = data.error || `เกิดข้อผิดพลาด (${resp.status})`;
                elErrBGlob.hidden = false;
                return;
            }
            // Navigate to the target group's detail page
            location.href = window.apiUrl(`Settings/Departments/${mapId}`);
        } catch (err) {
            elErrBGlob.textContent = `เกิดข้อผิดพลาด: ${err.message}`;
            elErrBGlob.hidden = false;
        } finally { setBusy(false); }
    }

    // ── Dispatch Save based on current step ────────────────────────────────
    async function handleSave() {
        if (currentStep === 'step2a') await submitA();
        if (currentStep === 'step2b') await submitB();
    }

    function setBusy(on) {
        elBtnSave.disabled    = on;
        elBtnSave.textContent = on ? 'กำลังบันทึก…' : 'บันทึก';
    }

    // ── Utils ──────────────────────────────────────────────────────────────
    function escHtml(s) {
        return String(s || '')
            .replace(/&/g, '&amp;').replace(/</g, '&lt;')
            .replace(/>/g, '&gt;').replace(/"/g, '&quot;').replace(/'/g, '&#39;');
    }

    // ── Events ─────────────────────────────────────────────────────────────
    function bindEvents() {
        // table filters
        document.querySelectorAll('input[name="fStatus"]')
            .forEach(r => r.addEventListener('change', applyFilters));
        elQ.addEventListener('input', () => {
            clearTimeout(elQ._t);
            elQ._t = setTimeout(applyFilters, 150);
        });
        elBtnClearQ.addEventListener('click', () => { elQ.value = ''; applyFilters(); elQ.focus(); });

        // pagination
        elBtnFirst.addEventListener('click', () => goTo(1));
        elBtnPrev.addEventListener ('click', () => goTo(curPage - 1));
        elBtnNext.addEventListener ('click', () => goTo(curPage + 1));
        elBtnLast.addEventListener ('click', () => goTo(Math.ceil(viewRows.length / pageSize)));
        elPageSize.addEventListener('change', () => {
            pageSize = parseInt(elPageSize.value, 10) || 10;
            curPage  = 1;
            render();
        });

        // modal open/close
        elBtnOpenAdd.addEventListener('click', openModal);
        elBtnClose.addEventListener  ('click', closeModal);
        elModalAdd.addEventListener('click', function (e) {
            if (e.target === elModalAdd) closeModal();
        });
        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape' && !elModalAdd.hidden) closeModal();
        });

        // step navigation
        elChoiceNew.addEventListener  ('click', () => showStep('step2a'));
        elChoiceReorg.addEventListener('click', () => showStep('step2b'));
        elBtnBack.addEventListener    ('click', () => showStep('step1'));
        elBtnCancel.addEventListener  ('click', closeModal);
        elBtnSave.addEventListener    ('click', handleSave);

        // Step 2B — auto-fill department name when selection changes
        elBSelect.addEventListener('change', function () {
            const selectedMapId = parseInt(this.value, 10);
            if (!selectedMapId) {
                elBMapName.value = '';
                return;
            }
            const dept = allRows.find(r => r.mapId === selectedMapId);
            if (dept) elBMapName.value = dept.mapName;
        });

        // Enter key in inputs
        [elAMapName, elADeptCode].forEach(el =>
            el?.addEventListener('keydown', e => { if (e.key === 'Enter') submitA(); }));
        [elBMapName, elBCode].forEach(el =>
            el?.addEventListener('keydown', e => { if (e.key === 'Enter') submitB(); }));
    }

    // ── Init ───────────────────────────────────────────────────────────────
    function init() { bindEvents(); loadData(); }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();

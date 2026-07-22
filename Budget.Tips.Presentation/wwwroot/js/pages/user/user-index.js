/* user-index.js — User Permissions list page
 * Handles:
 *   • Page-size dropdown (changePageSize, called from inline onchange)
 *   • Department filter dropdown population (GET /Settings/GetActiveDepartments)
 *   • Add User wizard — AD search + role/department assignment (POST /Settings/Users/Add)
 */

// ── Page size dropdown ──────────────────────────────────────────────────────
/**
 * Preserves all current filters.
 */
function changePageSize(v) {
    const url = new URL(window.location.href);
    url.searchParams.set('pageSize', v);
    url.searchParams.set('page', '1');
    window.location.href = url.toString();
}

(function () {
    'use strict';

    // ── Populate dept dropdown from active departments ────────────────────
    const selMap = document.getElementById('fMapId');
    const currentMapId = selMap?.dataset.current || '';
    if (selMap) {
        fetch(btApi.departments.activeList(), {
            headers: { 'X-Requested-With': 'XMLHttpRequest' }
        })
        .then(r => r.ok ? r.json() : [])
        .then(depts => {
            depts.forEach(d => {
                const opt = document.createElement('option');
                opt.value = d.mapId;
                opt.textContent = d.label;
                if (currentMapId && String(d.mapId) === String(currentMapId))
                    opt.selected = true;
                selMap.appendChild(opt);
            });
        })
        .catch(() => {
            const opt = document.createElement('option');
            opt.value = '';
            opt.textContent = '— โหลดไม่สำเร็จ —';
            selMap.appendChild(opt);
        });
    }

    // ── Helpers (shared with Add User wizard) ─────────────────────────────
    function esc(s) {
        return String(s ?? '')
            .replace(/&/g, '&amp;').replace(/</g, '&lt;')
            .replace(/>/g, '&gt;').replace(/"/g, '&quot;');
    }
    function getToken() {
        return document.querySelector('input[name="__RequestVerificationToken"]')?.value ?? '';
    }
    async function postForm(url, fields) {
        const fd = new FormData();
        fd.append('__RequestVerificationToken', getToken());
        for (const [k, v] of Object.entries(fields)) {
            if (Array.isArray(v))
                v.forEach(item => fd.append(k, String(item)));
            else
                fd.append(k, String(v));
        }
        const resp = await fetch(url, {
            method: 'POST',
            headers: { 'X-Requested-With': 'XMLHttpRequest' },
            body: fd,
        });
        if (!resp.ok) {
            const body = await resp.json().catch(() => ({}));
            throw new Error(body.error || 'เกิดข้อผิดพลาด');
        }
        return resp;
    }
    function showSuccess(msg) {
        return Swal.fire({
            icon: 'success', title: 'สำเร็จ', text: msg,
            confirmButtonColor: '#1e3a8a',
            timer: 2000, timerProgressBar: true,
        });
    }
    function showError(msg) {
        return Swal.fire({
            icon: 'error', title: 'เกิดข้อผิดพลาด', text: msg,
            confirmButtonColor: '#dc2626',
        });
    }
    function debounce(fn, ms) {
        let t;
        return function (...args) {
            clearTimeout(t);
            t = setTimeout(() => fn.apply(this, args), ms);
        };
    }

    // ── Add User wizard ─────────────────────────────────────────────────────
    let selectedCandidate = null;
    let deptOptions = [];

    async function loadDeptOptions() {
        if (deptOptions.length > 0) return;
        try {
            const res = await fetch(btApi.departments.activeList());
            deptOptions = await res.json();
        } catch {
            deptOptions = [];
        }
    }

    async function openAddUserWizard() {
        selectedCandidate = null;
        await loadDeptOptions();

        const result = await Swal.fire({
            title: 'เพิ่ม User ใหม่',
            html: `
                <div style="display:flex;flex-direction:column;gap:12px;text-align:left">
                    <div>
                        <label style="font-size:.85rem;font-weight:600;color:#374151;display:block">
                            1. ค้นหา User จาก Active Directory <span style="color:#dc2626">*</span>
                        </label>
                        <input id="swal-ad-search" type="text"
                               placeholder="พิมพ์อย่างน้อย 2 ตัวอักษร…"
                               style="width:100%;padding:8px 12px;border:1px solid #d1d5db;
                                      border-radius:6px;font-size:.9rem;margin-top:4px">
                        <div id="swal-ad-results" class="swal-ad-results"></div>
                        <div id="swal-ad-picked" class="swal-ad-picked" hidden></div>
                    </div>
                    <div>
                        <label style="font-size:.85rem;font-weight:600;color:#374151;display:block">
                            2. Role <span style="color:#dc2626">*</span>
                        </label>
                        <div style="display:flex;gap:8px;margin-top:6px">
                            <label class="swal-role-opt"><input type="radio" name="swal-role" value="Drafter" checked> Drafter</label>
                            <label class="swal-role-opt"><input type="radio" name="swal-role" value="Reviewer"> Reviewer</label>
                            <label class="swal-role-opt"><input type="radio" name="swal-role" value="Admin"> Admin</label>
                        </div>
                    </div>
                    <div id="swal-dept-block">
                        <label style="font-size:.85rem;font-weight:600;color:#374151;display:block">
                            3. แผนกที่อนุญาต <span style="color:#6b7280;font-weight:400;font-size:.78rem">(Drafter)</span>
                        </label>
                        <select id="swal-dept-multi" multiple size="6"
                                style="width:100%;padding:8px 12px;border:1px solid #d1d5db;
                                       border-radius:6px;font-size:.85rem;margin-top:4px">
                            ${deptOptions.map(d =>
                                `<option value="${d.mapId}">${esc(d.label)}</option>`
                            ).join('')}
                        </select>
                        <p style="margin:4px 0 0;color:#6b7280;font-size:.75rem">
                            Ctrl/Cmd + คลิก เพื่อเลือกหลายแผนก
                        </p>
                    </div>
                </div>
            `,
            width: 600,
            showCancelButton: true,
            confirmButtonText: 'บันทึก',
            cancelButtonText: 'ยกเลิก',
            confirmButtonColor: '#1e3a8a',
            cancelButtonColor: '#6b7280',
            focusConfirm: false,
            didOpen: () => {
                const inp    = document.getElementById('swal-ad-search');
                const out    = document.getElementById('swal-ad-results');
                const picked = document.getElementById('swal-ad-picked');
                const roleRadios = document.getElementsByName('swal-role');
                const deptBlock  = document.getElementById('swal-dept-block');

                function toggleDeptBlock() {
                    const role = Array.from(roleRadios).find(r => r.checked)?.value;
                    deptBlock.style.display = role === 'Drafter' ? '' : 'none';
                }
                Array.from(roleRadios).forEach(r =>
                    r.addEventListener('change', toggleDeptBlock));
                toggleDeptBlock();

                const doSearch = debounce(async () => {
                    const q = inp.value.trim();
                    if (q.length < 2) { out.innerHTML = ''; return; }
                    out.innerHTML = '<div class="swal-ad-loading">กำลังค้นหา…</div>';
                    try {
                        const res = await fetch(
                            '/Settings/Users/SearchAd?q=' + encodeURIComponent(q));
                        const list = await res.json();
                        if (list.length === 0) {
                            out.innerHTML = '<div class="swal-ad-empty">ไม่พบ user ใน AD</div>';
                            return;
                        }
                        out.innerHTML = list.map(c => `
                            <div class="swal-ad-row" data-sam="${esc(c.samAccountName)}"
                                 data-name="${esc(c.displayName)}" data-email="${esc(c.email ?? '')}">
                                <div class="swal-ad-row-name">${esc(c.displayName)}</div>
                                <div class="swal-ad-row-meta">
                                    <code>${esc(c.samAccountName)}</code>
                                    ${c.email ? '· ' + esc(c.email) : ''}
                                </div>
                            </div>`).join('');
                        out.querySelectorAll('.swal-ad-row').forEach(el =>
                            el.addEventListener('click', () => {
                                selectedCandidate = {
                                    samAccountName: el.dataset.sam,
                                    displayName:    el.dataset.name,
                                    email:          el.dataset.email,
                                };
                                picked.hidden = false;
                                picked.innerHTML = `
                                    <i class="fa-solid fa-circle-check" style="color:#16a34a"></i>
                                    <b>${esc(selectedCandidate.displayName)}</b>
                                    <code style="margin-left:8px">${esc(selectedCandidate.samAccountName)}</code>
                                    ${selectedCandidate.email
                                        ? '<span style="color:#6b7280;margin-left:8px">' +
                                            esc(selectedCandidate.email) + '</span>'
                                        : ''}`;
                                out.innerHTML = '';
                                inp.value = selectedCandidate.displayName;
                            }));
                    } catch {
                        out.innerHTML = '<div class="swal-ad-empty">ค้นหา AD ไม่สำเร็จ</div>';
                    }
                }, 300);
                inp.addEventListener('input', () => {
                    selectedCandidate = null;
                    picked.hidden = true;
                    doSearch();
                });
            },
            preConfirm: () => {
                if (!selectedCandidate) {
                    Swal.showValidationMessage('กรุณาเลือก user จาก AD ก่อน');
                    return false;
                }
                const role = Array.from(document.getElementsByName('swal-role'))
                    .find(r => r.checked)?.value ?? 'Drafter';
                const mapIds = role === 'Drafter'
                    ? Array.from(document.getElementById('swal-dept-multi').selectedOptions)
                        .map(o => parseInt(o.value, 10))
                    : [];
                return {
                    userId:   selectedCandidate.samAccountName,
                    userName: selectedCandidate.displayName,
                    email:    selectedCandidate.email,
                    role,
                    mapIds,
                };
            },
        });

        if (!result.value) return;
        try {
            await postForm('/Settings/Users/Add', result.value);
            await showSuccess(`เพิ่ม user "${result.value.userId}" เรียบร้อยแล้ว`);
            location.reload();
        } catch (e) {
            showError(e.message);
        }
    }

    const btnAddUser = document.getElementById('btnAddUser');
    if (btnAddUser) btnAddUser.addEventListener('click', openAddUserWizard);
})();

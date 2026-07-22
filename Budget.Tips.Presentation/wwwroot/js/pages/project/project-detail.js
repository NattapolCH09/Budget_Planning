/* project-detail.js — Project Management detail page
 * Handles:
 *   • Delete Project        (POST /Settings/Projects/Delete)
 *   • Edit Project Name     (POST /Settings/Projects/Update)
 *   • Remove Department     (POST /Settings/Projects/RemoveDepartment)
 *   • Add Department        (POST /Settings/Projects/AddDepartment)
 *
 * Requires: window.projectCode (set by Detail.cshtml)
 */
(function () {
    'use strict';

    // ── Constants ─────────────────────────────────────────────────────────
    const PROJECT_CODE = window.projectCode;

    // ── Helpers ───────────────────────────────────────────────────────────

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
        for (const [k, v] of Object.entries(fields)) fd.append(k, String(v));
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

    // ── Delete Project ─────────────────────────────────────────────────────

    const btnDelete = document.getElementById('btnDeleteProject');
    if (btnDelete) {
        btnDelete.addEventListener('click', async () => {
            const { value: typed } = await Swal.fire({
                title: 'ยืนยันการลบ Project',
                html: `พิมพ์ <b>${esc(PROJECT_CODE)}</b> เพื่อยืนยัน<br>
                       <small style="color:#6b7280">การดำเนินการนี้ไม่สามารถย้อนกลับได้</small>`,
                input: 'text',
                inputPlaceholder: PROJECT_CODE,
                inputAttributes: { autocomplete: 'off', spellcheck: 'false' },
                showCancelButton: true,
                confirmButtonText: '<i class="fa-solid fa-trash"></i> ลบ Project',
                cancelButtonText: 'ยกเลิก',
                confirmButtonColor: '#dc2626',
                cancelButtonColor: '#6b7280',
                customClass: { input: 'swal2-input' },
                inputValidator: v =>
                    v !== PROJECT_CODE
                        ? `กรุณาพิมพ์ "${PROJECT_CODE}" ให้ถูกต้อง`
                        : null,
            });
            if (!typed) return;
            try {
                await postForm('/Settings/Projects/Delete', { projectCode: PROJECT_CODE });
                await showSuccess(`ลบ Project "${PROJECT_CODE}" เรียบร้อยแล้ว`);
                window.location.href = btApi.pages.projectsList();
            } catch (e) {
                showError(e.message);
            }
        });
    }

    // ── Edit Project Name ──────────────────────────────────────────────────

    const btnEdit = document.getElementById('btnEditName');
    if (btnEdit) {
        btnEdit.addEventListener('click', async () => {
            const currentName = document.getElementById('projNameDisplay').textContent.trim();
            const { value: newName } = await Swal.fire({
                title: 'แก้ไขชื่อ Project',
                html: `
                    <div style="margin-bottom:6px">
                        <label style="font-size:.85rem;font-weight:600;color:#374151;display:block;text-align:left">
                            ชื่อ Project ใหม่ <span style="color:#dc2626">*</span>
                        </label>
                    </div>
                    <input id="swal-proj-name" class="swal2-input" type="text"
                           maxlength="1000" value="${esc(currentName)}"
                           placeholder="ชื่อโครงการ" style="margin:0;width:100%">
                `,
                showCancelButton: true,
                confirmButtonText: 'บันทึก',
                cancelButtonText: 'ยกเลิก',
                confirmButtonColor: '#1e3a8a',
                cancelButtonColor: '#6b7280',
                focusConfirm: false,
                didOpen: () => {
                    const inp = document.getElementById('swal-proj-name');
                    inp.focus();
                    inp.select();
                },
                preConfirm: () => {
                    const v = document.getElementById('swal-proj-name').value.trim();
                    if (!v) { Swal.showValidationMessage('กรุณาระบุชื่อ Project'); return false; }
                    return v;
                },
            });
            if (!newName) return;
            try {
                await postForm('/Settings/Projects/Update', {
                    projectCode: PROJECT_CODE,
                    projectName: newName,
                });
                document.getElementById('projNameDisplay').textContent = newName;
                await showSuccess('อัปเดตชื่อ Project เรียบร้อยแล้ว');
            } catch (e) {
                showError(e.message);
            }
        });
    }

    // ── Remove Department ──────────────────────────────────────────────────

    document.querySelectorAll('.btn-remove-dept').forEach(btn => {
        btn.addEventListener('click', async () => {
            const deptCode   = btn.dataset.deptCode;
            const deptName   = btn.dataset.deptName || deptCode;
            const budgetType = btn.dataset.budgetType;

            const result = await Swal.fire({
                title: 'ลบแผนกออก?',
                html: `ต้องการลบ <b>${esc(deptName)}</b>
                       <code style="font-size:.88em;background:#f1f5f9;padding:1px 5px;border-radius:3px">${esc(deptCode)}</code>
                       ออกจาก Project <b>${esc(PROJECT_CODE)}</b>?`,
                icon: 'warning',
                showCancelButton: true,
                confirmButtonText: 'ลบออก',
                cancelButtonText: 'ยกเลิก',
                confirmButtonColor: '#dc2626',
                cancelButtonColor: '#6b7280',
            });
            if (!result.isConfirmed) return;
            try {
                await postForm('/Settings/Projects/RemoveDepartment', {
                    projectCode: PROJECT_CODE,
                    deptCode,
                    budgetType,
                });
                await showSuccess(`ลบแผนก "${deptName}" เรียบร้อยแล้ว`);
                location.reload();
            } catch (e) {
                showError(e.message);
            }
        });
    });

    // ── Add Department ─────────────────────────────────────────────────────

    const btnAddDept = document.getElementById('btnAddDept');
    if (btnAddDept) {
        btnAddDept.addEventListener('click', async () => {
            let optionsHtml = '<option value="">— กำลังโหลด… —</option>';
            try {
                const res   = await fetch(btApi.departments.activeList());
                const items = await res.json();
                optionsHtml = '<option value="">— เลือกแผนก —</option>' +
                    items.map(d =>
                        `<option value="${d.mapId}">${esc(d.label)}</option>`
                    ).join('');
            } catch {
                optionsHtml = '<option value="">— ไม่สามารถโหลดข้อมูลได้ —</option>';
            }

            const { value: mapId } = await Swal.fire({
                title: `เพิ่มแผนกให้ ${esc(PROJECT_CODE)}`,
                html: `
                    <div style="margin-bottom:6px">
                        <label style="font-size:.85rem;font-weight:600;color:#374151;display:block;text-align:left">
                            แผนก <span style="color:#dc2626">*</span>
                        </label>
                    </div>
                    <select id="swal-dept-sel"
                            style="width:100%;padding:8px 12px;border:1px solid #d1d5db;
                                   border-radius:6px;font-size:.9rem;color:#374151;
                                   background:#fff;outline:none">
                        ${optionsHtml}
                    </select>
                `,
                showCancelButton: true,
                confirmButtonText: 'บันทึก',
                cancelButtonText: 'ยกเลิก',
                confirmButtonColor: '#1e3a8a',
                cancelButtonColor: '#6b7280',
                focusConfirm: false,
                preConfirm: () => {
                    const v = document.getElementById('swal-dept-sel').value;
                    if (!v) { Swal.showValidationMessage('กรุณาเลือกแผนก'); return false; }
                    return parseInt(v, 10);
                },
            });
            if (!mapId) return;
            try {
                await postForm('/Settings/Projects/AddDepartment', {
                    projectCode: PROJECT_CODE,
                    mapId,
                });
                await showSuccess('เพิ่มแผนกเรียบร้อยแล้ว');
                location.reload();
            } catch (e) {
                showError(e.message);
            }
        });
    }
})();

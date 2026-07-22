/* user-detail.js — User Permissions detail page
 * Handles:
 *   • Edit Profile modal      (POST /Settings/Users/UpdateProfile)
 *   • Change Role modal       (POST /Settings/Users/UpdateRole)
 *   • Set Departments modal   (POST /Settings/Users/SetDepartments)
 *   • Soft-Delete confirm     (POST /Settings/Users/SoftDelete)
 *   • Reactivate confirm      (POST /Settings/Users/Reactivate)
 *
 * Requires: window.userDetailPayload (set by Detail.cshtml) —
 * { userId, userName, email, role, currentMapIds }
 */
(function () {
    'use strict';

    const { userId: USER_ID, userName: USER_NAME, email: EMAIL, role: ROLE, currentMapIds: CURRENT_MAP_IDS } =
        window.userDetailPayload;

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
        for (const [k, v] of Object.entries(fields)) {
            if (Array.isArray(v))
                v.forEach(item => fd.append(k, String(item)));
            else if (v !== null && v !== undefined)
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

    // ── Edit Profile ──────────────────────────────────────────────────────
    const btnEditProfile = document.getElementById('btnEditProfile');
    if (btnEditProfile) {
        btnEditProfile.addEventListener('click', async () => {
            const result = await Swal.fire({
                title: 'แก้ไขโปรไฟล์',
                html: `
                    <div style="text-align:left;display:flex;flex-direction:column;gap:10px">
                        <div>
                            <label style="font-size:.85rem;font-weight:600;color:#374151;display:block">ชื่อ</label>
                            <input id="swal-name" type="text" maxlength="50" value="${esc(USER_NAME)}"
                                   style="width:100%;padding:8px 12px;border:1px solid #d1d5db;
                                          border-radius:6px;font-size:.9rem;margin-top:4px"
                                   placeholder="ชื่อที่แสดง">
                            <small style="color:#6b7280;font-size:.72rem">สูงสุด 50 ตัวอักษร</small>
                        </div>
                        <div>
                            <label style="font-size:.85rem;font-weight:600;color:#374151;display:block">Email</label>
                            <input id="swal-email" type="email" maxlength="50" value="${esc(EMAIL)}"
                                   style="width:100%;padding:8px 12px;border:1px solid #d1d5db;
                                          border-radius:6px;font-size:.9rem;margin-top:4px"
                                   placeholder="user@domain">
                            <small style="color:#6b7280;font-size:.72rem">สูงสุด 50 ตัวอักษร</small>
                        </div>
                    </div>
                `,
                showCancelButton: true,
                confirmButtonText: 'บันทึก',
                cancelButtonText: 'ยกเลิก',
                confirmButtonColor: '#1e3a8a',
                cancelButtonColor: '#6b7280',
                focusConfirm: false,
                preConfirm: () => ({
                    userName: document.getElementById('swal-name').value.trim(),
                    email:    document.getElementById('swal-email').value.trim(),
                }),
            });
            if (!result.value) return;
            try {
                await postForm('/Settings/Users/UpdateProfile', {
                    userId:   USER_ID,
                    userName: result.value.userName,
                    email:    result.value.email,
                });
                document.getElementById('userNameDisplay').textContent =
                    result.value.userName || '—';
                document.getElementById('userEmailDisplay').textContent =
                    result.value.email || '— ไม่มี email —';
                await showSuccess('แก้ไขโปรไฟล์เรียบร้อยแล้ว');
            } catch (e) {
                showError(e.message);
            }
        });
    }

    // ── Change Role ───────────────────────────────────────────────────────
    const btnChangeRole = document.getElementById('btnChangeRole');
    if (btnChangeRole) {
        btnChangeRole.addEventListener('click', async () => {
            const result = await Swal.fire({
                title: 'เปลี่ยน Role',
                html: `
                    <div style="text-align:left">
                        <p style="margin:0 0 12px;color:#6b7280;font-size:.85rem">
                            Role ปัจจุบัน: <b>${esc(ROLE)}</b>
                        </p>
                        <div style="display:flex;flex-direction:column;gap:8px">
                            <label class="swal-role-opt"><input type="radio" name="swal-role" value="Drafter"
                                ${ROLE === 'Drafter' ? 'checked' : ''}>
                                <span><b>Drafter</b> — ทำงานตามแผนกที่ผูก</span></label>
                            <label class="swal-role-opt"><input type="radio" name="swal-role" value="Reviewer"
                                ${ROLE === 'Reviewer' ? 'checked' : ''}>
                                <span><b>Reviewer</b> — ตรวจสอบทุกแผนก</span></label>
                            <label class="swal-role-opt"><input type="radio" name="swal-role" value="Admin"
                                ${ROLE === 'Admin' ? 'checked' : ''}>
                                <span><b>Admin</b> — เต็มสิทธิ์ทุกอย่าง</span></label>
                        </div>
                        <p style="margin:12px 0 0;color:#92400e;font-size:.78rem;
                                   background:#fef3c7;padding:8px 12px;border-radius:6px">
                            <i class="fa-solid fa-triangle-exclamation"></i>
                            หากเปลี่ยนเป็น Reviewer/Admin ระบบจะปลด ROLEDEPT ทั้งหมดของ user นี้
                        </p>
                    </div>
                `,
                showCancelButton: true,
                confirmButtonText: 'เปลี่ยน Role',
                cancelButtonText: 'ยกเลิก',
                confirmButtonColor: '#1e3a8a',
                cancelButtonColor: '#6b7280',
                focusConfirm: false,
                preConfirm: () => {
                    const v = Array.from(document.getElementsByName('swal-role'))
                        .find(r => r.checked)?.value;
                    if (!v) { Swal.showValidationMessage('กรุณาเลือก role'); return false; }
                    if (v === ROLE) { Swal.showValidationMessage('Role เดิม — ไม่มีอะไรเปลี่ยน'); return false; }
                    return v;
                },
            });
            if (!result.value) return;
            try {
                await postForm('/Settings/Users/UpdateRole', { userId: USER_ID, role: result.value });
                await showSuccess('เปลี่ยน Role เรียบร้อยแล้ว');
                location.reload();
            } catch (e) {
                showError(e.message);
            }
        });
    }

    // ── Set Departments (Drafter only) ────────────────────────────────────
    async function openSetDeptsDialog() {
        let options = [];
        try {
            const res = await fetch(btApi.departments.activeList());
            options = await res.json();
        } catch {
            showError('โหลดรายการแผนกไม่สำเร็จ');
            return;
        }
        const currentSet = new Set(CURRENT_MAP_IDS.map(Number));

        const result = await Swal.fire({
            title: 'จัดการแผนกที่อนุญาต',
            html: `
                <div style="text-align:left">
                    <p style="margin:0 0 8px;color:#6b7280;font-size:.85rem">
                        ติ๊กเลือกแผนกที่ user นี้ใช้งานได้ (เลือกได้หลายแผนก)
                    </p>
                    <div class="swal-dept-list" id="swal-dept-list">
                        ${options.map(d => `
                            <label class="swal-dept-row">
                                <input type="checkbox" value="${d.mapId}"
                                    ${currentSet.has(Number(d.mapId)) ? 'checked' : ''}>
                                <span>${esc(d.label)}</span>
                            </label>`).join('')}
                    </div>
                    <p style="margin:10px 0 0;color:#6b7280;font-size:.78rem">
                        <b>หมายเหตุ:</b> รายการที่ uncheck จะถูก soft-delete จาก ROLEDEPT
                    </p>
                </div>
            `,
            width: 600,
            showCancelButton: true,
            confirmButtonText: 'บันทึก',
            cancelButtonText: 'ยกเลิก',
            confirmButtonColor: '#1e3a8a',
            cancelButtonColor: '#6b7280',
            focusConfirm: false,
            preConfirm: () => {
                return Array.from(document.querySelectorAll('#swal-dept-list input:checked'))
                    .map(c => parseInt(c.value, 10));
            },
        });
        if (!result.value) return;
        try {
            await postForm('/Settings/Users/SetDepartments', {
                userId: USER_ID,
                mapIds: result.value,
            });
            await showSuccess('อัปเดตแผนกเรียบร้อยแล้ว');
            location.reload();
        } catch (e) {
            showError(e.message);
        }
    }
    const btnSetDepts = document.getElementById('btnSetDepts');
    if (btnSetDepts) btnSetDepts.addEventListener('click', openSetDeptsDialog);
    const lnkSetDepts = document.getElementById('lnkSetDepts');
    if (lnkSetDepts) lnkSetDepts.addEventListener('click', (e) => {
        e.preventDefault(); openSetDeptsDialog();
    });

    // ── Soft-Delete ───────────────────────────────────────────────────────
    const btnSoftDelete = document.getElementById('btnSoftDelete');
    if (btnSoftDelete) {
        btnSoftDelete.addEventListener('click', async () => {
            const result = await Swal.fire({
                title: 'ปิดใช้งาน User?',
                html: `ต้องการปิดใช้งาน user <b>${esc(USER_ID)}</b>?<br>
                       <small style="color:#6b7280">
                         - User จะไม่สามารถเข้าใช้งานระบบในรอบถัดไป<br>
                         - ROLEDEPT ทั้งหมดจะถูก soft-delete (CURRENT_FLAG=0)<br>
                         - กดเปิดใช้งานภายหลังได้ แต่ต้องตั้งแผนกใหม่
                       </small>`,
                icon: 'warning',
                showCancelButton: true,
                confirmButtonText: '<i class="fa-solid fa-pause"></i> ปิดใช้งาน',
                cancelButtonText: 'ยกเลิก',
                confirmButtonColor: '#dc2626',
                cancelButtonColor: '#6b7280',
            });
            if (!result.isConfirmed) return;
            try {
                await postForm('/Settings/Users/SoftDelete', { userId: USER_ID });
                await showSuccess(`ปิดใช้งาน user "${USER_ID}" เรียบร้อยแล้ว`);
                location.reload();
            } catch (e) {
                showError(e.message);
            }
        });
    }

    // ── Reactivate ────────────────────────────────────────────────────────
    const btnReactivate = document.getElementById('btnReactivate');
    if (btnReactivate) {
        btnReactivate.addEventListener('click', async () => {
            const result = await Swal.fire({
                title: 'เปิดใช้งาน User?',
                html: `เปิดใช้งาน user <b>${esc(USER_ID)}</b> อีกครั้ง<br>
                       <small style="color:#6b7280">
                         ROLEDEPT จะไม่ถูกเปิดใช้งานอัตโนมัติ —
                         ใช้ปุ่ม "จัดการแผนก" เพื่อกำหนดใหม่
                       </small>`,
                icon: 'question',
                showCancelButton: true,
                confirmButtonText: '<i class="fa-solid fa-play"></i> เปิดใช้งาน',
                cancelButtonText: 'ยกเลิก',
                confirmButtonColor: '#1e3a8a',
                cancelButtonColor: '#6b7280',
            });
            if (!result.isConfirmed) return;
            try {
                await postForm('/Settings/Users/Reactivate', { userId: USER_ID });
                await showSuccess(`เปิดใช้งาน user "${USER_ID}" เรียบร้อยแล้ว`);
                location.reload();
            } catch (e) {
                showError(e.message);
            }
        });
    }
})();

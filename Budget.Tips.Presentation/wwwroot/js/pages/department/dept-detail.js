/** dept-detail.js — Department Management detail page
 * Handles:
 *   • "Add Dept Code" modal  (POST /api/departments/{id}/codes)
 *   • "Edit DTL row" modal   (form POST /Settings/EditDeptCode)
 *   • "Reassign DEPT_CODE" modal (form POST /Settings/ReassignDeptCode)
 *
 * MAP_NAME is kept in sync automatically by the server (SetPrimaryDeptCodeAsync
 * and EditDeptCodeAsync), so there is no separate "Edit Name" modal here.
 *
 * Requires: window.deptMapId (set by the Razor view)
 */
(function () {
    'use strict';

    const mapId = window.deptMapId;  // injected by Detail.cshtml

    // ── DOM ────────────────────────────────────────────────────────────────
    const qs = id => document.getElementById(id);

    const elOverlay = qs('modalOverlay');

    // Add Code modal
    const elModalAdd       = qs('modalAddCode');
    const elBtnOpenAdd     = qs('btnOpenAddCode');
    const elBtnCloseAdd    = qs('btnCloseAddCode');
    const elBtnCancelAdd   = qs('btnCancelAddCode');
    const elBtnSaveAdd     = qs('btnSaveAddCode');
    const elAddMapName     = qs('addMapName');
    const elErrAddMapName  = qs('errAddMapName');
    const elAddDeptCode    = qs('addDeptCode');
    const elErrAddDeptCode = qs('errAddDeptCode');
    const elErrAddGlobal   = qs('errAddGlobal');

    // Edit DTL row modal
    const elModalEditDtl     = qs('modalEditDtl');
    const elBtnCloseEditDtl  = qs('btnCloseEditDtl');
    const elBtnCancelEditDtl = qs('btnCancelEditDtl');
    const elEditDtlId        = qs('editDtlId');
    const elEditDtlCode      = qs('editDtlCode');
    const elEditDtlName      = qs('editDtlName');
    const elEditDtlStart     = qs('editDtlStart');
    const elEditDtlEnd       = qs('editDtlEnd');
    const elEditDtlCodeLabel = qs('editDtlCodeLabel');

    // Reassign modal
    const elModalReassign        = qs('modalReassign');
    const elBtnCloseReassign     = qs('btnCloseReassign');
    const elBtnCancelReassign    = qs('btnCancelReassign');
    const elReassignDtlId        = qs('reassignDtlId');
    const elReassignCodeLabel    = qs('reassignCodeLabel');
    const elSelectReassignTarget = qs('selectReassignTarget');
    const elErrReassignTarget    = qs('errReassignTarget');
    const elErrReassignGlobal    = qs('errReassignGlobal');
    const elFrmReassign          = qs('frmReassign');

    // ── Add Dept Code modal (Case B) ───────────────────────────────────────
    function openAddCode() {
        clearAddErrors();
        // Reset name to its server-rendered default; clear the code field
        elAddMapName.value  = elAddMapName.defaultValue;
        elAddDeptCode.value = '';
        elModalAdd.hidden = false;
        elOverlay.hidden  = false;
        elAddMapName.focus();
    }

    function closeAddCode() {
        elModalAdd.hidden = true;
        elOverlay.hidden  = true;
    }

    function clearAddErrors() {
        elErrAddMapName.textContent  = '';
        elErrAddDeptCode.textContent = '';
        elErrAddGlobal.hidden        = true;
        elErrAddGlobal.textContent   = '';
    }

    async function submitAddCode() {
        clearAddErrors();
        const mapName  = (elAddMapName.value  || '').trim();
        const deptCode = (elAddDeptCode.value || '').trim();
        let valid = true;
        if (!mapName) {
            elErrAddMapName.textContent = 'กรุณากรอกชื่อแผนก';
            valid = false;
        }
        if (!deptCode) {
            elErrAddDeptCode.textContent = 'กรุณากรอกรหัสแผนก';
            valid = false;
        } else if (!/^[A-Za-z0-9]+$/.test(deptCode)) {
            elErrAddDeptCode.textContent =
                'รหัสแผนกต้องเป็น A–Z, a–z, 0–9 เท่านั้น ไม่มีช่องว่างหรืออักขระพิเศษ';
            valid = false;
        }
        if (!valid) return;

        elBtnSaveAdd.disabled    = true;
        elBtnSaveAdd.textContent = 'กำลังบันทึก…';

        try {
            const resp = await fetch(btApi.departments.addCode(mapId), {
                method: 'POST',
                headers: {
                    'Content-Type':    'application/json',
                    'X-Requested-With': 'XMLHttpRequest'
                },
                body: JSON.stringify({ deptCode, mapName })
            });

            if (resp.ok) {
                // Reload the page so the new DTL row appears in the history table
                location.reload();
            } else {
                const data = await resp.json().catch(() => ({}));
                elErrAddGlobal.textContent = data.error || `เกิดข้อผิดพลาด (${resp.status})`;
                elErrAddGlobal.hidden = false;
            }
        } catch (err) {
            elErrAddGlobal.textContent = `เกิดข้อผิดพลาด: ${err.message}`;
            elErrAddGlobal.hidden = false;
        } finally {
            elBtnSaveAdd.disabled    = false;
            elBtnSaveAdd.textContent = 'บันทึก';
        }
    }

    // ── Edit DTL row modal ─────────────────────────────────────────────────
    function openEditDtl(dtlId, deptCode, deptName, effStart, effEnd) {
        elEditDtlId.value              = dtlId;
        elEditDtlCode.value            = deptCode;
        elEditDtlName.value            = deptName;
        elEditDtlStart.value           = effStart;
        elEditDtlEnd.value             = effEnd;
        elEditDtlCodeLabel.textContent = deptCode;
        elModalEditDtl.hidden          = false;
        elOverlay.hidden               = false;
        elEditDtlCode.focus();
        elEditDtlCode.select();
    }

    function closeEditDtl() {
        elModalEditDtl.hidden = true;
        elOverlay.hidden      = true;
    }

    // ── Reassign modal ─────────────────────────────────────────────────────
    let reassignLoaded = false;   // cache: only fetch the list once per page load

    function clearReassignErrors() {
        elErrReassignTarget.textContent = '';
        elErrReassignGlobal.hidden      = true;
        elErrReassignGlobal.textContent = '';
    }

    async function openReassign(dtlId, deptCode) {
        clearReassignErrors();

        elReassignDtlId.value       = dtlId;
        elReassignCodeLabel.textContent = deptCode;

        // Show modal + overlay immediately (user sees a loading state in select)
        elSelectReassignTarget.innerHTML = '<option value="">— กำลังโหลด… —</option>';
        elModalReassign.hidden = false;
        elOverlay.hidden       = false;

        // Fetch active departments (cache after first load)
        if (!reassignLoaded) {
            try {
                const resp = await fetch(btApi.departments.activeList(), {
                    headers: { 'X-Requested-With': 'XMLHttpRequest' }
                });
                if (!resp.ok) throw new Error(`HTTP ${resp.status}`);
                const depts = await resp.json();

                // Rebuild options, excluding the current group
                const opts = depts.filter(d => d.mapId !== mapId);
                if (opts.length === 0) {
                    elSelectReassignTarget.innerHTML =
                        '<option value="">— ไม่มีแผนกอื่นให้เลือก —</option>';
                } else {
                    elSelectReassignTarget.innerHTML =
                        '<option value="">— เลือกแผนกปลายทาง —</option>' +
                        opts.map(d =>
                            `<option value="${d.mapId}">${escHtml(d.label)}</option>`
                        ).join('');
                }

                // Store so we can re-use on subsequent opens without re-fetching
                elSelectReassignTarget._cachedOptions =
                    elSelectReassignTarget.innerHTML;
                reassignLoaded = true;
            } catch (err) {
                elSelectReassignTarget.innerHTML = '<option value="">— โหลดไม่สำเร็จ —</option>';
                elErrReassignGlobal.textContent = `โหลดรายการแผนกไม่สำเร็จ: ${err.message}`;
                elErrReassignGlobal.hidden = false;
            }
        } else {
            // Restore cached options and reset selection
            elSelectReassignTarget.innerHTML =
                elSelectReassignTarget._cachedOptions || '';
            elSelectReassignTarget.value = '';
        }
    }

    function closeReassign() {
        elModalReassign.hidden = true;
        elOverlay.hidden       = true;
        clearReassignErrors();
    }

    function validateReassign() {
        clearReassignErrors();
        if (!elSelectReassignTarget.value) {
            elErrReassignTarget.textContent = 'กรุณาเลือกแผนกปลายทาง';
            return false;
        }
        return true;
    }

    /** Simple HTML escape for option labels (dept names from server). */
    function escHtml(str) {
        return str
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;');
    }

    // ── Event bindings ─────────────────────────────────────────────────────
    function init() {
        // Add Dept Code
        elBtnOpenAdd.addEventListener  ('click', openAddCode);
        elBtnCloseAdd.addEventListener ('click', closeAddCode);
        elBtnCancelAdd.addEventListener('click', closeAddCode);
        elBtnSaveAdd.addEventListener  ('click', submitAddCode);
        elAddMapName.addEventListener  ('keydown', e => { if (e.key === 'Enter') elAddDeptCode.focus(); });
        elAddDeptCode.addEventListener ('keydown', e => { if (e.key === 'Enter') submitAddCode(); });

        // Reassign
        elBtnCloseReassign.addEventListener ('click', closeReassign);
        elBtnCancelReassign.addEventListener('click', closeReassign);

        // Validate before the form actually submits
        elFrmReassign.addEventListener('submit', e => {
            if (!validateReassign()) e.preventDefault();
        });

        // Edit DTL row
        elBtnCloseEditDtl.addEventListener ('click', closeEditDtl);
        elBtnCancelEditDtl.addEventListener('click', closeEditDtl);

        // Delegate: ".btn-edit-dtl" buttons are rendered server-side in the table
        document.addEventListener('click', e => {
            const btn = e.target.closest('.btn-edit-dtl');
            if (!btn) return;
            openEditDtl(
                btn.dataset.dtlId,
                btn.dataset.deptCode,
                btn.dataset.deptName,
                btn.dataset.effStart,
                btn.dataset.effEnd
            );
        });

        // Backdrop click
        elModalEditDtl.addEventListener('click', function (e) {
            if (e.target === elModalEditDtl) closeEditDtl();
        });

        // Delegate: ".btn-reassign" buttons are rendered server-side in the table
        document.addEventListener('click', e => {
            const btn = e.target.closest('.btn-reassign');
            if (!btn) return;
            const dtlId   = btn.dataset.dtlId;
            const deptCode = btn.dataset.deptCode;
            openReassign(Number(dtlId), deptCode);
        });

        // Backdrop click: clicking the full-screen wrapper (not a child) closes that modal
        elModalAdd.addEventListener('click', function (e) {
            if (e.target === elModalAdd) closeAddCode();
        });
        elModalReassign.addEventListener('click', function (e) {
            if (e.target === elModalReassign) closeReassign();
        });

        // Escape key closes whichever modal is currently open
        document.addEventListener('keydown', function (e) {
            if (e.key !== 'Escape') return;
            if (!elModalAdd.hidden)     closeAddCode();
            if (!elModalReassign.hidden) closeReassign();
            if (!elModalEditDtl.hidden)  closeEditDtl();
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();

/** Delegated handler for per-DTL-row "ปิดใช้งานรหัส" buttons. */
(function () {
    document.addEventListener('click', function (e) {
        var btn = e.target.closest('.btn-deactivate-dtl');
        if (!btn || btn.disabled) return;
        var dtlId    = btn.dataset.dtlId;
        var deptCode = btn.dataset.deptCode;
        Swal.fire({
            title: 'ปิดใช้งานรหัส?',
            html:  'รหัส <strong>' + deptCode + '</strong> จะถูกปิดใช้งาน<br>' +
                   '<span style="color:#64748b;font-size:.88rem">' +
                   'แถวประวัติยังคงอยู่ในระบบ และสามารถเปิดใช้งานใหม่ได้ในภายหลัง</span>',
            icon:  'warning',
            iconColor: '#f59e0b',
            showCancelButton:   true,
            confirmButtonColor: '#dc2626',
            cancelButtonColor:  '#64748b',
            confirmButtonText:  'ปิดใช้งาน',
            cancelButtonText:   'ยกเลิก',
            reverseButtons: true,
            focusCancel:    true
        }).then(function (result) {
            if (result.isConfirmed) {
                document.getElementById('frmDeactivateDtl-' + dtlId).submit();
            }
        });
    });
})();

(function () {
    var btnDeactivate = document.getElementById('btnDeactivate');
    if (!btnDeactivate) return;   // page is in "inactive" state — button not rendered

    var mapName = window.deptMapName;

    btnDeactivate.addEventListener('click', function () {
        Swal.fire({
            title: 'ปิดใช้งานแผนก?',
            html:  'แผนก <strong>' + mapName + '</strong> จะถูกปิดใช้งาน<br>' +
                   '<span style="color:#64748b;font-size:.88rem">' +
                   'รหัสแผนกและประวัติทั้งหมดยังคงอยู่ในระบบ</span>',
            icon:  'warning',
            iconColor: '#f59e0b',
            showCancelButton:  true,
            confirmButtonColor: '#dc2626',
            cancelButtonColor:  '#64748b',
            confirmButtonText:  '<i class="fa-solid fa-ban"></i> ปิดใช้งาน',
            cancelButtonText:   'ยกเลิก',
            reverseButtons: true,
            focusCancel:    true
        }).then(function (result) {
            if (result.isConfirmed) {
                document.getElementById('frmDeactivate').submit();
            }
        });
    });
})();

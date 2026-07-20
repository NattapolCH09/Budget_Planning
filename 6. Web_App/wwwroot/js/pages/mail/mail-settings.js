// Mail Settings — Phase 2 admin editor (templates + per-department recipients).
// Conventions mirrored from Views/Users/Index.cshtml: esc/getToken/postForm/showSuccess/showError,
// window.apiUrl(...) prefixing, FormData + __RequestVerificationToken, SweetAlert2 dialogs.

(function () {
    'use strict';

    const EVENT_LABELS = {
        SUBMIT: 'ส่งขออนุมัติ',
        SEND_TO_UPDATE: 'ส่งกลับให้แก้ไข',
        REQ_REVISE: 'ขอแก้ไข',
        SUBMIT_REVISED: 'ส่งฉบับแก้ไข',
    };

    let deptOptions = [];   // [{mapId, label}]
    let recipientsCache = [];

    // ── Shared helpers (same behavior as Users/Index.cshtml) ───────────────────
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
            if (v !== null && v !== undefined) fd.append(k, String(v));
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

    function eventLabel(code) {
        return code ? (EVENT_LABELS[code] ?? code) : 'ทุก event';
    }
    function deptLabel(mapId) {
        if (mapId === null || mapId === undefined) return 'ทุกแผนก';
        const d = deptOptions.find(x => String(x.mapId) === String(mapId));
        return d ? d.label : `MapId ${mapId}`;
    }

    async function loadDeptOptions() {
        try {
            const res = await fetch(window.apiUrl('Settings/GetActiveDepartments'), {
                headers: { 'X-Requested-With': 'XMLHttpRequest' },
            });
            deptOptions = res.ok ? await res.json() : [];
        } catch {
            deptOptions = [];
        }
    }

    // ── C1) Templates ───────────────────────────────────────────────────────
    function renderTemplates(templates) {
        document.querySelectorAll('.mail-tpl-block').forEach(block => {
            const code = block.dataset.eventCode;
            const t = templates.find(x => x.eventCode === code);

            block.querySelector('.mail-tpl-subject').value  = t?.subject ?? '';
            block.querySelector('.mail-tpl-body').value     = t?.body ?? '';
            block.querySelector('.mail-tpl-ishtml').checked   = !!t?.isHtml;
            block.querySelector('.mail-tpl-isactive').checked = t ? !!t.isActive : true;
        });
    }

    async function saveTemplate(block) {
        const code = block.dataset.eventCode;
        const btn  = block.querySelector('.mail-tpl-save');
        const subject = block.querySelector('.mail-tpl-subject').value;
        const body    = block.querySelector('.mail-tpl-body').value;
        const isHtml  = block.querySelector('.mail-tpl-ishtml').checked;
        const isActive = block.querySelector('.mail-tpl-isactive').checked;

        btn.disabled = true;
        try {
            await postForm(window.apiUrl('Settings/Mail/Template/Update'), {
                eventCode: code, subject, body, isHtml, isActive,
            });
            await showSuccess(`บันทึกข้อความ "${eventLabel(code)}" แล้ว`);
        } catch (e) {
            showError(e.message);
        } finally {
            btn.disabled = false;
        }
    }

    // ── C2) Recipients ──────────────────────────────────────────────────────
    function renderRecipients(recipients) {
        recipientsCache = recipients;
        const tbody = document.getElementById('recipientRows');
        if (!recipients.length) {
            tbody.innerHTML = '<tr><td colspan="7" class="um-empty-state">ยังไม่มีผู้รับที่ตั้งค่าไว้</td></tr>';
            return;
        }

        tbody.innerHTML = recipients.map(r => {
            const typeClass = 'mail-badge-type-' + r.recipientType.toLowerCase();
            const statusPill = r.isActive
                ? '<span class="mail-pill mail-pill--on">ใช้งาน</span>'
                : '<span class="mail-pill mail-pill--off">ปิด</span>';
            return `
                <tr class="${r.isActive ? '' : 'mail-recipient-inactive'}" data-id="${r.recipientId}">
                    <td>${esc(deptLabel(r.mapId))}</td>
                    <td>${esc(r.email)}</td>
                    <td style="text-align:center">
                        <span class="mail-badge-type ${typeClass}">${esc(r.recipientType)}</span>
                    </td>
                    <td>${esc(eventLabel(r.eventCode))}</td>
                    <td>${esc(r.displayName ?? '—')}</td>
                    <td style="text-align:center">${statusPill}</td>
                    <td>
                        <div class="mail-row-actions">
                            <button type="button" class="mail-row-btn mail-row-btn-toggle"
                                    title="${r.isActive ? 'ปิดใช้งาน' : 'เปิดใช้งาน'}">
                                <i class="fa-solid ${r.isActive ? 'fa-toggle-on' : 'fa-toggle-off'}" aria-hidden="true"></i>
                            </button>
                            <button type="button" class="mail-row-btn mail-row-btn-danger mail-row-btn-delete"
                                    title="ลบ">
                                <i class="fa-solid fa-trash" aria-hidden="true"></i>
                            </button>
                        </div>
                    </td>
                </tr>`;
        }).join('');

        tbody.querySelectorAll('.mail-row-btn-toggle').forEach(btn => {
            btn.addEventListener('click', () => {
                const tr = btn.closest('tr');
                const r = recipientsCache.find(x => String(x.recipientId) === tr.dataset.id);
                toggleRecipientActive(r);
            });
        });
        tbody.querySelectorAll('.mail-row-btn-delete').forEach(btn => {
            btn.addEventListener('click', () => {
                const tr = btn.closest('tr');
                const r = recipientsCache.find(x => String(x.recipientId) === tr.dataset.id);
                deleteRecipient(r);
            });
        });
    }

    async function toggleRecipientActive(r) {
        try {
            await postForm(window.apiUrl('Settings/Mail/Recipient/SetActive'), {
                recipientId: r.recipientId, isActive: !r.isActive,
            });
            await loadMailData();
        } catch (e) {
            showError(e.message);
        }
    }

    async function deleteRecipient(r) {
        const result = await Swal.fire({
            icon: 'warning',
            title: 'ยืนยันการลบ',
            text: `ลบผู้รับ "${r.email}" ใช่หรือไม่?`,
            showCancelButton: true,
            confirmButtonText: 'ลบ',
            cancelButtonText: 'ยกเลิก',
            confirmButtonColor: '#dc2626',
            cancelButtonColor: '#6b7280',
        });
        if (!result.isConfirmed) return;

        try {
            await postForm(window.apiUrl('Settings/Mail/Recipient/Delete'), { recipientId: r.recipientId });
            await loadMailData();
        } catch (e) {
            showError(e.message);
        }
    }

    async function openAddRecipientDialog() {
        const deptOptionsHtml = ['<option value="">ทุกแผนก</option>']
            .concat(deptOptions.map(d => `<option value="${d.mapId}">${esc(d.label)}</option>`))
            .join('');

        const result = await Swal.fire({
            title: 'เพิ่มผู้รับ',
            html: `
                <div style="display:flex;flex-direction:column;gap:12px;text-align:left">
                    <div>
                        <label style="font-size:.85rem;font-weight:600;color:#374151;display:block">แผนก</label>
                        <select id="swal-mail-dept" style="width:100%;padding:8px 12px;border:1px solid #d1d5db;
                                border-radius:6px;font-size:.9rem;margin-top:4px">
                            ${deptOptionsHtml}
                        </select>
                    </div>
                    <div>
                        <label style="font-size:.85rem;font-weight:600;color:#374151;display:block">
                            อีเมล <span style="color:#dc2626">*</span>
                        </label>
                        <input id="swal-mail-email" type="email" placeholder="someone@corp"
                               style="width:100%;padding:8px 12px;border:1px solid #d1d5db;
                               border-radius:6px;font-size:.9rem;margin-top:4px">
                    </div>
                    <div>
                        <label style="font-size:.85rem;font-weight:600;color:#374151;display:block">ประเภท</label>
                        <select id="swal-mail-type" style="width:100%;padding:8px 12px;border:1px solid #d1d5db;
                                border-radius:6px;font-size:.9rem;margin-top:4px">
                            <option value="TO">TO</option>
                            <option value="CC" selected>CC</option>
                            <option value="BCC">BCC</option>
                        </select>
                    </div>
                    <div>
                        <label style="font-size:.85rem;font-weight:600;color:#374151;display:block">Event</label>
                        <select id="swal-mail-event" style="width:100%;padding:8px 12px;border:1px solid #d1d5db;
                                border-radius:6px;font-size:.9rem;margin-top:4px">
                            <option value="">ทุก event</option>
                            <option value="SUBMIT">${EVENT_LABELS.SUBMIT}</option>
                            <option value="SEND_TO_UPDATE">${EVENT_LABELS.SEND_TO_UPDATE}</option>
                            <option value="REQ_REVISE">${EVENT_LABELS.REQ_REVISE}</option>
                            <option value="SUBMIT_REVISED">${EVENT_LABELS.SUBMIT_REVISED}</option>
                        </select>
                    </div>
                    <div>
                        <label style="font-size:.85rem;font-weight:600;color:#374151;display:block">ชื่อแสดง</label>
                        <input id="swal-mail-name" type="text" placeholder="(ไม่บังคับ)"
                               style="width:100%;padding:8px 12px;border:1px solid #d1d5db;
                               border-radius:6px;font-size:.9rem;margin-top:4px">
                    </div>
                </div>
            `,
            width: 480,
            showCancelButton: true,
            confirmButtonText: 'เพิ่ม',
            cancelButtonText: 'ยกเลิก',
            confirmButtonColor: '#1e3a8a',
            cancelButtonColor: '#6b7280',
            focusConfirm: false,
            preConfirm: () => {
                const email = document.getElementById('swal-mail-email').value.trim();
                if (!email || !email.includes('@')) {
                    Swal.showValidationMessage('กรุณาระบุอีเมลที่ถูกต้อง');
                    return false;
                }
                return {
                    mapId: document.getElementById('swal-mail-dept').value || '',
                    email,
                    recipientType: document.getElementById('swal-mail-type').value,
                    eventCode: document.getElementById('swal-mail-event').value || '',
                    displayName: document.getElementById('swal-mail-name').value.trim(),
                };
            },
        });

        if (!result.value) return;
        try {
            await postForm(window.apiUrl('Settings/Mail/Recipient/Add'), result.value);
            await showSuccess(`เพิ่มผู้รับ "${result.value.email}" เรียบร้อยแล้ว`);
            await loadMailData();
        } catch (e) {
            showError(e.message);
        }
    }

    // ── D) Recipient preview ────────────────────────────────────────────────
    // Reuses the deptOptions cache loadDeptOptions() already populates (same GetActiveDepartments
    // endpoint), and calls PreviewRecipientsAsync's live-send-identical resolution — never a
    // client-side re-implementation.
    function populatePreviewDeptSelect() {
        const sel = document.getElementById('mailPreviewDept');
        if (!sel) return;
        sel.innerHTML = '<option value="">— เลือกแผนก —</option>' +
            deptOptions.map(d => `<option value="${d.mapId}">${esc(d.label)}</option>`).join('');
    }

    function renderAddressChips(container, addresses) {
        container.innerHTML = (addresses || [])
            .map(a => `<span class="mail-chip">${esc(a)}</span>`)
            .join('');
    }

    async function loadRecipientPreview(mapId) {
        const result = document.getElementById('mailPreviewResult');
        const toNote = document.getElementById('mailPreviewToNote');
        if (!result || !toNote) return;

        if (!mapId) {
            result.style.display = 'none';
            toNote.innerHTML = '';
            return;
        }

        try {
            const res = await fetch(
                window.apiUrl('Settings/Mail/PreviewRecipients?mapId=' + encodeURIComponent(mapId)),
                { headers: { 'X-Requested-With': 'XMLHttpRequest' } });
            if (!res.ok) throw new Error('โหลดข้อมูลไม่สำเร็จ');
            const preview = await res.json();

            renderAddressChips(document.getElementById('mailPreviewTo'), preview.to);
            renderAddressChips(document.getElementById('mailPreviewCc'), preview.cc);

            const bccRow = document.getElementById('mailPreviewBccRow');
            if (preview.bcc && preview.bcc.length) {
                renderAddressChips(document.getElementById('mailPreviewBcc'), preview.bcc);
                bccRow.style.display = '';
            } else {
                bccRow.style.display = 'none';
            }

            if (!preview.to || !preview.to.length) {
                toNote.innerHTML =
                    '<div class="mail-alert mail-alert--err" role="alert">' +
                    '<i class="fa-solid fa-circle-exclamation" aria-hidden="true"></i> ' +
                    'ยังไม่มีผู้รับ — ไม่มี Reviewer ที่ active และไม่ได้ตั้ง FallbackTo</div>';
            } else if (preview.usedFallback) {
                toNote.innerHTML =
                    '<div class="mail-alert mail-alert--warn" role="alert">' +
                    '<i class="fa-solid fa-triangle-exclamation" aria-hidden="true"></i> ' +
                    'กำลังใช้เมลกลาง (FallbackTo) — ไม่พบผู้ใช้ Role Reviewer ที่ active</div>';
            } else {
                toNote.innerHTML = '';
            }

            result.style.display = '';
        } catch (e) {
            result.style.display = 'none';
            toNote.innerHTML =
                `<div class="mail-alert mail-alert--err" role="alert">
                    <i class="fa-solid fa-circle-exclamation" aria-hidden="true"></i> ${esc(e.message)}
                </div>`;
        }
    }

    // ── Load + wire up ──────────────────────────────────────────────────────
    async function loadMailData() {
        try {
            const res = await fetch(window.apiUrl('Settings/Mail/Data'), {
                headers: { 'X-Requested-With': 'XMLHttpRequest' },
            });
            if (!res.ok) throw new Error('โหลดข้อมูลไม่สำเร็จ');
            const data = await res.json();
            renderTemplates(data.templates ?? []);
            renderRecipients(data.recipients ?? []);
        } catch (e) {
            document.getElementById('recipientRows').innerHTML =
                `<tr><td colspan="7" class="um-empty-state">${esc(e.message)}</td></tr>`;
        }
    }

    document.querySelectorAll('.mail-tpl-save').forEach(btn => {
        btn.addEventListener('click', () => saveTemplate(btn.closest('.mail-tpl-block')));
    });

    const btnAddRecipient = document.getElementById('btnAddRecipient');
    if (btnAddRecipient) btnAddRecipient.addEventListener('click', openAddRecipientDialog);

    const mailPreviewDept = document.getElementById('mailPreviewDept');
    if (mailPreviewDept) {
        mailPreviewDept.addEventListener('change', () => loadRecipientPreview(mailPreviewDept.value));
    }

    (async function init() {
        await loadDeptOptions();
        populatePreviewDeptSelect();
        await loadMailData();
    })();
})();

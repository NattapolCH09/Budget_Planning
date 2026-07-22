(function () {

    /* ─── PAGE DATA (injected by Razor via window.__bdPage) ─── */
    var __page      = window.__bdPage || {};
    var mockRole    = __page.role   || 'role-requester';
    var mockStatus  = __page.status || 'draft';
    var mockUser    = __page.user   || {};
    var requestGuid = __page.id     || '';

    /* ─── STATUS CONFIG ─── */
    /**
     * 'waitapprove' and 'approved' are obsolete statuses — no longer reachable
     * via current transitions, but kept so old history rows still render a
     * label/badge.
     */
    var statusConfig = {
        'draft':       { label: 'แบบร่าง',             badge: 'bd-badge-draft',     canEdit: true  },
        'pending':     { label: 'ส่งแล้ว',               badge: 'bd-badge-pending',   canEdit: false },
        'revise':      { label: 'ขอแก้ไข',              badge: 'bd-badge-revise',    canEdit: false },
        'fail':        { label: 'ไม่ผ่าน',               badge: 'bd-badge-fail',      canEdit: true  },
        'editing':     { label: 'กำลังแก้ไข',            badge: 'bd-badge-editing',   canEdit: true  },
        'confirmed':   { label: 'ยืนยันงบประมาณแล้ว',   badge: 'bd-badge-confirmed', canEdit: false },
        'cancelled':   { label: 'ยกเลิก',               badge: 'bd-badge-cancelled', canEdit: false },
        'waitapprove': { label: 'รอพิจารณา',             badge: 'bd-badge-wait',      canEdit: false },
        'approved':    { label: 'อนุมัติแล้ว',           badge: 'bd-badge-approved',  canEdit: false }
    };

    /* ─── ACTION CONFIG ─── */
    /**
     * apiAction: 'submit' | 'cancel' | 'review-action' | null
     * apiKey: the action string sent to POST /api/budget/{id}/action
     *
     * open-edit — reviewer sends a To-Account item straight back for editing
     * (authoritative, reason required). Pending → Editing — NOT a rejection.
     *
     * req-edit — drafter requests to edit a To-Account item BEFORE approval
     * (gated): Pending → Revise; the reviewer then approves (→Editing) or
     * denies (→back to To Account).
     */
    var actionConfig = {
        'send':          { label: 'ส่งตรวจสอบ',        btnClass: 'btn-primary',            required: false, nextStatus: 'pending',   activityLabel: 'ส่งคำขอตรวจสอบแล้ว',         apiAction: 'submit',        apiKey: null              },
        'cancel':        { label: 'ยกเลิกคำขอ',         btnClass: 'bd-btn-danger-outline',  required: true,  nextStatus: 'cancelled', activityLabel: 'ยกเลิกคำขอ',                  apiAction: 'cancel',        apiKey: null              },
        'confirm':       { label: 'ยืนยันงบประมาณ',     btnClass: 'btn-success',            required: false, nextStatus: 'confirmed', activityLabel: 'ยืนยันงบประมาณแล้ว',          apiAction: 'review-action', apiKey: 'confirm'         },
        'open-edit':     { label: 'ส่งกลับแก้ไข',       btnClass: 'bd-btn-warning-outline', required: true,  nextStatus: 'editing',   activityLabel: 'ส่งกลับให้แก้ไข',             apiAction: 'review-action', apiKey: 'open-edit'       },
        'reject':        { label: 'ไม่ผ่าน',             btnClass: 'bd-btn-danger-outline',  required: true,  nextStatus: 'fail',      activityLabel: 'ไม่ผ่านการตรวจสอบ',           apiAction: 'review-action', apiKey: 'reject'          },
        'approve':       { label: 'อนุมัติให้แก้ไข',    btnClass: 'btn-success',            required: false, nextStatus: 'editing',   activityLabel: 'อนุมัติให้แก้ไขงบประมาณ',    apiAction: 'review-action', apiKey: 'approve-revise'  },
        'req-revise':    { label: 'ขอแก้ไขงบประมาณ',    btnClass: 'btn-outline',            required: true,  nextStatus: 'revise',    activityLabel: 'ขอแก้ไขหลังยืนยันงบประมาณ',  apiAction: 'review-action', apiKey: 'req-revise'      },
        'req-edit':      { label: 'ขอแก้ไข',            btnClass: 'btn-outline',            required: true,  nextStatus: 'revise',    activityLabel: 'ขอแก้ไขก่อนอนุมัติ',          apiAction: 'review-action', apiKey: 'req-edit'        },
        'reject-revise': { label: 'ปฏิเสธคำขอแก้ไข',   btnClass: 'bd-btn-danger-outline',  required: true,  nextStatus: 'confirmed', activityLabel: 'ปฏิเสธคำขอแก้ไขงบประมาณ',   apiAction: 'review-action', apiKey: 'deny-revise'     }
    };

    /* ─── ACTIONS MAP ─── */
    /**
     * Per-item actions available for each role/status. Bulk-only actions are
     * intentionally absent here: role-requester's send/cancel are centralised
     * in the "Send to Account" / "Update to Account" bulk flow on Budget
     * Overview; role-approver's confirm/reject are centralised in the bulk
     * "approve all departments" flow — only send-back-for-edit remains
     * per-item.
     */
    var actionsMap = {
        'role-requester': {
            'draft':       [],
            'fail':        [],
            'editing':     [],
            'confirmed':   ['req-revise'],   // request change to approved budget
            'pending':     ['req-edit'],     // request edit while in To Account → reviewer approves/denies
            'revise':      [],               // waiting for reviewer to decide on revise request
            'cancelled':   [],
            'waitapprove': [],
            'approved':    []
        },
        'role-approver': {
            'pending':     ['open-edit'],
            'revise':      ['approve', 'reject-revise'],
            'draft':       [],
            'fail':        [],
            'editing':     [],
            'confirmed':   [],
            'cancelled':   [],
            'waitapprove': [],
            'approved':    []
        }
    };

    /* ─── DATA HINT CONFIG (from service via window.__bdPage) ─── */
    var dataHintMap = __page.dataHints || {};

    /* ─── DOM REFS ─── */
    var statusBadge   = document.getElementById('bd-status-badge');
    var editBtn       = document.getElementById('bd-edit-btn');
    var actionsEl     = document.getElementById('bd-sidebar-actions');
    var dataHintEl    = document.getElementById('bd-data-hint');
    var popup         = document.getElementById('bd-action-popup');
    var backdrop      = document.getElementById('bd-popup-backdrop');
    var popupTitle    = document.getElementById('bd-popup-title');
    var popupLabel    = document.getElementById('bd-popup-label');
    var popupTextarea = document.getElementById('bd-popup-textarea');
    var popupHint     = document.getElementById('bd-popup-hint');
    var popupCancel   = document.getElementById('bd-popup-cancel');
    var popupConfirm  = document.getElementById('bd-popup-confirm');
    var activityLog   = document.getElementById('bd-activity-log');
    var commentThread = document.getElementById('bd-comment-thread');

    var currentAction = null;

    /* ─── RENDER STATUS ─── */
    function renderStatus() {
        var cfg = statusConfig[mockStatus];
        if (!cfg) return;

        if (statusBadge) {
            statusBadge.textContent = cfg.label;
            statusBadge.className   = 'bd-badge ' + cfg.badge;
        }

        if (editBtn) {
            editBtn.style.display = cfg.canEdit && mockRole === 'role-requester' ? '' : 'none';
        }
    }

    /* ─── RENDER SIDEBAR ACTIONS ─── */
    function renderActions() {
        if (!actionsEl) return;
        actionsEl.innerHTML = '';
        var actions = (actionsMap[mockRole] || {})[mockStatus] || [];
        actions.forEach(function (key) {
            var cfg = actionConfig[key];
            if (!cfg) return;
            var btn = document.createElement('button');
            btn.className   = cfg.btnClass;
            btn.textContent = cfg.label;
            btn.addEventListener('click', function () { openPopup(key); });
            actionsEl.appendChild(btn);
        });
        renderDataHint();
    }

    /* ─── RENDER DATA HINT ─── */
    function renderDataHint() {
        if (!dataHintEl) return;
        var hint = dataHintMap[mockStatus];
        if (hint && mockRole === 'role-requester') {
            dataHintEl.innerHTML =
                '<i class="fa-solid ' + hint.icon + '"></i> ' + hint.text;
            dataHintEl.style.display = '';
        } else {
            dataHintEl.style.display = 'none';
            dataHintEl.innerHTML = '';
        }
    }

    /* ─── POPUP ─── */
    function openPopup(actionKey) {
        currentAction = actionKey;
        var cfg = actionConfig[actionKey];
        if (!cfg) return;
        if (popupTitle)    popupTitle.textContent  = cfg.label;
        if (popupLabel)    popupLabel.textContent  = cfg.required ? 'เหตุผล *' : 'หมายเหตุ (optional)';
        if (popupTextarea) popupTextarea.value     = '';
        if (popupHint)     popupHint.classList.add('bd-hidden');
        if (popupConfirm)  popupConfirm.disabled   = cfg.required;
        if (popup)         popup.classList.add('bd-visible');
        if (backdrop)      backdrop.classList.remove('bd-hidden');
        if (popupTextarea) popupTextarea.focus();
    }

    function closePopup() {
        currentAction = null;
        if (popup)         popup.classList.remove('bd-visible');
        if (backdrop)      backdrop.classList.add('bd-hidden');
        if (popupTextarea) popupTextarea.value = '';
        if (popupHint)     popupHint.classList.add('bd-hidden');
    }

    if (popupCancel) popupCancel.addEventListener('click', closePopup);
    if (backdrop)    backdrop.addEventListener('click', closePopup);

    if (popupTextarea) {
        popupTextarea.addEventListener('input', function () {
            var cfg = currentAction ? actionConfig[currentAction] : null;
            if (!cfg) return;
            var hasContent = popupTextarea.value.trim().length > 0;
            if (popupConfirm) popupConfirm.disabled = cfg.required && !hasContent;
            if (popupHint) {
                if (cfg.required && !hasContent) {
                    popupHint.classList.remove('bd-hidden');
                } else {
                    popupHint.classList.add('bd-hidden');
                }
            }
        });
    }

    if (popupConfirm) {
        popupConfirm.addEventListener('click', handleConfirm);
    }

    /* ─── CONFIRM HANDLER (shared by static + dynamic popup) ─── */
    async function handleConfirm() {
        if (!currentAction) return;
        var cfg    = actionConfig[currentAction];
        var reason = popupTextarea ? popupTextarea.value.trim() : '';
        if (!cfg) return;

        // ── Real API: submit ──────────────────────────────────────
        if (cfg.apiAction === 'submit') {
            if (popupConfirm) popupConfirm.disabled = true;
            try {
                var res = await fetch(btApi.budget.submit(requestGuid), {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({})
                });
                if (res.ok) {
                    closePopup();
                    await Swal.fire({
                        icon:              'success',
                        title:             'ส่งตรวจสอบเรียบร้อย',
                        text:              'ระบบบันทึกการดำเนินการเรียบร้อยแล้ว',
                        confirmButtonText: 'ตกลง',
                        confirmButtonColor:'#4CAF50'
                    });
                    location.reload();
                } else {
                    var body = await res.json().catch(function () { return {}; });
                    if (popupConfirm) popupConfirm.disabled = false;
                    await Swal.fire({
                        icon:              'error',
                        title:             'ส่งตรวจสอบไม่สำเร็จ',
                        html:              _reviewActionBuildErrorHtml(res.status, body),
                        confirmButtonText: 'ปิด',
                        confirmButtonColor:'#d33'
                    });
                }
            } catch (ex) {
                console.error('[Submit] error', ex);
                if (popupConfirm) popupConfirm.disabled = false;
                await Swal.fire({
                    icon:              'error',
                    title:             'เกิดข้อผิดพลาดในการเชื่อมต่อ',
                    text:              'ไม่สามารถติดต่อ server ได้ กรุณาลองใหม่อีกครั้ง',
                    confirmButtonText: 'ปิด',
                    confirmButtonColor:'#d33'
                });
            }
            return;
        }

        // ── Real API: cancel ──────────────────────────────────────
        if (cfg.apiAction === 'cancel') {
            if (popupConfirm) popupConfirm.disabled = true;
            try {
                var res = await fetch(btApi.budget.cancel(requestGuid), {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ reason: reason })
                });
                if (res.ok) {
                    closePopup();
                    await Swal.fire({
                        icon:              'success',
                        title:             'ยกเลิกคำขอเรียบร้อย',
                        text:              'ระบบบันทึกการดำเนินการเรียบร้อยแล้ว',
                        confirmButtonText: 'ตกลง',
                        confirmButtonColor:'#4CAF50'
                    });
                    location.reload();
                } else {
                    var body = await res.json().catch(function () { return {}; });
                    if (popupConfirm) popupConfirm.disabled = false;
                    await Swal.fire({
                        icon:              'error',
                        title:             'ยกเลิกไม่สำเร็จ',
                        html:              _reviewActionBuildErrorHtml(res.status, body),
                        confirmButtonText: 'ปิด',
                        confirmButtonColor:'#d33'
                    });
                }
            } catch (ex) {
                console.error('[Cancel] error', ex);
                if (popupConfirm) popupConfirm.disabled = false;
                await Swal.fire({
                    icon:              'error',
                    title:             'เกิดข้อผิดพลาดในการเชื่อมต่อ',
                    text:              'ไม่สามารถติดต่อ server ได้ กรุณาลองใหม่อีกครั้ง',
                    confirmButtonText: 'ปิด',
                    confirmButtonColor:'#d33'
                });
            }
            return;
        }

        // ── Real API: review-action ───────────────────────────────
        // Covers: confirm / reject / open-edit / approve-revise / deny-revise / req-revise
        if (cfg.apiAction === 'review-action') {
            if (popupConfirm) popupConfirm.disabled = true;
            try {
                var res = await fetch(btApi.budget.reviewAction(requestGuid), {
                    method:  'POST',
                    headers: { 'Content-Type': 'application/json' },
                    body:    JSON.stringify({ action: cfg.apiKey, remark: reason || null })
                });

                if (res.ok) {
                    // Close the remark-input popup BEFORE showing Swal so they don't stack.
                    closePopup();
                    var titleMap = {
                        'confirm':       'ยืนยันงบประมาณสำเร็จ',
                        'reject':        'ปฏิเสธงบประมาณเรียบร้อย',
                        'deny-reject':   'ปฏิเสธงบประมาณเรียบร้อย',
                        'open-edit':     'ส่งกลับแก้ไขเรียบร้อย',
                        'approve-revise':'อนุมัติให้แก้ไขเรียบร้อย',
                        'deny-revise':   'ส่งกลับให้แก้ไขเรียบร้อย',
                        'req-revise':    'ส่งคำขอแก้ไขเรียบร้อย'
                    };
                    await Swal.fire({
                        icon:              'success',
                        title:             titleMap[cfg.apiKey] || 'ดำเนินการสำเร็จ',
                        text:              'ระบบบันทึกการดำเนินการเรียบร้อยแล้ว',
                        confirmButtonText: 'ตกลง',
                        confirmButtonColor:'#4CAF50'
                    });
                    location.reload();
                } else {
                    var body = await res.json().catch(function () { return {}; });
                    var html = _reviewActionBuildErrorHtml(res.status, body);
                    if (popupConfirm) popupConfirm.disabled = false;
                    await Swal.fire({
                        icon:              'error',
                        title:             'ดำเนินการไม่สำเร็จ',
                        html:              html,
                        confirmButtonText: 'ปิด',
                        confirmButtonColor:'#d33'
                    });
                }
            } catch (ex) {
                console.error('[ReviewAction] error', ex);
                if (popupConfirm) popupConfirm.disabled = false;
                await Swal.fire({
                    icon:              'error',
                    title:             'เกิดข้อผิดพลาดในการเชื่อมต่อ',
                    text:              'ไม่สามารถติดต่อ server ได้ กรุณาลองใหม่อีกครั้ง',
                    confirmButtonText: 'ปิด',
                    confirmButtonColor:'#d33'
                });
            }
            return;
        }

        // ── Mock-only fallback (no real API) ──────────────────────
        mockStatus = cfg.nextStatus;
        renderStatus();
        renderActions();
        syncRoleSelects();
        addActivityEntry(cfg.activityLabel, reason, mockUser.name);
        closePopup();
    }

    /* ─── ADD ACTIVITY ENTRY ─── */
    function addActivityEntry(label, reason, userName) {
        if (!activityLog) return;
        var now     = new Date();
        var dateStr = now.toLocaleDateString('th-TH', {
            day: 'numeric', month: 'short', year: 'numeric',
            hour: '2-digit', minute: '2-digit'
        });
        var entry = document.createElement('div');
        entry.className = 'bd-timeline-entry bd-entry-new';
        entry.innerHTML =
            '<div class="bd-timeline-rail">' +
                '<div class="bd-timeline-dot bd-dot-event"></div>' +
            '</div>' +
            '<div class="bd-tl-event">' +
                '<p class="bd-tl-event-title">' + escHtml(label) + '</p>' +
                (reason ? '<p class="bd-tl-rev-reason">เหตุผล: ' + escHtml(reason) + '</p>' : '') +
                '<p class="bd-tl-event-meta">' + escHtml(userName) + ' • ' + dateStr + '</p>' +
            '</div>';
        activityLog.insertBefore(entry, activityLog.firstChild);
    }

    function addComment(text, user) {
        if (!commentThread) return;
        var now     = new Date();
        var dateStr = now.toLocaleDateString('th-TH', {
            day: 'numeric', month: 'short', year: 'numeric',
            hour: '2-digit', minute: '2-digit'
        });
        var comment = document.createElement('div');
        comment.className = 'bd-comment bd-entry-new';
        comment.innerHTML =
            '<div class="bd-avatar">' + escHtml(user.initials) + '</div>' +
            '<div class="bd-comment-body">' +
                '<div class="bd-comment-header">' +
                    '<span class="bd-comment-name">' + escHtml(user.name) + '</span>' +
                    '<span class="bd-comment-dept"> — ' + escHtml(user.dept) + '</span>' +
                    '<span class="bd-comment-date">' + dateStr + '</span>' +
                '</div>' +
                '<p class="bd-comment-text">' + escHtml(text) + '</p>' +
            '</div>';
        var replyBox = commentThread.querySelector('.bd-reply-box');
        if (replyBox) {
            commentThread.insertBefore(comment, replyBox);
        } else {
            commentThread.appendChild(comment);
        }
        comment.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
    }

    /* ─── ROLE SWITCHER SYNC ─── */
    function syncRoleSelects() {
        document.querySelectorAll('.bd-role-select-all').forEach(function (s) {
            s.value = mockRole;
        });
        document.querySelectorAll('.bd-status-select-all').forEach(function (s) {
            s.value = mockStatus;
        });
    }

    document.querySelectorAll('.bd-role-select-all').forEach(function (sel) {
        sel.addEventListener('change', function () {
            mockRole = this.value;
            syncRoleSelects();
            renderStatus();
            renderActions();
        });
    });

    document.querySelectorAll('.bd-status-select-all').forEach(function (sel) {
        sel.addEventListener('change', function () {
            mockStatus = this.value;
            syncRoleSelects();
            renderStatus();
            renderActions();
        });
    });

    /* ─── TAB SWITCHING ─── */
    document.querySelectorAll('.bd-tab').forEach(function (tab) {
        tab.addEventListener('click', function () {
            var target = this.dataset.tab;
            document.querySelectorAll('.bd-tab').forEach(function (t) {
                t.classList.remove('active');
            });
            document.querySelectorAll('.bd-tab-content').forEach(function (c) {
                c.classList.remove('active');
            });
            this.classList.add('active');
            var pane = target ? document.getElementById('tab-' + target) : null;
            if (pane) pane.classList.add('active');
        });
    });

    /* ─── DIFF COLLAPSE ─── */
    document.querySelectorAll('.bd-diff-toggle').forEach(function (btn) {
        btn.addEventListener('click', function () {
            var expanded = this.dataset.expanded === 'true';
            var collapse = this.nextElementSibling;
            if (!collapse) return;
            collapse.style.display = expanded ? 'none' : 'block';
            this.dataset.expanded  = expanded ? 'false' : 'true';
        });
    });

    /* ─── COLLAPSIBLE BUDGET ROWS ─── */
    /**
     * Freeze-pane / sticky behavior: table.css keys off the row's
     * data-expanded attribute, so flipping dataset.expanded is enough to opt
     * the row into sticky. The IntersectionObserver is still attached so the
     * row releases at its zone-end (the last month-row for this category)
     * instead of clinging until the end of the tbody.
     */
    document.querySelectorAll('.bd-cat-row').forEach(function (row) {
        row.addEventListener('click', function () {
            var key     = this.dataset.cat;
            var chevron = this.querySelector('.bd-chevron');
            var exp     = this.dataset.expanded === 'true';
            document.querySelectorAll('[data-parent="' + key + '"]').forEach(function (child) {
                child.style.display = exp ? 'none' : '';
            });
            this.dataset.expanded = exp ? 'false' : 'true';
            if (chevron) chevron.style.transform = exp ? '' : 'rotate(90deg)';

            var self = this;
            if (!exp /* just transitioned to expanded=true */) {
                window.btStickyAttach && window.btStickyAttach(self, function () {
                    var monthRows = document.querySelectorAll('tr.month-row[data-parent="' + key + '"]');
                    return monthRows.length ? monthRows[monthRows.length - 1] : null;
                });
            } else {
                window.btStickyDetach && window.btStickyDetach(self);
            }
        });
    });

    /**
     * Collapsible group header rows (Brain + Asset summary). Mirrors Create
     * Step 2's assetToggleGroup exactly: open-state is read from the DOM
     * (first item's display), the › / ⌄ chevron is text-swapped, and
     * collapsing cascade-closes each item's month rows + resets the item
     * chevron. Scoped to .bd-group-row so the Opex section rows (plain
     * .bd-section-row) stay non-collapsible. Items start collapsed
     * (display:none in markup).
     */
    document.querySelectorAll('.bd-group-row').forEach(function (groupRow) {
        groupRow.addEventListener('click', function () {
            var key     = this.dataset.section;
            var table   = this.closest('table');
            if (!table) return;
            var chevron = this.querySelector('.chevron');
            var items   = table.querySelectorAll('.bd-cat-row[data-section="' + key + '"]');
            var isOpen  = items.length > 0 && items[0].style.display !== 'none';

            items.forEach(function (item) {
                item.style.display = isOpen ? 'none' : '';
                if (isOpen) {
                    var catId = item.dataset.cat;
                    if (catId) {
                        table.querySelectorAll('.month-row[data-parent="' + catId + '"]')
                            .forEach(function (mr) { mr.style.display = 'none'; });
                    }
                    item.dataset.expanded = 'false';
                    var itemChev = item.querySelector('.bd-chevron');
                    if (itemChev) itemChev.style.transform = '';
                }
            });

            if (chevron) chevron.textContent = isOpen ? '›' : '⌄';
        });
    });

    /* ─── SHOW MORE COMMENTS ─── */
    var showMoreBtn = document.getElementById('bd-show-more-btn');
    if (showMoreBtn) {
        showMoreBtn.addEventListener('click', function () {
            var overflow = document.querySelector('.bd-comments-overflow');
            if (overflow) overflow.style.display = 'block';
            this.style.display = 'none';
        });
    }

    /* ─── UTILS ─── */
    function escHtml(str) {
        return String(str)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;');
    }

    /**
     * Build the HTML body for a SweetAlert2 error modal on a failed review-action.
     * For 422 UnprocessableEntity (ORA-02290) it surfaces the constraint name and
     * the raw Oracle message so the admin can act without opening server logs.
     *
     * @param {number} status  HTTP status code
     * @param {object} body    Parsed JSON body (may be partially empty)
     */
    function _reviewActionBuildErrorHtml(status, body) {
        var primary = escHtml(body.error || ('ดำเนินการไม่สำเร็จ (HTTP ' + status + ')'));
        var html    = '<p style="margin:0 0 8px">' + primary + '</p>';

        if (status === 422 && body.constraint) {
            html += '<p style="margin:0 0 4px;font-size:.85em;color:#555">' +
                        '<strong>Constraint:</strong> ' + escHtml(body.constraint) +
                    '</p>';
        }
        if (status === 422 && body.oracleMessage) {
            html += '<p style="margin:0;font-size:.8em;color:#888;word-break:break-all">' +
                        escHtml(body.oracleMessage) +
                    '</p>';
        }
        return html;
    }

    /* ─── INIT ─── */
    renderStatus();
    renderActions();

    if (!document.getElementById('bd-action-popup')) {
        var popupEl = document.createElement('div');
        popupEl.innerHTML =
            '<div class="bd-action-popup" id="bd-action-popup">' +
                '<div class="bd-action-popup-inner">' +
                    '<p class="bd-action-popup-title" id="bd-popup-title"></p>' +
                    '<label class="bd-action-popup-label" id="bd-popup-label"></label>' +
                    '<textarea class="bd-action-popup-textarea" id="bd-popup-textarea" placeholder="ระบุเหตุผล..."></textarea>' +
                    '<p class="bd-action-popup-hint bd-hidden" id="bd-popup-hint">* กรุณาระบุเหตุผล</p>' +
                    '<div class="bd-action-popup-footer">' +
                        '<button class="btn-ghost" id="bd-popup-cancel">ยกเลิก</button>' +
                        '<button class="btn-primary" id="bd-popup-confirm">ยืนยัน</button>' +
                    '</div>' +
                '</div>' +
            '</div>' +
            '<div class="bd-popup-backdrop bd-hidden" id="bd-popup-backdrop"></div>';
        document.body.appendChild(popupEl);

        popup         = document.getElementById('bd-action-popup');
        backdrop      = document.getElementById('bd-popup-backdrop');
        popupTitle    = document.getElementById('bd-popup-title');
        popupLabel    = document.getElementById('bd-popup-label');
        popupTextarea = document.getElementById('bd-popup-textarea');
        popupHint     = document.getElementById('bd-popup-hint');
        popupCancel   = document.getElementById('bd-popup-cancel');
        popupConfirm  = document.getElementById('bd-popup-confirm');

        if (popupCancel) popupCancel.addEventListener('click', closePopup);
        if (backdrop)    backdrop.addEventListener('click', closePopup);
        if (popupTextarea) {
            popupTextarea.addEventListener('input', function () {
                var cfg = currentAction ? actionConfig[currentAction] : null;
                if (!cfg) return;
                var hasContent = popupTextarea.value.trim().length > 0;
                if (popupConfirm) popupConfirm.disabled = cfg.required && !hasContent;
                if (popupHint) {
                    if (cfg.required && !hasContent) {
                        popupHint.classList.remove('bd-hidden');
                    } else {
                        popupHint.classList.add('bd-hidden');
                    }
                }
            });
        }
        if (popupConfirm) {
            popupConfirm.addEventListener('click', handleConfirm);
        }
    }

    /**
     * Detail table filter (entry-status radio + live keyword search). Shared
     * by the สรุปงบประมาณ / สมองกล / Asset tabs. A cat-row shows when it
     * matches BOTH the radio mode (all/filled/empty) AND the search box
     * (auto-filter by the account/item label in the first column — name or
     * code); its month-rows (if expanded) follow the same show/hide. Section
     * + subtotal rows hide only when they have cat-rows and all of them were
     * filtered out — a group that's empty by structure (0 cat-rows, e.g. a
     * brain CT group with no data) must still show its header, or the fixed
     * 4-group layout would break.
     */
    function filterDetailTable(tableId, radioName, searchId) {
        var table = document.getElementById(tableId);
        if (!table) return;

        var modeEl = document.querySelector('input[name="' + radioName + '"]:checked');
        var mode   = modeEl ? modeEl.value : 'all';
        var searchEl = document.getElementById(searchId);
        var q = (searchEl ? searchEl.value : '').trim().toLowerCase();

        table.querySelectorAll('tr.bd-cat-row').forEach(function (row) {
            var hasValue = row.dataset.hasValue === '1';
            var modeOk   = mode === 'all' ? true : (mode === 'filled' ? hasValue : !hasValue);
            var label    = (row.cells[0] ? row.cells[0].textContent : '').toLowerCase();
            var textOk   = !q || label.indexOf(q) !== -1;
            var show     = modeOk && textOk;
            row.style.display = show ? '' : 'none';

            var catId = row.dataset.cat;
            if (catId) {
                table.querySelectorAll('tr.month-row[data-parent="' + catId + '"]')
                    .forEach(function (mr) {
                        mr.style.display = (show && row.dataset.expanded === 'true') ? '' : 'none';
                    });
            }
        });

        table.querySelectorAll('tr.bd-section-row[data-section]').forEach(function (secRow) {
            var key = secRow.dataset.section;
            var catRows = table.querySelectorAll('tr.bd-cat-row[data-section="' + key + '"]');
            var total = catRows.length;
            var anyVisible = false;
            catRows.forEach(function (r) { if (r.style.display !== 'none') anyVisible = true; });
            var show = (total === 0 || anyVisible);
            secRow.style.display = show ? '' : 'none';
            var subRow = table.querySelector('tr.group-subtotal-row[data-group="' + key + '"]');
            if (subRow) subRow.style.display = show ? '' : 'none';
        });

        // Re-apply negative-value coloring — filtering can reveal/hide cells and the
        // section header's own totals cell text doesn't change, so this is cheap either way.
        if (typeof window.btColorizeNegatives === 'function') window.btColorizeNegatives(table);
    }

    /* ─── BUDGET FILTER (Tab 3) — radio + search both call this (param ignored) ─── */
    window.applyBudgetFilter = function () {
        filterDetailTable('budgetSummaryTable', 'budgetFilter', 'budgetSearch');
    };

    /* ─── BRAIN FILTER (Tab 4) — radio + search both call this (param ignored) ─── */
    window.applyBrainFilter = function () {
        filterDetailTable('brainSummaryTable', 'brainFilter', 'brainSearch');
    };

    /* ─── ASSET TAB SWITCH (Tab 5) ─── */
    /**
     * Switches the active tab in the account breakdown (Asset tab). Toggling
     * `.active` matches the `.abb-tab.active` CSS rule. Monthly Actual/Forecast
     * cell IDs (`abb-actual-{m}`, `abb-main-{m}`, m = 1..12) match the Create
     * wizard's naming convention. Does NOT filter assetSummaryTable — every
     * section always renders here; filtering is handled separately by
     * applyAssetFilter (radio: all / has-value / no-value).
     */
    window.switchAssetTab = function (btn, accountCode) {
        var data = (window.__assetData || {})[accountCode];
        if (!data) return;

        document.querySelectorAll('#abbTabs .abb-tab').forEach(function (b) {
            b.classList.toggle('active', b.dataset.accountCode === accountCode);
        });

        var labelEl = document.getElementById('abbAccountLabel');
        var valueEl = document.getElementById('abbBudgetValue');
        if (labelEl) labelEl.textContent = 'งบประมาณรวม (' + accountCode + ')';
        if (valueEl) valueEl.textContent =
            (data.budget || 0).toLocaleString('th-TH', { minimumFractionDigits: 2 });

        var fmt = function (v) {
            return v === 0 ? '0' : Number(v).toLocaleString('th-TH');
        };
        var actualTotal = 0, forecastTotal = 0;
        for (var m = 1; m <= 12; m++) {
            var aVal = (data.monthlyActual   && data.monthlyActual[m - 1])   || 0;
            var fVal = (data.monthlyForecast && data.monthlyForecast[m - 1]) || 0;
            actualTotal   += aVal;
            forecastTotal += fVal;
            var aCell = document.getElementById('abb-actual-' + m);
            var fCell = document.getElementById('abb-main-'   + m);
            if (aCell) aCell.textContent = fmt(aVal);
            if (fCell) fCell.textContent = fmt(fVal);
        }
        var aTotEl = document.getElementById('abb-actual-total');
        var fTotEl = document.getElementById('abb-main-total');
        if (aTotEl) aTotEl.textContent = fmt(actualTotal);
        if (fTotEl) fTotEl.textContent = fmt(forecastTotal);
    };

    /* ─── ASSET FILTER (Tab 5) — radio + search both call this (param ignored) ─── */
    window.applyAssetFilter = function () {
        filterDetailTable('assetSummaryTable', 'assetFilter', 'assetSearch');
    };

    /**
     * Negative-value coloring on initial load. This file's <script> tag sits
     * at the bottom of Detail.cshtml's body, so the tables are already in the
     * DOM by the time this IIFE runs — no DOMContentLoaded wrapper needed
     * (matches the rest of this file, which runs its top-level setup the
     * same way).
     */
    if (typeof window.btColorizeNegatives === 'function') {
        ['budgetSummaryTable', 'brainSummaryTable', 'assetSummaryTable'].forEach(function (id) {
            window.btColorizeNegatives(document.getElementById(id));
        });
    }

}());

/* ─── COMMENT EDITOR (Quill) + ATTACHMENT + SEND ─── */
const quill = new Quill('#bd-quill-editor', {
    theme: 'snow',
    placeholder: 'เขียนความคิดเห็น...',
    modules: {
        toolbar: [
            [{ 'header': [1, 2, 3, false] }],
            ['bold', 'italic', 'underline', 'strike'],
            [{ 'color': [] }, { 'background': [] }],
            [{ 'list': 'ordered' }, { 'list': 'bullet' }],
            ['blockquote', 'code-block'],
            ['link', 'image'],
            [{ 'align': [] }],
            ['clean']
        ]
    }
});

// ── Image upload helper ────────────────────────────────────────
async function uploadAndInsertImage(file) {
    const MAX_IMG = 5 * 1024 * 1024;
    if (file.size > MAX_IMG) {
        alert('ขนาดรูปภาพต้องไม่เกิน 5 MB');
        return;
    }
    const form = new FormData();
    form.append('file', file);
    let url;
    try {
        const res = await fetch(btApi.budget.image(), { method: 'POST', body: form });
        if (!res.ok) {
            const err = await res.json().catch(() => ({}));
            alert(err.error || 'ไม่สามารถอัปโหลดรูปภาพได้');
            return;
        }
        ({ url } = await res.json());
    } catch {
        alert('เกิดข้อผิดพลาดในการเชื่อมต่อ');
        return;
    }
    const range = quill.getSelection(true);
    quill.insertEmbed(range ? range.index : quill.getLength(), 'image', url, 'user');
    quill.setSelection((range ? range.index : quill.getLength()) + 1);
}

// Replace default image handler (which prompts for base64)
quill.getModule('toolbar').addHandler('image', () => {
    const input = document.createElement('input');
    input.type = 'file';
    input.accept = 'image/jpeg,image/png,image/gif,image/webp';
    input.onchange = () => { if (input.files[0]) uploadAndInsertImage(input.files[0]); };
    input.click();
});

quill.root.addEventListener('paste', (e) => {
    const items = Array.from(e.clipboardData?.items ?? []);
    const imgItem = items.find(i => i.type.startsWith('image/'));
    if (!imgItem) return;          // let Quill handle text paste normally
    e.preventDefault();
    const file = imgItem.getAsFile();
    if (file) uploadAndInsertImage(file);
});

quill.root.addEventListener('dragover', (e) => e.preventDefault());
quill.root.addEventListener('drop', (e) => {
    const files = Array.from(e.dataTransfer?.files ?? []);
    const imgFile = files.find(f => f.type.startsWith('image/'));
    if (!imgFile) return;
    e.preventDefault();
    uploadAndInsertImage(imgFile);
});

const MAX_CHARS = 1800;
const WARN_THRESHOLD = 1620; // 90%
quill.on('text-change', function () {
    const len     = quill.getLength() - 1; // Quill always counts trailing \n
    const counter = document.getElementById('bd-char-counter');
    counter.textContent = `${len} / ${MAX_CHARS}`;
    counter.classList.toggle('bd-counter-warn',  len >= WARN_THRESHOLD && len < MAX_CHARS);
    counter.classList.toggle('bd-counter-limit', len >= MAX_CHARS);
});

// requestGuid is available via window.__bdPage.id (set above)
var requestGuid = (window.__bdPage || {}).id || '';

// ── File attachment handlers ──────────────────────────────
document.getElementById('bd-attach-btn')?.addEventListener('click', () => {
    document.getElementById('bd-file-input').click();
});

document.getElementById('bd-file-input')?.addEventListener('change', function () {
    const file = this.files[0];
    if (!file) return;
    document.getElementById('bd-file-preview-name').textContent = file.name;
    document.getElementById('bd-file-preview').style.display = 'flex';
});

document.getElementById('bd-file-remove')?.addEventListener('click', () => {
    document.getElementById('bd-file-input').value = '';
    document.getElementById('bd-file-preview').style.display = 'none';
});

// ── Send comment (with optional file upload) ──────────────
document.getElementById('bd-send-btn')?.addEventListener('click', async () => {
    const btn = document.getElementById('bd-send-btn');
    try {
        // Use root.innerHTML — works across all Quill versions
        const html      = (quill.root.innerHTML || '').trim();
        const textOnly  = quill.getText().trim();
        const fileInput = document.getElementById('bd-file-input');
        const hasFile   = fileInput.files.length > 0;

        if ((!textOnly || textOnly === '\n') && !hasFile) return;

        if (textOnly.replace(/\n$/, '').length > MAX_CHARS) {
            alert('ข้อความยาวเกิน ' + MAX_CHARS + ' ตัวอักษร');
            return;
        }

        if (btn) btn.disabled = true;

        let attachmentPath = null;
        if (hasFile) {
            const fd = new FormData();
            fd.append('file', fileInput.files[0]);
            const upRes = await fetch(btApi.budget.attachment(), {
                method: 'POST', body: fd
            });
            if (!upRes.ok) {
                alert('อัปโหลดไฟล์ไม่สำเร็จ (' + upRes.status + ')');
                return;
            }
            const upData = await upRes.json();
            attachmentPath = upData.url;
        }

        const res = await fetch(btApi.budget.comment(requestGuid), {
            method:  'POST',
            headers: { 'Content-Type': 'application/json' },
            body:    JSON.stringify({ text: html, attachmentPath })
        });

        if (res.ok) {
            quill.setText('');
            fileInput.value = '';
            document.getElementById('bd-file-preview').style.display = 'none';
            location.reload();
        } else {
            let msg = 'ส่งความคิดเห็นไม่สำเร็จ (' + res.status + ')';
            try {
                const err = await res.json();
                if (err?.error) msg += ': ' + err.error;
            } catch { /* ignore non-JSON body */ }
            alert(msg);
            console.error('[AddComment] API error', res.status);
        }
    } catch (ex) {
        console.error('[AddComment] Unexpected error:', ex);
        alert('เกิดข้อผิดพลาดที่ไม่คาดคิด กรุณาลองใหม่');
    } finally {
        if (btn) btn.disabled = false;
    }
});

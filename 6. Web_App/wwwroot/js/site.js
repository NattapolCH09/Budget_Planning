// ── Test Mode Switcher ─────────────────────────────────────────
(function () {
    'use strict';

    var wrapper  = document.getElementById('tmSwitcher');
    var trigger  = document.getElementById('tmTrigger');
    var panel    = document.getElementById('tmPanel');
    var form     = document.getElementById('tmForm');

    if (!wrapper || !trigger || !panel) return;

    var radios = form ? Array.from(form.querySelectorAll('.tm-radio')) : [];

    // ── Open / close ──────────────────────────────────────────

    function openPanel() {
        panel.hidden = false;
        trigger.setAttribute('aria-expanded', 'true');
    }

    function closePanel() {
        panel.hidden = true;
        trigger.setAttribute('aria-expanded', 'false');
    }

    trigger.addEventListener('click', function (e) {
        e.stopPropagation();
        panel.hidden ? openPanel() : closePanel();
    });

    document.addEventListener('click', function (e) {
        if (!panel.hidden && !wrapper.contains(e.target)) closePanel();
    });

    document.addEventListener('keydown', function (e) {
        if (e.key === 'Escape' && !panel.hidden) closePanel();
    });

    // ── Role radio change (is-checked highlight only) ─────────

    radios.forEach(function (radio) {
        radio.addEventListener('change', function () {
            radios.forEach(function (r) {
                r.closest('.tm-role-opt').classList.toggle('is-checked', r.checked);
            });
        });
    });

    // ── Person-picker ─────────────────────────────────────────

    var userSearch  = document.getElementById('tmUserSearch');
    var userResults = document.getElementById('tmUserResults');
    var userIdInput = document.getElementById('tmUserId');
    var userPicked  = document.getElementById('tmUserPicked');
    var searchTimer = null;

    if (userSearch && userResults) {
        userSearch.addEventListener('input', function () {
            var q = userSearch.value.trim();
            clearTimeout(searchTimer);
            if (!q) { userResults.hidden = true; userResults.innerHTML = ''; return; }
            searchTimer = setTimeout(function () { runUserSearch(q); }, 250);
        });
    }

    function runUserSearch(q) {
        fetch(window.apiUrl('Settings/SearchUsers?q=' + encodeURIComponent(q)))
            .then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); })
            .then(function (items) {
                userResults.innerHTML = '';
                if (!items.length) {
                    userResults.innerHTML = '<div class="tm-user-empty">ไม่พบผู้ใช้</div>';
                } else {
                    items.forEach(function (u) {
                        var row = document.createElement('button');
                        row.type = 'button';
                        row.className = 'tm-user-row';
                        row.textContent = u.userId + ' — ' + (u.userName || '') +
                                          ' · ' + u.role + ' · ' + u.deptCount + ' แผนก';
                        row.addEventListener('click', function () { pickUser(u); });
                        userResults.appendChild(row);
                    });
                }
                userResults.hidden = false;
            })
            .catch(function () {
                userResults.innerHTML = '<div class="tm-user-empty">ค้นหาไม่ได้</div>';
                userResults.hidden = false;
            });
    }

    function pickUser(u) {
        if (userIdInput) userIdInput.value = u.userId;
        if (userPicked) {
            userPicked.innerHTML = 'เลือก: <strong>' + esc(u.userId) + '</strong> — ' + esc(u.userName || '') +
                ' (' + esc(u.role) + ', ' + u.deptCount + ' แผนก) ' +
                '<a href="#" class="tm-user-clear">ล้าง</a>';
            userPicked.hidden = false;
            var clr = userPicked.querySelector('.tm-user-clear');
            if (clr) clr.addEventListener('click', function (e) { e.preventDefault(); clearUser(); });
        }
        userResults.hidden = true;
        if (userSearch) userSearch.value = '';
    }

    function clearUser() {
        if (userIdInput) userIdInput.value = '';
        if (userPicked) { userPicked.hidden = true; userPicked.innerHTML = ''; }
    }

    function esc(s) {
        return String(s || '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
    }
})();

// ── Sidebar toggle ─────────────────────────────────────────────
(function () {
    const STORAGE_KEY = 'sidebar-collapsed';
    const shell = document.getElementById('shell');
    const btn   = document.getElementById('bt-toggle');

    if (!shell || !btn) return;

    function setCollapsed(collapsed) {
        shell.classList.toggle('collapsed', collapsed);
        btn.setAttribute('aria-expanded', String(!collapsed));
        try { localStorage.setItem(STORAGE_KEY, collapsed ? '1' : '0'); } catch (_) {}
    }

    // Restore persisted state
    try {
        if (localStorage.getItem(STORAGE_KEY) === '1') setCollapsed(true);
    } catch (_) {}

    btn.addEventListener('click', function () {
        setCollapsed(!shell.classList.contains('collapsed'));
    });
})();

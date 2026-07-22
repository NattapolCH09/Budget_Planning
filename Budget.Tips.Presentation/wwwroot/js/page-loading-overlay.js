/* ──────────────────────────────────────────────────────────────────────
   Page loading overlay helpers — reference-counted so nested show/hide
   pairs (DOMContentLoaded → fetch → cascading fetch) all close cleanly.
   The overlay only goes away when the LAST hide fires (count back to 0).
   Pages that never call these never see the overlay.
   ────────────────────────────────────────────────────────────────────── */
(function () {
    let _count = 0;
    const root = function () { return document.getElementById('btPageLoading'); };
    const txt  = function () { return document.getElementById('btPageLoadingText'); };

    window.btShowPageLoading = function (msg) {
        _count++;
        const el = root();
        if (!el) return;
        if (msg && txt()) txt().textContent = msg;
        else if (txt() && _count === 1) txt().textContent = 'กำลังโหลดข้อมูล...';
        el.classList.add('show');
        el.setAttribute('aria-hidden', 'false');
    };
    window.btHidePageLoading = function () {
        _count = Math.max(0, _count - 1);
        if (_count > 0) return;
        const el = root();
        if (!el) return;
        el.classList.remove('show');
        el.setAttribute('aria-hidden', 'true');
    };
})();

/* ──────────────────────────────────────────────────────────────────────
   Negative-value coloring — shared by detail.js and wizard.js so every
   budget table (Detail summary/brain/asset, Create/Edit OPEX grid + brain
   panel + asset panel) colors negative Budget/Actual/Forecast/Remaining
   cells the same way. Display-only: toggles a CSS class, never touches
   the underlying value. Re-run this after anything that repaints a
   table's cell text (filtering, recalculating, expanding a row).
   ────────────────────────────────────────────────────────────────────── */
window.btColorizeNegatives = function (root) {
    if (!root) return;
    root.querySelectorAll('td, th, span').forEach(function (el) {
        if (el.querySelector('input, select, table')) return;      // skip containers/editable
        var txt = (el.textContent || '').trim();
        var isNeg = /^-[\d,]+(\.\d+)?$/.test(txt);                  // whole text is a negative number
        el.classList.toggle('bt-neg-val', isNeg);
    });
};

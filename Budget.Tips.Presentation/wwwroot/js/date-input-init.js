/* ──────────────────────────────────────────────────────────────────────
   Global dd/mm/yyyy date-picker init.
   Chrome on Windows ignores <html lang> + per-input lang attributes for
   <input type="date">; it always uses the OS regional setting. So
   lang="en-GB" alone wasn't enough — every page still showed mm/dd/yyyy
   on Thai-Windows machines.
   Fix: flatpickr (already bundled in /lib/flatpickr/) replaces the
   native picker on every <input type="date"> with:
     - dateFormat: 'Y-m-d'   → underlying value stays ISO for JS / server
     - altInput: true        → visible companion input
     - altFormat: 'd/m/Y'    → user sees DD/MM/YYYY everywhere
     - allowInput: true      → user can type the date as well as pick it
   min / max attributes already on the input (e.g. 2027-01-01 →
   2029-12-31 on brain/asset modals) are read automatically.
   Inline onchange="…" handlers continue to fire because flatpickr
   triggers a native 'change' event on the source input when the
   value is updated. The original input keeps its ID so any
   document.getElementById('brainAddStart').value still returns ISO.
   ────────────────────────────────────────────────────────────────────── */

/**
 * btInitDateInputs — converts every <input type="date"> inside `scope` to a
 * flatpickr that DISPLAYS dd/mm/yyyy (altInput) while keeping ISO Y-m-d as value.
 * Calling it on a scope that already contains initialised inputs is safe (el._flatpickr guard).
 * wizard.js calls this after btRenderSubRows writes fresh modal inputs to the DOM.
 */
window.btInitDateInputs = function (scope) {
    if (typeof flatpickr === 'undefined') return;
    var root = scope || document;
    root.querySelectorAll('input[type="date"]').forEach(function (el) {
        if (el._flatpickr) return;   // never double-init
        flatpickr(el, {
            dateFormat: 'Y-m-d',
            altInput:   true,
            altFormat:  'd/m/Y',
            allowInput: true,
            onReady: function (_, __, fp) {
                if (!fp.altInput) return;

                // 1. Placeholder
                fp.altInput.placeholder = 'dd/mm/yyyy';

                // 2. Disabled source → disabled altInput (Forecast locked rows).
                if (fp.input.disabled) fp.altInput.disabled = true;

                // 3. Auto-slash as the user types — strip non-digits, rebuild dd/mm/yyyy.
                //    Paste fires the same 'input' event so it works identically to typing.
                //    Skip flatpickr's own programmatic writes (they don't fire 'input').
                fp.altInput.addEventListener('input', function (ev) {
                    if (ev.inputType === undefined && !ev.isTrusted) return;
                    const digits = (this.value || '').replace(/\D/g, '').slice(0, 8);
                    let out = digits.slice(0, 2);
                    if (digits.length >= 3) out += '/' + digits.slice(2, 4);
                    if (digits.length >= 5) out += '/' + digits.slice(4, 8);
                    if (out !== this.value) this.value = out;
                });
            },
        });
    });
};
document.addEventListener('DOMContentLoaded', function () { window.btInitDateInputs(document); });

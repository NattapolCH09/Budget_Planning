
(function () {
    function updateAltBE(inst) {
        if (!inst?.altInput || !inst.selectedDates?.length) return;
        inst.altInput.value = DateEra.toDisplayBE(inst.selectedDates[0]);
    }
    function updateYearBE(inst) {
        if (!inst?.currentYearElement) return;
        const ceYear = inst.currentYear;
        inst.currentYearElement.value = ceYear + 543;
    }
    function normalizeToISO(val) {
        if (!val) return null;
        const fromDisplay = DateEra.parseDisplayToISO(val);
        return fromDisplay || val;
    }

    /**
     * input mask สำหรับ altInput (dd/MM/yyyy, พ.ศ.)
     */
    const pad2 = n => String(n).padStart(2, "0");
    const clamp = (n, lo, hi) => Math.max(lo, Math.min(hi, n));
    function daysInMonthCE(mm, yyyyCE) { return new Date(yyyyCE, mm, 0).getDate(); }

    function formatMask(raw) {
        const digits = (raw || "").replace(/\D/g, "");
        let d = digits.slice(0, 2);
        let m = digits.slice(2, 4);
        let y = digits.slice(4, 8);

        if (d.length === 2) d = pad2(clamp(+d, 1, 31));
        else if (d.length === 1 && +d >= 4) d = pad2(+d);
        if (m.length === 2) m = pad2(clamp(+m, 1, 12));
        else if (m.length === 1 && +m >= 2) m = pad2(+m);
        if (y.length > 4) y = y.slice(0, 4);

        /**
         * ถ้ามีเดือน+ปีครบแล้ว ให้ clamp วันตามจำนวนวันจริง
         */
        if (d && m && y.length === 4) {
            const ce = DateEra.isBE(+y) ? DateEra.toCE(+y) : +y;
            d = pad2(clamp(+d, 1, daysInMonthCE(+m, ce)));
        }

        let out = "";
        if (d) out += d;
        if (m || digits.length > 2) out += (out ? "/" : "") + (m || "");
        if (y || digits.length > 4) out += (out.endsWith("/") ? "" : "/") + (y || "");
        return out.slice(0, 10); // dd/MM/yyyy
    }

    function attachInputMask(inst) {
        const ai = inst?.altInput;
        if (!ai || ai._beMaskAttached) return;
        ai._beMaskAttached = true;

        ai.setAttribute("inputmode", "numeric");
        ai.setAttribute("maxlength", "10"); // dd/MM/yyyy

        /**
         * กันการพิมพ์ตัวที่ไม่ใช่เลข (เราจะจัดการ '/' ให้อัตโนมัติเอง)
         */
        ai.addEventListener("keydown", (ev) => {
            const ok = ["Backspace", "Delete", "ArrowLeft", "ArrowRight", "Tab", "Home", "End"].includes(ev.key);
            if (ok) return;
            if (ev.key === "/") { ev.preventDefault(); return; }
            if (!/^\d$/.test(ev.key)) ev.preventDefault();
        });

        ai.addEventListener("input", () => {
            const masked = formatMask(ai.value);
            ai.value = masked;
            /**
             * ครบรูปแบบแล้ว → sync เข้า flatpickr (และ value จริงแบบ ISO)
             */
            if (masked.length === 10) {
                const iso = DateEra.parseDisplayToISO(masked);
                if (iso) inst.setDate(iso, false); // ไม่ต้อง trigger change ซ้ำ ๆ
            }
        });

        ai.addEventListener("blur", () => {
            const masked = formatMask(ai.value);
            ai.value = masked;
            const iso = DateEra.parseDisplayToISO(masked);
            if (iso) inst.setDate(iso, true); // อัปเดตจริงเมื่อออกจากช่อง
        });
    }

    document.addEventListener('DOMContentLoaded', function () {
        if (typeof flatpickr === 'undefined') {
            console.error('Flatpickr not loaded');
            return;
        }
        if (window.flatpickr?.l10ns?.th) flatpickr.localize(flatpickr.l10ns.th);

        document.querySelectorAll('input[data-role="be-date"]').forEach(function (el) {
            el.setAttribute('type', 'text');

            flatpickr(el, {
                allowInput: true,
                dateFormat: 'Y-m-d',   // ค่าที่ submit (ค.ศ.)
                altInput: true,
                altFormat: 'd/m/Y',
                defaultDate: normalizeToISO(el.value),

                onReady: (_, __, inst) => { updateAltBE(inst); updateYearBE(inst); attachInputMask(inst); },
                onOpen: (_, __, inst) => { updateYearBE(inst); attachInputMask(inst); },
                onYearChange: (_, __, inst) => { updateYearBE(inst); },
                onMonthChange: (_, __, inst) => { updateYearBE(inst); },
                onValueUpdate: (_, __, inst) => { updateAltBE(inst); updateYearBE(inst); attachInputMask(inst); },

                parseDate: (input) => {
                    const iso = DateEra.parseDisplayToISO(input);
                    return iso ? new Date(iso) : new Date(input);
                }
            });
        });
    });
})();


/**
 * แปลงสตริงวันที่ให้เป็น dd/MM/yyyy (พ.ศ.)
 */
function fmtThaiBE(dateStr) {
    if (!dateStr) return "-";

    /**
     * parser หลวมๆ รองรับ 3 รูปแบบหลัก
     */
    const s = String(dateStr).trim();
    let m;

    // 1) dd/MM/yyyy หรือ dd-MM-yyyy (ทั้ง ค.ศ./พ.ศ.)
    m = s.match(/^(\d{1,2})[\/\-](\d{1,2})[\/\-](\d{4})$/);
    if (m) {
        let d = +m[1], mo = +m[2], y = +m[3];
        if (y >= 2400) y -= 543;           // ถ้าเป็น พ.ศ. แปลงเป็น ค.ศ. ก่อนสร้าง Date
        const dt = new Date(y, mo - 1, d);
        if (!isNaN(dt)) {
            const dd = String(dt.getDate()).padStart(2, "0");
            const mm = String(dt.getMonth() + 1).padStart(2, "0");
            const yyyy = dt.getFullYear() + 543;
            return `${dd}/${mm}/${yyyy}`;
        }
    }

    // 2) yyyy-mm-dd (ISO สั้น)
    m = s.match(/^(\d{4})-(\d{1,2})-(\d{1,2})$/);
    if (m) {
        const y = +m[1], mo = +m[2], d = +m[3];
        const dt = new Date(y, mo - 1, d);
        if (!isNaN(dt)) {
            const dd = String(dt.getDate()).padStart(2, "0");
            const mm = String(dt.getMonth() + 1).padStart(2, "0");
            const yyyy = dt.getFullYear() + 543;
            return `${dd}/${mm}/${yyyy}`;
        }
    }

    // 3) Fallback: ให้ Date พยายาม parse เอง
    const dt = new Date(s);
    if (!isNaN(dt)) {
        const dd = String(dt.getDate()).padStart(2, "0");
        const mm = String(dt.getMonth() + 1).padStart(2, "0");
        const yyyy = dt.getFullYear() + 543;
        return `${dd}/${mm}/${yyyy}`;
    }

    return "-";
}

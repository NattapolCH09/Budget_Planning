/**
 * Utility กลาง: แปลงปี พ.ศ. ↔ ค.ศ. และ parse/format
 */
window.DateEra = (() => {
    const isBE = y => y >= 2400;
    const toBE = ce => ce + 543;
    const toCE = be => be - 543;
    const pad = n => String(n).padStart(2, '0');

    /**
     * Date -> 'dd/MM/พ.ศ.'
     */
    function toDisplayBE(date) {
        if (!(date instanceof Date) || isNaN(date)) return '';
        const d = date.getDate(), m = date.getMonth() + 1, y = date.getFullYear();
        return `${pad(d)}/${pad(m)}/${toBE(y)}`;
    }

    /**
     * 'dd/MM/yyyy(พ.ศ./ค.ศ.)' -> 'YYYY-MM-DD' (ค.ศ./ISO)
     */
    function parseDisplayToISO(text) {
        if (!text) return null;
        const m = text.trim().match(/^(\d{1,2})[\/\-](\d{1,2})[\/\-](\d{4})$/);
        if (!m) return null;
        const dd = +m[1], mm = +m[2], yyyy = +m[3];
        const ce = isBE(yyyy) ? toCE(yyyy) : yyyy;
        const dt = new Date(ce, mm - 1, dd);
        if (isNaN(dt)) return null;
        return `${dt.getFullYear()}-${pad(mm)}-${pad(dd)}`;
    }

    return { isBE, toBE, toCE, toDisplayBE, parseDisplayToISO };
})();

/**
 * Client-side sortable column headers for flat data tables.
 * Auto-initialises via event delegation — no per-table setup needed.
 * Opt-in: add class="sortable" to the <table>; exclude columns with class="no-sort".
 */
(function () {
    'use strict';

    function detectType(values) {
        if (values.length === 0) return 'text';
        var numRe  = /^[\d,.฿\s]+$/;
        var dateRe = /^\d{2}\/\d{2}\/\d{4}$/;
        if (values.every(function (v) { return dateRe.test(v.trim()); })) return 'date';
        if (values.every(function (v) {
            return numRe.test(v.trim()) && !isNaN(parseFloat(v.replace(/[,\s฿]/g, '')));
        })) return 'number';
        return 'text';
    }

    function sortKey(type, raw) {
        if (raw === '') return null;
        if (type === 'number') {
            var n = parseFloat(raw.replace(/[,\s฿]/g, ''));
            return isNaN(n) ? null : n;
        }
        if (type === 'date') {
            var parts = raw.split('/');
            return parts.length === 3 ? parts[2] + parts[1] + parts[0] : null;
        }
        return raw;
    }

    function cellValue(td) {
        if (!td) return '';
        return (td.dataset.sortValue !== undefined
            ? td.dataset.sortValue
            : td.textContent
        ).trim();
    }

    function clearIndicators(thead) {
        thead.querySelectorAll('th[data-sort-dir]').forEach(function (th) {
            th.removeAttribute('data-sort-dir');
        });
    }

    document.addEventListener('click', function (ev) {
        var th = ev.target.closest('table.sortable thead th');
        if (!th || th.classList.contains('no-sort')) return;

        var table = th.closest('table.sortable');
        var thead = table.tHead;
        var tbody = table.tBodies[0];
        if (!tbody) return;

        var colIdx = Array.from(th.parentNode.children).indexOf(th);
        var curDir = th.getAttribute('data-sort-dir');
        var newDir = curDir === 'asc' ? 'desc' : 'asc';

        clearIndicators(thead);
        th.setAttribute('data-sort-dir', newDir);

        var rows = Array.from(tbody.querySelectorAll(':scope > tr'));

        var samples = rows
            .map(function (r) { return cellValue(r.cells[colIdx]); })
            .filter(function (v) { return v !== ''; });

        var type = detectType(samples);

        rows.sort(function (a, b) {
            var rawA = cellValue(a.cells[colIdx]);
            var rawB = cellValue(b.cells[colIdx]);

            if (rawA === '' && rawB === '') return 0;
            if (rawA === '') return 1;
            if (rawB === '') return -1;

            var kA = sortKey(type, rawA);
            var kB = sortKey(type, rawB);

            if (kA === null && kB === null) return 0;
            if (kA === null) return 1;
            if (kB === null) return -1;

            var cmp;
            if (type === 'text') {
                cmp = rawA.localeCompare(rawB, 'th', { sensitivity: 'base' });
            } else {
                cmp = kA < kB ? -1 : kA > kB ? 1 : 0;
            }
            return newDir === 'asc' ? cmp : -cmp;
        });

        var frag = document.createDocumentFragment();
        rows.forEach(function (r) { frag.appendChild(r); });
        tbody.appendChild(frag);
    });
}());

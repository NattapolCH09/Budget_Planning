(function () {
    'use strict';

    // ── Constants ─────────────────────────────────────────────────────────────
    var POLL_INTERVAL_MS  = 1500;   // how often to ask the server for progress
    var MAX_POLL_FAILURES = 5;      // consecutive network errors before giving up

    // ── State ─────────────────────────────────────────────────────────────────
    var _pollTimer    = null;
    var _inFlight     = false;   // true while a job is running — blocks duplicate submits
    var _polling      = false;   // true while a single poll fetch is in-flight
    var _pollFailures = 0;       // consecutive network-error count

    // ── Date parser ───────────────────────────────────────────────────────────
    // Accepts DD/MM/YYYY (Thai BE datepicker) or YYYY-MM-DD (ISO hidden input).
    function parseDate(str) {
        if (!str) return null;
        var parts = str.split('/');
        if (parts.length === 3) return new Date(+parts[2], parts[1] - 1, +parts[0]);
        return new Date(str);
    }

    // ── Status banner (below the card) ────────────────────────────────────────
    function clearStatus() {
        var el = document.getElementById('rp-status');
        el.hidden    = true;
        el.className = 'rp-status';
        el.innerHTML = '';
    }

    function setStatus(type, msg) {
        clearStatus();
        var el   = document.getElementById('rp-status');
        var icon = type === 'success' ? '✓' : '✕';
        el.className = 'rp-status rp-status--' + type;
        el.innerHTML = '<span aria-hidden="true">' + icon + '</span><span>' + escHtml(msg) + '</span>';
        el.hidden    = false;
    }

    // ── Submit button / field lock ────────────────────────────────────────────
    var _originalBtnHtml = '<i class="fa-solid fa-download"></i> สร้าง Excel';

    function setLoading(loading) {
        var btn        = document.getElementById('submitBtn');
        var fieldsWrap = document.getElementById('rp-field-lock');

        btn.disabled  = loading;
        btn.innerHTML = loading
            ? '<span class="rp-spinner" aria-hidden="true"></span> กำลังดำเนินการ…'
            : _originalBtnHtml;

        if (fieldsWrap) {
            if (loading) fieldsWrap.classList.add('rp-fields--locked');
            else         fieldsWrap.classList.remove('rp-fields--locked');
        }

        document.querySelectorAll('#reportForm select, #reportForm input[type="text"]')
            .forEach(function (el) { el.disabled = loading; });
    }

    // ── Modal helpers ─────────────────────────────────────────────────────────
    var _modal       = document.getElementById('rp-modal');
    var _modalSpinner = document.getElementById('rp-modal-spinner');
    var _modalStep   = document.getElementById('rp-modal-step');
    var _progressBar = document.getElementById('rp-progress-bar');
    var _progressPct = document.getElementById('rp-progress-pct');
    var _progressTrk = document.getElementById('rp-progress-track');
    var _modalError  = document.getElementById('rp-modal-error');
    var _modalActions = document.getElementById('rp-modal-actions');

    function showModal() {
        _modal.hidden = false;
    }

    function resetModal() {
        _modalSpinner.hidden  = false;
        _modalStep.textContent = 'กำลังเริ่มจัดทำรายงาน...';
        _modalError.hidden    = true;
        _modalError.textContent = '';
        _modalActions.hidden  = true;
        setBarPct(0);
    }

    function hideModal() {
        _modal.hidden = true;
        resetModal();
    }

    function setBarPct(pct) {
        var p = Math.max(0, Math.min(100, pct));
        _progressBar.style.width = p + '%';
        _progressPct.textContent = p + '%';
        _progressTrk.setAttribute('aria-valuenow', p);
    }

    function showModalError(msg) {
        _modalSpinner.hidden    = true;
        _modalError.textContent = msg;
        _modalError.hidden      = false;
        _modalActions.hidden    = false;
    }

    function showModalSuccess() {
        _modalSpinner.hidden = true;
        _modalActions.hidden = false;
    }

    // ── Blob download trigger ─────────────────────────────────────────────────
    function filenameFromDisposition(header) {
        if (!header) return 'report.xlsx';
        var m = header.match(/filename\*=UTF-8''([^;]+)/i);
        if (m) return decodeURIComponent(m[1].trim());
        m = header.match(/filename=([^;]+)/i);
        return m ? m[1].trim().replace(/['"]/g, '') : 'report.xlsx';
    }

    function triggerBlobDownload(blob, filename) {
        var url = URL.createObjectURL(blob);
        var a   = document.createElement('a');
        a.href     = url;
        a.download = filename;
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        URL.revokeObjectURL(url);
    }

    // ── HTML escape (used when inserting untrusted text as innerHTML) ─────────
    function escHtml(str) {
        return String(str)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;');
    }

    // ── Polling ───────────────────────────────────────────────────────────────
    function startPolling(jobId) {
        _pollFailures = 0;
        pollOnce(jobId);   // poll immediately, then on interval
        _pollTimer = setInterval(function () { pollOnce(jobId); }, POLL_INTERVAL_MS);
    }

    function stopPolling() {
        if (_pollTimer) { clearInterval(_pollTimer); _pollTimer = null; }
        _polling = false;
    }

    function pollOnce(jobId) {
        if (_polling) return;   // skip tick if previous fetch is still in-flight
        _polling = true;

        fetch(window.apiUrl('Report/Progress/' + encodeURIComponent(jobId)), { credentials: 'same-origin' })
            .then(function (r) {
                if (!r.ok) throw new Error('HTTP ' + r.status);
                return r.json();
            })
            .then(function (data) {
                _polling      = false;
                _pollFailures = 0;

                if (data.percent !== undefined) setBarPct(data.percent);
                if (data.status)  _modalStep.textContent = data.status;

                if (data.isCompleted) {
                    stopPolling();
                    downloadFile(jobId);
                } else if (data.isFailed) {
                    stopPolling();
                    showModalError(data.errorMessage || 'จัดทำรายงานไม่สำเร็จ กรุณาลองใหม่อีกครั้ง');
                }
            })
            .catch(function () {
                _polling = false;
                _pollFailures++;
                if (_pollFailures >= MAX_POLL_FAILURES) {
                    stopPolling();
                    showModalError('ไม่สามารถติดต่อเซิร์ฟเวอร์ได้ กรุณารีเฟรชหน้าและลองใหม่อีกครั้ง');
                    showModalClose();
                    setLoading(false);
                    _inFlight = false;
                }
            });
    }

    // ── File download after job completes ─────────────────────────────────────
    function downloadFile(jobId) {
        _modalStep.textContent = 'กำลังดาวน์โหลดไฟล์...';

        fetch(window.apiUrl('Report/DownloadGenerated/' + encodeURIComponent(jobId)), { credentials: 'same-origin' })
            .then(function (r) {
                if (!r.ok) {
                    return r.json()
                        .catch(function () { return {}; })
                        .then(function (j) {
                            throw new Error(j.message || 'ไม่สามารถดาวน์โหลดไฟล์ได้');
                        });
                }
                var disp = r.headers.get('Content-Disposition') || '';
                var name = filenameFromDisposition(disp);
                return r.blob().then(function (blob) { return { blob: blob, name: name }; });
            })
            .then(function (result) {
                triggerBlobDownload(result.blob, result.name);
                setBarPct(100);
                _modalStep.textContent = 'จัดทำรายงานเสร็จสิ้น — กำลังดาวน์โหลด';
                showModalSuccess();
            })
            .catch(function (err) {
                showModalError(err.message || 'ไม่สามารถดาวน์โหลดไฟล์ได้ กรุณาลองใหม่อีกครั้ง');
            });
    }

    // ── Modal close ───────────────────────────────────────────────────────────
    document.getElementById('rp-modal-close').addEventListener('click', function () {
        stopPolling();
        hideModal();
        setLoading(false);
        _inFlight = false;
        clearStatus();
    });

    // ── Form submit ───────────────────────────────────────────────────────────
    document.getElementById('reportForm').addEventListener('submit', function (e) {
        e.preventDefault();

        if (_inFlight) return;   // block while a job is in progress

        // Client-side validation — fiscal-year dropdown is `required`, so the
        // browser blocks empty submits. Just sanity-check that an integer landed.
        var fyEl  = document.getElementById('fiscalYear');
        var fyErr = document.getElementById('fiscalYearErr');
        if (fyErr) fyErr.textContent = '';
        clearStatus();

        var fy = parseInt(fyEl?.value, 10);
        if (!fy || isNaN(fy)) {
            if (fyErr) fyErr.textContent = 'กรุณาเลือกปีงบประมาณ';
            return;
        }

        // Collect FormData before disabling inputs (includes the CSRF token)
        var formData = new FormData(this);

        _inFlight = true;
        setLoading(true);
        resetModal();
        showModal();

        fetch(window.apiUrl('Report/StartGenerate'), {
            method:      'POST',
            body:        formData,
            credentials: 'same-origin'
        })
        .then(function (r) {
            if (!r.ok) {
                return r.json()
                    .catch(function () { return {}; })
                    .then(function (j) {
                        throw new Error(j.message || 'เกิดข้อผิดพลาดในการเริ่มจัดทำรายงาน');
                    });
            }
            return r.json();
        })
        .then(function (data) {
            if (!data.jobId) throw new Error('ไม่ได้รับ jobId จากเซิร์ฟเวอร์');
            startPolling(data.jobId);
        })
        .catch(function (err) {
            stopPolling();
            hideModal();
            setStatus('error', err.message || 'ไม่สามารถเชื่อมต่อเซิร์ฟเวอร์ได้');
            setLoading(false);
            _inFlight = false;
        });
    });
}());

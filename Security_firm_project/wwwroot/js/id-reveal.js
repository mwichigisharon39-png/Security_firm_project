// Admin-only "Show" eye for masked ID numbers. The page only ever contains the masked value;
// the full value is fetched on demand from POST /Admin/RevealId (admin + org check, audited)
// and is dropped again when hidden.
(function () {
    function token() {
        var el = document.querySelector('input[name="__RequestVerificationToken"]');
        return el ? el.value : '';
    }
    document.addEventListener('click', function (e) {
        var btn = e.target.closest && e.target.closest('.masked-id-reveal');
        if (!btn) return;
        e.preventDefault();
        var wrap = btn.closest('.masked-id');
        var out = wrap.querySelector('.masked-id-value');
        var icon = btn.querySelector('i');
        if (btn.getAttribute('aria-pressed') === 'true') {
            out.textContent = out.getAttribute('data-masked');
            btn.setAttribute('aria-pressed', 'false');
            btn.title = 'Show full ID'; btn.setAttribute('aria-label', 'Show full ID');
            icon.className = 'bi bi-eye';
            return;
        }
        btn.disabled = true;
        var body = new URLSearchParams({ kind: wrap.getAttribute('data-kind'), id: wrap.getAttribute('data-id') });
        fetch('/Admin/RevealId', {
            method: 'POST', credentials: 'same-origin', cache: 'no-store',
            headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'RequestVerificationToken': token() },
            body: body
        }).then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); })
          .then(function (d) {
              if (!d || !d.ok) throw new Error('denied');
              out.textContent = d.value;
              btn.setAttribute('aria-pressed', 'true');
              btn.title = 'Hide ID'; btn.setAttribute('aria-label', 'Hide ID');
              icon.className = 'bi bi-eye-slash';
          })
          .catch(function () { alert('Could not show this ID. You may not have permission, or your session expired.'); })
          .finally(function () { btn.disabled = false; });
    });
})();
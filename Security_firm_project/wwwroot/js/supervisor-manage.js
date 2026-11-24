(function () {
    // Allocate modal: fill the supervisor, grey out properties they are already in charge of.
    var alloc = document.getElementById('supAllocModal');
    if (alloc) {
        alloc.addEventListener('show.bs.modal', function (ev) {
            var b = ev.relatedTarget; if (!b) return;
            document.getElementById('supAllocId').value = b.getAttribute('data-sup-id') || '';
            document.getElementById('supAllocName').textContent = b.getAttribute('data-sup-name') || '';
            var held = (b.getAttribute('data-in-charge') || '').split(',').filter(Boolean);
            alloc.querySelectorAll('.sup-alloc-prop').forEach(function (c) {
                var has = held.indexOf(c.value) >= 0;
                c.checked = false; c.disabled = has;
                var note = c.parentElement.querySelector('.sup-alloc-note');
                if (note) note.textContent = has ? '(already in charge)' : '';
            });
        });
    }
    // Edit modal: load the form (phone, email, next of kin, reset) from the server so next-of-kin details are never in the list HTML.
    var edit = document.getElementById('supEditModal');
    if (edit) {
        edit.addEventListener('show.bs.modal', function (ev) {
            var b = ev.relatedTarget; if (!b) return;
            var body = document.getElementById('supEditBody');
            document.getElementById('supEditName').textContent = b.getAttribute('data-sup-name') || '';
            body.innerHTML = '<div class="text-muted">Loading…</div>';
            fetch(b.getAttribute('data-sup-edit'), { credentials: 'same-origin', headers: { 'X-Requested-With': 'XMLHttpRequest' } })
                .then(function (r) { if (!r.ok) throw new Error('HTTP ' + r.status); return r.text(); })
                .then(function (html) {
                    body.innerHTML = html;
                    // innerHTML does not run scripts; re-run the next-of-kin field script.
                    body.querySelectorAll('script').forEach(function (old) {
                        var s = document.createElement('script');
                        s.text = old.textContent;
                        old.parentNode.replaceChild(s, old);
                    });
                })
                .catch(function () { body.innerHTML = '<div class="alert alert-danger mb-0">Could not load the form. Close this and try again.</div>'; });
        });
    }
})();
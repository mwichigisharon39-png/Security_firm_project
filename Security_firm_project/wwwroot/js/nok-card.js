// Next-of-kin card (Views/Shared/_NextOfKinCard.cshtml). Values are masked in the page source;
// "Reveal" POSTs to the card's data-reveal-url (server repeats the access check) and the
// full values are dropped again on "Hide" or when the card is collapsed.
(function () {
    if (window.__nokCardInit) return;
    window.__nokCardInit = true;

    function remask(card) {
        card.querySelectorAll('[data-nok-field]').forEach(function (el) {
            var m = el.getAttribute('data-masked');
            el.textContent = m ? m : '-';
        });
        // Also re-mask an ID the admin eye (id-reveal.js) has shown.
        card.querySelectorAll('.masked-id-reveal[aria-pressed="true"]').forEach(function (b) { b.click(); });
        var btn = card.querySelector('.nok-reveal');
        if (btn) {
            btn.setAttribute('aria-pressed', 'false');
            btn.querySelector('span').textContent = 'Reveal contact details';
            btn.querySelector('i').className = 'bi bi-unlock me-1';
        }
    }

    document.addEventListener('shown.bs.collapse', function (e) {
        var card = e.target.closest('[data-nok-card]');
        if (!card || e.target.parentElement !== card) return;
        var t = card.querySelector('.nok-toggle');
        t.setAttribute('aria-expanded', 'true');
        t.querySelector('span').textContent = 'Hide next of kin';
        t.querySelector('i').className = 'bi bi-eye-slash me-1';
    });
    document.addEventListener('hidden.bs.collapse', function (e) {
        var card = e.target.closest('[data-nok-card]');
        if (!card || e.target.parentElement !== card) return;
        var t = card.querySelector('.nok-toggle');
        t.setAttribute('aria-expanded', 'false');
        t.querySelector('span').textContent = 'Show next of kin';
        t.querySelector('i').className = 'bi bi-eye me-1';
        remask(card);
    });

    document.addEventListener('click', function (e) {
        var btn = e.target.closest && e.target.closest('.nok-reveal');
        if (!btn) return;
        e.preventDefault();
        var card = btn.closest('[data-nok-card]');
        if (btn.getAttribute('aria-pressed') === 'true') { remask(card); return; }
        var url = card.getAttribute('data-reveal-url');
        if (!url) return;
        var tokenEl = card.querySelector('input[name="__RequestVerificationToken"]');
        var body = new URLSearchParams();
        card.querySelectorAll('input[data-nok-post]').forEach(function (i) { body.append(i.name, i.value); });
        btn.disabled = true;
        fetch(url, {
            method: 'POST', credentials: 'same-origin', cache: 'no-store',
            headers: { 'Content-Type': 'application/x-www-form-urlencoded', 'RequestVerificationToken': tokenEl ? tokenEl.value : '' },
            body: body
        }).then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); })
          .then(function (d) {
              if (!d || !d.ok) throw new Error('denied');
              card.querySelectorAll('[data-nok-field]').forEach(function (el) {
                  var f = el.getAttribute('data-nok-field');
                  var v = d[f] || '';
                  el.textContent = '';
                  if (!v) { el.textContent = '-'; return; }
                  if (f === 'phone' || f === 'phone2' || f === 'email') {
                      var a = document.createElement('a');
                      a.href = (f === 'email' ? 'mailto:' : 'tel:') + v;
                      a.textContent = v;
                      el.appendChild(a);
                  } else { el.textContent = v; }
              });
              btn.setAttribute('aria-pressed', 'true');
              btn.querySelector('span').textContent = 'Hide contact details';
              btn.querySelector('i').className = 'bi bi-lock me-1';
          })
          .catch(function () { alert('Could not show these details. You may not have permission, or your session expired.'); })
          .finally(function () { btn.disabled = false; });
    });
})();

(function () {
    document.querySelectorAll('[data-pn-root]').forEach(function (root) {
        var backdrop = root.querySelector('[data-pn-backdrop]');
        function closeSheets() {
            root.querySelectorAll('.g-sheet').forEach(function (s) { s.hidden = true; });
            if (backdrop) backdrop.hidden = true;
            document.body.classList.remove('g-sheet-open', 'g-more-open');
        }
        function openSheet(which) {
            var target = root.querySelector('[data-pn-sheet="' + which + '"]');
            if (!target) return;
            var already = !target.hidden;
            closeSheets();
            if (already) return;
            target.hidden = false;
            if (backdrop) backdrop.hidden = false;
            document.body.classList.add('g-sheet-open');
            if (which === 'more') document.body.classList.add('g-more-open');
            var focus = target.querySelector('[data-g-close]');
            if (focus) focus.focus();
        }
        root.addEventListener('click', function (ev) {
            var opener = ev.target.closest('[data-g-open]');
            if (opener && root.contains(opener)) {
                ev.preventDefault();
                openSheet(opener.getAttribute('data-g-open'));
                return;
            }
            if (ev.target.closest('[data-g-close]') || ev.target === backdrop) closeSheets();
        });
        document.addEventListener('keydown', function (ev) {
            if (ev.key === 'Escape' && document.body.classList.contains('g-sheet-open')) closeSheets();
        });
        function syncHash() {
            var h = (location.hash || '').replace('#', '');
            var hashed = root.querySelectorAll('[data-pn-hash]');
            if (!hashed.length) return;
            var known = h === 'coverage' || h === 'incidents' || h === 'complaints';
            hashed.forEach(function (a) {
                var on = a.getAttribute('data-pn-hash') === h && known;
                a.classList.toggle('is-on', on);
                if (on) a.setAttribute('aria-current', 'page');
                else a.removeAttribute('aria-current');
            });
            var home = root.querySelector('[data-pn-home]');
            if (!home) return;
            var path = location.pathname.toLowerCase();
            var onDash = path.endsWith('/dashboard') || path.indexOf('/client/dashboard') >= 0;
            if (onDash) home.classList.toggle('is-on', !known);
        }
        window.addEventListener('hashchange', syncHash);
        syncHash();
    });
})();

// NanoSec theme toggle (dark default, optional light). The inline <head> script applies the
// saved choice before first paint; this file wires up the sun/moon buttons in the navbar.
(function () {
    var KEY = 'nanosec-theme';
    var root = document.documentElement;

    function current() { return root.getAttribute('data-bs-theme') === 'light' ? 'light' : 'dark'; }

    function syncButtons() {
        var t = current();
        document.querySelectorAll('[data-theme-toggle]').forEach(function (btn) {
            var icon = btn.querySelector('i');
            // Show the theme you will switch TO: sun in dark mode, moon in light mode.
            if (icon) icon.className = 'bi ' + (t === 'dark' ? 'bi-sun' : 'bi-moon-stars');
            var label = t === 'dark' ? 'Switch to light theme' : 'Switch to dark theme';
            btn.setAttribute('title', label);
            btn.setAttribute('aria-label', label);
            btn.setAttribute('aria-pressed', t === 'light' ? 'true' : 'false');
        });
    }

    function apply(t) {
        root.setAttribute('data-bs-theme', t);
        try { localStorage.setItem(KEY, t); } catch (e) { }
        syncButtons();
    }

    document.addEventListener('click', function (e) {
        var btn = e.target.closest && e.target.closest('[data-theme-toggle]');
        if (!btn) return;
        e.preventDefault();
        apply(current() === 'dark' ? 'light' : 'dark');
    });

    // Keep other open tabs in sync.
    window.addEventListener('storage', function (e) {
        if (e.key === KEY && (e.newValue === 'light' || e.newValue === 'dark')) {
            root.setAttribute('data-bs-theme', e.newValue);
            syncButtons();
        }
    });

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', syncButtons);
    else syncButtons();
})();
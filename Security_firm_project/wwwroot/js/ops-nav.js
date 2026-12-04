// Operations Admin sidebar: open, or a narrow icons-only rail. The saved choice is applied
// in the layout <head> before first paint (so-nav in localStorage). This file wires the button.
// The rail is desktop-only; at 800px and below the existing phone menu is used and this button is hidden.
(function () {
    var KEY = 'so-nav';
    var root = document.documentElement;

    function isRail() { return root.classList.contains('ops-nav-rail'); }

    function syncButton() {
        var btn = document.getElementById('opsNavRailBtn');
        if (!btn) return;
        var rail = isRail();
        var label = rail ? 'Open sidebar' : 'Hide sidebar';
        btn.setAttribute('aria-expanded', rail ? 'false' : 'true');
        btn.setAttribute('title', label);
        btn.setAttribute('aria-label', label);
        var icon = btn.querySelector('i');
        if (icon) icon.className = 'bi ' + (rail ? 'bi-chevron-right' : 'bi-chevron-left');
    }

    function apply(rail, persist) {
        if (rail) root.classList.add('ops-nav-rail');
        else root.classList.remove('ops-nav-rail');
        if (persist !== false) {
            try { localStorage.setItem(KEY, rail ? 'rail' : 'open'); } catch (e) { }
        }
        syncButton();
    }

    document.addEventListener('click', function (e) {
        var btn = e.target.closest && e.target.closest('#opsNavRailBtn');
        if (!btn) return;
        e.preventDefault();
        apply(!isRail(), true);
    });

    window.addEventListener('storage', function (e) {
        if (e.key === KEY && (e.newValue === 'rail' || e.newValue === 'open')) {
            apply(e.newValue === 'rail', false);
        }
    });

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', syncButton);
    else syncButton();
})();

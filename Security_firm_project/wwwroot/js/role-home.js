/* Kenya (EAT) clock and shift timer. Both start from the time the server rendered. */
(function () {
    function pad(n) { return (n < 10 ? "0" : "") + n; }
    document.querySelectorAll("[data-rh-clock]").forEach(function (el) {
        var parts = (el.getAttribute("data-rh-clock") || "").split(":");
        if (parts.length < 2) return;
        var base = (+parts[0]) * 3600 + (+parts[1]) * 60 + (+(parts[2] || 0));
        var t0 = Date.now();
        function tick() {
            var s = (base + Math.floor((Date.now() - t0) / 1000)) % 86400;
            if (s < 0) s += 86400;
            el.textContent = pad(Math.floor(s / 3600)) + ":" + pad(Math.floor((s / 60) % 60)) + ":" + pad(s % 60);
        }
        tick();
        setInterval(tick, 1000);
    });
    document.querySelectorAll("[data-rh-elapsed]").forEach(function (el) {
        var base = +el.getAttribute("data-rh-elapsed");
        if (isNaN(base) || base < 0) return;
        var t0 = Date.now();
        function tick() {
            var s = base + Math.floor((Date.now() - t0) / 1000);
            var h = Math.floor(s / 3600);
            el.textContent = pad(h) + ":" + pad(Math.floor((s % 3600) / 60)) + ":" + pad(s % 60);
        }
        tick();
        setInterval(tick, 1000);
    });
})();

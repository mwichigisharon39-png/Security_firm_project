// Show/hide eye button inside every <input type="password" data-pw-toggle>.
// Only switches the input type; it never reads, changes or clears the typed value, so it works
// alongside no-autofill.js (readonly-until-focus unlock and early clearing are left as they are).
(function () {
    var SVG = 'xmlns="http://www.w3.org/2000/svg" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false"';
    var EYE = '<svg ' + SVG + '><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12z"/><circle cx="12" cy="12" r="3"/></svg>';
    var EYE_OFF = '<svg ' + SVG + '><path d="M17.94 17.94A10.07 10.07 0 0 1 12 19c-6.5 0-10-7-10-7a18.45 18.45 0 0 1 5.06-5.94"/><path d="M9.9 4.24A9.12 9.12 0 0 1 12 4c6.5 0 10 7 10 7a18.5 18.5 0 0 1-2.16 3.19"/><path d="M14.12 14.12a3 3 0 1 1-4.24-4.24"/><line x1="2" y1="2" x2="22" y2="22"/></svg>';
    var seq = 0;

    function enhance(input) {
        if (input.getAttribute("data-pw-toggle-ready") === "1") return;
        input.setAttribute("data-pw-toggle-ready", "1");
        if (!input.id) input.id = "pw-toggle-input-" + (++seq);

        var wrap = document.createElement("span");
        wrap.className = "pw-wrap";
        input.parentNode.insertBefore(wrap, input);
        wrap.appendChild(input);
        // Margin utilities (mb-3 etc.) move to the wrapper so the eye stays centred on the box.
        Array.prototype.slice.call(input.classList).forEach(function (c) {
            if (/^m[tbsexy]?-[0-5]$/.test(c)) { input.classList.remove(c); wrap.classList.add(c); }
        });

        var btn = document.createElement("button");
        btn.type = "button";
        btn.className = "pw-eye";
        btn.setAttribute("aria-controls", input.id);
        wrap.appendChild(btn);

        function set(show) {
            input.type = show ? "text" : "password";
            var label = show ? "Hide password" : "Show password";
            btn.setAttribute("aria-label", label);
            btn.setAttribute("aria-pressed", show ? "true" : "false");
            btn.title = label;
            btn.innerHTML = show ? EYE_OFF : EYE;
        }
        set(false);

        // Keep focus and caret in the box when the eye is pressed with a mouse or finger.
        btn.addEventListener("mousedown", function (e) { e.preventDefault(); });
        btn.addEventListener("click", function () {
            set(input.type === "password");
            input.focus();
            try { var n = input.value.length; input.setSelectionRange(n, n); } catch (e) { /* some types refuse */ }
        });
        if (input.form) input.form.addEventListener("submit", function () { set(false); });
        window.addEventListener("pageshow", function () { set(false); });
    }

    function run() {
        Array.prototype.forEach.call(document.querySelectorAll("input[data-pw-toggle]"), enhance);
    }
    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", run); else run();
})();

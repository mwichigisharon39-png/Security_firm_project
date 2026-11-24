// Keeps browser password managers from pre-filling sign-in fields marked data-no-autofill.
// The fields start read-only (so browsers skip them) and unlock on focus/tap; anything a browser
// injects before the user types is cleared. Saved logins can still be removed only in the browser.
(function () {
    var fields = Array.prototype.slice.call(document.querySelectorAll("input[data-no-autofill]"));
    if (fields.length === 0) return;
    var touched = false;
    fields.forEach(function (el) {
        el.addEventListener("keydown", function () { touched = true; });
        el.addEventListener("paste", function () { touched = true; });
        el.addEventListener("pointerdown", function () { el.removeAttribute("readonly"); });
    });
    function clear() {
        if (touched) return;
        fields.forEach(function (el) { el.value = ""; el.defaultValue = ""; });
    }
    function burst() { clear(); [0, 50, 200, 500, 1000].forEach(function (ms) { setTimeout(clear, ms); }); }
    burst();
    document.addEventListener("DOMContentLoaded", burst);
    window.addEventListener("load", burst);
    window.addEventListener("pageshow", function (e) {
        if (e.persisted) { touched = false; fields.forEach(function (el) { el.setAttribute("readonly", ""); }); burst(); }
    });
})();

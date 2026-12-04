/*
 * NAN-47: ticked-only zone cover.
 * When a zone, cluster or region is picked for a supervisor, a pre-ticked list of its properties opens with a live count.
 * Ops unticks what the supervisor should not get and confirms; only ticked properties are linked on the server.
 *
 * Markup (any form):
 *   <form data-zone-ticks="/Ops/Coverage/ZoneProperties"            (list endpoint)
 *         data-zt-ticked-name="tickedPropertyIds"                    (hidden input name for each ticked property, default shown)
 *         data-zt-confirm-name="zoneTicksConfirmed"                  (hidden "true" once confirmed; no marker = server gives all)
 *         data-zt-initial="held|none">                               (held = checkboxes ticked on load are already held, not new)
 *     <input type="checkbox" data-zt="zone" value="5">  /  <select data-zt="zone">  /  <input type="hidden" data-zt="zone" value="5">
 *     <input type="checkbox" data-zt="region" value="1">
 *     <select data-zt-sup> or <input type="hidden" data-zt-sup value="12">   (optional: marks properties the supervisor already has)
 *   Inputs outside the form can join with the form="id" attribute.
 */
(function () {
    'use strict';

    var css = '' +
        '.zt-back{position:fixed;inset:0;background:rgba(0,0,0,.55);z-index:2000;display:flex;align-items:center;justify-content:center;padding:16px;}' +
        '.zt-box{background:var(--rl-card,#1e293b);color:var(--rl-text,#e2e8f0);border:1px solid rgba(148,163,184,.35);border-radius:12px;max-width:520px;width:100%;max-height:86vh;display:flex;flex-direction:column;box-shadow:0 10px 40px rgba(0,0,0,.4);}' +
        '.zt-head{padding:14px 16px 8px;border-bottom:1px solid rgba(148,163,184,.25);}' +
        '.zt-head h3{font-size:1.05rem;margin:0 0 4px;font-weight:700;}' +
        '.zt-sub{font-size:.8rem;opacity:.8;margin:0;}' +
        '.zt-body{padding:10px 16px;overflow:auto;flex:1;}' +
        '.zt-group{font-size:.7rem;letter-spacing:.07em;text-transform:uppercase;font-weight:700;opacity:.75;margin:10px 0 4px;}' +
        '.zt-row{display:flex;align-items:center;gap:8px;padding:5px 0;font-size:.9rem;cursor:pointer;margin:0;}' +
        '.zt-row input{width:16px;height:16px;margin:0;}' +
        '.zt-has{font-size:.72rem;opacity:.7;}' +
        '.zt-foot{padding:10px 16px 14px;border-top:1px solid rgba(148,163,184,.25);display:flex;flex-wrap:wrap;gap:8px;align-items:center;}' +
        '.zt-count{font-weight:700;margin-right:auto;font-size:.9rem;}' +
        '.zt-btn{border:1px solid rgba(148,163,184,.5);background:transparent;color:inherit;border-radius:8px;padding:6px 12px;font-size:.85rem;cursor:pointer;}' +
        '.zt-btn.zt-primary{background:var(--rl-accent,#2563eb);border-color:var(--rl-accent,#2563eb);color:#fff;}' +
        '.zt-link{background:none;border:0;color:var(--rl-link,#60a5fa);padding:0;font-size:.8rem;cursor:pointer;text-decoration:underline;}' +
        '.zt-summary{font-size:.8rem;margin-top:6px;}';
    var styleAdded = false;
    function addStyle() {
        if (styleAdded) return;
        var s = document.createElement('style'); s.textContent = css; document.head.appendChild(s); styleAdded = true;
    }

    function esc(t) { var d = document.createElement('div'); d.textContent = t == null ? '' : String(t); return d.innerHTML; }

    function fieldsOf(form, kind) {
        return Array.prototype.slice.call(form.elements).filter(function (el) { return el.getAttribute && el.getAttribute('data-zt') === kind; });
    }

    // Selected values of the zone or region inputs, as "z:5" / "r:1" keys.
    function selection(form) {
        var out = [];
        ['zone', 'region'].forEach(function (kind) {
            fieldsOf(form, kind).forEach(function (el) {
                var p = kind === 'zone' ? 'z:' : 'r:';
                if (el.tagName === 'SELECT') {
                    Array.prototype.slice.call(el.selectedOptions || []).forEach(function (o) { if (o.value && o.value !== '0') out.push(p + o.value); });
                } else if (el.type === 'checkbox' || el.type === 'radio') {
                    if (el.checked && el.value) out.push(p + el.value);
                } else if (el.value && el.value !== '0') {
                    out.push(p + el.value);
                }
            });
        });
        return out;
    }

    function supervisorId(form) {
        var el = Array.prototype.slice.call(form.elements).filter(function (e) { return e.hasAttribute && e.hasAttribute('data-zt-sup'); })[0];
        return el && el.value ? el.value : '';
    }

    function stateOf(form) {
        if (!form._zt) {
            var initialHeld = form.getAttribute('data-zt-initial') === 'held' ? selection(form) : [];
            form._zt = {
                held: initialHeld,        // areas the supervisor already has (not asked about again)
                confirmed: [],            // new areas whose ticks are confirmed
                ticked: {},               // propertyId -> true/false
                lastSel: selection(form)  // to undo a pick when the list is cancelled
            };
        }
        return form._zt;
    }

    function added(form) {
        var st = stateOf(form);
        return selection(form).filter(function (k) { return st.held.indexOf(k) < 0; });
    }

    function writeHidden(form, list) {
        var st = stateOf(form);
        var box = form.querySelector('.zt-hidden');
        if (!box) {
            box = document.createElement('div'); box.className = 'zt-hidden';
            form.appendChild(box);
        }
        var tickedName = form.getAttribute('data-zt-ticked-name') || 'tickedPropertyIds';
        var confirmName = form.getAttribute('data-zt-confirm-name') || 'zoneTicksConfirmed';
        var add = added(form);
        if (add.length === 0) { box.innerHTML = ''; return; }
        var html = '<input type="hidden" name="' + esc(confirmName) + '" value="true" />';
        var n = 0, total = 0;
        Object.keys(st.ticked).forEach(function (id) {
            if (st.ticked[id]) { html += '<input type="hidden" name="' + esc(tickedName) + '" value="' + esc(id) + '" />'; }
        });
        if (list) {
            total = list.length;
            list.forEach(function (p) { if (st.ticked[p.id]) n++; });
            st.summary = n + ' of ' + total + ' properties ticked';
        }
        html += '<div class="zt-summary"><span class="zt-summary-text">' + esc(st.summary || '') + '</span> <button type="button" class="zt-link zt-review">Review</button></div>';
        box.innerHTML = html;
        box.querySelector('.zt-review').addEventListener('click', function () { open(form, null); });
    }

    function fetchList(form, keys) {
        var url = form.getAttribute('data-zone-ticks') || '/Ops/Coverage/ZoneProperties';
        var qs = [];
        keys.forEach(function (k) {
            var v = k.substring(2);
            qs.push((k.charAt(0) === 'z' ? 'zoneIds=' : 'regionIds=') + encodeURIComponent(v));
        });
        var sid = supervisorId(form);
        if (sid) qs.push('supervisorId=' + encodeURIComponent(sid));
        return fetch(url + (url.indexOf('?') < 0 ? '?' : '&') + qs.join('&'), { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
            .then(function (r) { if (!r.ok) throw new Error('HTTP ' + r.status); return r.json(); });
    }

    // Opens the tick list for every new area. onDone(true) after Confirm, onDone(false) after Cancel.
    function open(form, onDone) {
        addStyle();
        var st = stateOf(form);
        var keys = added(form);
        if (keys.length === 0) { if (onDone) onDone(true); return; }
        var back = document.createElement('div'); back.className = 'zt-back';
        back.innerHTML = '<div class="zt-box" role="dialog" aria-modal="true" aria-labelledby="ztTitle">' +
            '<div class="zt-head"><h3 id="ztTitle">Which properties does this supervisor get?</h3>' +
            '<p class="zt-sub">All properties in the picked zones are ticked. Untick any the supervisor should not get. New properties added to the zone later will ask you first.</p></div>' +
            '<div class="zt-body" id="ztBody">Loading properties…</div>' +
            '<div class="zt-foot"><span class="zt-count" id="ztCount"></span>' +
            '<button type="button" class="zt-link" id="ztAll">Tick all</button><button type="button" class="zt-link" id="ztNone">Untick all</button>' +
            '<button type="button" class="zt-btn" id="ztCancel">Cancel</button><button type="button" class="zt-btn zt-primary" id="ztOk" disabled>Confirm</button></div></div>';
        // Inside an open Bootstrap modal, sit in that modal so its focus trap does not fight the list.
        (form.closest('.modal.show') || document.body).appendChild(back);
        var body = back.querySelector('#ztBody'), count = back.querySelector('#ztCount'), ok = back.querySelector('#ztOk');
        var list = [];

        function boxes() { return Array.prototype.slice.call(body.querySelectorAll('input.zt-prop')); }
        function refresh() {
            var b = boxes(), n = b.filter(function (c) { return c.checked; }).length;
            count.textContent = n + ' of ' + b.length + ' properties ticked';
        }
        function close(confirmed) {
            if (confirmed) {
                boxes().forEach(function (c) { st.ticked[c.value] = c.checked; });
                st.confirmed = keys.slice();
                st.lastSel = selection(form);
                writeHidden(form, list);
            } else {
                // Cancel: undo the area just picked (checkboxes / selects), keep earlier confirmed picks.
                fieldsOf(form, 'zone').concat(fieldsOf(form, 'region')).forEach(function (el) {
                    var p = el.getAttribute('data-zt') === 'zone' ? 'z:' : 'r:';
                    if (el.type === 'checkbox' && el.checked && st.lastSel.indexOf(p + el.value) < 0) el.checked = false;
                    if (el.tagName === 'SELECT' && !el.multiple && el.value && st.lastSel.indexOf(p + el.value) < 0) el.value = '';
                });
                writeHidden(form, null);
            }
            back.parentNode.removeChild(back);
            if (onDone) onDone(confirmed);
        }
        back.querySelector('#ztCancel').addEventListener('click', function () { close(false); });
        back.querySelector('#ztAll').addEventListener('click', function () { boxes().forEach(function (c) { c.checked = true; }); refresh(); });
        back.querySelector('#ztNone').addEventListener('click', function () { boxes().forEach(function (c) { c.checked = false; }); refresh(); });
        ok.addEventListener('click', function () { close(true); });

        fetchList(form, keys).then(function (data) {
            list = data || [];
            if (list.length === 0) {
                body.innerHTML = '<p class="zt-sub" id="ztEmpty">These zones have no properties yet. The supervisor gets the zone, and you will be asked when a property is added.</p>';
            } else {
                var html = '', group = null;
                list.forEach(function (p) {
                    if (p.group !== group) { group = p.group; html += '<div class="zt-group">' + esc(group || 'No zone') + '</div>'; }
                    var on = Object.prototype.hasOwnProperty.call(st.ticked, p.id) ? st.ticked[p.id] : true;
                    html += '<label class="zt-row"><input type="checkbox" class="zt-prop" value="' + esc(p.id) + '"' + (on ? ' checked' : '') + ' />' +
                        '<span>' + esc(p.name) + '</span>' + (p.linked ? ' <span class="zt-has">(already has it)</span>' : '') + '</label>';
                });
                body.innerHTML = html;
                boxes().forEach(function (c) { c.addEventListener('change', refresh); });
            }
            refresh();
            ok.disabled = false;
        }).catch(function () {
            body.innerHTML = '<p class="zt-sub">Could not load the properties. Close this and try again.</p>';
        });
    }

    function sameSet(a, b) { return a.length === b.length && a.every(function (x) { return b.indexOf(x) >= 0; }); }

    function attach(form) {
        if (form._ztAttached) return;
        form._ztAttached = true;
        stateOf(form);
        var onChange = function () {
            var st = stateOf(form);
            var add = added(form);
            var fresh = add.filter(function (k) { return st.confirmed.indexOf(k) < 0; });
            if (fresh.length === 0) {
                // Only removed areas: keep the ticks (the server ignores properties outside the picked areas).
                st.confirmed = add; st.lastSel = selection(form);
                writeHidden(form, null);
                return;
            }
            open(form, null);
        };
        fieldsOf(form, 'zone').concat(fieldsOf(form, 'region')).forEach(function (el) {
            if (el.type !== 'hidden') el.addEventListener('change', onChange);
        });
        form.addEventListener('submit', function (e) {
            var st = stateOf(form);
            var add = added(form);
            if (add.length === 0 || (st.confirmed.length > 0 && sameSet(add, st.confirmed))) return;
            e.preventDefault();
            var submitter = e.submitter;
            open(form, function (confirmed) {
                if (!confirmed) return;
                if (form.requestSubmit) form.requestSubmit(submitter && submitter.form === form ? submitter : undefined);
                else form.submit();
            });
        });
    }

    function init(root) {
        Array.prototype.slice.call((root || document).querySelectorAll('form[data-zone-ticks]')).forEach(attach);
    }

    window.ZoneTicks = { init: init, attach: attach, open: open };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', function () { init(); });
    else init();
})();

/* Asks for notification permission only when the Enable control is clicked. No timer. */
(function () {
    if (window.__nsPush) return;
    window.__nsPush = true;

    function boot() {
        var roots = document.querySelectorAll('[data-ns-push]');
        if (!roots.length) return;
        var supported = 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window;
        roots.forEach(function (root) { bind(root, supported); });
    }

    function bind(root, supported) {
        var btn = root.querySelector('[data-ns-push-btn]');
        var note = root.querySelector('[data-ns-push-note]');
        var ordinaryWrap = root.querySelector('[data-ns-push-ordinary]');
        var ordinaryInput = root.querySelector('[data-ns-push-ordinary-input]');
        var allowOrdinary = root.getAttribute('data-ordinary-allowed') === '1';
        var key = root.getAttribute('data-public-key') || '';
        if (!btn) return;

        if (!supported) {
            noteText(note, 'This browser cannot show notifications.');
            btn.disabled = true;
            return;
        }
        if (!key) {
            noteText(note, 'Notifications are not configured on this server.');
            btn.disabled = true;
            return;
        }

        if (ordinaryInput) {
            ordinaryInput.addEventListener('change', function () {
                post(root, '/push/ordinary', { enabled: ordinaryInput.checked }).catch(function () {
                    ordinaryInput.checked = !ordinaryInput.checked;
                    noteText(note, 'Could not save that choice. Try again.');
                });
            });
        }

        btn.addEventListener('click', function () { enable(root, btn, note, ordinaryWrap, allowOrdinary, key); });
        reflect(root, btn, note, ordinaryWrap, allowOrdinary, key);
    }

    function reflect(root, btn, note, ordinaryWrap, allowOrdinary, key) {
        if (Notification.permission === 'denied') {
            denied(btn, note);
            return;
        }
        if (Notification.permission !== 'granted') {
            btn.textContent = 'Enable notifications';
            return;
        }
        navigator.serviceWorker.getRegistration('/').then(function (reg) {
            if (!reg) return;
            return reg.pushManager.getSubscription();
        }).then(function (sub) {
            if (!sub) return;
            return post(root, '/push/status', { endpoint: sub.endpoint }).then(function (data) {
                if (data && data.mine) granted(btn, note, ordinaryWrap, allowOrdinary);
            });
        }).catch(function () { });
    }

    function enable(root, btn, note, ordinaryWrap, allowOrdinary, key) {
        btn.disabled = true;
        Notification.requestPermission().then(function (permission) {
            if (permission !== 'granted') {
                btn.disabled = false;
                if (permission === 'denied') denied(btn, note);
                else noteText(note, 'Notifications stay off until you allow them.');
                return null;
            }
            return navigator.serviceWorker.register('/sw.js', { scope: '/' }).then(function (reg) {
                return reg.pushManager.getSubscription().then(function (existing) {
                    if (existing) return existing;
                    return reg.pushManager.subscribe({
                        userVisibleOnly: true,
                        applicationServerKey: urlBase64ToUint8Array(key)
                    });
                });
            });
        }).then(function (sub) {
            if (!sub) return;
            var keys = sub.toJSON().keys || {};
            return post(root, '/push/subscribe', {
                endpoint: sub.endpoint,
                p256dh: keys.p256dh,
                auth: keys.auth
            }).then(function () {
                document.querySelectorAll('[data-ns-push]').forEach(function (other) {
                    var otherBtn = other.querySelector('[data-ns-push-btn]');
                    if (otherBtn) otherBtn.disabled = false;
                    granted(otherBtn, other.querySelector('[data-ns-push-note]'), other.querySelector('[data-ns-push-ordinary]'), other.getAttribute('data-ordinary-allowed') === '1');
                });
            });
        }).catch(function () {
            btn.disabled = false;
            noteText(note, 'Could not enable notifications. Try again.');
        });
    }

    function granted(btn, note, ordinaryWrap, allowOrdinary) {
        btn.textContent = 'Notifications on';
        noteText(note, '');
        if (allowOrdinary && ordinaryWrap) ordinaryWrap.hidden = false;
    }

    function denied(btn, note) {
        btn.textContent = 'Enable notifications';
        btn.disabled = false;
        noteText(note, 'Notifications are blocked in this browser.');
    }

    function noteText(note, text) {
        if (!note) return;
        note.textContent = text || '';
    }

    function post(root, url, body) {
        var token = root.querySelector('input[name="__RequestVerificationToken"]');
        return fetch(url, {
            method: 'POST',
            credentials: 'same-origin',
            headers: {
                'Content-Type': 'application/json',
                'X-Requested-With': 'XMLHttpRequest',
                'RequestVerificationToken': token ? token.value : ''
            },
            body: JSON.stringify(body)
        }).then(function (r) {
            if (!r.ok) throw new Error('push');
            return r.json().catch(function () { return {}; });
        });
    }

    function urlBase64ToUint8Array(base64String) {
        var padding = '='.repeat((4 - base64String.length % 4) % 4);
        var base64 = (base64String + padding).replace(/-/g, '+').replace(/_/g, '/');
        var raw = atob(base64);
        var out = new Uint8Array(raw.length);
        for (var i = 0; i < raw.length; ++i) out[i] = raw.charCodeAt(i);
        return out;
    }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', boot);
    else boot();
})();

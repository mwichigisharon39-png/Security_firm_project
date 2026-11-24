/* NanoSec web push. Opens the saved link. Does not mark the bell row read. */
self.addEventListener('install', function () { self.skipWaiting(); });
self.addEventListener('activate', function (event) { event.waitUntil(self.clients.claim()); });

self.addEventListener('push', function (event) {
    var data = {};
    try { data = event.data ? event.data.json() : {}; } catch (e) { data = {}; }
    var title = typeof data.title === 'string' && data.title ? data.title : 'NanoSec';
    var message = typeof data.message === 'string' ? data.message : '';
    var link = safeLink(data.link);
    event.waitUntil(self.registration.showNotification(title, {
        body: message,
        data: { link: link },
        icon: '/images/brand/apple-touch-icon.png',
        badge: '/images/brand/favicon-shield.png'
    }));
});

self.addEventListener('notificationclick', function (event) {
    event.notification.close();
    var link = safeLink(event.notification.data && event.notification.data.link);
    var absolute = new URL(link, self.location.origin).href;
    event.waitUntil(self.clients.openWindow(absolute));
});

function safeLink(link) {
    if (typeof link !== 'string' || link.charAt(0) !== '/' || link.charAt(1) === '/' || link.charAt(1) === '\\') return '/';
    return link;
}

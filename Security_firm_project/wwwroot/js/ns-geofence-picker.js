/* NAN-28: geofence map picker (Leaflet + OpenStreetMap tiles, Nominatim search). No API key.
   NsGeoPicker.open({ lat, lng, radius, buffer, center, title }, function (r) { r.lat, r.lng, r.radius, r.buffer, r.address })
   NsGeoPicker.thumb(element, lat, lng, radius, buffer)  -> small read-only map */
(function () {
    'use strict';
    if (!window.L) return;
    L.Icon.Default.imagePath = '/lib/leaflet/images/';
    var TILE = 'https://tile.openstreetmap.org/{z}/{x}/{y}.png';
    var ATTR = '&copy; <a href="https://www.openstreetmap.org/copyright" target="_blank" rel="noopener">OpenStreetMap</a> contributors';
    var NOMINATIM = 'https://nominatim.openstreetmap.org';
    function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
    function num(v, d) { var n = parseFloat(v); return isFinite(n) ? n : d; }
    function has(lat, lng) { return isFinite(lat) && isFinite(lng) && (Math.abs(lat) > 0.000001 || Math.abs(lng) > 0.000001); }
    function layers(map, lat, lng, r, b) {
        var outer = L.circle([lat, lng], { radius: r + b, color: '#f5b041', weight: 2, dashArray: '6 6', fillOpacity: 0.05, interactive: false }).addTo(map);
        var inner = L.circle([lat, lng], { radius: r, color: '#2f7bff', weight: 3, fillColor: '#2f7bff', fillOpacity: 0.22, interactive: false }).addTo(map);
        return { outer: outer, inner: inner };
    }

    var thumbs = new WeakMap();
    // Read-only (or lightly interactive) preview. Leaflet reports 0x0 if the box is still hidden or unlaid-out,
    // so we keep invalidating until the element has a real size, and again if it is later resized.
    function thumb(el, lat, lng, r, b, opts) {
        if (!el) return;
        var old = thumbs.get(el);
        if (old) {
            if (old._ro) try { old._ro.disconnect(); } catch (e) { }
            old.remove(); thumbs.delete(el);
        }
        lat = num(lat, NaN); lng = num(lng, NaN);
        if (!has(lat, lng)) { el.innerHTML = '<div class="nsap-thumb-empty"><i class="bi bi-geo"></i><span>No location yet</span></div>'; return; }
        el.innerHTML = '';
        opts = opts || {};
        var canPan = !!opts.interactive;
        var m = L.map(el, {
            zoomControl: canPan, attributionControl: false,
            dragging: canPan, scrollWheelZoom: false, doubleClickZoom: canPan,
            boxZoom: false, keyboard: false, touchZoom: canPan
        });
        L.tileLayer(TILE, { maxZoom: 19, attribution: ATTR }).addTo(m);
        var c = layers(m, lat, lng, num(r, 100), num(b, 50));
        L.marker([lat, lng], { interactive: false }).addTo(m);
        function layout() {
            if (!el.isConnected || !m._mapPane) return;
            if (el.clientWidth < 2 || el.clientHeight < 2) return false;
            m.invalidateSize();
            m.fitBounds(c.outer.getBounds(), { padding: [10, 10] });
            return true;
        }
        layout();
        requestAnimationFrame(function () { requestAnimationFrame(layout); });
        setTimeout(layout, 60);
        setTimeout(layout, 250);
        if (typeof ResizeObserver !== 'undefined') {
            var tries = 0;
            m._ro = new ResizeObserver(function () {
                if (layout() && ++tries > 8) { try { m._ro.disconnect(); } catch (e) { } }
            });
            m._ro.observe(el);
        }
        thumbs.set(el, m);
    }

    var ui = null, state = null;
    function build() {
        var ov = document.createElement('div');
        ov.className = 'nsap-ov nsap-ov3'; ov.id = 'geoPicker'; ov.hidden = true;
        ov.innerHTML =
            '<div class="nsap-md nsap-md-map" role="dialog" aria-modal="true" aria-labelledby="gpTitle">' +
            '<div class="nsap-mh"><div><h3 id="gpTitle">Pick the geofence on the map</h3><p id="gpSub">Click the map or drag the pin, then set the radius.</p></div>' +
            '<button type="button" class="nsap-x" data-gp-close aria-label="Close"><i class="bi bi-x-lg"></i></button></div>' +
            '<div class="nsap-mapwrap"><div class="nsap-mapmain"><div id="gpMap" class="nsap-map"></div>' +
            '<div class="nsap-mapsearch"><div class="nsap-search"><i class="bi bi-search"></i><input type="search" id="gpQ" placeholder="Search an address or place" aria-label="Search an address or place" /></div>' +
            '<button type="button" class="ops-btn-ghost nsap-sm nsap-solid" id="gpGo">Search</button><button type="button" class="ops-btn-ghost nsap-sm nsap-solid" id="gpMe"><i class="bi bi-crosshair"></i> My location</button></div>' +
            '<div class="nsap-results" id="gpResults" hidden></div>' +
            '<div class="nsap-maphint"><i class="bi bi-hand-index"></i> Click anywhere to move the pin. Drag the pin to fine-tune.</div></div>' +
            '<div class="nsap-mapside">' +
            '<div><div class="form-label">Pin location</div><div class="nsap-kv"><span>Latitude</span><b id="gpLat">-</b><span>Longitude</span><b id="gpLng">-</b></div></div>' +
            '<div><label class="form-label" for="gpR">Radius · <b id="gpRv">100</b> m</label><input type="range" class="form-range" id="gpR" min="10" max="1000" step="5" /><div class="form-text">Blue circle. Guards must be inside it.</div></div>' +
            '<div><label class="form-label" for="gpB">Buffer · <b id="gpBv">50</b> m</label><input type="range" class="form-range" id="gpB" min="0" max="500" step="5" /><div class="form-text">Dashed amber ring. Check-ins here are warnings.</div></div>' +
            '<div class="nsap-box nsap-addr"><b>Address found</b><div id="gpAddr" class="ops-muted">Move the pin to look up the address.</div></div>' +
            '<div class="nsap-grow"></div><div class="ops-muted" id="gpStatus" style="font-size:.78rem;"></div>' +
            '<button type="button" class="ops-btn nsap-primary justify-content-center" id="gpUse" disabled><i class="bi bi-check2"></i> Use this location</button>' +
            '<button type="button" class="ops-btn-ghost justify-content-center" data-gp-close>Cancel</button></div></div></div>';
        document.body.appendChild(ov);
        var $ = function (id) { return ov.querySelector('#' + id); };
        ui = { ov: ov, lat: $('gpLat'), lng: $('gpLng'), r: $('gpR'), b: $('gpB'), rv: $('gpRv'), bv: $('gpBv'), addr: $('gpAddr'), use: $('gpUse'), q: $('gpQ'), results: $('gpResults'), status: $('gpStatus'), sub: $('gpSub') };
        ov.querySelectorAll('[data-gp-close]').forEach(function (b) { b.addEventListener('click', close); });
        ov.addEventListener('keydown', function (e) { if (e.key === 'Escape') { e.stopPropagation(); close(); } });
        ui.r.addEventListener('input', function () { state.radius = +ui.r.value; draw(); });
        ui.b.addEventListener('input', function () { state.buffer = +ui.b.value; draw(); });
        $('gpGo').addEventListener('click', search);
        ui.q.addEventListener('keydown', function (e) { if (e.key === 'Enter') { e.preventDefault(); search(); } });
        $('gpMe').addEventListener('click', function () {
            if (!navigator.geolocation) { ui.status.textContent = 'Location is not available in this browser.'; return; }
            ui.status.textContent = 'Finding your location...';
            navigator.geolocation.getCurrentPosition(function (p) { ui.status.textContent = 'Accuracy about ' + Math.round(p.coords.accuracy) + ' m.'; place(p.coords.latitude, p.coords.longitude, true); },
                function (e) { ui.status.textContent = 'Could not get your location: ' + e.message; }, { enableHighAccuracy: true, timeout: 15000 });
        });
        ui.use.addEventListener('click', function () {
            if (state.lat == null) return;
            var cb = state.cb, r = { lat: +state.lat.toFixed(6), lng: +state.lng.toFixed(6), radius: state.radius, buffer: state.buffer, address: state.address || '' };
            close(); if (cb) cb(r);
        });
    }
    function draw() {
        ui.rv.textContent = state.radius; ui.bv.textContent = state.buffer;
        if (state.lat == null) return;
        if (state.circles) { state.circles.inner.remove(); state.circles.outer.remove(); }
        state.circles = layers(state.map, state.lat, state.lng, state.radius, state.buffer);
        ui.lat.textContent = state.lat.toFixed(6); ui.lng.textContent = state.lng.toFixed(6);
        ui.use.disabled = false;
    }
    var revTimer = null;
    function place(lat, lng, pan) {
        state.lat = lat; state.lng = lng;
        if (!state.marker) {
            state.marker = L.marker([lat, lng], { draggable: true, autoPan: true }).addTo(state.map);
            state.marker.on('drag', function (e) { var p = e.target.getLatLng(); state.lat = p.lat; state.lng = p.lng; draw(); });
            state.marker.on('dragend', function () { reverse(); });
        } else state.marker.setLatLng([lat, lng]);
        draw();
        if (pan) state.map.setView([lat, lng], Math.max(state.map.getZoom(), 17));
        reverse();
    }
    function reverse() {
        clearTimeout(revTimer);
        revTimer = setTimeout(function () {
            ui.addr.textContent = 'Looking up the address...';
            fetch(NOMINATIM + '/reverse?format=jsonv2&zoom=18&lat=' + state.lat + '&lon=' + state.lng, { headers: { 'Accept': 'application/json' } })
                .then(function (r) { return r.ok ? r.json() : null; })
                .then(function (j) { state.address = j && j.display_name ? j.display_name : ''; ui.addr.textContent = state.address || 'No address found here.'; })
                .catch(function () { ui.addr.textContent = 'Address lookup is unavailable right now.'; });
        }, 700);
    }
    function search() {
        var q = ui.q.value.trim(); if (!q) return;
        ui.results.hidden = false; ui.results.innerHTML = '<div class="nsap-res ops-muted">Searching...</div>';
        fetch(NOMINATIM + '/search?format=jsonv2&limit=5&q=' + encodeURIComponent(q), { headers: { 'Accept': 'application/json' } })
            .then(function (r) { return r.ok ? r.json() : []; })
            .then(function (list) {
                if (!list || !list.length) { ui.results.innerHTML = '<div class="nsap-res ops-muted">No places found. Try a nearby landmark or road.</div>'; return; }
                ui.results.innerHTML = list.map(function (x, i) { return '<button type="button" class="nsap-res" data-i="' + i + '"><i class="bi bi-geo-alt"></i> ' + esc(x.display_name) + '</button>'; }).join('');
                ui.results.querySelectorAll('[data-i]').forEach(function (b) {
                    b.addEventListener('click', function () { var x = list[+b.getAttribute('data-i')]; ui.results.hidden = true; place(+x.lat, +x.lon, true); });
                });
            })
            .catch(function () { ui.results.innerHTML = '<div class="nsap-res ops-muted">Search is unavailable right now.</div>'; });
    }
    function open(opts, cb) {
        if (!ui) build();
        opts = opts || {};
        if (state && state.map) state.map.remove();
        var lat = num(opts.lat, NaN), lng = num(opts.lng, NaN);
        state = { cb: cb, radius: Math.round(num(opts.radius, 100)), buffer: Math.round(num(opts.buffer, 50)), lat: null, lng: null, marker: null, circles: null, address: '' };
        ui.r.value = Math.min(Math.max(state.radius, 10), 1000); ui.b.value = Math.min(Math.max(state.buffer, 0), 500);
        ui.lat.textContent = '-'; ui.lng.textContent = '-'; ui.use.disabled = true; ui.results.hidden = true; ui.status.textContent = '';
        ui.addr.textContent = 'Click the map to drop the pin.'; ui.q.value = opts.query || '';
        ui.sub.textContent = (opts.title ? opts.title + ' · ' : '') + 'Click the map or drag the pin, then set the radius.';
        ui.ov.hidden = false;
        var center = has(lat, lng) ? [lat, lng] : (opts.center || [-1.2864, 36.8172]);
        state.map = L.map('gpMap', { zoomControl: true }).setView(center, has(lat, lng) ? 17 : 13);
        L.tileLayer(TILE, { maxZoom: 19, attribution: ATTR }).addTo(state.map);
        state.map.on('click', function (e) { place(e.latlng.lat, e.latlng.lng, false); });
        setTimeout(function () { state.map.invalidateSize(); if (has(lat, lng)) place(lat, lng, false); }, 50);
        draw();
        setTimeout(function () { ui.q.focus(); }, 80);
    }
    function close() { if (ui) ui.ov.hidden = true; if (state && state.map) { state.map.remove(); state.map = null; } }
    window.NsGeoPicker = { open: open, thumb: thumb, close: close };
})();

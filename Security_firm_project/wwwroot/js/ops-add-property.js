/* NAN-28: Ops > Properties. Add property wizard (1 property & geofence, 2 client, 3 confirm),
   "+ Add client" for an existing property, the New client pop-up and the client details pop-up. */
(function () {
    'use strict';
    var dataEl = document.getElementById('apData');
    var wiz = document.getElementById('apWizard');
    if (!dataEl || !wiz) return;
    var D = JSON.parse(dataEl.textContent || '{}');
    D.clients = D.clients || [];
    var $ = function (id) { return document.getElementById(id); };
    var form = $('apForm');
    var token = form.querySelector('input[name="__RequestVerificationToken"]').value;
    function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
    function ini(n) { return (String(n || '?').split(/[\s.]+/).filter(Boolean).map(function (w) { return w[0]; }).join('').slice(0, 2) || '?').toUpperCase(); }
    function hasGeo(lat, lng) { lat = parseFloat(lat); lng = parseFloat(lng); return isFinite(lat) && isFinite(lng) && (Math.abs(lat) > 1e-6 || Math.abs(lng) > 1e-6); }
    function post(url, fd) {
        fd.append('__RequestVerificationToken', token);
        return fetch(url, { method: 'POST', body: fd, credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
            .then(function (r) { if (r.redirected || !(r.headers.get('content-type') || '').includes('json')) throw new Error('Your session may have ended. Reload the page and sign in again.'); return r.json(); });
    }
    function showErrors(box, list) {
        if (!list || !list.length) { box.hidden = true; box.innerHTML = ''; return; }
        box.hidden = false; box.innerHTML = '<i class="bi bi-exclamation-triangle"></i><div>' + list.map(function (e) { return '<div>' + esc(e) + '</div>'; }).join('') + '</div>';
        box.scrollIntoView({ block: 'nearest' });
    }

    // ---------- step 1 selects ----------
    var typeSel = $('apType'), subSel = $('apSubType'), regSel = $('apRegion'), zoneSel = $('apZone'), newZone = $('apNewZone');
    var clusterSel = $('apCluster'), newCluster = $('apNewCluster');
    function opt(v, t, sel) { var o = document.createElement('option'); o.value = v; o.textContent = t; if (sel) o.selected = true; return o; }
    (D.types || []).forEach(function (t) { typeSel.appendChild(opt(t.id, t.name, t.id === D.defaultTypeId)); });
    function fillSubs(keep) {
        var tid = parseInt(typeSel.value || '0', 10); subSel.innerHTML = '';
        var list = (D.subTypes || []).filter(function (s) { return s.typeId === tid; });
        if (!list.length) subSel.appendChild(opt('', 'No active sub types'));
        list.forEach(function (s) { subSel.appendChild(opt(s.id, s.name, s.id === keep)); });
        if (!keep && list.length) { var g = list.filter(function (s) { return s.name === 'General'; })[0]; subSel.value = String((g || list[0]).id); }
    }
    fillSubs(D.defaultSubTypeId); typeSel.addEventListener('change', function () { fillSubs(null); });
    regSel.appendChild(opt('', 'No region'));
    (D.regions || []).forEach(function (r) { regSel.appendChild(opt(r.id, r.name)); });
    // Main zones only. Clusters are a separate list, filled once a zone is picked.
    function fillZones() {
        var rid = parseInt(regSel.value || '0', 10); zoneSel.innerHTML = '';
        zoneSel.appendChild(opt('', rid ? 'No zone' : 'Choose a region first'));
        (D.zones || []).filter(function (z) { return z.regionId === rid; }).forEach(function (z) { zoneSel.appendChild(opt(z.id, z.name)); });
        if (rid) zoneSel.appendChild(opt('-1', '+ Add a new zone in this region'));
        zoneSel.disabled = !rid; toggleZone(); fillClusters();
    }
    function toggleZone() { newZone.hidden = zoneSel.value !== '-1'; if (newZone.hidden) newZone.value = ''; }
    function fillClusters() {
        var zid = zoneSel.value; clusterSel.innerHTML = '';
        if (!zid) {
            clusterSel.appendChild(opt('', 'Choose a zone first'));
            clusterSel.disabled = true; toggleCluster(); return;
        }
        clusterSel.appendChild(opt('', 'None'));
        if (zid !== '-1') {
            (D.clusters || []).filter(function (c) { return String(c.zoneId) === String(zid); })
                .forEach(function (c) { clusterSel.appendChild(opt(c.id, c.name)); });
        }
        clusterSel.appendChild(opt('-1', '+ New cluster'));
        clusterSel.disabled = false; toggleCluster();
    }
    function toggleCluster() { newCluster.hidden = clusterSel.value !== '-1'; if (newCluster.hidden) newCluster.value = ''; }
    fillZones();
    regSel.addEventListener('change', fillZones);
    zoneSel.addEventListener('change', function () { toggleZone(); fillClusters(); });
    clusterSel.addEventListener('change', toggleCluster);

    // ---------- geofence ----------
    var lat = $('apLat'), lng = $('apLng'), rad = $('apRadius'), buf = $('apBuffer'), thumbEl = $('apThumb');
    function refreshThumb() { if (window.NsGeoPicker) NsGeoPicker.thumb(thumbEl, lat.value, lng.value, rad.value, buf.value); }
    [lat, lng, rad, buf].forEach(function (i) { i.addEventListener('change', refreshThumb); });
    var segBtns = wiz.querySelectorAll('[data-geo-mode]');
    function setSeg(mode) { segBtns.forEach(function (b) { b.classList.toggle('on', b.getAttribute('data-geo-mode') === mode); }); }
    function openPicker() {
        if (!window.NsGeoPicker) { $('apLocStatus').textContent = 'The map could not load. Enter the location manually.'; return; }
        setSeg('map');
        NsGeoPicker.open({ lat: lat.value, lng: lng.value, radius: rad.value, buffer: buf.value, center: D.mapCenter, title: $('apName').value.trim(), query: $('apAddress').value.trim() }, function (r) {
            lat.value = r.lat; lng.value = r.lng; rad.value = r.radius; buf.value = r.buffer;
            if (r.address && !$('apAddress').value.trim()) $('apAddress').value = r.address.slice(0, 300);
            $('apLocStatus').textContent = 'Location picked on the map.'; refreshThumb(); setSeg('manual');
        });
        // returning without picking leaves the manual fields as they were
        var gp = document.getElementById('geoPicker');
        if (gp) { var obs = new MutationObserver(function () { if (gp.hidden) { setSeg('manual'); obs.disconnect(); } }); obs.observe(gp, { attributes: true, attributeFilter: ['hidden'] }); }
    }
    segBtns.forEach(function (b) { b.addEventListener('click', function () { if (b.getAttribute('data-geo-mode') === 'map') openPicker(); else setSeg('manual'); }); });
    $('apPickMap').addEventListener('click', openPicker);
    $('apMyLoc').addEventListener('click', function () {
        var st = $('apLocStatus');
        if (!navigator.geolocation) { st.textContent = 'Location is not available in this browser.'; return; }
        st.textContent = 'Finding your location...';
        navigator.geolocation.getCurrentPosition(function (p) {
            lat.value = p.coords.latitude.toFixed(6); lng.value = p.coords.longitude.toFixed(6);
            st.textContent = 'Location set (accuracy about ' + Math.round(p.coords.accuracy) + ' m).'; refreshThumb();
        }, function (e) { st.textContent = 'Could not get your location: ' + e.message; }, { enableHighAccuracy: true, timeout: 15000 });
    });

    // ---------- wizard state ----------
    var step = 1, mode = 'add', attach = null, chosen = null, newClient = null;
    var panes = wiz.querySelectorAll('[data-pane]'), labels = wiz.querySelectorAll('[data-step-label]');
    var btnBack = $('apBack'), btnCancel = $('apCancel'), btnSkip = $('apSkip'), btnNext = $('apNext'), btnSave = $('apSave'), btnDone = $('apDoneBtn');
    function show(s) {
        step = s;
        panes.forEach(function (p) { p.hidden = p.getAttribute('data-pane') !== String(s); });
        labels.forEach(function (l) {
            var n = +l.getAttribute('data-step-label');
            l.hidden = mode === 'attach' && n === 1;
            l.className = n === s ? 'on' : (typeof s === 'number' && n < s ? 'dn' : (s === 'done' ? 'dn' : ''));
            l.querySelector('b').textContent = (l.className === 'dn') ? '\u2713' : String(mode === 'attach' ? n - 1 : n);
        });
        var first = mode === 'attach' ? 2 : 1;
        btnBack.hidden = s === first || s === 'done'; btnCancel.hidden = s !== first;
        btnSkip.hidden = !(s === 2 && mode === 'add');
        btnNext.hidden = !(s === 1 || s === 2); btnSave.hidden = s !== 3; btnDone.hidden = s !== 'done';
        btnNext.innerHTML = s === 1 ? 'Next: client <i class="bi bi-arrow-right"></i>' : 'Next: confirm <i class="bi bi-arrow-right"></i>';
        btnSave.innerHTML = '<i class="bi bi-check2"></i> ' + (mode === 'attach' ? 'Save client' : 'Save property');
        showErrors($('apErrors'), []);
        if (s === 2) renderClients();
        if (s === 3) renderReview();
        var body = wiz.querySelector('.nsap-body'); if (body) body.scrollTop = 0;
        if (s === 3) paintReviewMap();
    }
    function openWizard(opts) {
        opts = opts || {};
        mode = opts.attach ? 'attach' : 'add'; attach = opts.attach || null; chosen = null; newClient = null;
        if (mode === 'add') { form.reset(); fillSubs(D.defaultSubTypeId); typeSel.value = String(D.defaultTypeId || ''); fillSubs(D.defaultSubTypeId); fillZones(); rad.value = 100; buf.value = 50; $('apLocStatus').textContent = ''; setSeg('manual'); }
        $('apTitle').textContent = mode === 'attach' ? 'Add client · ' + attach.name : 'Add property';
        $('apSub').textContent = mode === 'attach' ? 'Pick the client for this property, or create a new one.' : 'Only the name is required. Everything else can be filled in later.';
        $('apClientSearch').value = '';
        wiz.hidden = false; document.body.classList.add('nsap-noscroll');
        show(mode === 'attach' ? 2 : 1);
        if (mode === 'add') { setTimeout(function () { $('apName').focus(); refreshThumb(); }, 50); }
    }
    function closeWizard() { wiz.hidden = true; document.body.classList.remove('nsap-noscroll'); if (step === 'done') location.reload(); }
    wiz.querySelectorAll('[data-ap-close]').forEach(function (b) { b.addEventListener('click', function () { var dirty = step !== 'done' && (chosen || newClient || (mode === 'add' && $('apName').value.trim())); if (dirty && !confirm('Close without saving? Nothing has been saved yet.')) return; closeWizard(); }); });
    document.querySelectorAll('[data-ap-open]').forEach(function (b) { b.addEventListener('click', function () { openWizard(); }); });
    document.querySelectorAll('[data-add-client]').forEach(function (b) {
        b.addEventListener('click', function () { openWizard({ attach: { id: +b.getAttribute('data-add-client'), name: b.getAttribute('data-property-name') } }); });
    });

    function validateStep1() {
        var e = [];
        if (!$('apName').value.trim()) e.push('Enter the property name.');
        var la = lat.value.trim(), lo = lng.value.trim();
        if ((la === '') !== (lo === '')) e.push('Enter both latitude and longitude, or leave both empty.');
        if (la !== '' && (isNaN(+la) || +la < -90 || +la > 90)) e.push('Latitude must be between -90 and 90.');
        if (lo !== '' && (isNaN(+lo) || +lo < -180 || +lo > 180)) e.push('Longitude must be between -180 and 180.');
        if (isNaN(+rad.value) || +rad.value < 10 || +rad.value > 5000) e.push('Radius must be between 10 and 5000 metres.');
        if (isNaN(+buf.value) || +buf.value < 0 || +buf.value > 1000) e.push('Buffer must be between 0 and 1000 metres.');
        if (zoneSel.value === '-1' && !newZone.value.trim()) e.push('Enter a name for the new zone.');
        if (clusterSel.value === '-1' && !newCluster.value.trim()) e.push('Enter a name for the new cluster.');
        if (clusterSel.value && clusterSel.value !== '' && !zoneSel.value) e.push('Choose the zone of the cluster.');
        [$('apDay'), $('apNight')].forEach(function (i) { if (isNaN(+i.value) || +i.value < 0 || +i.value > 50) e.push('Guards must be between 0 and 50.'); });
        return e;
    }
    btnNext.addEventListener('click', function () {
        if (step === 1) { var e = validateStep1(); if (e.length) { showErrors($('apErrors'), e); return; } show(2); return; }
        if (step === 2) {
            if (!chosen && !newClient) { if (mode === 'attach') { showErrors($('apErrors'), ['Pick a client, or create a new one.']); return; } }
            show(3);
        }
    });
    btnSkip.addEventListener('click', function () { chosen = null; newClient = null; show(3); });
    btnBack.addEventListener('click', function () { if (step === 3) show(2); else if (step === 2 && mode === 'add') show(1); });

    // ---------- step 2: picker ----------
    function clientById(id) { return D.clients.filter(function (c) { return c.id === id; })[0]; }
    function clientOf(c) { return c.properties && c.properties.length ? c.properties.map(function (p) { return esc(p.name); }).join(', ') : '<span class="ops-muted">No property yet</span>'; }
    function renderClients() {
        var q = $('apClientSearch').value.trim().toLowerCase();
        var list = D.clients.filter(function (c) { return !q || [c.name, c.email, c.phone, c.phone2].concat((c.properties || []).map(function (p) { return p.name; })).join(' ').toLowerCase().indexOf(q) >= 0; });
        var nc = $('apNewClientCard');
        nc.innerHTML = newClient ? '<div class="nsap-cl sel"><span class="nsap-rb"></span><span class="nsap-av">' + esc(ini(newClient.name)) + '</span><span class="nsap-clt"><b>' + esc(newClient.name) + ' <span class="ops-badge open">New client</span></b><small>' + esc(newClient.phone) + (newClient.phone2 ? ' · ' + esc(newClient.phone2) : '') + ' · ' + esc(newClient.email) + '</small></span><span class="nsap-clr"><button type="button" class="nsap-link" id="apNcEdit">Edit</button> <button type="button" class="nsap-link" id="apNcRemove">Remove</button></span></div>' : '';
        if (newClient) { $('apNcEdit').addEventListener('click', function () { openNewClient(newClient); }); $('apNcRemove').addEventListener('click', function () { newClient = null; renderClients(); }); }
        var box = $('apClientList');
        if (!list.length) { box.innerHTML = '<div class="ops-muted p-2">' + (D.clients.length ? 'No client matches "' + esc(q) + '". Use New client to add them.' : 'No clients yet. Use New client to add the first one.') + '</div>'; return; }
        box.innerHTML = list.map(function (c) {
            var sel = !newClient && chosen === c.id;
            var tag = c.disabled ? '<span class="ops-badge off">No sign-in</span>' : '';
            return '<button type="button" role="radio" aria-checked="' + sel + '" class="nsap-cl' + (sel ? ' sel' : '') + '" data-pick="' + c.id + '"><span class="nsap-rb"></span><span class="nsap-av">' + esc(ini(c.name)) + '</span>' +
                '<span class="nsap-clt"><b>' + esc(c.name) + '</b><small>' + esc(c.phone || 'No phone') + (c.phone2 ? ' · ' + esc(c.phone2) : '') + ' · ' + esc(c.email || 'No email') + '</small></span>' +
                '<span class="nsap-clr">' + tag + '<small>Client of</small><b>' + clientOf(c) + '</b></span></button>';
        }).join('');
        box.querySelectorAll('[data-pick]').forEach(function (b) { b.addEventListener('click', function () { chosen = +b.getAttribute('data-pick'); newClient = null; renderClients(); }); });
    }
    $('apClientSearch').addEventListener('input', renderClients);

    // ---------- New client pop-up ----------
    var ncOv = $('apNewClient');
    function openNewClient(prefill) {
        prefill = prefill || {};
        $('ncName').value = prefill.name || ($('apClientSearch').value.trim() && !/@|\d{5}/.test($('apClientSearch').value) ? $('apClientSearch').value.trim() : '');
        $('ncPhone').value = prefill.phone || ''; $('ncEmail').value = prefill.email || ''; $('ncPhone2').value = prefill.phone2 || '';
        $('ncPhone2Wrap').hidden = !prefill.phone2; $('ncAddPhone2').hidden = !!prefill.phone2;
        var acc = prefill.access || 'link';
        ncOv.querySelectorAll('input[name="ncAccess"]').forEach(function (r) { r.checked = r.value === acc; });
        $('apNcSub').textContent = 'Creates the client\u2019s account and makes them the client of ' + (mode === 'attach' ? attach.name : ($('apName').value.trim() || 'this property')) + '.';
        $('ncEmailNote').textContent = D.emailConfigured ? 'Links are emailed to the client.' : 'Email isn\u2019t set up on this server, so after saving you\u2019ll get the link to pass on to the client yourself.';
        showErrors($('apNcErrors'), []);
        ncOv.hidden = false; setTimeout(function () { $('ncName').focus(); }, 30);
    }
    function closeNewClient() { ncOv.hidden = true; }
    $('apNewClientBtn').addEventListener('click', function () { openNewClient(); });
    ncOv.querySelectorAll('[data-nc-close]').forEach(function (b) { b.addEventListener('click', closeNewClient); });
    $('ncAddPhone2').addEventListener('click', function () { $('ncPhone2Wrap').hidden = false; $('ncAddPhone2').hidden = true; $('ncPhone2').focus(); });
    $('ncRemovePhone2').addEventListener('click', function () { $('ncPhone2').value = ''; $('ncPhone2Wrap').hidden = true; $('ncAddPhone2').hidden = false; });
    var phoneRe = /^\+?[0-9 ()\-]{7,30}$/;
    $('ncAdd').addEventListener('click', function () {
        var c = { name: $('ncName').value.trim(), phone: $('ncPhone').value.trim(), phone2: $('ncPhone2').value.trim(), email: $('ncEmail').value.trim().toLowerCase(),
            access: (ncOv.querySelector('input[name="ncAccess"]:checked') || {}).value || 'link' };
        var e = [];
        if (!c.name) e.push('Enter the client\u2019s full name.');
        if (!c.phone) e.push('Enter the client\u2019s phone number.'); else if (!phoneRe.test(c.phone)) e.push('Phone: use digits only (spaces, +, - and brackets are fine).');
        if (c.phone2 && !phoneRe.test(c.phone2)) e.push('Another contact number: use digits only, or remove it.');
        if (!c.email) e.push('Enter the client\u2019s email. They sign in with it.'); else if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(c.email)) e.push('Enter a valid email address.');
        if (c.email && D.clients.some(function (x) { return (x.email || '').toLowerCase() === c.email; })) e.push('A client with this email already exists. Pick them from the list instead.');
        if (e.length) { showErrors($('apNcErrors'), e); return; }
        newClient = c; chosen = null; closeNewClient(); renderClients();
    });

    // ---------- step 3: confirm ----------
    function selText(sel) { var o = sel.options[sel.selectedIndex]; return o && o.value ? o.textContent : ''; }
    function notSet() { return '<span class="ops-muted">Not set</span>'; }
    // "New: Westlands" when adding inline; otherwise the selected label, or Not set.
    function reviewPick(sel, newInput) {
        if (!sel || !sel.value) return notSet();
        if (sel.value === '-1') {
            var n = newInput ? newInput.value.trim() : '';
            return n ? esc('New: ' + n) : notSet();
        }
        return esc(selText(sel) || '');
    }
    function paintReviewMap() {
        var el = $('apReviewMap');
        if (!el || !window.NsGeoPicker) return;
        var paint = function () { NsGeoPicker.thumb(el, lat.value, lng.value, rad.value, buf.value, { interactive: true }); };
        paint();
        requestAnimationFrame(function () { requestAnimationFrame(paint); });
        setTimeout(paint, 120);
        setTimeout(paint, 400);
    }
    function renderReview() {
        var html = '';
        if (mode === 'add') {
            var geoSet = hasGeo(lat.value, lng.value);
            html += '<div class="nsap-rv"><div class="nsap-box"><h4>Property <button type="button" class="nsap-link" data-goto="1">Edit</button></h4><div class="nsap-kv">' +
                '<span>Name</span><b>' + esc($('apName').value.trim()) + '</b><span>Type</span><span>' + esc(selText(typeSel)) + (selText(subSel) ? ' · ' + esc(selText(subSel)) : '') + '</span>' +
                '<span>Region</span><span>' + reviewPick(regSel) + '</span><span>Zone</span><span>' + reviewPick(zoneSel, newZone) + '</span>' +
                '<span>Cluster</span><span>' + reviewPick(clusterSel, newCluster) + '</span><span>Guards</span><span>Day ' + esc($('apDay').value) + ' · Night ' + esc($('apNight').value) + '</span>' +
                '<span>Address</span><span>' + (esc($('apAddress').value.trim()) || notSet()) + '</span><span>Sign-in page</span><span>Created automatically, switched on</span></div></div>' +
                '<div class="nsap-box"><h4>Geofence <button type="button" class="nsap-link" data-goto="1">Edit</button></h4><div class="nsap-thumb nsap-thumb-lg" id="apReviewMap"></div><div class="ops-muted mt-1" style="font-size:.78rem;">' +
                (geoSet ? esc((+lat.value).toFixed(6)) + ', ' + esc((+lng.value).toFixed(6)) + ' · radius ' + esc(rad.value) + ' m + ' + esc(buf.value) + ' m buffer' : 'Not set yet. Guards can\u2019t check in here until it is set.') + '</div></div></div>';
        } else {
            html += '<div class="nsap-box mb-2"><h4>Property</h4><div class="nsap-kv"><span>Name</span><b>' + esc(attach.name) + '</b></div></div>';
        }
        html += '<div class="nsap-box mt-2"><h4>Client <button type="button" class="nsap-link" data-goto="2">Edit</button></h4>';
        if (newClient) {
            var accText = { link: D.emailConfigured ? 'Set-password link by email' : 'Set-password link (you pass it on; email isn\u2019t set up)', invite: D.emailConfigured ? 'Registration invite by email' : 'Registration invite link (you pass it on)', none: 'No sign-in yet (account switched off)' }[newClient.access];
            html += '<div class="nsap-kv nsap-kv2"><span>Name</span><b>' + esc(newClient.name) + '</b><span>Email</span><span>' + esc(newClient.email) + '</span><span>Phone</span><span>' + esc(newClient.phone) + '</span><span>Other number</span><span>' + (esc(newClient.phone2) || '<span class="ops-muted">None</span>') + '</span><span>Access</span><span>' + esc(accText) + '</span><span>Status</span><span><span class="ops-badge open">New client</span></span></div>';
        } else if (chosen) {
            var c = clientById(chosen);
            html += '<div class="nsap-kv nsap-kv2"><span>Name</span><b>' + esc(c.name) + '</b><span>Email</span><span>' + esc(c.email || '-') + '</span><span>Phone</span><span>' + esc(c.phone || '-') + '</span><span>Other number</span><span>' + (esc(c.phone2) || '<span class="ops-muted">None</span>') + '</span><span>Also client of</span><span>' + clientOf(c) + '</span></div>';
        } else {
            html += '<div><span class="nsap-notset"><i class="bi bi-person-dash"></i> Client: not set</span> <span class="ops-muted">You can add the client later from the list.</span></div>';
        }
        html += '</div><div class="nsap-box mt-2 nsap-note"><i class="bi bi-info-circle"></i> Nothing is saved until you press <b>' + (mode === 'attach' ? 'Save client' : 'Save property') + '</b>.</div>';
        $('apReview').innerHTML = html;
        $('apReview').querySelectorAll('[data-goto]').forEach(function (b) { b.addEventListener('click', function () { var g = +b.getAttribute('data-goto'); if (mode === 'attach' && g === 1) return; show(g); }); });
        if (mode === 'add') paintReviewMap();
    }
    function setClientFields() {
        $('apClientMode').value = newClient ? 'new' : (chosen ? 'existing' : 'none');
        $('apExistingClientId').value = chosen && !newClient ? chosen : '';
        $('apNcName').value = newClient ? newClient.name : ''; $('apNcPhone').value = newClient ? newClient.phone : '';
        $('apNcPhone2').value = newClient ? newClient.phone2 : ''; $('apNcEmail').value = newClient ? newClient.email : '';
        $('apNcAccess').value = newClient ? newClient.access : 'link';
    }
    btnSave.addEventListener('click', function () {
        setClientFields();
        var fd;
        if (mode === 'attach') {
            fd = new FormData();
            ['ClientMode', 'ExistingClientId', 'NewClientName', 'NewClientPhone', 'NewClientPhone2', 'NewClientEmail', 'NewClientAccess'].forEach(function (n) { fd.append(n, form.querySelector('[name="' + n + '"]').value); });
        } else {
            fd = new FormData(form); fd.delete('__RequestVerificationToken');
        }
        btnSave.disabled = true; btnSave.innerHTML = '<span class="spinner-border spinner-border-sm"></span> Saving...';
        post(mode === 'attach' ? '/Ops/Properties/' + attach.id + '/Client' : '/Ops/Properties/Add', fd).then(function (r) {
            btnSave.disabled = false;
            if (!r.ok) { show(3); showErrors($('apErrors'), r.errors || ['Could not save.']); return; }
            var h = '<div class="nsap-done"><i class="bi bi-check-circle-fill"></i><div><h4>' + (mode === 'attach' ? esc(r.client) + ' is now the client of ' + esc(r.name) : esc(r.name) + ' was created') + '</h4>' +
                '<p class="ops-muted mb-1">' + (mode === 'attach' ? '' : (r.client ? 'Client: ' + esc(r.client) + '.' : 'Client: not set yet. Use + Add client on the list when you know who it is.')) + '</p>' +
                (r.message ? '<p class="mb-1">' + esc(r.message) + '</p>' : '') + '</div></div>';
            if (r.link) h += '<div class="nsap-box mt-2"><label class="form-label" for="apLink">Link for the client</label><div class="d-flex gap-2"><input class="form-control" id="apLink" readonly value="' + esc(r.link) + '" /><button type="button" class="ops-btn-ghost nsap-sm" id="apCopy"><i class="bi bi-clipboard"></i> Copy</button></div><div class="form-text">The link works once and expires. It does not contain a password.</div></div>';
            if (mode === 'add') h += '<p class="mt-2 mb-0"><a href="/Ops/Properties/' + r.id + '">Open ' + esc(r.name) + '</a></p>';
            $('apDone').innerHTML = h; show('done');
            var cp = $('apCopy'); if (cp) cp.addEventListener('click', function () { var i = $('apLink'); i.select(); try { navigator.clipboard.writeText(i.value); } catch (e) { document.execCommand('copy'); } cp.innerHTML = '<i class="bi bi-check2"></i> Copied'; });
        }).catch(function (err) { btnSave.disabled = false; show(3); showErrors($('apErrors'), [err.message || 'Could not save. Check your connection and try again.']); });
    });
    btnDone.addEventListener('click', function () { location.href = '/Ops/Properties'; });

    // ---------- client details pop-up ----------
    var cc = $('apClientCard');
    function closeCard() { cc.hidden = true; document.body.classList.remove('nsap-noscroll'); }
    cc.addEventListener('click', function (e) { if (e.target === cc) closeCard(); });
    function renderCard(c, editing, msg) {
        var link = msg && msg.link ? '<div class="nsap-box mt-2"><label class="form-label" for="ccLink">Set-password link</label><div class="d-flex gap-2"><input class="form-control" id="ccLink" readonly value="' + esc(msg.link) + '" /><button type="button" class="ops-btn-ghost nsap-sm" id="ccCopy"><i class="bi bi-clipboard"></i></button></div></div>' : '';
        var props = (c.properties || []).map(function (p) {
            return '<a class="nsap-cl" href="/Ops/Properties/' + p.id + '"><span class="nsap-av nsap-sq">' + esc(ini(p.name)) + '</span><span class="nsap-clt"><b>' + esc(p.name) + '</b><small>' + esc(p.area || 'No zone') + ' · Day ' + p.day + ' · Night ' + p.night + ' · ' + (p.geo ? 'geofence set' : 'geofence not set') + '</small></span><span class="nsap-clr"><span class="ops-badge ' + (p.active ? 'on' : 'off') + '">' + (p.active ? 'Active' : 'Inactive') + '</span></span></a>';
        }).join('') || '<div class="ops-muted">Not the client of any property yet.</div>';
        var pw = c.disabled ? '<span class="ops-badge off">Sign-in off</span>' : (c.locked ? '<span class="ops-badge off">Locked</span>' : '<span class="ops-badge on">Sign-in on</span>');
        var body = '<div class="nsap-cph"><div class="nsap-big">' + esc(ini(c.name)) + '</div><div><h3 id="ccName">' + esc(c.name) + '</h3><p>Client of ' + ((c.properties || []).map(function (p) { return esc(p.name); }).join(', ') || 'no property yet') + '</p><div><span class="ops-badge open">Client</span> ' + pw + '</div></div><button type="button" class="nsap-x" data-cc-close aria-label="Close"><i class="bi bi-x-lg"></i></button></div>';
        if (editing) {
            body += '<div class="nsap-body"><div class="nsap-errors" id="ccErrors" hidden></div>' +
                '<div class="mb-2"><label class="form-label" for="ceName">Full name</label><input class="form-control" id="ceName" maxlength="150" value="' + esc(c.name) + '" /></div>' +
                '<div class="row g-2 mb-2"><div class="col-6"><label class="form-label" for="cePhone">Phone</label><input class="form-control" id="cePhone" maxlength="30" value="' + esc(c.phone) + '" /></div><div class="col-6"><label class="form-label" for="cePhone2">Another contact number <span class="ops-muted">(optional)</span></label><input class="form-control" id="cePhone2" maxlength="30" value="' + esc(c.phone2) + '" /></div></div>' +
                '<div class="mb-2"><label class="form-label" for="ceEmail">Email (used to sign in)</label><input class="form-control" id="ceEmail" type="email" maxlength="150" value="' + esc(c.email) + '" /></div>' +
                '<p class="ops-muted mb-0" style="font-size:.78rem;">Saving also updates the contact shown on ' + ((c.properties || []).length || 'their') + ' propert' + ((c.properties || []).length === 1 ? 'y' : 'ies') + '. Changing the email changes what they sign in with.</p></div>' +
                '<div class="nsap-mf"><button type="button" class="ops-btn-ghost" id="ceCancel">Cancel</button><span class="flex-grow-1"></span><button type="button" class="ops-btn nsap-primary" id="ceSave"><i class="bi bi-check2"></i> Save</button></div>';
        } else {
            body += '<div class="nsap-act">' +
                (c.phone ? '<a href="tel:' + esc(c.phone.replace(/\s+/g, '')) + '"><i class="bi bi-telephone"></i>Call</a>' : '<span class="dis"><i class="bi bi-telephone"></i>Call</span>') +
                (c.email ? '<a href="mailto:' + esc(c.email) + '"><i class="bi bi-envelope"></i>Email</a>' : '<span class="dis"><i class="bi bi-envelope"></i>Email</span>') +
                '<button type="button" id="ccEdit"><i class="bi bi-pencil"></i>Edit</button><button type="button" id="ccLinkBtn"><i class="bi bi-key"></i>Send reset link</button></div>' +
                (msg && msg.text ? '<div class="nsap-sec"><div class="alert ' + (msg.bad ? 'alert-danger' : 'alert-success') + ' py-2 mb-0">' + esc(msg.text) + '</div>' + link + '</div>' : '') +
                '<div class="nsap-sec"><h4>Contact</h4><div class="nsap-kv"><span>Phone</span><b>' + esc(c.phone || '-') + '</b><span>Other number</span>' + (c.phone2 ? '<b>' + esc(c.phone2) + '</b>' : '<span class="ops-muted">Not added · <button type="button" class="nsap-link" id="ccAdd2">+ Add</button></span>') + '<span>Email</span><b>' + esc(c.email || '-') + '</b></div></div>' +
                '<div class="nsap-sec"><h4>Properties (' + (c.properties || []).length + ')</h4><div class="nsap-list">' + props + '</div></div>' +
                '<div class="nsap-sec"><h4>Portal access</h4><div class="nsap-kv"><span>Sign-in</span><span>Client portal · /client/login</span><span>Password</span><span>' + (c.mustChange ? '<span class="nsap-warn">Hasn\u2019t set their own password yet</span>' : 'Set by the client') + '</span><span>Access</span><span>' + (c.disabled ? 'Switched off' : 'Enabled') + ' · <button type="button" class="nsap-link" id="ccToggle">' + (c.disabled ? 'Enable' : 'Disable') + '</button></span></div></div>' +
                '<div class="nsap-sec nsap-last"><a class="nsap-link" href="/Ops/Users?tab=clients"><i class="bi bi-people"></i> Open in Users &rsaquo; Clients</a></div>';
        }
        $('ccBody').innerHTML = body;
        cc.querySelectorAll('[data-cc-close]').forEach(function (b) { b.addEventListener('click', closeCard); });
        if (editing) {
            $('ceCancel').addEventListener('click', function () { renderCard(c, false); });
            $('ceSave').addEventListener('click', function () {
                var fd = new FormData(); fd.append('Name', $('ceName').value); fd.append('Phone', $('cePhone').value); fd.append('Phone2', $('cePhone2').value); fd.append('Email', $('ceEmail').value);
                post('/Ops/Properties/Clients/' + c.id + '/Edit', fd).then(function (r) {
                    if (!r.ok) { showErrors($('ccErrors'), r.errors); return; }
                    c.name = $('ceName').value.trim(); c.phone = $('cePhone').value.trim(); c.phone2 = $('cePhone2').value.trim(); c.email = $('ceEmail').value.trim().toLowerCase();
                    renderCard(c, false, { text: 'Saved. The list updates when you close this.' }); cc.dataset.dirty = '1';
                }).catch(function (e) { showErrors($('ccErrors'), [e.message]); });
            });
            setTimeout(function () { var f = editing === 'phone2' ? $('cePhone2') : $('ceName'); f.focus(); }, 30);
            return;
        }
        $('ccEdit').addEventListener('click', function () { renderCard(c, true); });
        var a2 = $('ccAdd2'); if (a2) a2.addEventListener('click', function () { renderCard(c, 'phone2'); });
        $('ccLinkBtn').addEventListener('click', function () {
            if (!confirm('Send ' + c.name + ' a link to set a new password?')) return;
            post('/Ops/Properties/Clients/' + c.id + '/SendLink', new FormData()).then(function (r) {
                renderCard(c, false, r.ok ? { text: r.message, link: r.link } : { text: (r.errors || ['Could not create the link.']).join(' '), bad: true });
                var cp = $('ccCopy'); if (cp) cp.addEventListener('click', function () { var i = $('ccLink'); i.select(); try { navigator.clipboard.writeText(i.value); } catch (e) { document.execCommand('copy'); } });
            }).catch(function (e) { renderCard(c, false, { text: e.message, bad: true }); });
        });
        $('ccToggle').addEventListener('click', function () {
            var dis = !c.disabled;
            if (dis && !confirm(c.name + ' will not be able to sign in until you enable them again. Continue?')) return;
            var fd = new FormData(); fd.append('disable', dis ? 'true' : 'false');
            post('/Ops/Properties/Clients/' + c.id + '/Access', fd).then(function (r) {
                if (r.ok) { c.disabled = r.disabled; renderCard(c, false, { text: r.disabled ? c.name + ' can no longer sign in.' : c.name + ' can sign in again.' }); cc.dataset.dirty = '1'; }
                else renderCard(c, false, { text: (r.errors || []).join(' '), bad: true });
            }).catch(function (e) { renderCard(c, false, { text: e.message, bad: true }); });
        });
    }
    var origClose = closeCard;
    closeCard = function () { origClose(); if (cc.dataset.dirty === '1') location.reload(); };
    document.querySelectorAll('[data-client-id]').forEach(function (b) {
        b.addEventListener('click', function () { var c = clientById(+b.getAttribute('data-client-id')); if (!c) return; cc.dataset.dirty = ''; renderCard(c, false); cc.hidden = false; document.body.classList.add('nsap-noscroll'); });
    });
    document.addEventListener('keydown', function (e) {
        if (e.key !== 'Escape') return;
        var gp = document.getElementById('geoPicker');
        if (gp && !gp.hidden) return;
        if (!ncOv.hidden) { closeNewClient(); return; }
        if (!cc.hidden) { closeCard(); return; }
    });
    if (/[?&]add=1\b/.test(location.search)) openWizard();
})();

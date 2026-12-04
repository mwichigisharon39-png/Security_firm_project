// Shared "take photo" component (Views/Shared/_CameraCapture.cshtml). Every [data-camera-capture] box works independently:
// live camera (rear first) -> Capture -> resize to max 800px wide JPEG ~0.7 -> into the box's file input (DataTransfer)
// or, if that is not possible, its hidden base64 field. Fallback when the camera is unavailable/denied:
// <input type=file accept=image/* capture=environment> (opens the phone camera). Photos stay optional.
(function () {
    if (window.ncCameraCapture) { window.ncCameraCapture.init(); return; }
    function resizeToJpeg(source, w, h) {
        return new Promise(function (res) {
            var scale = Math.min(1, 800 / w), c = document.createElement('canvas');
            c.width = Math.round(w * scale); c.height = Math.round(h * scale);
            c.getContext('2d').drawImage(source, 0, 0, c.width, c.height);
            c.toBlob(function (b) { res(b); }, 'image/jpeg', 0.7);
        });
    }
    var active = [];
    function init(box) {
        if (box.dataset.ccInit) return; box.dataset.ccInit = '1';
        var q = function (s) { return box.querySelector('[data-cc=' + s + ']'); };
        var start = q('start'), cap = q('capture'), sw = q('switch'), cancel = q('cancel'), retake = q('retake'), remove = q('remove');
        var video = q('video'), thumb = q('thumb'), msg = q('msg'), fallback = q('fallback'), file = q('file'), b64 = q('b64');
        var pick = q('pick'), upload = q('upload'), keep = q('keep'); // keep: token of a photo kept after a form error // optional 'Upload existing photo' (gallery, no capture attr)
        var fname = box.dataset.ccFilename || 'photo.jpg', hint = box.dataset.ccHint || 'Point the camera at the scene, then Capture.';
        var maxBytes = parseInt(box.dataset.ccMaxBytes || '2097152', 10);
        var stream = null, facing = 'environment', thumbUrl = null, multiCam = false;
        var camOk = !!(navigator.mediaDevices && navigator.mediaDevices.getUserMedia) && window.isSecureContext !== false;
        var show = function (el, on) { if (el) el.classList.toggle('d-none', !on); };
        var say = function (t, cls) { msg.textContent = t || ''; msg.className = 'small mt-1 ' + (cls || 'text-muted'); };
        function stop() {
            if (stream) { stream.getTracks().forEach(function (t) { t.stop(); }); var s0 = stream; active = active.filter(function (s) { return s !== s0; }); stream = null; }
            video.srcObject = null; show(video, false);
        }
        function dropKept() { if (keep) keep.value = ''; }
        function hasPhoto() { return (file.files && file.files.length > 0) || !!(b64 && b64.value) || !!(keep && keep.value) || !!(upload && upload.files && upload.files.length > 0); }
        function ui(state) { // idle | live | done | none
            show(start, state === 'idle'); show(cap, state === 'live'); show(cancel, state === 'live'); show(sw, state === 'live' && multiCam);
            show(retake, state === 'done' && camOk); show(remove, state === 'done'); show(pick, state !== 'live');
        }
        function useFallback(reason) {
            camOk = false; stop(); show(start, false); show(fallback, true);
            say((reason ? reason + ' ' : '') + 'Use the button below to take a photo with your phone camera (optional).', 'text-warning');
            ui(hasPhoto() ? 'done' : 'none');
        }
        async function open() {
            if (!camOk) { useFallback('Camera not available in this browser.'); return; }
            stop();
            try {
                stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: { ideal: facing }, width: { ideal: 1280 } }, audio: false });
                active.push(stream);
                video.srcObject = stream; show(video, true); show(thumb, false); say(hint);
                try { multiCam = (await navigator.mediaDevices.enumerateDevices()).filter(function (d) { return d.kind === 'videoinput'; }).length > 1; } catch (e) { multiCam = false; }
                ui('live');
            } catch (e) {
                useFallback(e && (e.name === 'NotAllowedError' || e.name === 'SecurityError') ? 'Camera permission was denied.' : 'Could not open the camera.');
            }
        }
        function finish(blob) {
            if (thumbUrl) URL.revokeObjectURL(thumbUrl);
            thumbUrl = URL.createObjectURL(blob); thumb.src = thumbUrl; show(thumb, true);
            var big = blob.size > maxBytes;
            say(big ? 'Photo is too large and will be rejected - retake it.' : 'Photo ready (' + Math.round(blob.size / 1024) + ' KB). It is saved when you submit.', big ? 'text-danger' : 'text-success');
            ui('done');
        }
        function setPhoto(blob) {
            dropKept();
            var viaInput = false;
            try { var dt = new DataTransfer(); dt.items.add(new File([blob], fname, { type: 'image/jpeg' })); file.files = dt.files; viaInput = file.files.length === 1; } catch (e) { viaInput = false; }
            if (upload && (viaInput || b64)) upload.value = ''; // compressed copy replaces the raw upload
            if (viaInput) { if (b64) b64.value = ''; finish(blob); }
            else if (b64) { try { file.value = ''; } catch (e) { } var r = new FileReader(); r.onload = function () { b64.value = r.result; finish(blob); }; r.readAsDataURL(blob); }
            else { finish(blob); } // no DataTransfer and no base64 field: the original camera file is sent; server enforces limits
        }
        start.addEventListener('click', open);
        sw.addEventListener('click', function () { facing = facing === 'environment' ? 'user' : 'environment'; open(); });
        cancel.addEventListener('click', function () { stop(); ui(hasPhoto() ? 'done' : 'idle'); if (hasPhoto()) show(thumb, true); say(''); });
        cap.addEventListener('click', async function () {
            if (!video.videoWidth) { say('Camera is still starting - try again.', 'text-warning'); return; }
            var blob = await resizeToJpeg(video, video.videoWidth, video.videoHeight);
            stop();
            if (blob) setPhoto(blob); else say('Could not capture the photo.', 'text-danger');
        });
        retake.addEventListener('click', open);
        remove.addEventListener('click', function () {
            stop(); file.value = ''; dropKept(); if (b64) b64.value = ''; if (upload) upload.value = ''; show(thumb, false); say('Photo removed (optional).');
            ui(camOk ? 'idle' : 'none'); if (!camOk) show(fallback, true);
        });
        file.addEventListener('change', function () {
            var f = file.files && file.files[0];
            if (!f) return;
            if (!/^image\//.test(f.type)) { say('Please take a photo (image).', 'text-danger'); file.value = ''; return; }
            var url = URL.createObjectURL(f), img = new Image();
            img.onload = async function () { var blob = await resizeToJpeg(img, img.naturalWidth, img.naturalHeight); URL.revokeObjectURL(url); if (blob) setPhoto(blob); };
            img.onerror = function () { URL.revokeObjectURL(url); say('Could not read that image.', 'text-danger'); file.value = ''; };
            img.src = url;
        });
        if (pick && upload) {
            pick.addEventListener('click', function () { stop(); upload.click(); });
            upload.addEventListener('change', function () {
                var f = upload.files && upload.files[0];
                if (!f) return;
                if (!/^image\//.test(f.type)) { say('Please choose an image file.', 'text-danger'); upload.value = ''; return; }
                if (f.size > 10 * 1024 * 1024) { say('That image is over 10 MB - choose a smaller one.', 'text-danger'); upload.value = ''; return; }
                var url = URL.createObjectURL(f), img = new Image();
                img.onload = async function () {
                    var blob = await resizeToJpeg(img, img.naturalWidth, img.naturalHeight); URL.revokeObjectURL(url);
                    if (blob) { try { file.value = ''; } catch (e) { } setPhoto(blob); }
                    else { dropKept(); thumb.src = URL.createObjectURL(f); show(thumb, true); say('Photo selected (sent as-is).', 'text-success'); ui('done'); }
                };
                img.onerror = function () { URL.revokeObjectURL(url); say('Could not read that image.', 'text-danger'); upload.value = ''; };
                img.src = url;
            });
        }
        var form = box.closest('form');
        if (form) form.addEventListener('reset', function () { stop(); dropKept(); if (b64) b64.value = ''; show(thumb, false); say(''); ui(camOk ? 'idle' : 'none'); });
        if (keep && keep.value && thumb.getAttribute('src')) { show(thumb, true); }
        if (!camOk) useFallback('Camera not available in this browser.'); else ui(hasPhoto() ? 'done' : 'idle');
        if (keep && keep.value) say('Photo kept from your last try. It is saved when you submit.', 'text-success');
    }
    function initAll(root) { (root || document).querySelectorAll('[data-camera-capture]').forEach(init); }
    window.ncCameraCapture = { init: initAll };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', function () { initAll(); }); else initAll();
    window.addEventListener('pagehide', function () { active.forEach(function (s) { s.getTracks().forEach(function (t) { t.stop(); }); }); active = []; });
})();

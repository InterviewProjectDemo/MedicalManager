/* Microphone, speaker, and camera chosen on Profile. Device ids belong to this
   browser, so the choice stays in localStorage and the next capture or playback
   on this machine uses it. */
(function () {
    var KEY = "mm-media-devices";
    var watchHandler = null;
    var watchRef = null;
    var previewStream = null;

    function emptySelection() {
        return { audioInputId: "", audioOutputId: "", videoInputId: "" };
    }

    function read() {
        try {
            var raw = localStorage.getItem(KEY);
            var parsed = raw ? JSON.parse(raw) : null;
            if (!parsed || typeof parsed !== "object")
                return emptySelection();
            return {
                audioInputId: parsed.audioInputId || "",
                audioOutputId: parsed.audioOutputId || "",
                videoInputId: parsed.videoInputId || ""
            };
        } catch (e) {
            return emptySelection();
        }
    }

    function applySpeech(outputId) {
        var id = outputId || "";
        try {
            if (window.speechSynthesis && typeof window.speechSynthesis.setSinkId === "function")
                window.speechSynthesis.setSinkId(id);
        } catch (e) { /* this browser keeps the system voice */ }
    }

    function save(selection) {
        selection = selection || {};
        var next = {
            audioInputId: selection.audioInputId || "",
            audioOutputId: selection.audioOutputId || "",
            videoInputId: selection.videoInputId || ""
        };
        try {
            localStorage.setItem(KEY, JSON.stringify(next));
        } catch (e) {
            throw new Error("This browser could not store the device choice.");
        }
        applySpeech(next.audioOutputId);
        applyRoute(next.audioOutputId);
        return next;
    }

    function mapKind(devices, kind) {
        var seen = {};
        var result = [];
        for (var i = 0; i < devices.length; i++) {
            var device = devices[i];
            if (!device || device.kind !== kind || !device.deviceId || seen[device.deviceId])
                continue;
            seen[device.deviceId] = true;
            result.push({ deviceId: device.deviceId, label: device.label || "" });
        }
        return result;
    }

    function isHandheld() {
        var ua = navigator.userAgent || "";
        if (/Android|iPhone|iPad|iPod/i.test(ua))
            return true;
        return navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1;
    }

    function rememberedOutputs() {
        try {
            var raw = localStorage.getItem(KEY + "-outputs");
            var parsed = raw ? JSON.parse(raw) : null;
            return Array.isArray(parsed) ? parsed : [];
        } catch (e) {
            return [];
        }
    }

    function rememberOutput(device) {
        if (!device || !device.deviceId)
            return;
        var next = rememberedOutputs().filter(function (item) {
            return item && item.deviceId !== device.deviceId;
        });
        next.push({ deviceId: device.deviceId, label: device.label || "Speaker" });
        try {
            localStorage.setItem(KEY + "-outputs", JSON.stringify(next.slice(-8)));
        } catch (e) { /* the dropdown still shows it for this visit */ }
    }

    function mergeOutputs(outputs) {
        var seen = {};
        outputs.forEach(function (device) { seen[device.deviceId] = true; });
        rememberedOutputs().forEach(function (device) {
            if (!device || !device.deviceId || seen[device.deviceId])
                return;
            outputs.push({ deviceId: device.deviceId, label: device.label || "Speaker" });
            seen[device.deviceId] = true;
        });
        return outputs;
    }

    function addPhoneCameras(videoInputs) {
        if (!isHandheld())
            return videoInputs;
        var hasFront = videoInputs.some(function (device) { return /front|user|face|facetime/i.test(device.label || ""); });
        var hasBack = videoInputs.some(function (device) { return /back|rear|environment/i.test(device.label || ""); });
        if (!hasFront)
            videoInputs.push({ deviceId: "facing:user", label: "Front camera" });
        if (!hasBack)
            videoInputs.push({ deviceId: "facing:environment", label: "Back camera" });
        return videoInputs;
    }

    function catalogFrom(devices) {
        var audioInputs = mapKind(devices, "audioinput");
        var audioOutputs = mergeOutputs(mapKind(devices, "audiooutput"));
        var videoInputs = addPhoneCameras(mapKind(devices, "videoinput"));
        var named = audioInputs.concat(videoInputs.filter(function (device) {
            return device.deviceId.indexOf("facing:") !== 0;
        }));
        return {
            audioInputs: audioInputs,
            audioOutputs: audioOutputs,
            videoInputs: videoInputs,
            labelsHidden: named.length > 0 && named.every(function (device) { return !device.label; }),
            sinkSupported: typeof HTMLMediaElement !== "undefined" && !!HTMLMediaElement.prototype.setSinkId,
            canPickSpeaker: !!(navigator.mediaDevices && navigator.mediaDevices.selectAudioOutput),
            secure: window.isSecureContext !== false,
            handheld: isHandheld()
        };
    }

    function emptyCatalog() {
        return catalogFrom([]);
    }

    function list() {
        if (!navigator.mediaDevices || !navigator.mediaDevices.enumerateDevices)
            return Promise.resolve(emptyCatalog());
        return navigator.mediaDevices.enumerateDevices().then(catalogFrom).catch(function () {
            return emptyCatalog();
        });
    }

    function stopStream(stream) {
        if (!stream)
            return;
        stream.getTracks().forEach(function (track) { track.stop(); });
    }

    function friendly(error, fallback) {
        if (error && typeof error.message === "string" && /^(Allow |No |This browser|The |Camera |That )/.test(error.message))
            throw error;
        if (error && (error.name === "NotAllowedError" || error.name === "SecurityError"))
            throw new Error(fallback || "Allow the microphone and camera in the browser prompt, then try again.");
        if (error && (error.name === "NotFoundError" || error.name === "OverconstrainedError"))
            throw new Error("That device is not available. Plug it in and refresh the list.");
        throw new Error(fallback || "The browser could not use that device. Refresh the list and try again.");
    }

    function requestAccess() {
        if (window.isSecureContext === false)
            return Promise.reject(new Error("Open this site with https to use the microphone and camera."));
        if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia)
            return Promise.reject(new Error("This browser cannot list cameras and microphones."));

        // Called from the tap, so this permission request still counts on iPad and Android.
        var opening = navigator.mediaDevices.getUserMedia({ audio: true, video: true });
        return opening.then(function (stream) {
            return list().then(function (catalog) {
                stopStream(stream);
                return catalog;
            });
        }).catch(function (error) {
            if (error && (error.name === "NotAllowedError" || error.name === "SecurityError"))
                friendly(error, "Allow the microphone and camera when the device asks. The list then shows headsets and cameras.");
            var audioTry = navigator.mediaDevices.getUserMedia({ audio: true, video: false }).then(function (stream) { return stream; }).catch(function (audioError) { return audioError; });
            var videoTry = navigator.mediaDevices.getUserMedia({ audio: false, video: true }).then(function (stream) { return stream; }).catch(function (videoError) { return videoError; });
            return Promise.all([audioTry, videoTry]).then(function (results) {
                var opened = false;
                results.forEach(function (result) {
                    if (result && typeof result.getTracks === "function") {
                        opened = true;
                        stopStream(result);
                    }
                });
                if (!opened)
                    friendly(error, "Allow the microphone and camera when the device asks. The list then shows headsets and cameras.");
                return list();
            });
        });
    }

    function mediaConstraint(extra, deviceId, kind) {
        if (!extra)
            return false;
        // facing:* ids are cameras only; never apply them to the microphone.
        if (kind === "video") {
            if (deviceId === "facing:user")
                return { facingMode: "user" };
            if (deviceId === "facing:environment")
                return { facingMode: "environment" };
        } else if (deviceId && String(deviceId).indexOf("facing:") === 0) {
            deviceId = "";
        }
        var base = typeof extra === "object" ? Object.assign({}, extra) : {};
        if (deviceId) {
            base.deviceId = { ideal: deviceId };
            delete base.facingMode;
        }
        return Object.keys(base).length ? base : true;
    }

    function openStream(requested) {
        if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia)
            return Promise.reject(new Error("This browser cannot use a microphone or camera."));
        var selection = read();
        requested = requested || {};
        // Mic capture while speakers may also play (visits, calls, voice prompts).
        if (requested.audio)
            setAudioSession("play-and-record");
        var constraints = {
            audio: mediaConstraint(requested.audio, selection.audioInputId, "audio"),
            video: mediaConstraint(requested.video, selection.videoInputId, "video")
        };
        return navigator.mediaDevices.getUserMedia(constraints).catch(function (error) {
            if (error && (error.name === "NotAllowedError" || error.name === "SecurityError"))
                throw error;
            return navigator.mediaDevices.getUserMedia({
                audio: !!requested.audio,
                video: !!requested.video
            });
        });
    }

    /* playback is fine for TTS and help clips. WebRTC / phone calls need
       play-and-record so the mic keeps sending while remote audio plays.
       Never downgrade an active call session back to playback-only. */
    var callSessionDepth = 0;

    function setAudioSession(type) {
        try {
            if (!navigator.audioSession || navigator.audioSession.type === type)
                return;
            navigator.audioSession.type = type;
        } catch (e) { /* this browser has no audio session */ }
    }

    function beginCallSession() {
        callSessionDepth += 1;
        setAudioSession("play-and-record");
        // Wake-word / guide SpeechRecognition must release the mic so WebRTC
        // and Twilio can publish live audio to other peers.
        try {
            document.dispatchEvent(new CustomEvent("mm-voice-exclusive", { detail: { depth: callSessionDepth } }));
        } catch (e) { /* ignore */ }
    }

    function endCallSession() {
        if (callSessionDepth > 0)
            callSessionDepth -= 1;
        if (callSessionDepth === 0) {
            setAudioSession("playback");
            try {
                document.dispatchEvent(new CustomEvent("mm-voice-shared"));
            } catch (e) { /* ignore */ }
        }
    }

    function applyRoute(outputId) {
        var id = outputId === undefined || outputId === null ? read().audioOutputId : String(outputId);
        // Speaker routing must not demote a live duplex/mic session to playback-only.
        if (callSessionDepth > 0)
            setAudioSession("play-and-record");
        return id;
    }

    function applySink(element, outputId) {
        var id = applyRoute(outputId);
        if (!element || typeof element.setSinkId !== "function")
            return Promise.resolve(!id);
        if (!id || id.indexOf("facing:") === 0)
            return Promise.resolve(true);
        return element.setSinkId(id).then(function () { return true; }).catch(function () { return false; });
    }

    function applyContext(audioContext) {
        if (!audioContext || typeof audioContext.setSinkId !== "function")
            return Promise.resolve(false);
        var id = read().audioOutputId;
        if (!id)
            return Promise.resolve(true);
        return audioContext.setSinkId(id).then(function () { return true; }).catch(function () { return false; });
    }

    var beepUrl = "";

    function beepWavUrl() {
        if (beepUrl)
            return beepUrl;
        var rate = 8000;
        var count = 3600;
        var bytes = new Uint8Array(44 + count * 2);
        var view = new DataView(bytes.buffer);
        function text(offset, value) {
            for (var i = 0; i < value.length; i++)
                bytes[offset + i] = value.charCodeAt(i);
        }
        text(0, "RIFF");
        view.setUint32(4, 36 + count * 2, true);
        text(8, "WAVE");
        text(12, "fmt ");
        view.setUint32(16, 16, true);
        view.setUint16(20, 1, true);
        view.setUint16(22, 1, true);
        view.setUint32(24, rate, true);
        view.setUint32(28, rate * 2, true);
        view.setUint16(32, 2, true);
        view.setUint16(34, 16, true);
        text(36, "data");
        view.setUint32(40, count * 2, true);
        for (var sample = 0; sample < count; sample++) {
            var envelope = Math.min(1, sample / 200) * Math.min(1, (count - sample) / 400);
            var wave = Math.sin(2 * Math.PI * 880 * sample / rate) * 0.25 * envelope;
            view.setInt16(44 + sample * 2, wave * 32767, true);
        }
        beepUrl = URL.createObjectURL(new Blob([bytes], { type: "audio/wav" }));
        return beepUrl;
    }

    function toneElement() {
        var element = document.getElementById("mm-device-tone");
        if (element)
            return element;
        element = document.createElement("audio");
        element.id = "mm-device-tone";
        element.setAttribute("playsinline", "true");
        element.setAttribute("webkit-playsinline", "true");
        element.playsInline = true;
        element.preload = "auto";
        element.style.cssText = "position:fixed;width:0;height:0;opacity:0;pointer-events:none;";
        (document.body || document.documentElement).appendChild(element);
        return element;
    }

    function testSpeaker(outputId) {
        var chosen = outputId || "";
        applyRoute(chosen);
        var element = toneElement();
        element.src = beepWavUrl();
        var routed = !chosen || typeof element.setSinkId !== "function"
            ? Promise.resolve(true)
            : element.setSinkId(chosen).then(function () { return true; }).catch(function () { return false; });
        var played;
        try { played = element.play(); }
        catch (error) { return Promise.reject(error); }
        return Promise.all([Promise.resolve(played), routed]).then(function (results) {
            return new Promise(function (resolve) { setTimeout(resolve, 700); }).then(function () {
                try { element.pause(); } catch (e) { /* already quiet */ }
                return chosen && results[1] === false ? "default" : "played";
            });
        }).catch(function (error) {
            friendly(error, "The speaker test did not play. Tap Test speaker again and allow sound.");
        });
    }

    function pickSpeaker() {
        if (!navigator.mediaDevices || !navigator.mediaDevices.selectAudioOutput)
            return Promise.reject(new Error("This browser cannot open a speaker list. Connect a headset in the device settings, then choose Speaker or connected headset."));
        return navigator.mediaDevices.selectAudioOutput().then(function (device) {
            if (!device || !device.deviceId)
                throw new Error("No speaker was found. Connect a headset and try again.");
            rememberOutput(device);
            return { deviceId: device.deviceId, label: device.label || "Speaker" };
        }).catch(function (error) {
            if (error && typeof error.message === "string" && /^(No |This browser)/.test(error.message))
                throw error;
            if (error && (error.name === "AbortError" || error.name === "NotAllowedError"))
                throw new Error("Speaker choice was cancelled.");
            friendly(error, "No speaker was found. Connect a headset and try again.");
        });
    }

    var previewToken = 0;
    var pendingCamera = null;

    function videoOptions(videoId) {
        if (videoId === "facing:environment")
            return { facingMode: "environment" };
        if (videoId === "facing:user")
            return { facingMode: "user" };
        if (videoId)
            return { deviceId: { ideal: videoId } };
        return true;
    }

    function armPreview(videoId) {
        if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia)
            return Promise.reject(new Error("This browser cannot use a camera."));
        var token = ++previewToken;
        stopStream(previewStream);
        previewStream = null;
        var opening = navigator.mediaDevices.getUserMedia({ audio: false, video: videoOptions(videoId || "") });
        opening.then(function (stream) {
            if (token !== previewToken)
                stopStream(stream);
        }, function () { /* startPreview reports the failure */ });
        pendingCamera = { token: token, opening: opening };
        return opening;
    }

    function attachPreview(video, stream, token) {
        if (!(video instanceof HTMLVideoElement)) {
            stopStream(stream);
            return Promise.reject(new Error("Camera preview is not ready yet. Try again."));
        }
        if (token !== previewToken) {
            stopStream(stream);
            return Promise.resolve();
        }
        previewStream = stream;
        video.muted = true;
        video.playsInline = true;
        video.setAttribute("playsinline", "true");
        video.setAttribute("webkit-playsinline", "true");
        video.srcObject = stream;
        var played;
        try { played = video.play(); }
        catch (error) { played = Promise.reject(error); }
        return Promise.resolve(played).catch(function () { /* the muted preview can start on its own */ });
    }

    function startPreview(video, videoId) {
        var armed = pendingCamera;
        pendingCamera = null;
        if (armed && armed.opening) {
            return armed.opening.then(function (stream) {
                return attachPreview(video, stream, armed.token);
            }).catch(function (error) {
                if (armed.token !== previewToken)
                    return;
                friendly(error, "The camera did not start. Allow the camera and try again.");
            });
        }
        if (!(video instanceof HTMLVideoElement))
            return Promise.reject(new Error("Camera preview is not ready yet. Try again."));
        if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia)
            return Promise.reject(new Error("This browser cannot use a camera."));
        var token = ++previewToken;
        return navigator.mediaDevices.getUserMedia({ audio: false, video: videoOptions(videoId || "") }).catch(function (error) {
            if (error && (error.name === "NotAllowedError" || error.name === "SecurityError"))
                throw error;
            return navigator.mediaDevices.getUserMedia({ audio: false, video: true });
        }).then(function (stream) {
            return attachPreview(video, stream, token);
        }).catch(function (error) {
            if (token !== previewToken)
                return;
            friendly(error, "The camera did not start. Allow the camera and try again.");
        });
    }

    function stopPreview() {
        previewToken++;
        pendingCamera = null;
        stopStream(previewStream);
        previewStream = null;
        var video = document.getElementById("profile-camera-preview");
        if (video)
            video.srcObject = null;
    }

    var pendingRefresh = null;
    var pendingSpeaker = null;
    var pendingPick = null;

    function selectedValue(id) {
        var element = document.getElementById(id);
        return element ? (element.value || "") : "";
    }

    function onMediaClick(event) {
        var node = event.target;
        if (!node || !node.closest)
            return;
        var button = node.closest("[data-mm-media]");
        if (!button || button.disabled)
            return;
        var action = button.getAttribute("data-mm-media");
        if (action === "refresh")
            pendingRefresh = requestAccess();
        else if (action === "speaker")
            pendingSpeaker = testSpeaker(selectedValue("media-speaker"));
        else if (action === "pick-speaker")
            pendingPick = pickSpeaker();
        else if (action === "camera") {
            if (previewStream || pendingCamera)
                stopPreview();
            else
                armPreview(selectedValue("media-camera"));
        }
    }

    document.addEventListener("click", onMediaClick, true);

    function consumeRefresh() {
        var pending = pendingRefresh;
        pendingRefresh = null;
        return pending || requestAccess();
    }

    function consumeSpeakerTest(outputId) {
        var pending = pendingSpeaker;
        pendingSpeaker = null;
        return pending || testSpeaker(outputId || "");
    }

    function consumePickSpeaker() {
        var pending = pendingPick;
        pendingPick = null;
        return pending || pickSpeaker();
    }

    function watch(dotNetRef) {
        unwatch();
        if (!navigator.mediaDevices || !navigator.mediaDevices.addEventListener || !dotNetRef)
            return;
        watchRef = dotNetRef;
        watchHandler = function () {
            if (watchRef)
                watchRef.invokeMethodAsync("OnMediaDevicesChanged").catch(function () { });
        };
        navigator.mediaDevices.addEventListener("devicechange", watchHandler);
    }

    function unwatch() {
        if (watchHandler && navigator.mediaDevices && navigator.mediaDevices.removeEventListener)
            navigator.mediaDevices.removeEventListener("devicechange", watchHandler);
        watchHandler = null;
        watchRef = null;
    }

    window.mmDevices = {
        read: read,
        save: save,
        list: list,
        requestAccess: requestAccess,
        consumeRefresh: consumeRefresh,
        consumeSpeakerTest: consumeSpeakerTest,
        consumePickSpeaker: consumePickSpeaker,
        openStream: openStream,
        applySink: applySink,
        applyContext: applyContext,
        beginCallSession: beginCallSession,
        endCallSession: endCallSession,
        testSpeaker: testSpeaker,
        startPreview: startPreview,
        stopPreview: stopPreview,
        watch: watch,
        unwatch: unwatch
    };

    applySpeech(read().audioOutputId);
})();

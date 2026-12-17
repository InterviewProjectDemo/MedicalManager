let pc = null;
let localStream = null;
let remoteAudioStream = null;
let remoteVideoStream = null;
let remoteAudio = null;
let dotNet = null;
let inCallSession = false;
const pendingIce = [];

function beginDuplexAudio() {
    if (inCallSession)
        return;
    inCallSession = true;
    window.mmDevices?.beginCallSession?.();
}

function endDuplexAudio() {
    if (!inCallSession)
        return;
    inCallSession = false;
    window.mmDevices?.endCallSession?.();
}

function ensureRemoteAudio() {
    if (remoteAudio && remoteAudio.isConnected !== false)
        return remoteAudio;
    const audio = document.createElement("audio");
    audio.setAttribute("playsinline", "true");
    audio.setAttribute("webkit-playsinline", "true");
    audio.playsInline = true;
    audio.autoplay = true;
    audio.controls = false;
    audio.volume = 1;
    audio.muted = false;
    audio.style.cssText = "position:fixed;width:0;height:0;opacity:0;pointer-events:none;";
    (document.body || document.documentElement).appendChild(audio);
    remoteAudio = audio;
    return audio;
}

async function unlockRemoteAudio() {
    const audio = ensureRemoteAudio();
    // Join is a user gesture: unlock unmuted remote playback before tracks arrive.
    audio.muted = true;
    try {
        audio.srcObject = new MediaStream();
        await audio.play().catch(() => { });
    } catch {
        /* later ontrack play retries */
    }
    audio.muted = false;
    window.mmDevices?.applySink?.(audio);
}

function playMedia(element) {
    if (!element)
        return;
    const started = element.play?.();
    if (started && typeof started.catch === "function")
        started.catch(() => { });
}

function attachRemote(remoteVideo, track, streams) {
    if (!track)
        return;
    track.enabled = true;

    if (track.kind === "audio") {
        const inbound = remoteAudioStream || new MediaStream();
        if (!inbound.getTracks().includes(track))
            inbound.addTrack(track);
        remoteAudioStream = inbound;
        const audio = ensureRemoteAudio();
        audio.srcObject = inbound;
        audio.muted = false;
        audio.volume = 1;
        window.mmDevices?.applySink?.(audio);
        playMedia(audio);
        return;
    }

    if (!(remoteVideo instanceof HTMLVideoElement))
        return;

    // Prefer the peer's MediaStream when present, but keep audio on the
    // dedicated <audio> element so autoplay policies do not mute speech.
    let inbound = remoteVideoStream;
    if (streams && streams[0]) {
        inbound = new MediaStream(streams[0].getVideoTracks());
        for (const audioTrack of streams[0].getAudioTracks()) {
            audioTrack.enabled = true;
            const audioInbound = remoteAudioStream || new MediaStream();
            if (!audioInbound.getTracks().includes(audioTrack))
                audioInbound.addTrack(audioTrack);
            remoteAudioStream = audioInbound;
            const audio = ensureRemoteAudio();
            audio.srcObject = audioInbound;
            audio.muted = false;
            audio.volume = 1;
            window.mmDevices?.applySink?.(audio);
            playMedia(audio);
        }
    } else {
        inbound = inbound || new MediaStream();
        if (!inbound.getTracks().includes(track))
            inbound.addTrack(track);
    }
    remoteVideoStream = inbound;
    remoteVideo.srcObject = inbound;
    remoteVideo.muted = true;
    remoteVideo.playsInline = true;
    remoteVideo.autoplay = true;
    playMedia(remoteVideo);
}

export async function startCall(localVideo, remoteVideo, dotNetRef) {
    hangup(localVideo, remoteVideo);
    dotNet = dotNetRef;
    beginDuplexAudio();
    try {
        await unlockRemoteAudio();
        localStream = window.mmDevices?.openStream
            ? await window.mmDevices.openStream({ audio: true, video: true })
            : await navigator.mediaDevices.getUserMedia({ audio: true, video: true });
        for (const track of localStream.getTracks())
            track.enabled = true;
        if (!(localStream.getAudioTracks().length > 0))
            throw new Error("Microphone track missing.");
        localVideo.srcObject = localStream;
        localVideo.muted = true;
        await localVideo.play().catch(() => { });

        pc = new RTCPeerConnection({ iceServers: [{ urls: "stun:stun.l.google.com:19302" }] });
        for (const track of localStream.getTracks())
            pc.addTrack(track, localStream);

        pc.ontrack = (event) => attachRemote(remoteVideo, event.track, event.streams);
        pc.onicecandidate = (event) => {
            if (!event.candidate || !dotNet)
                return;
            dotNet.invokeMethodAsync("OnLocalIce", JSON.stringify(event.candidate.toJSON()));
        };
        pc.onconnectionstatechange = () => {
            if (dotNet && pc)
                dotNet.invokeMethodAsync("OnConnectionState", pc.connectionState);
        };
    } catch (error) {
        hangup(localVideo, remoteVideo);
        throw error;
    }
}

export async function makeOffer() {
    if (!pc)
        throw new Error("Call is not ready.");
    const offer = await pc.createOffer();
    await pc.setLocalDescription(offer);
    return JSON.stringify(pc.localDescription);
}

export async function takeOffer(sdpJson) {
    if (!pc)
        throw new Error("Call is not ready.");
    await pc.setRemoteDescription(JSON.parse(sdpJson));
    await flushIce();
    const answer = await pc.createAnswer();
    await pc.setLocalDescription(answer);
    return JSON.stringify(pc.localDescription);
}

export async function takeAnswer(sdpJson) {
    if (!pc)
        throw new Error("Call is not ready.");
    if (pc.signalingState === "stable")
        return;
    await pc.setRemoteDescription(JSON.parse(sdpJson));
    await flushIce();
}

export async function addIce(candidateJson) {
    const candidate = JSON.parse(candidateJson);
    if (!pc || !pc.remoteDescription)
    {
        pendingIce.push(candidate);
        return;
    }
    await pc.addIceCandidate(candidate);
}

export function resume(localVideo, remoteVideo) {
    beginDuplexAudio();
    if (remoteAudio) {
        remoteAudio.muted = false;
        remoteAudio.volume = 1;
        window.mmDevices?.applySink?.(remoteAudio);
        playMedia(remoteAudio);
    }
    playMedia(localVideo);
    playMedia(remoteVideo);
}

export function clearRemote(remoteVideo) {
    remoteAudioStream = null;
    remoteVideoStream = null;
    if (remoteAudio) {
        remoteAudio.srcObject = null;
        try { remoteAudio.pause(); } catch { /* already quiet */ }
    }
    if (remoteVideo)
        remoteVideo.srcObject = null;
}

let transcriptRec = null;
let transcriptRef = null;
let transcriptOn = false;

export function startTranscript(dotNetRef) {
    const Recognition = window.SpeechRecognition || window.webkitSpeechRecognition;
    if (!Recognition)
        return "unsupported";

    stopTranscript();
    transcriptRef = dotNetRef;
    transcriptOn = true;
    const rec = new Recognition();
    transcriptRec = rec;
    rec.lang = "en-US";
    rec.continuous = true;
    rec.interimResults = true;
    rec.onresult = (event) => {
        let finalText = "";
        let interim = "";
        for (let index = event.resultIndex; index < event.results.length; index += 1) {
            const result = event.results[index];
            const piece = (result[0] && result[0].transcript) || "";
            if (result.isFinal)
                finalText += piece;
            else
                interim += piece;
        }
        const line = finalText.trim();
        if (line && transcriptRef)
            transcriptRef.invokeMethodAsync("OnTranscriptLine", line);
        if (transcriptRef)
            transcriptRef.invokeMethodAsync("OnTranscriptInterim", interim.trim());
    };
    rec.onerror = (event) => {
        const code = event && event.error;
        if (code === "not-allowed" || code === "service-not-allowed") {
            transcriptOn = false;
            transcriptRec = null;
            if (transcriptRef)
                transcriptRef.invokeMethodAsync("OnTranscriptError", "Microphone speech recognition was blocked. You can type the transcript.");
        }
    };
    rec.onend = () => {
        if (!transcriptOn || transcriptRec !== rec)
            return;
        try {
            rec.start();
        } catch {
            transcriptOn = false;
        }
    };
    try {
        rec.start();
    } catch {
        transcriptOn = false;
        transcriptRec = null;
        return "blocked";
    }
    return "ok";
}

export function stopTranscript() {
    transcriptOn = false;
    const rec = transcriptRec;
    transcriptRec = null;
    if (!rec)
        return;
    rec.onend = null;
    rec.onresult = null;
    rec.onerror = null;
    try {
        rec.stop();
    } catch {
        try { rec.abort(); } catch { /* already stopped */ }
    }
}

export function hangup(localVideo, remoteVideo) {
    pendingIce.length = 0;
    stopTranscript();
    if (pc)
    {
        pc.ontrack = null;
        pc.onicecandidate = null;
        pc.onconnectionstatechange = null;
        pc.close();
        pc = null;
    }
    if (localStream)
    {
        for (const track of localStream.getTracks())
            track.stop();
        localStream = null;
    }
    remoteAudioStream = null;
    remoteVideoStream = null;
    if (localVideo)
        localVideo.srcObject = null;
    if (remoteVideo)
        remoteVideo.srcObject = null;
    if (remoteAudio) {
        remoteAudio.srcObject = null;
        try { remoteAudio.pause(); } catch { /* already quiet */ }
        try { remoteAudio.remove(); } catch { /* already gone */ }
        remoteAudio = null;
    }
    dotNet = null;
    endDuplexAudio();
}

async function flushIce() {
    while (pendingIce.length > 0 && pc)
        await pc.addIceCandidate(pendingIce.shift());
}

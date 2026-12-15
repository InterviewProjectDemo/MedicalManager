let root = null;
let dotnet = null;
let topics = [];
let posted = [];
let onPointer = null;
let onClick = null;
let onKey = null;
let onChange = null;

let player = null;
let audioUrl = null;
let token = 0;
let mode = "idle";
let desired = "idle";
let lastText = "";
let rate = 1;
let volume = 1;
let muted = false;

let rec = null;
let listening = false;
let unlocked = false;
let lastReported = "";
let stepWeights = [];
let stepIndex = -1;
let pendingStep = null;
let seekUntil = 0;
let mouthTimer = null;
let mouthAt = 0;
let mouthCursor = 0;
const mouthShapes = [0, 1, 2, 1, 0, 1, 5, 1, 0];

const silentWav = "data:audio/wav;base64,UklGRiQAAABXQVZFZm10IBAAAAABAAEAQB8AAEAfAAABAAgAZGF0YQAAAAA=";

function notify(method, ...args) {
    if (!dotnet) return Promise.resolve();
    return dotnet.invokeMethodAsync(method, ...args).catch(() => { });
}

function clock(seconds) {
    const total = Math.max(0, Math.floor(Number(seconds) || 0));
    return Math.floor(total / 60) + ":" + String(total % 60).padStart(2, "0");
}

function prefersStill() {
    return window.matchMedia?.("(prefers-reduced-motion: reduce)")?.matches;
}

function showMouth(frame) {
    mouthAt = frame;
    const images = root?.querySelectorAll("[data-ai-presenter] img");
    if (!images?.length) return;
    images.forEach((img, index) => img.classList.toggle("is-on", index === frame));
}

function mouthDelay() {
    const speed = rate > 0 ? rate : 1;
    const hold = 280 + Math.floor(Math.random() * 120);
    return Math.max(160, Math.round(hold / speed));
}

function startMouth() {
    if (mouthTimer || prefersStill()) return;
    const tick = () => {
        mouthCursor = (mouthCursor + 1) % mouthShapes.length;
        showMouth(mouthShapes[mouthCursor]);
        mouthTimer = setTimeout(tick, mouthDelay());
    };
    mouthTimer = setTimeout(tick, mouthDelay());
}

function stopMouth() {
    if (mouthTimer) {
        clearTimeout(mouthTimer);
        mouthTimer = null;
    }
    mouthCursor = 0;
    showMouth(0);
}

function paint(state, current, duration) {
    const bar = root?.querySelector("[data-ai-progress]");
    const time = root?.querySelector("[data-ai-time]");
    const presenter = root?.querySelector("[data-ai-presenter]");
    const pct = duration > 0 ? Math.min(100, Math.max(0, (current / duration) * 100)) : 0;
    if (bar) bar.style.width = pct + "%";
    if (time) time.textContent = clock(current) + " / " + clock(duration);
    const speaking = state === "playing" && !prefersStill();
    if (presenter) presenter.classList.toggle("is-speaking", speaking);
    if (speaking) {
        showMouth(mouthAt);
        startMouth();
    } else {
        stopMouth();
    }
}

function report(state, current, duration) {
    const now = Number(current) || 0;
    const length = Number(duration) || 0;
    paint(state, now, length);
    syncStep(state, now, length);
    if (state === lastReported && state === "playing") return;
    lastReported = state;
    notify("OnPlayback", state, now, length);
}

function weightsFrom(steps) {
    return (steps || []).map((step) => Math.max(24, String(step.cue || "").length));
}

function timeFor(index, duration) {
    const total = stepWeights.reduce((sum, weight) => sum + weight, 0);
    let before = 0;
    for (let i = 0; i < index; i += 1) before += stepWeights[i];
    const at = total > 0 ? (before / total) * duration : 0;
    return Math.min(Math.max(0, duration - 0.05), Math.max(0, at));
}

function indexFor(current, duration) {
    if (!stepWeights.length || !(duration > 0)) return 0;
    const total = stepWeights.reduce((sum, weight) => sum + weight, 0);
    const mark = Math.min(0.999, Math.max(0, current / duration)) * total;
    let cursor = 0;
    for (let i = 0; i < stepWeights.length; i += 1) {
        cursor += stepWeights[i];
        if (mark < cursor) return i;
    }
    return stepWeights.length - 1;
}

function publishStep(index) {
    if (!stepWeights.length) return;
    const next = Math.max(0, Math.min(stepWeights.length - 1, index));
    if (next === stepIndex) return;
    stepIndex = next;
    notify("OnStep", next);
}

function syncStep(state, current, duration) {
    if (!stepWeights.length || Date.now() < seekUntil) return;
    if (state === "loading") return;
    if (state === "ended") {
        publishStep(stepWeights.length - 1);
        return;
    }
    publishStep(indexFor(current, duration));
}

function seekStep(index) {
    if (!stepWeights.length) return;
    const next = Math.max(0, Math.min(stepWeights.length - 1, Number(index) || 0));
    seekUntil = Date.now() + 450;
    const audio = mode === "audio" ? player : null;
    if (audio && audio.duration > 0) {
        try { audio.currentTime = timeFor(next, audio.duration); } catch { /* not ready */ }
        pendingStep = null;
    } else {
        pendingStep = next;
    }
    stepIndex = -1;
    publishStep(next);
}

function clampRate(value) {
    const next = Number(value);
    if (!Number.isFinite(next)) return 1;
    return Math.min(2, Math.max(0.5, next));
}

function clampVolume(value) {
    const next = Number(value);
    if (!Number.isFinite(next)) return 1;
    return Math.min(1, Math.max(0, next));
}

function ensurePlayer() {
    if (!player) {
        player = new Audio();
        player.preload = "auto";
        player.playsInline = true;
    }
    return player;
}

function unlock() {
    if (unlocked) return;
    unlocked = true;
    const audio = new Audio(silentWav);
    const started = audio.play();
    if (started && typeof started.then === "function")
        started.then(() => audio.pause()).catch(() => { });
}

function readTopics() {
    const node = root?.querySelector("[data-ai-topics]");
    if (!node) {
        topics = [];
        return;
    }
    try {
        topics = JSON.parse(node.textContent || "[]");
    } catch {
        topics = [];
    }
}

function hasPhrase(question, phrase) {
    const needle = phrase.toLowerCase();
    const hay = question.toLowerCase();
    let index = 0;
    while ((index = hay.indexOf(needle, index)) >= 0) {
        const before = index === 0 || !/[a-z0-9]/i.test(hay[index - 1]);
        const after = index + needle.length >= hay.length || !/[a-z0-9]/i.test(hay[index + needle.length]);
        if (before && after) return true;
        index += needle.length;
    }
    return false;
}

function matchTopic(question) {
    let best = null;
    let score = 0;
    for (const topic of topics) {
        for (const phrase of topic.keywords || []) {
            if (phrase && phrase.length > score && hasPhrase(question, phrase)) {
                best = topic;
                score = phrase.length;
            }
        }
    }
    return best;
}

function cleanQuestion(question) {
    return String(question || "").replace(/\s+/g, " ").trim().slice(0, 140);
}

function fallbackNarration(question) {
    const asked = cleanQuestion(question);
    const lead = asked ? `You asked, ${asked}. ` : "";
    return lead + "I can walk you from the picture you click, into the window, and through each field. Choose How to, or ask about a medication, blood pressure, labs, a doctor approval, a message, a video visit, or a visit summary.";
}

function homeSteps(narration) {
    return [{
        kind: "home",
        label: "Home",
        cue: narration,
        title: "Home",
        target: "",
        fields: []
    }];
}

function answerFor(question) {
    const topic = matchTopic(question);
    if (topic) {
        return {
            title: topic.title,
            narration: topic.narration,
            image: topic.image,
            steps: topic.steps || []
        };
    }
    const asked = cleanQuestion(question);
    const narration = fallbackNarration(question);
    return {
        title: asked.length > 52 ? asked.slice(0, 49).trimEnd() + "…" : (asked || "Your question"),
        narration,
        image: "/studio/studio-home.jpg",
        steps: homeSteps(narration)
    };
}

function stopAudio() {
    const audio = player;
    if (!audio) return;
    audio.onended = null;
    audio.onerror = null;
    audio.ontimeupdate = null;
    audio.onloadedmetadata = null;
    try {
        audio.pause();
    } catch {
        /* already quiet */
    }
    if (audioUrl) {
        URL.revokeObjectURL(audioUrl);
        audioUrl = null;
    }
}

function stopPlayback() {
    token += 1;
    stopAudio();
    mode = "idle";
    desired = "idle";
}

function applySound(audio) {
    if (!audio) return;
    audio.volume = volume;
    audio.muted = muted || volume === 0;
    audio.playbackRate = rate;
}

function playBlob(blob, id) {
    const audio = ensurePlayer();
    stopAudio();
    const url = URL.createObjectURL(blob);
    audioUrl = url;
    mode = "audio";
    audio.onloadedmetadata = () => {
        if (id !== token) return;
        if (pendingStep != null && audio.duration > 0) {
            const held = pendingStep;
            pendingStep = null;
            seekUntil = Date.now() + 450;
            try { audio.currentTime = timeFor(held, audio.duration); } catch { /* not ready */ }
            stepIndex = -1;
            publishStep(held);
        }
        report(audio.paused ? "paused" : "playing", audio.currentTime, audio.duration || 0);
    };
    audio.ontimeupdate = () => {
        if (id !== token) return;
        if (audio.ended) return;
        report(audio.paused ? "paused" : "playing", audio.currentTime, audio.duration || 0);
    };
    audio.onended = () => {
        if (id !== token) return;
        desired = "ended";
        report("ended", audio.duration || audio.currentTime || 0, audio.duration || 0);
    };
    audio.onerror = () => {
        if (id !== token) return;
        mode = "idle";
        voiceMissing();
    };
    audio.src = url;
    applySound(audio);
    const started = audio.play();
    if (started && typeof started.then === "function") {
        return started.then(() => {
            if (id !== token) return;
            if (desired === "pause") audio.pause();
            report(audio.paused ? "paused" : "playing", audio.currentTime, audio.duration || 0);
        }).catch((err) => {
            if (id !== token) return;
            if (err && err.name === "NotAllowedError") {
                desired = "pause";
                report("paused", 0, audio.duration || 0);
                notify("OnStatus", "Tap Resume to start the video.");
                return;
            }
            mode = "idle";
            voiceMissing();
        });
    }
    return Promise.resolve();
}

async function fetchVoice(text) {
    const response = await fetch("/onboarding-speech", {
        method: "POST",
        credentials: "same-origin",
        headers: {
            "Content-Type": "application/json",
            "Accept": "audio/mpeg"
        },
        body: JSON.stringify({ text, conversation: true })
    });
    const type = response.headers.get("content-type") || "";
    if (!response.ok || !type.includes("audio")) return null;
    const blob = await response.blob();
    if (!blob || blob.size < 200) return null;
    return blob;
}

function voiceMissing() {
    report("error", 0, 0);
    notify("OnStatus", "The guide's voice could not play. The answer is written under the walkthrough.");
}

async function play(text) {
    const spoken = String(text || "").trim();
    if (!spoken) {
        report("error", 0, 0);
        return;
    }
    stopListen();
    stopPlayback();
    const id = ++token;
    lastText = spoken;
    desired = "play";
    lastReported = "";
    report("loading", 0, 0);
    try {
        const blob = await fetchVoice(spoken);
        if (id !== token) return;
        if (blob) {
            await playBlob(blob, id);
            return;
        }
    } catch {
        if (id !== token) return;
    }
    if (id !== token) return;
    voiceMissing();
}

function pause() {
    if (desired !== "play" && mode === "idle") return;
    desired = "pause";
    if (mode === "audio" && player && !player.paused) {
        player.pause();
        report("paused", player.currentTime, player.duration || 0);
    }
}

function resume() {
    if (desired === "ended" || (mode === "audio" && player && player.ended)) {
        void play(lastText);
        return;
    }
    desired = "play";
    if (mode === "audio" && player) {
        applySound(player);
        const started = player.play();
        if (started && typeof started.catch === "function")
            started.catch(() => notify("OnStatus", "Tap Resume again to start the video."));
        report("playing", player.currentTime, player.duration || 0);
    }
}

function setRate(next) {
    rate = clampRate(next);
    if (mode === "audio" && player) player.playbackRate = rate;
    notify("OnSetting", rate, volume, muted);
}

function setSound(nextMuted, nextVolume) {
    muted = !!nextMuted;
    volume = clampVolume(nextVolume);
    if (volume === 0) muted = true;
    if (mode === "audio" && player) applySound(player);
    notify("OnSetting", rate, volume, muted);
}

async function remember(clip) {
    const postedId = (crypto.randomUUID && crypto.randomUUID()) || String(Date.now());
    const steps = Array.isArray(clip.steps) ? clip.steps : [];
    const saved = {
        postedId,
        title: clip.title,
        narration: clip.narration,
        image: clip.image,
        steps
    };
    posted.unshift(saved);
    stepWeights = weightsFrom(steps);
    stepIndex = -1;
    pendingStep = null;
    await notify("Posted", saved.postedId, saved.title, saved.narration, saved.image, JSON.stringify(steps));
    void play(saved.narration);
}

function ask() {
    const input = root?.querySelector("[data-ai-input]");
    const question = cleanQuestion(input?.value || "");
    if (!question) return;
    if (input) input.value = "";
    remember(answerFor(question));
}

function chooseTopic(id) {
    const topic = topics.find((item) => item.id === id);
    const select = root?.querySelector("[data-ai-how]");
    if (select) select.value = "";
    if (!topic) return;
    void remember({
        title: topic.title,
        narration: topic.narration,
        image: topic.image,
        steps: topic.steps || []
    });
}

function replay(postedId) {
    const clip = posted.find((item) => item.postedId === postedId);
    if (!clip) return;
    stepWeights = weightsFrom(clip.steps);
    stepIndex = -1;
    pendingStep = null;
    notify("Shown", postedId);
    void play(clip.narration);
}

function stopListen() {
    listening = false;
    const current = rec;
    rec = null;
    if (!current) return;
    current.onresult = null;
    current.onerror = null;
    current.onend = null;
    try { current.stop(); } catch { /* already stopped */ }
}

function startListen() {
    const Recognition = window.SpeechRecognition || window.webkitSpeechRecognition;
    if (!Recognition) {
        notify("OnVoiceError", "This browser cannot hear a question. Type it instead.");
        return;
    }
    stopListen();
    pause();
    const next = new Recognition();
    rec = next;
    listening = true;
    next.lang = "en-US";
    next.interimResults = true;
    next.continuous = false;
    notify("OnVoiceState", true);
    next.onresult = (event) => {
        let text = "";
        let final = false;
        for (let i = event.resultIndex; i < event.results.length; i += 1) {
            text = event.results[i][0]?.transcript || text;
            if (event.results[i].isFinal) final = true;
        }
        const heard = cleanQuestion(text);
        const input = root?.querySelector("[data-ai-input]");
        if (input) input.value = heard;
        if (final && heard) {
            stopListen();
            notify("OnVoiceState", false);
            if (input) input.value = "";
            remember(answerFor(heard));
        }
    };
    next.onerror = (event) => {
        listening = false;
        notify("OnVoiceState", false);
        if (event.error === "not-allowed" || event.error === "service-not-allowed")
            notify("OnVoiceError", "Allow the microphone, then use Voice again.");
        else if (event.error !== "aborted" && event.error !== "no-speech")
            notify("OnVoiceError", "Voice did not catch that. Type the question, or try Voice again.");
    };
    next.onend = () => {
        if (rec !== next) return;
        rec = null;
        listening = false;
        notify("OnVoiceState", false);
    };
    try {
        next.start();
    } catch {
        listening = false;
        notify("OnVoiceState", false);
        notify("OnVoiceError", "Voice did not start. Type the question instead.");
    }
}

function handleClick(event) {
    const jump = event.target.closest("[data-ai-go]");
    if (jump && root?.contains(jump) && !jump.disabled) {
        seekStep(jump.dataset.aiGo);
        return;
    }
    const topicButton = event.target.closest("[data-ai-topic]");
    if (topicButton && root?.contains(topicButton)) {
        chooseTopic(topicButton.dataset.aiTopic || "");
        return;
    }
    const button = event.target.closest("[data-ai-act]");
    if (!button || !root?.contains(button)) return;
    const act = button.dataset.aiAct;
    if (act === "ask") ask();
    else if (act === "voice") {
        if (listening) {
            stopListen();
            notify("OnVoiceState", false);
        } else startListen();
    } else if (act === "pause") pause();
    else if (act === "resume") resume();
    else if (act === "mute") setSound(!muted, volume || 1);
    else if (act === "clip") replay(button.dataset.aiClip || "");
}

function handleChange(event) {
    const target = event.target;
    if (!root?.contains(target)) return;
    if (target.matches("[data-ai-how]")) chooseTopic(target.value);
    else if (target.matches("[data-ai-speed]")) setRate(target.value);
    else if (target.matches("[data-ai-sound]")) setSound(false, target.value);
}

function handleKey(event) {
    if (event.key === "Enter" && event.target.matches?.("[data-ai-input]")) {
        event.preventDefault();
        ask();
    }
}

export function attach(next, ref) {
    if (!next) return;
    dotnet = ref;
    if (root === next) {
        readTopics();
        return;
    }
    detach();
    root = next;
    readTopics();
    onPointer = () => unlock();
    onClick = (event) => handleClick(event);
    onKey = (event) => handleKey(event);
    onChange = (event) => handleChange(event);
    root.addEventListener("pointerdown", onPointer);
    root.addEventListener("click", onClick);
    root.addEventListener("keydown", onKey);
    root.addEventListener("change", onChange);
}

export function detach() {
    if (!root) return;
    root.removeEventListener("pointerdown", onPointer);
    root.removeEventListener("click", onClick);
    root.removeEventListener("keydown", onKey);
    root.removeEventListener("change", onChange);
    root = null;
}

export function focusStep() {
    const current = root?.querySelector(".ai-step-rail [aria-current='step']");
    const rail = current?.parentElement;
    if (current && rail) {
        const left = current.offsetLeft - (rail.clientWidth - current.offsetWidth) / 2;
        rail.scrollLeft = Math.max(0, left);
    }
    if (mode === "audio" && player) {
        const state = player.ended ? "ended" : (player.paused ? "paused" : "playing");
        paint(state, player.currentTime || 0, player.duration || 0);
    }
}

export function stop() {
    stopMouth();
    stopListen();
    stopPlayback();
    lastText = "";
    lastReported = "";
}

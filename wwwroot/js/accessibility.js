(function () {
    var KEY = "mm-accessibility";
    var SIZE_CLASSES = ["a11y-text-sm", "a11y-text-lg", "a11y-text-xl"];
    var SIZES = { sm: "a11y-text-sm", lg: "a11y-text-lg", xl: "a11y-text-xl" };
    var FLAGS = [
        ["highContrast", "a11y-contrast"],
        ["reduceMotion", "a11y-motion"],
        ["largeTargets", "a11y-targets"],
        ["strongFocus", "a11y-focus"],
        ["underlineLinks", "a11y-links"],
        ["comfortableSpacing", "a11y-spacing"],
        ["dialysisLargeNumbers", "a11y-dialysis-numbers"],
        ["dialysisSimple", "a11y-dialysis-simple"],
        ["dialysisContrast", "a11y-dialysis-contrast"],
        ["authLarge", "a11y-auth-large"],
        ["authPlain", "a11y-auth-plain"],
        ["authConfirm", "a11y-auth-confirm"],
        ["socialReading", "a11y-social-reading"],
        ["socialContacts", "a11y-social-contacts"],
        ["govForms", "a11y-gov-forms"],
        ["govPrint", "a11y-gov-print"],
        ["govSticky", "a11y-gov-sticky"],
        ["medicareDates", "a11y-medicare-dates"],
        ["medicareAmounts", "a11y-medicare-amounts"],
        ["medicarePlain", "a11y-medicare-plain"]
    ];

    function load() {
        try {
            var raw = localStorage.getItem(KEY);
            return raw ? JSON.parse(raw) : null;
        } catch (e) {
            return null;
        }
    }

    function doctorView() {
        return document.documentElement.dataset.a11yScope === "doctor";
    }

    function apply(state) {
        var root = document.documentElement;
        var classes = SIZE_CLASSES.concat(FLAGS.map(function (flag) { return flag[1]; }));
        root.classList.remove.apply(root.classList, classes);
        if (doctorView() || !state)
            return;
        var size = SIZES[state.textSize];
        if (size)
            root.classList.add(size);
        FLAGS.forEach(function (flag) {
            if (state[flag[0]])
                root.classList.add(flag[1]);
        });
    }

    function save(state) {
        try {
            localStorage.setItem(KEY, JSON.stringify(state));
        } catch (e) { /* private mode */ }
        apply(state);
    }

    var helpCall = null;
    var helpWatch = null;
    var helpGeneration = 0;
    var helpToken = 0;

    function humanGuideClip(text) {
        return fetch("/onboarding-speech", {
            method: "POST",
            credentials: "same-origin",
            headers: {
                "Content-Type": "application/json",
                "Accept": "audio/mpeg"
            },
            body: JSON.stringify({ text: String(text || ""), conversation: true })
        }).then(function (response) {
            var type = response.headers.get("content-type") || "";
            if (!response.ok || type.indexOf("audio") < 0)
                return null;
            return response.blob();
        }).then(function (blob) {
            return blob && blob.size > 200 ? blob : null;
        });
    }

    function startGuideVoice(phrase) {
        if (doctorView() || !phrase)
            return false;
        publishHelp(String(phrase));
        humanGuideClip(phrase).then(function (blob) {
            if (!blob)
                return;
            if (helpCall && !helpCall.stopped && helpCall.phrase === String(phrase) && helpCall.usingVoice && !helpCall.guideVoice)
                return;
            beginVoiceLoop(phrase, blob, true);
        }).catch(function () { });
        return true;
    }

    function watchHelp() {
        if (!helpCall || helpCall.stopped)
            return;
        if (helpCall.deviceVoice) {
            releaseSpeechHold();
            paintAttended(helpCall.phrase);
            paintCalling(helpCall.phrase);
            if (helpCall.resumeDevice && !helpCall.deviceTimer && window.speechSynthesis && !window.speechSynthesis.speaking && !window.speechSynthesis.pending)
                helpCall.resumeDevice();
            return;
        }
        paintAttended(helpCall.phrase);
        paintCalling(helpCall.phrase);
        if (helpCall.waiting)
            return;
        if (!helpCall.usingVoice || helpCall.between)
            return;
        if (helpCall.player && helpCall.player.nudge)
            helpCall.player.nudge();
        else if (helpCall.audio && helpCall.audio.paused)
            helpCall.audio.play().catch(function () { });
    }

    var helpWatcher = null;

    function releaseSpeechHold() {
        var synth = window.speechSynthesis;
        if (!synth)
            return;
        var started = helpCall && helpCall.spokenSince ? helpCall.spokenSince : 0;
        if (started && Date.now() - started > 8000) {
            helpCall.spokenSince = 0;
            try { synth.cancel(); } catch (e) { /* the phrase starts again on the next gap */ }
            return;
        }
        if (!synth.speaking)
            return;
        try {
            synth.pause();
            synth.resume();
        } catch (e) { /* the next phrase still speaks */ }
    }

    function paintAttended(phrase) {
        var live = !!phrase;
        document.querySelectorAll(".a11y-attended").forEach(function (button) {
            button.classList.toggle("is-live", live);
            if (live)
                button.title = phrase;
        });
    }

    function paintCalling(phrase) {
        var live = phrase ? String(phrase) : "";
        document.querySelectorAll(".dialysis-call").forEach(function (button) {
            var on = live.length > 0 && button.getAttribute("data-phrase") === live;
            button.classList.toggle("is-calling", on);
            button.setAttribute("aria-pressed", on ? "true" : "false");
        });
    }

    function publishHelp(phrase) {
        var next = phrase ? String(phrase) : "";
        paintAttended(next);
        paintCalling(next);
        if (publishHelp.current === next)
            return;
        publishHelp.current = next;
        if (!helpWatcher)
            return;
        helpWatcher.invokeMethodAsync("HelpCallChanged", next).catch(function () { });
    }

    function naturalVoice() {
        if (!window.speechSynthesis)
            return null;
        var voices = window.speechSynthesis.getVoices() || [];
        var english = voices.filter(function (voice) {
            return /^en/i.test(voice.lang || "") || /english/i.test(voice.name || "");
        });
        function named(list, pattern) {
            for (var i = 0; i < list.length; i++) {
                if (pattern.test(list[i].name || ""))
                    return list[i];
            }
            return null;
        }
        var preferred = named(english, /natural|neural|premium|enhanced/i)
            || named(english, /zira|aria|jenny|guy|sonia|libby|sara|hazel|susan|google|samantha|karen|moira|allison|ava|serena/i);
        if (preferred)
            return preferred;
        for (var i = 0; i < english.length; i++) {
            if (!/david|mark|espeak|compact/i.test(english[i].name || ""))
                return english[i];
        }
        return english[0] || voices[0] || null;
    }

    function stopDeviceVoice() {
        if (helpCall) {
            helpCall.deviceVoice = false;
            helpCall.resumeDevice = null;
            if (helpCall.deviceTimer) {
                clearTimeout(helpCall.deviceTimer);
                helpCall.deviceTimer = null;
            }
        }
        if (window.speechSynthesis) {
            try { window.speechSynthesis.cancel(); } catch (e) { /* already quiet */ }
        }
    }

    function beginDevicePhrase(phrase) {
        if (!window.speechSynthesis)
            return false;
        var generation = ++helpGeneration;
        var text = String(phrase);
        var synth = window.speechSynthesis;
        var wasSpeaking = !!(synth.speaking || synth.pending);
        if (helpCall && helpCall.player)
            helpCall.player.stop();
        if (helpCall && helpCall.deviceTimer) {
            clearTimeout(helpCall.deviceTimer);
            helpCall.deviceTimer = null;
        }
        if (helpCall) {
            helpCall.deviceVoice = false;
            helpCall.resumeDevice = null;
        }
        if (wasSpeaking)
            synth.cancel();
        helpCall = {
            phrase: text,
            stopped: false,
            pending: false,
            quietSince: 0,
            generation: generation,
            usingVoice: false,
            deviceVoice: true,
            between: false,
            waiting: true,
            spokenSince: 0
        };
        function say() {
            if (!helpCall || helpCall.stopped || helpCall.generation !== generation || !helpCall.deviceVoice)
                return;
            helpCall.deviceTimer = null;
            var liveSynth = window.speechSynthesis;
            if (!liveSynth)
                return;
            var utter = new SpeechSynthesisUtterance(text);
            utter.lang = "en-US";
            utter.rate = 0.92;
            utter.pitch = 1;
            var voice = naturalVoice();
            if (voice)
                utter.voice = voice;
            utter.onstart = function () {
                if (helpCall && helpCall.generation === generation)
                    helpCall.spokenSince = Date.now();
            };
            utter.onend = function () {
                if (!helpCall || helpCall.stopped || helpCall.generation !== generation || !helpCall.deviceVoice)
                    return;
                if (helpCall)
                    helpCall.spokenSince = 0;
                helpCall.deviceTimer = setTimeout(say, 700);
            };
            try {
                liveSynth.resume();
                liveSynth.speak(utter);
            } catch (e) { /* this phrase waits for the next gap */ }
        }
        helpCall.resumeDevice = say;
        if (wasSpeaking)
            setTimeout(say, 60);
        else
            say();
        if (!helpWatch)
            helpWatch = setInterval(watchHelp, 1000);
        publishHelp(text);
        return true;
    }

    function playOwnVoice(blob) {
        if (!window.mmAudio || !helpCall)
            return Promise.resolve(false);
        var player = window.mmAudio.loop(blob, 350);
        helpCall.player = player;
        return player.started;
    }

    function sameCall(phrase) {
        return !!(helpCall && !helpCall.stopped && helpCall.usingVoice && !helpCall.waiting && helpCall.phrase === String(phrase));
    }

    function beginVoiceLoop(phrase, blob, guideVoice) {
        var generation = ++helpGeneration;
        stopDeviceVoice();
        if (helpCall && helpCall.player)
            helpCall.player.stop();
        helpCall = {
            phrase: String(phrase),
            stopped: false,
            pending: false,
            quietSince: 0,
            generation: generation,
            usingVoice: true,
            guideVoice: guideVoice === true,
            between: false,
            waiting: false
        };
        publishHelp(String(phrase));
        return playOwnVoice(blob).then(function (played) {
            if (!helpCall || helpCall.generation !== generation)
                return false;
            if (!played) {
                if (!guideVoice)
                    startGuideVoice(phrase);
                return false;
            }
            document.dispatchEvent(new CustomEvent("mm-own-voice"));
            if (!helpWatch)
                helpWatch = setInterval(watchHelp, 1000);
            return true;
        });
    }

    function playHelpNow(phrase, blob) {
        if (doctorView() || !phrase)
            return false;
        if (blob) {
            if (sameCall(phrase) && helpCall.player)
                return true;
            beginVoiceLoop(phrase, blob);
            return true;
        }
        if (helpCall && !helpCall.stopped && helpCall.deviceVoice && helpCall.phrase === String(phrase))
            return true;
        return startGuideVoice(phrase);
    }

    async function startHelpCall(phrase) {
        if (doctorView()) {
            stopHelpCall();
            return false;
        }
        if (sameCall(phrase) && helpCall.player)
            return true;
        var deviceAlready = !!(helpCall && !helpCall.stopped && helpCall.deviceVoice && helpCall.phrase === String(phrase));
        if (!deviceAlready)
            stopHelpCall(true);
        var token = helpToken;
        function abandoned() { return token !== helpToken; }
        var ready = false;
        if (window.mmVoice && window.mmVoice.ensureVoice) {
            try { ready = await window.mmVoice.ensureVoice(); } catch (e) { ready = false; }
        }
        if (abandoned())
            return false;
        if (!ready) {
            if (!deviceAlready)
                startGuideVoice(phrase);
            return false;
        }
        if (window.mmVoice.cachedPhrase) {
            try {
                var clip = await window.mmVoice.cachedPhrase(phrase);
                if (abandoned())
                    return false;
                if (clip)
                    return await beginVoiceLoop(phrase, clip);
            } catch (e) { /* the saved voice is generated next */ }
        }
        if (abandoned())
            return false;
        if (!deviceAlready)
            startGuideVoice(phrase);
        if (abandoned())
            return false;
        if (!helpCall || helpCall.phrase !== String(phrase)) {
            helpCall = {
                phrase: String(phrase),
                stopped: false,
                pending: true,
                quietSince: 0,
                generation: ++helpGeneration,
                usingVoice: false,
                waiting: true
            };
        }
        if (!helpWatch)
            helpWatch = setInterval(watchHelp, 1000);
        var heard = helpCall.generation;
        window.mmVoice.speakPhrase(phrase).then(function (blob) {
            if (abandoned() || !blob || !helpCall || helpCall.stopped || helpCall.phrase !== String(phrase))
                return;
            if (helpCall.generation !== heard && !helpCall.guideVoice)
                return;
            stopDeviceVoice();
            if (helpCall && helpCall.player) {
                helpCall.player.stop();
                helpCall.player = null;
            }
            if (!helpCall || helpCall.stopped || helpCall.phrase !== String(phrase))
                return;
            helpCall.deviceVoice = false;
            helpCall.guideVoice = false;
            helpCall.resumeDevice = null;
            helpCall.usingVoice = true;
            helpCall.waiting = false;
            helpCall.pending = false;
            helpCall.between = false;
            return playOwnVoice(blob).then(function (played) {
                if (!helpCall || helpCall.stopped || helpCall.phrase !== String(phrase))
                    return;
                if (!played)
                    startGuideVoice(phrase);
            });
        }).catch(function () { });
        return true;
    }

    function stopHelpCall(silent) {
        helpToken += 1;
        helpGeneration += 1;
        stopDeviceVoice();
        if (helpCall && helpCall.player)
            helpCall.player.stop();
        document.querySelectorAll("audio[data-live='1']").forEach(function (el) {
            try {
                el.onended = null;
                el.pause();
            } catch (e) { /* already quiet */ }
        });
        if (helpCall && helpCall.audio) {
            helpCall.audio.onended = null;
            helpCall.audio.pause();
        }
        if (helpCall && helpCall.audioUrl)
            URL.revokeObjectURL(helpCall.audioUrl);
        if (helpCall)
            helpCall.stopped = true;
        helpCall = null;
        if (helpWatch) {
            clearInterval(helpWatch);
            helpWatch = null;
        }
        if (!silent)
            publishHelp("");
    }

    function helpCallPhrase() {
        return helpCall && !helpCall.stopped ? helpCall.phrase : "";
    }

    function speak(text) {
        if (doctorView() || helpCall || !text)
            return;
        if (document.documentElement.classList.contains("a11y-motion"))
            return;
        if (!window.mmVoice || !window.mmVoice.ensureVoice)
            return;
        window.mmVoice.ensureVoice().then(function (ready) {
            if (!ready || helpCall)
                return;
            return window.mmVoice.speakPhrase(text).then(function (blob) {
                if (!blob || helpCall)
                    return;
                if (window.mmAudio)
                    window.mmAudio.play(blob);
            });
        }).catch(function () { });
    }

    document.addEventListener("submit", function (event) {
        if (!document.documentElement.classList.contains("a11y-auth-confirm"))
            return;
        var form = event.target;
        if (!(form instanceof HTMLFormElement))
            return;
        var submitter = event.submitter;
        var label = ((submitter && submitter.textContent) || "") + " " + (form.getAttribute("aria-label") || "");
        if (!/approv|authoriz|consent|grant/i.test(label))
            return;
        if (!window.confirm("Send this authorization?"))
            event.preventDefault();
    }, true);

    function holdForDoctor() {
        document.documentElement.dataset.a11yScope = "doctor";
        stopHelpCall();
        apply(null);
    }

    function releaseHold() {
        if (document.documentElement.dataset.a11yScope === "doctor")
            delete document.documentElement.dataset.a11yScope;
        apply(load());
    }

    var LAYOUT_KEY = "mm-a11y-layout";

    function readLayout() {
        try {
            var raw = localStorage.getItem(LAYOUT_KEY);
            var data = raw ? JSON.parse(raw) : null;
            if (!data || typeof data !== "object")
                return { tabs: {}, boards: {} };
            data.tabs = data.tabs && typeof data.tabs === "object" ? data.tabs : {};
            data.boards = data.boards && typeof data.boards === "object" ? data.boards : {};
            return data;
        } catch (e) {
            return { tabs: {}, boards: {} };
        }
    }

    function writeLayout(data) {
        try { localStorage.setItem(LAYOUT_KEY, JSON.stringify(data)); } catch (e) { /* this browser may block storage */ }
    }

    function clamp(value, min, max) {
        return Math.min(max, Math.max(min, value));
    }

    function watchLayout(root) {
        if (!root || root.dataset.a11yWatch === "1")
            return;
        root.dataset.a11yWatch = "1";
        bindGestures(root);
        var frame = 0;
        var applySoon = function () {
            if (root.dataset.a11yDragging === "1")
                return;
            cancelAnimationFrame(frame);
            frame = requestAnimationFrame(function () { layoutRoot(root); });
        };
        var observer = new MutationObserver(applySoon);
        observer.observe(root, { childList: true, subtree: true });
        if (window.ResizeObserver) {
            var resize = new ResizeObserver(applySoon);
            resize.observe(root);
        }
        applySoon();
    }

    function layoutRoot(root) {
        if (!root || !root.isConnected || root.dataset.a11yDragging === "1")
            return;
        var data = readLayout();
        applyTabWeights(root, data);
        var board = root.querySelector("[data-a11y-board]");
        if (!board)
            return;
        if (board.dataset.a11yBoardWatch !== "1" && window.ResizeObserver) {
            board.dataset.a11yBoardWatch = "1";
            var boardResize = new ResizeObserver(function () {
                if (root.dataset.a11yDragging === "1")
                    return;
                layoutRoot(root);
            });
            boardResize.observe(board);
        }
        var tiles = Array.prototype.slice.call(board.querySelectorAll("[data-a11y-tile]"));
        if (tiles.length === 0)
            return;
        var width = board.clientWidth;
        var height = board.clientHeight;
        if (width < 80 || height < 80)
            return;
        var boardId = board.dataset.a11yBoard || "general";
        var saved = data.boards[boardId];
        if (!saved || typeof saved !== "object" || !sameTiles(tiles, saved))
            saved = {};
        var changed = placeMissing(board, tiles, saved, width, height);
        tiles.forEach(function (tile) {
            applyBox(tile, saved[tile.dataset.a11yTile], width, height);
        });
        if (changed) {
            data.boards[boardId] = saved;
            writeLayout(data);
        }
    }

    function applyTabWeights(root, data) {
        var tabs = root.querySelectorAll("[data-a11y-tab]");
        Array.prototype.forEach.call(tabs, function (tab) {
            var weight = Number(data.tabs[tab.dataset.a11yTab]);
            if (!(weight > 0))
                weight = 1;
            tab.style.flex = weight + " 1 0px";
            tab.style.maxWidth = "none";
            tab.style.minWidth = "0";
        });
    }

    function sameTiles(tiles, saved) {
        var ids = tiles.map(function (tile) { return tile.dataset.a11yTile; });
        var keys = Object.keys(saved);
        if (keys.length !== ids.length)
            return false;
        return ids.every(function (id) { return !!saved[id]; });
    }

    function columnCount(board, count, width, height) {
        if (board.dataset.a11yFill === "row")
            return Math.max(1, count);
        return Math.max(1, Math.round(Math.sqrt(count * (width / Math.max(height, 1)))));
    }

    function placeMissing(board, tiles, saved, width, height) {
        var missing = tiles.filter(function (tile) { return !saved[tile.dataset.a11yTile]; });
        if (missing.length === 0)
            return false;
        var gap = 8;
        if (missing.length === tiles.length) {
            var cols = columnCount(board, tiles.length, width, height);
            var rows = Math.ceil(tiles.length / cols);
            var tw = (width - gap * (cols + 1)) / cols;
            var th = (height - gap * (rows + 1)) / rows;
            tiles.forEach(function (tile, index) {
                var column = index % cols;
                var row = Math.floor(index / cols);
                saved[tile.dataset.a11yTile] = {
                    x: (gap + column * (tw + gap)) / width,
                    y: (gap + row * (th + gap)) / height,
                    w: tw / width,
                    h: th / height
                };
            });
            return true;
        }

        var columns = columnCount(board, tiles.length, width, height);
        var cellWidth = (width - gap * (columns + 1)) / columns;
        var cellHeight = (height - gap * (Math.ceil(tiles.length / columns) + 1)) / Math.ceil(tiles.length / columns);
        var start = tiles.length - missing.length;
        missing.forEach(function (tile, index) {
            var slot = start + index;
            var column = slot % columns;
            var row = Math.floor(slot / columns);
            saved[tile.dataset.a11yTile] = {
                x: (gap + column * (cellWidth + gap)) / width,
                y: (gap + row * (cellHeight + gap)) / height,
                w: cellWidth / width,
                h: cellHeight / height
            };
        });
        return true;
    }

    function applyBox(tile, box, width, height) {
        if (!box)
            return;
        var w = clamp(box.w * width, 72, width);
        var h = clamp(box.h * height, 56, height);
        var x = clamp(box.x * width, 0, Math.max(0, width - w));
        var y = clamp(box.y * height, 0, Math.max(0, height - h));
        tile.style.left = x + "px";
        tile.style.top = y + "px";
        tile.style.width = w + "px";
        tile.style.height = h + "px";
    }

    function tilesOf(board) {
        return Array.prototype.slice.call(board.querySelectorAll("[data-a11y-tile]"));
    }

    function currentBox(tile, board, saved) {
        var stored = saved[tile.dataset.a11yTile];
        if (stored)
            return stored;
        var boardRect = board.getBoundingClientRect();
        var rect = tile.getBoundingClientRect();
        var width = Math.max(board.clientWidth, 1);
        var height = Math.max(board.clientHeight, 1);
        return {
            x: (rect.left - boardRect.left) / width,
            y: (rect.top - boardRect.top) / height,
            w: rect.width / width,
            h: rect.height / height
        };
    }

    function tileName(tile) {
        var strong = tile.querySelector("strong");
        if (strong && strong.textContent.trim())
            return strong.textContent.trim();
        var dialysis = tile.querySelector(".dialysis-call > span:not(.dialysis-call-logo):not(.dialysis-call-state)");
        if (dialysis && dialysis.textContent.trim())
            return dialysis.textContent.trim();
        var control = tile.querySelector("button, label");
        return ((control ? control.innerText : tile.innerText) || "").replace(/\s+/g, " ").trim();
    }

    function activeBoard(root) {
        return root ? root.querySelector("[data-a11y-board]") : null;
    }

    function defaultSize(root) {
        var board = activeBoard(root);
        if (!board)
            return;
        var tiles = tilesOf(board);
        var width = board.clientWidth;
        var height = board.clientHeight;
        if (tiles.length === 0 || width < 80 || height < 80)
            return;
        var data = readLayout();
        var boardId = board.dataset.a11yBoard || "general";
        var saved = data.boards[boardId];
        if (!saved || typeof saved !== "object")
            saved = {};
        var gap = 10;
        var tw = (width - gap * (tiles.length + 1)) / tiles.length;
        var th = height - gap * 2;
        var next = {};
        tiles.forEach(function (tile) {
            var current = currentBox(tile, board, saved);
            var w = tw / width;
            var h = th / height;
            next[tile.dataset.a11yTile] = {
                x: clamp(current.x, 0, Math.max(0, 1 - w)),
                y: clamp(current.y, 0, Math.max(0, 1 - h)),
                w: w,
                h: h
            };
        });
        data.boards[boardId] = next;
        writeLayout(data);
        layoutRoot(root);
    }

    function defaultPosition(root) {
        var board = activeBoard(root);
        if (!board)
            return;
        var tiles = tilesOf(board);
        var width = board.clientWidth;
        var height = board.clientHeight;
        if (tiles.length === 0 || width < 80 || height < 80)
            return;
        tiles.sort(function (a, b) {
            return tileName(a).localeCompare(tileName(b), undefined, { sensitivity: "base" });
        });
        var data = readLayout();
        var boardId = board.dataset.a11yBoard || "general";
        var saved = data.boards[boardId];
        if (!saved || typeof saved !== "object")
            saved = {};
        var gap = 10;
        var sizes = tiles.map(function (tile) {
            var box = currentBox(tile, board, saved);
            return {
                id: tile.dataset.a11yTile,
                w: Math.max(96, box.w * width),
                h: Math.min(Math.max(96, box.h * height), height - gap * 2)
            };
        });
        var total = sizes.reduce(function (sum, item) { return sum + item.w; }, 0);
        var room = width - gap * (sizes.length + 1);
        var scale = total > room && total > 0 ? room / total : 1;
        var x = gap;
        var next = {};
        sizes.forEach(function (item) {
            var w = item.w * scale;
            next[item.id] = {
                x: x / width,
                y: gap / height,
                w: w / width,
                h: item.h / height
            };
            x += w + gap;
        });
        data.boards[boardId] = next;
        writeLayout(data);
        layoutRoot(root);
    }

    function bindGestures(root) {
        var drag = null;

        root.addEventListener("dragstart", function (event) {
            if (event.target instanceof Element && event.target.closest("[data-tab-resize], [data-tile-resize]"))
                event.preventDefault();
        }, true);

        root.addEventListener("pointerdown", function (event) {
            if (event.button !== undefined && event.button !== 0)
                return;
            var target = event.target;
            if (!(target instanceof Element))
                return;
            if (target.closest(".a11y-attended, .a11y-layout, .a11y-ack, .studio-float-actions, .studio-float-resize"))
                return;

            var tabResize = target.closest("[data-tab-resize]");
            var tab = target.closest("[data-a11y-tab]");
            if (tabResize && tab) {
                event.preventDefault();
                event.stopPropagation();
                var data = readLayout();
                var weights = {};
                root.querySelectorAll("[data-a11y-tab]").forEach(function (item) {
                    var weight = Number(data.tabs[item.dataset.a11yTab]);
                    weights[item.dataset.a11yTab] = weight > 0 ? weight : 1;
                });
                drag = {
                    kind: "tab",
                    pointerId: event.pointerId,
                    tab: tab,
                    startX: event.clientX,
                    startWeight: weights[tab.dataset.a11yTab],
                    weights: weights,
                    barWidth: tab.parentElement ? tab.parentElement.clientWidth : 1,
                    moved: false
                };
                root.dataset.a11yDragging = "1";
                try { tab.setPointerCapture(event.pointerId); } catch (e) { /* the window listeners still follow the pointer */ }
                return;
            }

            var tile = target.closest("[data-a11y-tile]");
            if (!tile)
                return;
            var board = tile.closest("[data-a11y-board]");
            if (!board)
                return;
            var resizeHandle = target.closest("[data-tile-resize]");
            var resizing = !!resizeHandle;
            if (resizing) {
                event.preventDefault();
                event.stopPropagation();
            }
            var boardRect = board.getBoundingClientRect();
            var rect = tile.getBoundingClientRect();
            drag = {
                kind: "tile",
                mode: resizing ? "resize" : "move",
                pointerId: event.pointerId,
                pointerType: event.pointerType || "",
                tile: tile,
                board: board,
                startX: event.clientX,
                startY: event.clientY,
                origX: rect.left - boardRect.left,
                origY: rect.top - boardRect.top,
                origW: rect.width,
                origH: rect.height,
                moved: false
            };
            if (resizing) {
                try { resizeHandle.setPointerCapture(event.pointerId); } catch (e) { /* drag still follows while the pointer stays down */ }
            }
        });

        root.addEventListener("pointermove", function (event) {
            if (!drag || event.pointerId !== drag.pointerId)
                return;
            if (drag.kind === "tab") {
                if (Math.abs(event.clientX - drag.startX) < 4)
                    return;
                var total = Object.keys(drag.weights).reduce(function (sum, key) { return sum + drag.weights[key]; }, 0);
                var next = clamp(drag.startWeight + ((event.clientX - drag.startX) / Math.max(drag.barWidth, 1)) * total, 0.45, 4);
                drag.weights[drag.tab.dataset.a11yTab] = next;
                drag.tab.style.flex = next + " 1 0px";
                drag.moved = true;
                return;
            }

            var dx = event.clientX - drag.startX;
            var dy = event.clientY - drag.startY;
            var slop = drag.pointerType === "mouse" ? 16 : 32;
            if (!drag.moved && Math.hypot(dx, dy) < slop)
                return;
            drag.moved = true;
            root.dataset.a11yDragging = "1";
            var width = drag.board.clientWidth;
            var height = drag.board.clientHeight;
            if (drag.mode === "resize") {
                var w = clamp(drag.origW + dx, 72, width);
                var h = clamp(drag.origH + dy, 56, height);
                var x = clamp(drag.origX, 0, width - w);
                var y = clamp(drag.origY, 0, height - h);
                drag.tile.style.left = x + "px";
                drag.tile.style.top = y + "px";
                drag.tile.style.width = w + "px";
                drag.tile.style.height = h + "px";
                return;
            }
            var left = clamp(drag.origX + dx, 0, Math.max(0, width - drag.origW));
            var top = clamp(drag.origY + dy, 0, Math.max(0, height - drag.origH));
            drag.tile.style.left = left + "px";
            drag.tile.style.top = top + "px";
            drag.tile.style.width = drag.origW + "px";
            drag.tile.style.height = drag.origH + "px";
        });

        var finish = function (event) {
            if (!drag || event.pointerId !== drag.pointerId)
                return;
            var current = drag;
            drag = null;
            delete root.dataset.a11yDragging;
            if (current.kind === "tab") {
                if (current.moved)
                    current.tab.dataset.suppressClick = "1";
                var data = readLayout();
                data.tabs[current.tab.dataset.a11yTab] = current.weights[current.tab.dataset.a11yTab];
                writeLayout(data);
                return;
            }
            if (!current.moved)
                return;
            var travel = Math.hypot(event.clientX - current.startX, event.clientY - current.startY);
            var tapSlop = current.pointerType === "mouse" ? 16 : 32;
            if (current.mode === "move" && travel <= tapSlop) {
                current.tile.style.left = current.origX + "px";
                current.tile.style.top = current.origY + "px";
                current.tile.style.width = current.origW + "px";
                current.tile.style.height = current.origH + "px";
                return;
            }
            current.tile.dataset.suppressClick = "1";
            var board = current.board;
            var width = board.clientWidth;
            var height = board.clientHeight;
            if (width < 1 || height < 1)
                return;
            var rect = current.tile.getBoundingClientRect();
            var boardRect = board.getBoundingClientRect();
            var stored = readLayout();
            var boardId = board.dataset.a11yBoard || "general";
            var boxes = stored.boards[boardId];
            if (!boxes || typeof boxes !== "object")
                boxes = {};
            boxes[current.tile.dataset.a11yTile] = {
                x: (rect.left - boardRect.left) / width,
                y: (rect.top - boardRect.top) / height,
                w: rect.width / width,
                h: rect.height / height
            };
            stored.boards[boardId] = boxes;
            writeLayout(stored);
        };
        root.addEventListener("pointerup", finish);
        root.addEventListener("pointercancel", finish);

        root.addEventListener("click", function (event) {
            var host = event.target instanceof Element
                ? event.target.closest("[data-a11y-tile], [data-a11y-tab]")
                : null;
            if (!host || host.dataset.suppressClick !== "1")
                return;
            event.preventDefault();
            event.stopPropagation();
            delete host.dataset.suppressClick;
        }, true);
    }

    window.mmAccessibility = {
        load: load,
        save: save,
        apply: apply,
        speak: speak,
        holdForDoctor: holdForDoctor,
        releaseHold: releaseHold,
        startHelpCall: startHelpCall,
        playHelpNow: playHelpNow,
        stopHelpCall: stopHelpCall,
        helpCallPhrase: helpCallPhrase,
        watchLayout: watchLayout,
        defaultSize: defaultSize,
        defaultPosition: defaultPosition,
        watchHelpCall: function (dotnet) {
            helpWatcher = dotnet;
            publishHelp.current = null;
            publishHelp(helpCall && !helpCall.stopped ? helpCall.phrase : "");
        },
        unwatchHelpCall: function () {
            helpWatcher = null;
        }
    };
    if (window.speechSynthesis) {
        window.speechSynthesis.getVoices();
        if (window.speechSynthesis.addEventListener) {
            window.speechSynthesis.addEventListener("voiceschanged", function () {
                window.speechSynthesis.getVoices();
            });
        }
    }
    function speechBusy() {
        return !!(helpCall && !helpCall.stopped && helpCall.deviceVoice && window.speechSynthesis &&
            (window.speechSynthesis.speaking || window.speechSynthesis.pending));
    }

    function disarmSpeechResume() {
        if (helpCall && helpCall.deviceTimer) {
            clearTimeout(helpCall.deviceTimer);
            helpCall.deviceTimer = null;
        }
    }

    function releaseFloatCapture(pointerId) {
        var released = false;
        var nodes = document.querySelectorAll("[data-float-grip], [data-float-resize], [data-a11y-tile], [data-controls-tile], [data-tile-resize], [data-a11y-tab], button.quick-call-close, button.guide-close");
        for (var i = 0; i < nodes.length; i++) {
            try {
                if (nodes[i].hasPointerCapture && pointerId != null && nodes[i].hasPointerCapture(pointerId)) {
                    nodes[i].releasePointerCapture(pointerId);
                    released = true;
                }
            } catch (e) { /* already released */ }
        }
        return released;
    }

    document.addEventListener("pointerdown", function (event) {
        var under = document.elementFromPoint(event.clientX, event.clientY);
        var chrome = under instanceof Element
            ? under.closest("button.studio-float-fit, button.studio-float-close, button.studio-float-resize, button.window-fit, button.quick-call-close, button.guide-close, button.quick-call-end, button.guide-end, .window-actions button, .rx-actions button")
            : null;
        if (chrome) {
            var captured = releaseFloatCapture(event.pointerId);
            var speaking = speechBusy();
            var retargeted = !(event.target instanceof Element) || (event.target !== chrome && !chrome.contains(event.target));
            if (window.mmReleasePointer)
                window.mmReleasePointer(event.pointerId);
            if (speaking) {
                disarmSpeechResume();
                if (window.mmSettleSpeech)
                    window.mmSettleSpeech();
                else {
                    try { window.speechSynthesis.cancel(); } catch (e) { /* the window button still runs */ }
                }
            }
            if (speaking || captured || retargeted) {
                var generation = helpCall ? helpCall.generation : 0;
                setTimeout(function () {
                    chrome.click();
                    if (!speaking)
                        return;
                    setTimeout(function () {
                        if (!helpCall || helpCall.stopped || helpCall.generation !== generation || !helpCall.resumeDevice)
                            return;
                        helpCall.resumeDevice();
                    }, 180);
                }, 40);
            }
            return;
        }
        var target = event.target instanceof Element ? event.target : null;
        var button = target ? target.closest(".a11y-attended, .controls-attended button") : null;
        if (button) {
            stopHelpCall();
            return;
        }
        if (!helpCall || helpCall.stopped || !helpCall.deviceVoice || !window.speechSynthesis)
            return;
        var nextIcon = event.target instanceof Element ? event.target.closest(".dialysis-call") : null;
        var nextPhrase = nextIcon ? (nextIcon.getAttribute("data-phrase") || "") : "";
        if (window.mmSettleSpeech)
            window.mmSettleSpeech();
        else {
            try { window.speechSynthesis.cancel(); } catch (e) { /* the click still goes through */ }
        }
        if (nextPhrase && nextPhrase !== helpCall.phrase) {
            if (helpCall.deviceTimer) {
                clearTimeout(helpCall.deviceTimer);
                helpCall.deviceTimer = null;
            }
            return;
        }
        var generation = helpCall.generation;
        if (helpCall.deviceTimer) {
            clearTimeout(helpCall.deviceTimer);
            helpCall.deviceTimer = null;
        }
        helpCall.deviceTimer = setTimeout(function () {
            if (!helpCall || helpCall.stopped || helpCall.generation !== generation || !helpCall.deviceVoice || !helpCall.resumeDevice)
                return;
            helpCall.deviceTimer = null;
            helpCall.resumeDevice();
        }, 400);
    }, true);
    apply(doctorView() ? null : load());
})();

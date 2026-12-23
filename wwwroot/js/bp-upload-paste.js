const PROMPT_PREFIX = "mm-bp-upload-prompt:";
const WINDOW_KEY = "mm-bp-upload-window";
const windowHandles = new WeakMap();

function clamp(value, min, max) {
    return Math.min(max, Math.max(min, value));
}

function windowStorageKey(panel) {
    return (panel && panel.dataset && panel.dataset.uploadWindowKey) || WINDOW_KEY;
}

function rememberWindow(panel) {
    try {
        const rect = panel.getBoundingClientRect();
        localStorage.setItem(windowStorageKey(panel), JSON.stringify({
            left: rect.left,
            top: rect.top,
            width: rect.width,
            height: rect.height
        }));
    } catch {
        // This browser may block storage.
    }
}

function restoreWindow(panel) {
    try {
        const raw = localStorage.getItem(windowStorageKey(panel));
        if (!raw) {
            return;
        }
        const place = JSON.parse(raw);
        if (!place || !place.width || !place.height) {
            return;
        }
        const width = clamp(place.width, 360, Math.max(360, window.innerWidth - 16));
        const height = clamp(place.height, 280, Math.max(280, window.innerHeight - 16));
        const left = clamp(place.left ?? 24, 8, Math.max(8, window.innerWidth - 96));
        const top = clamp(place.top ?? 24, 8, Math.max(8, window.innerHeight - 48));
        panel.style.left = left + "px";
        panel.style.top = top + "px";
        panel.style.width = width + "px";
        panel.style.height = height + "px";
        panel.style.right = "auto";
        panel.style.bottom = "auto";
        panel.style.transform = "none";
    } catch {
        // Keep the default place if the saved size cannot be read.
    }
}

export function attachWindow(panel, dotnet, windowKey) {
    if (!panel || windowHandles.has(panel)) {
        return;
    }

    panel.dataset.uploadWindowKey = windowKey || WINDOW_KEY;

    const grip = panel.querySelector("[data-upload-grip]");
    const resize = panel.querySelector("[data-upload-resize]");
    if (!grip || !resize) {
        return;
    }

    restoreWindow(panel);
    const state = { mode: null };

    const finish = (event) => {
        if (!state.mode || (event.pointerId != null && state.pointerId != null && event.pointerId !== state.pointerId)) {
            return;
        }
        state.mode = null;
        for (const handle of [grip, resize]) {
            try {
                if (state.pointerId != null && handle.hasPointerCapture?.(state.pointerId)) {
                    handle.releasePointerCapture(state.pointerId);
                }
            } catch {
                // already released
            }
        }
        rememberWindow(panel);
        if (dotnet) {
            dotnet.invokeMethodAsync("OnWindowMoved");
        }
    };

    const move = (event) => {
        if (!state.mode || event.pointerId !== state.pointerId) {
            return;
        }
        const dx = event.clientX - state.startX;
        const dy = event.clientY - state.startY;
        if (state.mode === "move") {
            const left = clamp(state.left + dx, 8, Math.max(8, window.innerWidth - 96));
            const top = clamp(state.top + dy, 8, Math.max(8, window.innerHeight - 48));
            panel.style.left = left + "px";
            panel.style.top = top + "px";
            return;
        }

        panel.style.width = clamp(state.width + dx, 360, Math.max(360, window.innerWidth - 16)) + "px";
        panel.style.height = clamp(state.height + dy, 280, Math.max(280, window.innerHeight - 16)) + "px";
    };

    const begin = (mode) => (event) => {
        if (event.button !== 0) {
            return;
        }
        if (mode !== "resize" && event.target instanceof Element && event.target.closest("button, a, input, textarea, select, label")) {
            return;
        }

        const rect = panel.getBoundingClientRect();
        state.mode = mode;
        state.pointerId = event.pointerId;
        state.startX = event.clientX;
        state.startY = event.clientY;
        state.left = rect.left;
        state.top = rect.top;
        state.width = rect.width;
        state.height = rect.height;
        panel.style.left = rect.left + "px";
        panel.style.top = rect.top + "px";
        panel.style.width = rect.width + "px";
        panel.style.height = rect.height + "px";
        panel.style.right = "auto";
        panel.style.bottom = "auto";
        panel.style.transform = "none";
        panel.classList.remove("is-full", "is-reduced");
        try {
            event.currentTarget.setPointerCapture(event.pointerId);
        } catch {
            // drag still follows while the pointer stays down
        }
        event.preventDefault();
    };

    const onGrip = begin("move");
    const onResize = begin("resize");
    grip.addEventListener("pointerdown", onGrip);
    resize.addEventListener("pointerdown", onResize);
    grip.addEventListener("pointermove", move);
    resize.addEventListener("pointermove", move);
    grip.addEventListener("pointerup", finish);
    resize.addEventListener("pointerup", finish);
    grip.addEventListener("pointercancel", finish);
    resize.addEventListener("pointercancel", finish);
    window.addEventListener("pointerup", finish, true);
    window.addEventListener("pointercancel", finish, true);
    windowHandles.set(panel, { grip, resize, onGrip, onResize, move, finish });
}

export function setWindowFrame(panel, frame) {
    if (!panel) {
        return;
    }

    panel.classList.remove("is-full", "is-reduced");
    if (frame === "is-full") {
        panel.classList.add("is-full");
        panel.style.left = "8px";
        panel.style.top = "8px";
        panel.style.width = Math.max(360, window.innerWidth - 16) + "px";
        panel.style.height = Math.max(280, window.innerHeight - 16) + "px";
        panel.style.right = "auto";
        panel.style.bottom = "auto";
        panel.style.transform = "none";
        rememberWindow(panel);
        return;
    }

    if (frame === "is-reduced") {
        panel.classList.add("is-reduced");
        const width = Math.min(480, Math.max(360, window.innerWidth - 24));
        const height = Math.min(640, Math.max(280, Math.round(window.innerHeight * 0.7)));
        const rect = panel.getBoundingClientRect();
        panel.style.width = width + "px";
        panel.style.height = height + "px";
        panel.style.left = clamp(rect.left, 8, Math.max(8, window.innerWidth - 96)) + "px";
        panel.style.top = clamp(rect.top, 8, Math.max(8, window.innerHeight - 48)) + "px";
        rememberWindow(panel);
    }
}

export function detachWindow(panel) {
    const handles = panel && windowHandles.get(panel);
    if (!handles) {
        return;
    }
    handles.grip.removeEventListener("pointerdown", handles.onGrip);
    handles.resize.removeEventListener("pointerdown", handles.onResize);
    handles.grip.removeEventListener("pointermove", handles.move);
    handles.resize.removeEventListener("pointermove", handles.move);
    handles.grip.removeEventListener("pointerup", handles.finish);
    handles.resize.removeEventListener("pointerup", handles.finish);
    handles.grip.removeEventListener("pointercancel", handles.finish);
    handles.resize.removeEventListener("pointercancel", handles.finish);
    window.removeEventListener("pointerup", handles.finish, true);
    window.removeEventListener("pointercancel", handles.finish, true);
    windowHandles.delete(panel);
}

function promptKey(patientId, prefix) {
    return (prefix || PROMPT_PREFIX) + (patientId || "anon");
}

export function loadPrompt(patientId, prefix) {
    try {
        return localStorage.getItem(promptKey(patientId, prefix)) || "";
    } catch {
        return "";
    }
}

export function savePrompt(patientId, text, prefix) {
    try {
        const value = (text || "").slice(0, 800);
        if (value.trim()) {
            localStorage.setItem(promptKey(patientId, prefix), value);
        } else {
            localStorage.removeItem(promptKey(patientId, prefix));
        }
    } catch {
        // This browser may block storage.
    }
}

export function clearPrompt(patientId, prefix) {
    try {
        localStorage.removeItem(promptKey(patientId, prefix));
    } catch {
        // This browser may block storage.
    }
}

export function attachPrompt(element, patientId, prefix) {
    const keyPrefix = prefix || PROMPT_PREFIX;
    if (!element) {
        return loadPrompt(patientId, keyPrefix);
    }

    const saved = loadPrompt(patientId, keyPrefix);
    if (saved && !element.value) {
        element.value = saved;
        element.dispatchEvent(new Event("input", { bubbles: true }));
    }

    if (element.dataset.bpPromptReady !== "1" && element.dataset.uploadPromptReady !== "1") {
        element.dataset.bpPromptReady = "1";
        element.dataset.uploadPromptReady = "1";
        element.dataset.uploadPromptPrefix = keyPrefix;
        element.addEventListener("input", () => savePrompt(patientId, element.value, element.dataset.uploadPromptPrefix || keyPrefix));
    }

    return saved;
}

const folderFiles = [];

export function attachFolderPicker(input, dotnet) {
    if (!input || !dotnet || input.dataset.folderReady === "1") {
        return;
    }

    input.dataset.folderReady = "1";
    input.addEventListener("change", async () => {
        const chosen = Array.from(input.files || []);
        folderFiles.length = 0;
        const topLevel = chosen.filter((file) => {
            const relative = file.webkitRelativePath || file.name || "";
            const parts = relative.split("/").filter(Boolean);
            return parts.length >= 1 && parts.every((part) => !part.startsWith("."));
        });
        folderFiles.push(...topLevel);
        const folderName = ((chosen[0] && chosen[0].webkitRelativePath) || "").split("/").filter(Boolean)[0] || "Selected folder";
        const meta = folderFiles.map((file, index) => ({
            index,
            name: file.name,
            size: file.size,
            lastModified: file.lastModified
        }));
        input.value = "";
        await dotnet.invokeMethodAsync("OnFolderChosen", folderName, meta);
    });
}

export function readFolderFile(index) {
    return folderFiles[index] || null;
}

export function clearFolderFiles() {
    folderFiles.length = 0;
}

export function attachPaste(element, dotnet) {
    if (!element || element.dataset.bpPasteReady === "1") {
        return;
    }

    element.dataset.bpPasteReady = "1";
    element.addEventListener("paste", async (event) => {
        const items = event.clipboardData && event.clipboardData.items;
        if (!items) {
            return;
        }

        for (const item of items) {
            if (!item.type || !item.type.startsWith("image/")) {
                continue;
            }

            const file = item.getAsFile();
            if (!file) {
                continue;
            }

            event.preventDefault();
            const buffer = await file.arrayBuffer();
            const bytes = new Uint8Array(buffer);
            let binary = "";
            const chunk = 0x8000;
            for (let i = 0; i < bytes.length; i += chunk) {
                binary += String.fromCharCode.apply(null, bytes.subarray(i, i + chunk));
            }

            await dotnet.invokeMethodAsync("OnPasteImage", btoa(binary), item.type, file.name || "screenshot.png");
            return;
        }
    });
}

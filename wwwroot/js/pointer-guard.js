(function () {
    // Chrome drops later mouse clicks if a button or a captured tile is removed while it
    // still owns the pointer. Closing Call family does that: the dialog button is taken
    // out of the page after the click, and the page ignores the mouse until a refresh.
    var held = [];
    var down = new Set();
    var nativeSet = Element.prototype.setPointerCapture;
    var nativeRemoveChild = Node.prototype.removeChild;
    var nativeRemove = Element.prototype.remove;
    var nativeReplaceChild = Node.prototype.replaceChild;

    function releaseNode(node, pointerId) {
        if (!node || pointerId == null || typeof node.hasPointerCapture !== "function")
            return false;
        try {
            if (!node.hasPointerCapture(pointerId))
                return false;
            node.releasePointerCapture(pointerId);
            return true;
        } catch (e) {
            return false;
        }
    }

    function forget(node, pointerId) {
        for (var i = held.length - 1; i >= 0; i--) {
            var item = held[i];
            if (item.id === pointerId && (node == null || item.el === node))
                held.splice(i, 1);
        }
    }

    function releaseHeld(pointerId) {
        for (var i = held.length - 1; i >= 0; i--) {
            if (held[i].id !== pointerId)
                continue;
            releaseNode(held[i].el, pointerId);
            held.splice(i, 1);
        }
    }

    function releaseChain(target, pointerId) {
        var node = target instanceof Element ? target : null;
        while (node) {
            releaseNode(node, pointerId);
            node = node.parentElement;
        }
        releaseHeld(pointerId);
        down.delete(pointerId);
    }

    function releaseTree(root) {
        if (!(root instanceof Element) || (held.length === 0 && down.size === 0))
            return;

        for (var i = held.length - 1; i >= 0; i--) {
            var item = held[i];
            if (item.el === root || (root.contains && root.contains(item.el))) {
                releaseNode(item.el, item.id);
                held.splice(i, 1);
            }
        }

        if (down.size === 0)
            return;

        var ids = Array.from(down);
        var nodes = [];
        if (root.matches && root.matches("button, a, input, textarea, select, label, [role='button']"))
            nodes.push(root);
        if (root.querySelectorAll)
            nodes.push.apply(nodes, root.querySelectorAll("button, a, input, textarea, select, label, [role='button']"));
        for (var n = 0; n < nodes.length; n++) {
            for (var p = 0; p < ids.length; p++)
                releaseNode(nodes[n], ids[p]);
        }
    }

    function settleSpeech() {
        var synth = window.speechSynthesis;
        if (!synth)
            return;
        try { synth.resume(); } catch (e) { /* a paused utterance still needs cancel */ }
        try { synth.cancel(); } catch (e) { /* already quiet */ }
    }

    Element.prototype.setPointerCapture = function (pointerId) {
        held.push({ el: this, id: pointerId });
        try {
            nativeSet.call(this, pointerId);
        } catch (e) {
            forget(this, pointerId);
        }
    };

    Node.prototype.removeChild = function (child) {
        if (child instanceof Element) {
            try { releaseTree(child); } catch (e) { /* removal still proceeds */ }
        }
        return nativeRemoveChild.call(this, child);
    };

    Element.prototype.remove = function () {
        try { releaseTree(this); } catch (e) { /* removal still proceeds */ }
        return nativeRemove.call(this);
    };

    Node.prototype.replaceChild = function (next, child) {
        if (child instanceof Element) {
            try { releaseTree(child); } catch (e) { /* replacement still proceeds */ }
        }
        return nativeReplaceChild.call(this, next, child);
    };

    document.addEventListener("pointerdown", function (event) {
        down.add(event.pointerId);
    }, true);

    document.addEventListener("pointerup", function (event) {
        releaseChain(event.target, event.pointerId);
    }, true);

    document.addEventListener("pointercancel", function (event) {
        releaseChain(event.target, event.pointerId);
    }, true);

    window.mmReleasePointer = releaseHeld;
    window.mmSettleSpeech = settleSpeech;
    window.mmSettleInput = function () {
        var ids = [];
        held.forEach(function (item) {
            if (ids.indexOf(item.id) < 0)
                ids.push(item.id);
        });
        down.forEach(function (id) {
            if (ids.indexOf(id) < 0)
                ids.push(id);
        });
        ids.forEach(function (id) {
            releaseHeld(id);
            down.delete(id);
        });
        var active = document.activeElement;
        if (active instanceof HTMLElement && active.closest(".float-panel, .quick-call-window, .guide-window")) {
            try { active.blur(); } catch (e) { /* the dialog is leaving */ }
        }
        settleSpeech();
    };
})();

// Standard Gamepad mapping: confirm/back, shoulders and the four D-pad buttons.
export function connectGamepads(onPress) {
    if (!navigator.getGamepads) return;
    const previous = new Map();
    let frame;
    function poll() {
        const connected = new Set();
        for (const pad of navigator.getGamepads()) {
            if (!pad?.connected || pad.mapping !== "standard") continue;
            connected.add(pad.index);
            const pressed = pad.buttons.map(button => button.pressed);
            for (const i of [0, 1, 4, 5, 12, 13, 14, 15]) {
                if (pressed[i] && !previous.get(pad.index)?.[i]) onPress(i);
            }
            previous.set(pad.index, pressed);
        }
        for (const index of previous.keys()) if (!connected.has(index)) previous.delete(index);
        frame = requestAnimationFrame(poll);
    }
    function resume() {
        cancelAnimationFrame(frame);
        previous.clear();
        if (!document.hidden) frame = requestAnimationFrame(poll);
    }
    document.addEventListener("visibilitychange", resume);
    resume();
}

import { connectGamepads } from "./gamepad.js";

function initialize(hub) {
    const deck = hub.querySelector(".deck");
    const viewport = hub.querySelector(".viewport");
    const track = hub.querySelector(".track");
    const panels = [...hub.querySelectorAll('[role="tabpanel"]')];
    const tabs = [...hub.querySelectorAll('[role="tab"]')];
    const dialog = hub.querySelector("dialog");
    const back = dialog.querySelector("[data-back]");
    const openers = [...hub.querySelectorAll("[data-game], [data-title]")];
    const catalog = hub.querySelector(".game-list");
    const reduced = matchMedia("(prefers-reduced-motion: reduce)");
    const memory = new Map();
    let active = 0;
    let opener;
    let gesture;

    function position(page, animate) {
        track.style.transition = animate && !reduced.matches ? "transform 240ms ease-out" : "none";
        track.style.transform = "translateX(" + (-100 * page) + "%)";
    }

    function visiblePage() {
        const matrix = getComputedStyle(track).transform;
        return matrix === "none" ? 0 : -new DOMMatrixReadOnly(matrix).m41 / track.clientWidth;
    }

    function select(index, focus = "restore", animate = true) {
        active = Math.max(0, Math.min(tabs.length - 1, index));
        deck.style.setProperty("--active", active);
        tabs.forEach((tab, i) => {
            tab.tabIndex = i === active ? 0 : -1;
            tab.setAttribute("aria-selected", String(i === active));
            tab.classList.toggle("after", i > active);
            panels[i].inert = i !== active;
            panels[i].setAttribute("aria-hidden", String(i !== active));
        });
        position(active, animate);
        if (focus === "none") return;
        const remembered = memory.get(active);
        const target = focus === "restore" && remembered?.getClientRects().length ? remembered : tabs[active];
        target.focus({ preventScroll: true });
    }

    panels.forEach((panel, index) => panel.addEventListener("focusin", event => {
        if (event.target.matches("button")) memory.set(index, event.target);
    }));
    tabs.forEach((tab, index) => {
        tab.addEventListener("click", () => select(index));
        tab.addEventListener("keydown", event => {
            const keys = { ArrowLeft: (index + 3) % 4, ArrowRight: (index + 1) % 4, Home: 0, End: 3 };
            if (!(event.key in keys)) return;
            event.preventDefault();
            select(keys[event.key], "tab");
        });
    });

    function showDetail(button) {
        const item = button.dataset.game
            ? catalog.querySelector('[data-game="' + button.dataset.game + '"]').dataset
            : button.dataset;
        opener = button;
        dialog.querySelector("h2").textContent = item.title;
        dialog.querySelector(".description").textContent = item.description;
        const image = dialog.querySelector("img");
        image.hidden = !item.art;
        if (item.art) image.src = item.art;
        else image.removeAttribute("src");
        if (!dialog.open) dialog.showModal();
        back.focus();
    }

    openers.forEach((button, index) => button.addEventListener("click", () => {
        history.pushState({ ...history.state, dashboardDetail: index }, "");
        showDetail(button);
    }));
    function dismiss() {
        if (dialog.open) history.back();
    }
    back.addEventListener("click", dismiss);
    dialog.addEventListener("cancel", event => { event.preventDefault(); dismiss(); });
    function syncDetail() {
        const index = history.state?.dashboardDetail;
        if (Number.isInteger(index) && openers[index]) {
            const panel = openers[index].closest('[role="tabpanel"]');
            select(panels.indexOf(panel), "none", false);
            showDetail(openers[index]);
        } else if (dialog.open) {
            dialog.close();
            opener?.focus({ preventScroll: true });
        }
    }
    window.addEventListener("popstate", syncDetail);
    hub.querySelector("[data-blade]")?.addEventListener("click", () => select(2));
    const filters = [...hub.querySelectorAll("[data-filter]")];
    for (const filter of filters) {
        filter.addEventListener("click", () => {
            for (const button of filters) button.setAttribute("aria-pressed", String(button === filter));
            for (const row of hub.querySelectorAll("[data-installed]")) {
                row.hidden = filter.dataset.filter === "installed" && row.dataset.installed === "false";
            }
        });
    }

    // Defer capture until horizontal intent is clear so taps, scrolling and OS edge gestures still work.
    let suppressClick = false;
    viewport.addEventListener("pointerdown", event => {
        suppressClick = false;
        if (!event.isPrimary || event.button !== 0 || (event.pointerType === "touch" &&
            (event.clientX < 24 || event.clientX > window.innerWidth - 24))) return;
        gesture = { id: event.pointerId, x: event.clientX, y: event.clientY, dragging: false };
    });
    viewport.addEventListener("pointermove", event => {
        if (gesture?.id !== event.pointerId) return;
        const dx = event.clientX - gesture.x;
        const dy = event.clientY - gesture.y;
        if (!gesture.dragging) {
            if (Math.max(Math.abs(dx), Math.abs(dy)) < 6) return;
            if (Math.abs(dy) >= Math.abs(dx)) { gesture = null; return; }
            gesture.start = visiblePage();
            gesture.dragging = true;
            viewport.setPointerCapture(event.pointerId);
        }
        const page = Math.max(0, Math.min(tabs.length - 1, gesture.start - dx / track.clientWidth));
        position(page, false);
    });
    function finishGesture(event, cancelled) {
        if (gesture?.id !== event.pointerId) return;
        if (gesture.dragging) {
            const dx = event.clientX - gesture.x;
            const delta = !cancelled && Math.abs(dx) > track.clientWidth / 3 ? -Math.sign(dx) : 0;
            suppressClick = true;
            select(active + delta);
        }
        gesture = null;
    }
    viewport.addEventListener("pointerup", event => finishGesture(event, false));
    viewport.addEventListener("pointercancel", event => finishGesture(event, true));
    viewport.addEventListener("click", event => {
        if (suppressClick && event.detail !== 0) { event.preventDefault(); event.stopPropagation(); suppressClick = false; }
    }, true);
    viewport.addEventListener("dragstart", event => event.preventDefault());
    reduced.addEventListener("change", () => position(active, false));

    function controller(button) {
        if (button === 1) { dismiss(); return; }
        if (dialog.open) {
            if (button === 0) back.click();
            return;
        }
        if (button === 4 || button === 5) {
            select((active + (button === 4 ? 3 : 1)) % 4);
        } else if (button === 0) {
            (hub.contains(document.activeElement) ? document.activeElement : tabs[active]).click();
        } else if ([12, 13, 14, 15].includes(button)) {
            const controls = [tabs[active], ...panels[active].querySelectorAll("button")].filter(el => el.getClientRects().length);
            const current = controls.indexOf(document.activeElement);
            const delta = button === 12 || button === 14 ? -1 : 1;
            const target = controls[(current + delta + controls.length) % controls.length];
            target.focus();
        }
        document.activeElement?.setAttribute("data-pad-focus", "");
    }
    hub.addEventListener("focusout", event => event.target.removeAttribute("data-pad-focus"));
    connectGamepads(controller);
    select(0, "none", false);
    syncDetail();
    hub.dataset.ready = "true";
}

// In Hybrid the native renderer attaches the root after the host document loads.
const root = document.querySelector("[data-hub]");
if (root) initialize(root);
else {
    const observer = new MutationObserver(() => {
        const hub = document.querySelector("[data-hub]");
        if (!hub?.querySelector("[data-back]")) return;
        observer.disconnect();
        initialize(hub);
    });
    observer.observe(document.body, { subtree: true, childList: true });
}

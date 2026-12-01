(async () => {
    const hardwareCount = [...navigator.getGamepads()].filter(Boolean).length;
    const buttons = Array.from({ length: 17 }, () => ({ pressed: false }));
    Object.defineProperty(navigator, "getGamepads", {
        configurable: true, value: () => [{ connected: true, mapping: "standard", index: 0, buttons }]
    });
    const frame = () => new Promise(resolve => requestAnimationFrame(resolve));
    async function press(index) {
        buttons[index].pressed = true;
        await frame(); await frame();
        buttons[index].pressed = false;
        await frame(); await frame();
    }
    async function verify(predicate, description) {
        const limit = performance.now() + 5000;
        while (!predicate()) {
            if (performance.now() > limit) throw new Error(description);
            await frame();
        }
    }

    const actions = [];
    const dialog = document.querySelector("dialog");
    await press(0);
    for (const name of ["Home", "Library", "Stores", "Account"]) {
        const tab = document.getElementById("tab-" + name);
        await verify(() => tab.ariaSelected === "true", "Should select " + name);
        for (const action of document.getElementById("panel-" + name).querySelectorAll("button")) {
            await press(13);
            await verify(() => action === document.activeElement, "D-pad should focus " + action.innerText);
            await press(0);
            if (action.dataset.blade) {
                await verify(() => document.getElementById("tab-Stores").ariaSelected === "true", "View stores should open Stores");
                await press(4); await press(4);
            } else if (action.dataset.filter) {
                await verify(() => action.ariaPressed === "true", "Filter should be selected");
                if (action.dataset.filter === "installed") {
                    await press(12); await press(0); await press(13);
                }
            } else {
                await verify(() => dialog.open, "Confirm should open " + action.innerText);
                await press(1);
                await verify(() => !dialog.open && action === document.activeElement, "Back should restore " + action.innerText);
            }
            actions.push(name + " / " + action.innerText.trim());
        }
        await press(5);
    }
    const track = document.querySelector(".track");
    await Promise.all(track.getAnimations().map(animation => animation.finished));
    const cover = new Image();
    cover.src = new URL("_content/GameHubby.Dashboard/art/orbit-feature.jpg", document.baseURI).href;
    await cover.decode();
    await frame();
    return { host: navigator.userAgent, input: "simulated standard gamepad readings", exposedHardwareBeforeSimulation: hardwareCount, actions };
})()

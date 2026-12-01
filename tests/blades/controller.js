import { expect } from "@playwright/test";

export async function checkController(page) {
    // Replace only the hardware readings. The real per-frame poller, mapping and focus path run.
    await page.evaluate(() => {
        const buttons = Array.from({ length: 17 }, () => ({ pressed: false }));
        Object.defineProperty(navigator, "getGamepads", {
            configurable: true, value: () => [{ connected: true, mapping: "standard", index: 0, buttons }]
        });
    });
    async function press(index) {
        await page.evaluate(async index => {
            const button = navigator.getGamepads()[0].buttons[index];
            const frame = () => new Promise(resolve => requestAnimationFrame(resolve));
            button.pressed = true;
            await frame(); await frame();
            button.pressed = false;
            await frame(); await frame();
        }, index);
    }
    await press(0);
    const visited = [];
    for (const name of ["Home", "Library", "Stores", "Account"]) {
        const tab = page.getByRole("tab", { name, exact: true });
        await expect(tab).toHaveAttribute("aria-selected", "true");
        const panel = page.getByRole("tabpanel", { name, exact: true });
        for (const action of await panel.getByRole("button").all()) {
            await press(13);
            await expect(action).toBeFocused();
            if (await action.getAttribute("data-blade")) {
                await press(0);
                await expect(page.getByRole("tab", { name: "Stores" })).toHaveAttribute("aria-selected", "true");
                await press(4); await press(4);
            } else if (await action.getAttribute("data-filter")) {
                await press(0);
                await expect(action).toHaveAttribute("aria-pressed", "true");
                // Keep all three fixture entries reachable during this traversal.
                if (await action.getAttribute("data-filter") === "installed") {
                    await press(12); await press(0); await press(13);
                }
            } else {
                await press(0);
                await expect(page.getByRole("dialog")).toBeVisible();
                await press(1);
                await expect(action).toBeFocused();
            }
            visited.push(name + " / " + (await action.innerText()).trim());
        }
        await press(5);
    }
    return visited;
}

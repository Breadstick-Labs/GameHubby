import { test, expect } from "@playwright/test";
import { waitForArtwork } from "./artwork.js";
import { checkController } from "./controller.js";

test.beforeEach(async ({ page }) => {
    await page.goto("/");
    await expect(page.locator("[data-ready]")).toBeVisible();
});

test("pointer and keyboard reach the blades, actions and originating focus", async ({ page }, info) => {
    const outcomes = [];
    for (const mode of ["pointer", "keyboard"]) {
        await page.reload();
        await expect(page.locator("[data-ready]")).toBeVisible();
        await page.keyboard.press("Tab");
        for (const [i, name] of ["Home", "Library", "Stores", "Account"].entries()) {
            const tab = page.getByRole("tab", { name, exact: true });
            if (mode === "pointer") await tab.click();
            else if (i > 0) await page.keyboard.press("ArrowRight");
            await expect(tab).toBeFocused();
            const panel = page.getByRole("tabpanel", { name });
            const actions = await panel.getByRole("button").all();
            for (const action of actions) {
                const destination = await action.getAttribute("data-blade");
                const filter = await action.getAttribute("data-filter");
                if (mode === "keyboard") {
                    await page.keyboard.press("Tab");
                    await expect(action).toBeFocused();
                    await page.keyboard.press("Enter");
                } else await action.click();

                if (destination) {
                    await expect(page.getByRole("tab", { name: "Stores" })).toHaveAttribute("aria-selected", "true");
                    if (mode === "keyboard") {
                        await page.keyboard.press("Home");
                        await expect(page.getByRole("tab", { name: "Home" })).toBeFocused();
                    } else await tab.click();
                } else if (filter) {
                    await expect(action).toHaveAttribute("aria-pressed", "true");
                    if (filter === "installed") {
                        await expect(panel.getByRole("button", { name: /Harborlight/ })).toHaveCount(0);
                        if (mode === "keyboard") {
                            await page.keyboard.press("Shift+Tab"); await page.keyboard.press("Enter"); await page.keyboard.press("Tab");
                        } else await panel.getByRole("button", { name: "All games" }).click();
                    }
                } else {
                    await expect(page.getByRole("dialog")).toBeVisible();
                    if (mode === "keyboard") await page.keyboard.press("Escape");
                    else await page.getByRole("button", { name: "Back", exact: true }).click();
                    await expect(action).toBeFocused();
                }
                outcomes.push(mode + " / " + name + " / " + (await action.innerText()).trim());
            }
            // Return to the active tab using keyboard alone.
            if (mode === "keyboard") {
                for (let n = 0; n <= actions.length && !await tab.evaluate(el => el === document.activeElement); n++)
                    await page.keyboard.press("Shift+Tab");
                await expect(tab).toBeFocused();
            }
        }
    }
    await info.attach("input-and-focus", { body: outcomes.join("\n"), contentType: "text/plain" });
});

test("standard controller polling reaches all actions and restores focus", async ({ page }, info) => {
    const outcomes = await checkController(page);
    await info.attach("simulated-controller", { body: outcomes.join("\n"), contentType: "text/plain" });
});

test("desktop and enlarged phone layouts stay reachable", async ({ page }, info) => {
    await waitForArtwork(page);
    await info.attach("desktop-home", { body: await page.screenshot(), contentType: "image/png" });
    const tab = page.getByRole("tab", { name: "Library" });
    for (const width of [800, 799, 390]) {
        await page.setViewportSize({ width, height: 844 });
        await expect(page.getByRole("tab", { name: "Stores" })).toHaveCSS("writing-mode", width >= 800 ? "vertical-rl" : "horizontal-tb");
    }
    await tab.tap();
    await expect(tab).toHaveAttribute("aria-selected", "true");
    await page.locator(".track").evaluate(el => Promise.all(el.getAnimations().map(a => a.finished)));
    await info.attach("phone-library", { body: await page.screenshot(), contentType: "image/png" });
    await page.addStyleTag({ content: "html { font-size: 200% }" });
    for (const nav of await page.getByRole("tab").all()) {
        await nav.tap();
        const size = await nav.boundingBox();
        expect(Math.min(size.width, size.height)).toBeGreaterThanOrEqual(48);
        const panel = page.getByRole("tabpanel");
        await expect(panel).toHaveCount(1);
        expect(await panel.evaluate(el => el.scrollWidth - el.clientWidth)).toBeLessThanOrEqual(1);
        expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(390);
        const last = panel.getByRole("button").last();
        await last.scrollIntoViewIfNeeded();
        await expect(last).toBeInViewport();
        if (await nav.innerText() === "Library") {
            await last.tap();
            await expect(page.getByRole("dialog")).toBeVisible();
            await page.goBack();
            await expect(last).toBeFocused();
            const scroll = await panel.evaluate(el => el.scrollTop);
            expect(scroll).toBeGreaterThan(0);
            await page.getByRole("tab", { name: "Account" }).tap();
            await nav.tap();
            await expect(last).toBeFocused();
            expect(await panel.evaluate(el => el.scrollTop)).toBe(scroll);
            await page.locator(".track").evaluate(el => Promise.all(el.getAnimations().map(a => a.finished)));
            await info.attach("phone-library-200-percent", { body: await page.screenshot(), contentType: "image/png" });
        }
    }
});

test("measure easing, swipe takeover and instant reduced motion", async ({ page }, info) => {
    await page.setViewportSize({ width: 390, height: 844 });
    const measurement = await page.evaluate(async () => {
        const track = document.querySelector(".track");
        const frame = () => new Promise(resolve => requestAnimationFrame(resolve));
        const x = () => new DOMMatrixReadOnly(getComputedStyle(track).transform).m41;
        const ended = new Promise(resolve => track.addEventListener("transitionend", e => resolve(e.elapsedTime * 1000), { once: true }));
        const frames = [];
        const start = performance.now();
        document.querySelector("#tab-Library").click();
        while (performance.now() - start < 320) {
            await frame();
            frames.push({ ms: performance.now() - start, x: x() });
        }
        return { elapsedMs: await ended, frames };
    });
    expect(measurement.elapsedMs).toBeCloseTo(240, 0);
    expect(measurement.frames.some(f => f.x < -5 && f.x > -385)).toBeTruthy();
    await page.mouse.move(75, 460);
    await page.mouse.down();
    await page.mouse.move(260, 460, { steps: 5 });
    await page.mouse.up();
    // Reverse during the settling animation using actual pointer events.
    await page.mouse.down();
    const readX = () => page.locator(".track").evaluate(el => new DOMMatrixReadOnly(getComputedStyle(el).transform).m41);
    const before = await readX();
    await page.mouse.move(248, 460);
    const takeover = await readX();
    expect(before).toBeLessThan(-1);
    expect(Math.abs(takeover - before)).toBeLessThan(100);
    await page.mouse.move(70, 460, { steps: 5 });
    await page.mouse.up();
    await expect(page.getByRole("tab", { name: "Library" })).toHaveAttribute("aria-selected", "true");
    await page.emulateMedia({ reducedMotion: "reduce" });
    const reduced = await page.evaluate(() => {
        document.querySelector("#tab-Stores").click();
        const track = document.querySelector(".track");
        return { x: new DOMMatrixReadOnly(getComputedStyle(track).transform).m41, width: track.clientWidth, animations: track.getAnimations().length };
    });
    expect(reduced.animations).toBe(0);
    expect(reduced.x).toBe(-2 * reduced.width);
    await info.attach("motion", { body: JSON.stringify({ ...measurement, before, takeover, reduced }, null, 2), contentType: "application/json" });
});

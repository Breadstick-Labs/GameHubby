import { spawn, execFileSync } from "node:child_process";
import { mkdtemp, mkdir, rm, writeFile } from "node:fs/promises";
import { createServer } from "node:net";
import { tmpdir } from "node:os";
import { join, dirname, resolve } from "node:path";
import { chromium, expect } from "@playwright/test";
import { waitForArtwork } from "./artwork.js";
import { checkController } from "./controller.js";

const exe = resolve(process.argv[2]);
const output = resolve("test-results", "windows-webview");
await mkdir(output, { recursive: true });
const userData = await mkdtemp(join(tmpdir(), "gamehubby-webview-"));
const probe = createServer();
await new Promise(resolve => probe.listen(0, "127.0.0.1", resolve));
const port = probe.address().port;
await new Promise(resolve => probe.close(resolve));
const app = spawn(exe, [], {
    cwd: dirname(exe),
    windowsHide: true,
    env: { ...process.env, WEBVIEW2_USER_DATA_FOLDER: userData,
        WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: "--remote-debugging-port=" + port }
});
let browser;
try {
    app.on("error", error => { console.error(error); });
    await expect.poll(async () => {
        if (app.exitCode !== null) return "client exited " + app.exitCode;
        try { return (await fetch("http://127.0.0.1:" + port + "/json/version")).status; }
        catch { return "starting"; }
    }, { timeout: 90000 }).toBe(200);
    browser = await chromium.connectOverCDP("http://127.0.0.1:" + port);
    const context = browser.contexts()[0];
    await expect.poll(() => context.pages().length).toBeGreaterThan(0);
    const page = context.pages()[0];
    page.on("pageerror", error => console.error(error));
    await expect(page.locator("[data-ready]")).toBeVisible({ timeout: 45000 });
    const hardwareCount = await page.evaluate(() => [...navigator.getGamepads()].filter(Boolean).length);
    await waitForArtwork(page);
    await page.screenshot({ path: join(output, "home.png") });
    const actions = await checkController(page);
    const proof = { commit: process.env.GITHUB_SHA, host: "MAUI Windows / WebView2",
        userAgent: await page.evaluate(() => navigator.userAgent), exposedHardwareBeforeSimulation: hardwareCount,
        input: "simulated standard gamepad readings", actions };
    await writeFile(join(output, "controller.json"), JSON.stringify(proof, null, 2));
    console.log(proof);
} catch (error) {
    // Capture startup dialogs while the app is still alive on the hosted desktop.
    const processInfo = execFileSync("powershell.exe", ["-NoProfile", "-Command",
        "Get-Process GameHubby.Client,msedgewebview2 -ErrorAction SilentlyContinue | Select-Object Id,ProcessName,MainWindowTitle,Responding,SessionId | Format-Table | Out-String; exit 0"
    ], { encoding: "utf8", windowsHide: true });
    console.error(processInfo);
    await writeFile(join(output, "startup.txt"), processInfo + "\n" + String(error));
    throw error;
} finally {
    await browser?.close();
    if (app.exitCode === null) app.kill();
    await rm(userData, { recursive: true, force: true, maxRetries: 5, retryDelay: 500 }).catch(console.warn);
}

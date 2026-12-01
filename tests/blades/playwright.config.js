import { defineConfig } from "@playwright/test";

export default defineConfig({
    testMatch: "*.spec.js",
    workers: 1,
    timeout: 120000,
    reporter: [["list"], ["html", { open: "never" }]],
    use: {
        baseURL: "http://127.0.0.1:5272",
        channel: process.env.BLADE_BROWSER || undefined,
        viewport: { width: 1280, height: 800 },
        hasTouch: true,
        trace: "on"
    },
    webServer: {
        command: "dotnet run --no-launch-profile --project ../GameHubby.Dashboard.Host --urls http://127.0.0.1:5272",
        url: "http://127.0.0.1:5272",
        timeout: 180000
    }
});

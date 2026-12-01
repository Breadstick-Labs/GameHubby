import { readFile } from "node:fs/promises";
import { expect } from "@playwright/test";

export async function checkController(page) {
    const source = await readFile(new URL("./controller-probe.js", import.meta.url), "utf8");
    const result = await page.evaluate(source);
    expect(result.actions).toHaveLength(12);
    return result.actions;
}

export async function waitForArtwork(page) {
    await page.evaluate(async () => {
        const paths = [...document.querySelectorAll(".entry img")].map(image => image.src);
        paths.push(new URL("_content/GameHubby.Dashboard/art/orbit-feature.jpg", document.baseURI).href);
        await Promise.all(paths.map(async path => {
            const image = new Image();
            image.src = path;
            await image.decode();
        }));
        await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
    });
}

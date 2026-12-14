import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { resolve } from "node:path";

const require = createRequire(resolve(process.env.MOON_BROWSER_TOOLS, "package.json"));
const { chromium } = require("playwright");
const browser = await chromium.launch({ headless: true });
const base = process.env.MOON_TEST_URL || "http://127.0.0.1:4173";
try {
  for (const viewport of [{ width: 1600, height: 900 }, { width: 390, height: 844 }]) {
    const page = await browser.newPage({ viewport });
    try {
      await page.route("**/api/**", route => route.fulfill({ status: 503, body: "" }));
      await page.route("https://mahcsr.ir/**", route => route.abort());
      await page.goto(base + "/", { waitUntil: "domcontentloaded" });
      const frame = page.locator(".mah-mobile-hero-media");
      const copy = page.locator(".mah-hero-cover-copy");
      await frame.waitFor({ state: "visible" });
      await copy.waitFor({ state: "visible" });
      const measured = await frame.evaluate(el => {
        const rect = el.getBoundingClientRect();
        const style = getComputedStyle(el);
        return { width: rect.width, height: rect.height, background: style.backgroundImage, size: style.backgroundSize };
      });
      assert.match(measured.background, /landing\.webp/);
      assert.equal(measured.size, "cover");
      assert.ok(Math.abs(measured.width / measured.height - 16 / 9) < 0.03, `hero aspect ratio ${viewport.width}`);
      const title = await copy.locator(".mah-hero-cover-title").innerText();
      assert.equal(title.replace(/\s+/g, " ").trim(), "با ماه، فرصت‌های تازه برای رشد می‌سازیم");
      assert.equal(await copy.locator(".mah-hero-cover-subtitle").innerText(), "مسئولیت اجتماعی هوشمند");
      console.log(`Mah billboard cover: ${viewport.width}x${viewport.height}`);
    } finally {
      await page.close();
    }
  }
} finally {
  await browser.close();
}
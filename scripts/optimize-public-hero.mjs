import { readFileSync, copyFileSync, statSync, mkdirSync } from "node:fs";
import { dirname } from "node:path";
import assert from "node:assert/strict";
import vm from "node:vm";
import { createHash } from "node:crypto";

// Preserve the exact approved WebP bytes in both development and production.
const version = "landing-b45dda16.webp";
const source = "public/assets/mah-hero/" + version;
const target = "dist/assets/mah-hero/" + version;
const bytes = readFileSync(source);
assert.equal(bytes.subarray(0, 4).toString(), "RIFF");
assert.equal(bytes.subarray(8, 12).toString(), "WEBP");
const gitBlob = createHash("sha1").update("blob " + bytes.length + "\0").update(bytes).digest("hex");
assert.equal(gitBlob, "b45dda1682a7217a4ce044f62f9e09f884951e0d", "Approved cover blob drift");
mkdirSync(dirname(target), { recursive: true });
copyFileSync(source, target);
copyFileSync(source, "dist/assets/mah-hero/landing.webp");
const html = readFileSync("dist/index.html", "utf8");
const script = html.match(/<script>\s*\/\/ Start only the current route's hero request[\s\S]*?<\/script>/);
assert.ok(script, "Route-specific preload script missing");
const expected = new Map([
  ["/", "landing"], ["/startups", "startups"], ["/for-startups", "startups"],
  ["/companies", "companies"], ["/for-companies", "companies"], ["/about/", "about"],
  ["/panel/company", null], ["/news", null], ["/constructor", null]
]);
for (const [pathname, hero] of expected) {
  const links = [];
  vm.runInNewContext(script[0].replace(/^<script>|<\/script>$/g, ""), {
    location: { pathname },
    document: {
      createElement: () => ({ setAttribute(name, value) { this[name] = value; } }),
      head: { appendChild: link => links.push(link) }
    }
  });
  assert.equal(links.length, hero ? 1 : 0, pathname);
  if (hero) {
    assert.equal(links[0].href, "/assets/mah-hero/" + (hero === "landing" ? version : hero + ".webp"));
    assert.equal(links[0].rel, "preload");
    assert.equal(links[0].as, "image");
    assert.equal(links[0].fetchpriority, "high");
    assert.ok(statSync("dist" + links[0].href).size > 0);
  }
}
console.log("Approved hero WebP verified:", gitBlob, bytes.length);

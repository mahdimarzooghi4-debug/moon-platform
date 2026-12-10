import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { createHash } from "node:crypto";
import ts from "typescript";

const source = await readFile(new URL("../src/auth/oidc.ts", import.meta.url), "utf8");
const js = ts.transpileModule(source.replace("import.meta.env", "({})"), {
  compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ES2022 },
}).outputText;
const auth = await import("data:text/javascript;base64," + Buffer.from(js).toString("base64"));
assert.equal(auth.toPersianLoginDigits("0123456789"),"۰۱۲۳۴۵۶۷۸۹");
assert.equal(auth.toPersianLoginDigits("٠١٢٣٤٥٦٧٨٩"),"۰۱۲۳۴۵۶۷۸۹");
assert.equal(auth.toPersianLoginDigits("۰۹1٢- x"),"۰۹۱۲- x");
assert.equal(auth.toPersianLoginDigits("۰۹۱۲"),"۰۹۱۲");
assert.equal(auth.normalizeIranMobile(auth.toPersianLoginDigits("09120000000")),"09120000000");
assert.equal(auth.isValidIranMobile(auth.toPersianLoginDigits("09120000000")),true);
assert.equal(auth.isValidIranMobile(auth.toPersianLoginDigits("0912000000x")),false);
const storage = new Map();
globalThis.sessionStorage = { setItem: (k,v) => storage.set(k,v), getItem: k => storage.get(k) ?? null, removeItem: k => storage.delete(k) };
let destination;
globalThis.window = { location: { origin: "https://mahcsr.ir", assign: v => { destination=v; } } };
for (const accountType of ["company","startup","internal"]) {
  await auth.beginLogin({accountType,mobile:"۰۹۱۲۰۰۰۰۰۰۰",returnTo:"/panel/startup/projects"});
  const url=new URL(destination);
  const q=url.searchParams;
  const pending=JSON.parse(storage.get("moon.auth.pending"));
  assert.equal(url.pathname,"/realms/moon/protocol/openid-connect/auth");
  assert.equal(q.get("login_hint"),"09120000000");
  assert.equal(q.get("response_type"),"code");
  assert.equal(q.get("prompt"),"login");
  assert.equal(q.get("code_challenge_method"),"S256");
  assert.equal(q.get("code_challenge"),createHash("sha256").update(pending.verifier).digest("base64url"));
  assert.equal(q.get("state"),pending.state);
  assert.equal(q.get("nonce"),pending.nonce);
  assert.equal(q.get("redirect_uri"),"https://mahcsr.ir/auth/callback");
  assert.equal(q.has("role"),false);
  assert.equal(q.has("otp"),false);
  assert.equal(pending.accountType,accountType);
}
await assert.rejects(auth.beginLogin({accountType:"internal",mobile:"invalid"}),/invalid_mobile/);
for(const v of ["https://evil.example/panel/admin","//evil.example/panel/admin","/panel/unknown","/panel/startup/../../auth","/panel/startup/%2e%2e/admin","/panel/startup\\evil","/panel/startup#fragment"]) {
  assert.equal(auth.safePanelReturnTo(v),undefined,v);
}
assert.equal(auth.safePanelReturnTo("/panel/startup/projects?q=1"),"/panel/startup/projects?q=1");
assert.equal(auth.canAccessPanelPath(["startup"],"/panel/admin"),false);
assert.equal(auth.canAccessPanelPath(["auditor"],"/panel/admin"),false);
assert.equal(auth.canAccessPanelPath(["startup"],"/panel/unknown"),false);
for(const [role,panel] of Object.entries({company:"company",startup:"startup",system_admin:"admin",product_owner:"creative-house",evaluator:"creative-house",finance:"fund-manager",supervisor:"emdad"})) {
  assert.equal(auth.defaultPanelForRoles([role]),"/panel/"+panel);
  assert.equal(auth.canAccessPanelPath([role],"/panel/"+panel),true);
}
console.log("Moon OIDC entry and existing role routing tests passed");

 // These fixture tokens test callback claim guards only, not cryptographic validation.
const token = (payload) => "fixture." + Buffer.from(JSON.stringify(payload)).toString("base64url") + ".fixture";
async function callbackScenario(change, expectedError) {
  auth.clearSession();
  await auth.beginLogin({accountType:"internal",mobile:"09120000000"});
  const pending = JSON.parse(storage.get("moon.auth.pending"));
  const claims = {sub:"fixture-subject",nonce:pending.nonce};
  const response = {access_token:token({sub:"fixture-subject",exp:Math.floor(Date.now()/1000)+300}),id_token:token(claims)};
  change(response, claims);
  globalThis.fetch = async () => new Response(JSON.stringify(response), {status:200});
  const callback = "?code=fixture-code&state=" + pending.state;
  if (expectedError) {
    await assert.rejects(auth.completeLogin(callback), expectedError);
    assert.equal(storage.has("moon.auth.session"),false);
  } else {
    const result = await auth.completeLogin(callback);
    assert.equal(result.session.subject,"fixture-subject");
    assert.equal(storage.has("moon.auth.pending"),false);
  }
}
await callbackScenario(() => {},null);
await callbackScenario(r => delete r.id_token,/missing_token/);
await callbackScenario((r,c) => { delete c.nonce; r.id_token=token(c); },/invalid_nonce/);
await callbackScenario((r,c) => { c.nonce="wrong"; r.id_token=token(c); },/invalid_nonce/);
await callbackScenario((r,c) => { c.sub="different"; r.id_token=token(c); },/invalid_subject/);
await callbackScenario(r => { r.access_token=token({}); },/invalid_subject/);
console.log("Moon callback rejects absent/mismatched nonce and subject");

// Display conversion must preserve leading zero, separators, and cursor selection.
{
  let selection;
  const input = { value: "012٣۴5", selectionStart: 2, selectionEnd: 4, selectionDirection: "backward", setSelectionRange(...args) { selection = args; } };
  assert.equal(auth.localizePersianNumericInput(input), "۰۱۲۳۴۵");
  assert.equal(input.value, "۰۱۲۳۴۵");
  assert.deepEqual(selection, [2, 4, "backward"]);
  assert.equal(auth.normalizeIranMobile("۰۹۱۲۳۴۵۶۷۸۹"), "09123456789");
}

// Mehrad has one exact post-login return route; it is not a panel role or an open redirect.
assert.equal(auth.safeAuthReturnTo("/mehrad/confirm"),"/mehrad/confirm");
assert.equal(auth.safePanelReturnTo("/mehrad/confirm"),undefined);
for (const value of ["/mehrad/confirm?next=evil","/mehrad/confirm#x","/mehrad/confirm/","//evil.example/mehrad/confirm","https://mahcsr.ir/mehrad/confirm"]) assert.equal(auth.safeAuthReturnTo(value),undefined,value);
await auth.beginLogin({accountType:"internal",mobile:"09120000000",returnTo:"/mehrad/confirm"});
assert.equal(JSON.parse(storage.get("moon.auth.pending")).returnTo,"/mehrad/confirm");

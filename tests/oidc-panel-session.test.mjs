import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import ts from "typescript";

const source = readFileSync(new URL("../src/auth/oidc.ts", import.meta.url), "utf8");
const js = ts.transpileModule(source.replace("import.meta.env", "({})"), {
  compilerOptions: { module: ts.ModuleKind.ESNext, target: ts.ScriptTarget.ES2022 },
}).outputText;
const auth = await import("data:text/javascript;base64," + Buffer.from(js).toString("base64"));
const key = "moon.auth.session";
const settle = () => new Promise(resolve => setImmediate(resolve));
const token = payload => "fixture." + Buffer.from(JSON.stringify(payload)).toString("base64url") + ".fixture";

test("visible panel maintenance renews near expiry, preserves roles, and stops on cleanup", async () => {
  const values = new Map();
  globalThis.sessionStorage = {getItem:k=>values.get(k)??null,setItem:(k,v)=>values.set(k,v),removeItem:k=>values.delete(k)};
  const doc = new EventTarget();
  doc.visibilityState = "visible";
  globalThis.document = doc;
  const win = new EventTarget();
  let tick;
  let cleared = false;
  win.setInterval = fn => { tick=fn; return 42; };
  win.clearInterval = id => { assert.equal(id,42); cleared=true; };
  globalThis.window = win;
  const seed = ms => values.set(key, JSON.stringify({
    accessToken:"fixture-old",refreshToken:"fixture-refresh",subject:"fixture-subject",
    roles:["startup"],panelRoles:["startup"],expiresAt:Date.now()+ms,
  }));
  seed(300_000);
  let requests=0,ended=0;
  globalThis.fetch=async (_url, init)=>{
    requests++;
    assert.equal(init.body.get("grant_type"),"refresh_token");
    assert.equal(init.body.get("refresh_token"),"fixture-refresh");
    return new Response(JSON.stringify({
      access_token:token({sub:"fixture-subject",exp:Math.floor(Date.now()/1000)+300,roles:["startup"]}),
      refresh_token:"fixture-new-refresh",
    }),{status:200});
  };
  const stop=auth.maintainPanelSession(()=>ended++);
  await settle();
  assert.equal(requests,0);
  seed(40_000);
  doc.visibilityState="hidden";
  tick(); await settle(); assert.equal(requests,0);
  doc.visibilityState="visible";
  doc.dispatchEvent(new Event("visibilitychange"));
  win.dispatchEvent(new Event("focus"));
  await settle();
  assert.equal(requests,1);
  assert.equal(JSON.parse(values.get(key)).refreshToken,"fixture-new-refresh");
  assert.deepEqual(JSON.parse(values.get(key)).panelRoles,["startup"]);
  // A transient failure does not erase the session or trigger navigation.
  seed(-1000);
  globalThis.fetch=async()=>{requests++;return new Response("",{status:503});};
  tick();await settle();assert.equal(ended,0);assert.ok(values.has(key));
  // An authoritative invalid grant ends the session rather than bypassing Keycloak.
  globalThis.fetch=async()=>{requests++;return new Response(JSON.stringify({error:"invalid_grant"}),{status:400});};
  tick();await settle();assert.equal(ended,1);assert.equal(values.has(key),false);
  stop();assert.equal(cleared,true);
  const count=requests;seed(40_000);tick();win.dispatchEvent(new Event("focus"));await settle();assert.equal(requests,count);
});

test("realm import policy has bounded online sessions; no access-token extension",()=>{
  for(const name of ["moon-realm.json","moon-realm-production.json"]){
    const realm=JSON.parse(readFileSync(new URL("../backend/keycloak/"+name,import.meta.url),"utf8"));
    assert.equal(realm.ssoSessionIdleTimeout,86400);
    assert.equal(realm.ssoSessionMaxLifespan,2592000);
    assert.equal(realm.clientSessionIdleTimeout,0);
    assert.equal(realm.clientSessionMaxLifespan,0);
    assert.equal(realm.accessTokenLifespan,undefined);
  }
});

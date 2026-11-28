import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { resolve } from "node:path";

const require = createRequire(resolve(process.env.MOON_BROWSER_TOOLS, "package.json"));
const { chromium } = require("playwright");
const base = "http://127.0.0.1:4174";
const panels = [
  ["internal", "/panel/admin", "/panel/admin/company-applications", ".admin-sidebar", ".admin-brand"],
  ["internal", "/panel/creative-house", "/panel/creative-house/project-evaluations", '[data-name="colored-sidebar"]', '[data-name="brand-logo"]'],
  ["startup", "/panel/startup", "/panel/startup/projects", ".startup-sidebar", ".startup-brand"],
  ["company", "/panel/company", "/panel/company/projects", ".company-sidebar", ".company-brand"],
  ["internal", "/panel/emdad", "/panel/emdad/payment-history", ".moon-organization-sidebar", ".moon-organization-brand"],
];
const browser = await chromium.launch({headless:true});
try {
  for (const width of [1440, 390]) {
    const gap = width < 768 ? 16 : 24;
    for (const [account, home, nested, sidebar, brand] of panels) {
      for (const path of [home,nested]) {
        const page = await browser.newPage({viewport:{width,height:900}});
        try {
          // Existing dev-only preview. No production credentials or API operations.
          await page.addInitScript(role => sessionStorage.setItem("moon.auth.dev-panel-preview",role),account);
          await page.route("**/*", route => {
            const url = new URL(route.request().url());
            if (url.origin !== base) return route.abort();
            if (url.pathname.startsWith("/api/")) return route.fulfill({status:503,body:""});
            return route.continue();
          });
          await page.goto(base+path,{waitUntil:"domcontentloaded"});
          const side=page.locator(sidebar).first();
          const box=side.locator(brand).first();
          await box.waitFor({state:"visible"});
          await page.evaluate(()=>document.fonts.ready);
          const geometry=await box.evaluate(el=>{
            const image=el.querySelector("img");
            const rect=n=>{const r=n.getBoundingClientRect();return {x:r.x,y:r.y,w:r.width,h:r.height};};
            return {brand:rect(el),image:rect(image),top:el.closest(".admin-sidebar,.company-sidebar,.startup-sidebar,.moon-organization-sidebar,[data-name='colored-sidebar']").getBoundingClientRect().top,padding:getComputedStyle(document.querySelector("#app")).paddingBlockStart};
          });
          assert.equal(geometry.padding,gap+"px",path+" one top gap");
          assert.ok(geometry.top >= gap-1,path+" sidebar starts below viewport edge");
          const {brand:b,image:i}=geometry;
          assert.ok(i.w>0 && i.h>0,path+" visible logo geometry");
          assert.ok(Math.abs(b.x+b.w/2-i.x-i.w/2)<=2,path+" logo centered horizontally "+JSON.stringify(geometry));
          assert.ok(Math.abs(b.y+b.h/2-i.y-i.h/2)<=2,path+" logo centered vertically");
          if(path.startsWith("/panel/emdad")) {
            assert.ok(new URL(page.url()).pathname.startsWith("/panel/organization"),path+" legacy route redirected");
            assert.ok(Math.abs(geometry.top-gap)<=1,path+" organization has one gap, not doubled");
          }
          console.log("Panel layout:",path,width);
        } finally {await page.close();}
      }
    }
  }
  const page=await browser.newPage({viewport:{width:390,height:900}});
  try {
    await page.route("**/*",route=>{
      const url=new URL(route.request().url());
      if(url.origin!==base)return route.abort();
      if(url.pathname.startsWith("/api/"))return route.fulfill({status:503,body:""});
      return route.continue();
    });
    await page.goto(base+"/auth",{waitUntil:"domcontentloaded"});
    await page.locator(".mah-auth-entry").waitFor({state:"visible"});
    assert.equal(await page.locator("#app").evaluate(el=>getComputedStyle(el).paddingBlockStart),"0px","auth unaffected");
  } finally {await page.close();}

  // Mock-only authorization regression, no dev preview and no live identity provider.
  const authPage=await browser.newPage({viewport:{width:1440,height:900}});
  try {
    let deny=false;
    let blockedRequest;
    let release;
    const pending=new Promise(resolve=>{release=resolve;});
    await authPage.addInitScript(()=>{
      sessionStorage.setItem("moon.auth.session",JSON.stringify({accessToken:"fixture-token",expiresAt:Date.now()+600000,roles:["company"]}));
    });
    const identity={userId:"fixture-user",externalSubject:"fixture",isActive:true,identityRoles:[],memberships:[{membershipId:"fixture-membership",organizationId:"fixture-company",organizationName:"Fixture company",organizationType:"company",roleCode:"company",roleName:"Company"}]};
    await authPage.route("**/*",async route=>{
      const url=new URL(route.request().url());
      if(url.pathname==="/api/v1/me"){
        if(deny){blockedRequest=true;await pending;return route.fulfill({json:{...identity,isActive:false}});}
        return route.fulfill({json:identity});
      }
      if(url.pathname==="/api/v1/public/projects")return route.fulfill({json:[]});
      if(url.origin!==base)return route.abort();
      if(url.pathname.startsWith("/api/"))return route.fulfill({status:503,body:""});
      return route.continue();
    });
    await authPage.goto(base+"/panel/company",{waitUntil:"domcontentloaded"});
    await authPage.getByText("Fixture company",{exact:true}).first().waitFor({state:"visible"});
    deny=true;
    await authPage.locator('.company-nav a[href="/panel/company/projects"]').click();
    await authPage.waitForURL("**/panel/company/projects");
    await authPage.getByText("در حال بررسی دسترسی امن...",{exact:true}).waitFor({state:"visible"});
    assert.equal(await authPage.locator(".company-panel-shell").count(),0,"prior authorization cannot mount a new protected route");
    for(let attempt=0;!blockedRequest&&attempt<50;attempt++)await new Promise(resolve=>setTimeout(resolve,20));
    assert.ok(blockedRequest,"navigation requested fresh identity");
    release();
    await authPage.waitForURL("**/auth?error=forbidden");
    assert.equal(await authPage.locator(".company-panel-shell").count(),0,"revoked account cannot render company workspace");
  } finally {await authPage.close();}

} finally {await browser.close();}

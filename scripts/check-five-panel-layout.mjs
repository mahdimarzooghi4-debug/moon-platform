import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { resolve } from "node:path";
import { captureResponsiveEvidence } from "./responsive-evidence.mjs";

const require = createRequire(resolve(process.env.MOON_BROWSER_TOOLS, "package.json"));
const { chromium } = require("playwright");
const base = "http://127.0.0.1:4174";
const panels = [
  ["internal", "/panel/admin", "/panel/admin/company-applications", ".admin-shared-sidebar", '[data-name="brand-logo"]'],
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
      for (const path of account === "company" ? [home, nested, home + "/participations", home + "/reports", home + "/certificates", home + "/account"] : [home,nested]) {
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
          const logout=side.getByRole("button",{name:"خروج از سیستم",exact:true});
          assert.equal(await logout.count(),1,path+" one shared logout button");
          assert.equal(await logout.locator("img,svg,i,span").count(),0,path+" no logout icon");
          assert.equal(await logout.evaluate(el=>el.classList.contains("moon-panel-logout")),true,path+" uses shared component");
          const logoutStyle=await logout.evaluate(el=>{const s=getComputedStyle(el);return {height:s.height,radius:s.borderRadius,color:s.color,fontSize:s.fontSize,weight:s.fontWeight,justify:s.justifyContent,background:s.backgroundImage,width:el.getBoundingClientRect().width};});
          assert.equal(logoutStyle.height,"44px",path+" logout height");
          assert.equal(logoutStyle.radius,"10px",path+" logout radius");
          assert.equal(logoutStyle.color,"rgb(255, 255, 255)",path+" logout text color");
          assert.equal(logoutStyle.fontSize,"13px");
          assert.equal(logoutStyle.weight,"700");
          assert.equal(logoutStyle.justify,"center");
          assert.match(logoutStyle.background,/linear-gradient/);
          assert.ok(logoutStyle.width>0);
          const {brand:b,image:i}=geometry;
          assert.ok(i.w>0 && i.h>0,path+" visible logo geometry");
          assert.ok(Math.abs(b.x+b.w/2-i.x-i.w/2)<=2,path+" logo centered horizontally "+JSON.stringify(geometry));
          assert.ok(Math.abs(b.y+b.h/2-i.y-i.h/2)<=2,path+" logo centered vertically");
          if(path.startsWith("/panel/emdad")) {
            assert.ok(new URL(page.url()).pathname.startsWith("/panel/organization"),path+" legacy route redirected");
            assert.ok(Math.abs(geometry.top-gap)<=1,path+" organization has one gap, not doubled");
          }
          if (account === "company") {
            assert.deepEqual(await side.locator("nav a").allTextContents(), ["داشبورد", "پروژه‌ها", "مشارکت‌های شرکت", "گزارش مالی", "گواهی مالیاتی", "تنظیمات"]);
            assert.equal(await side.locator("nav a img").count(), 6);
            assert.equal(await side.locator("nav a[aria-current=page]").getAttribute("href"), path);
            const icons = await side.locator("nav a img").evaluateAll(images => Promise.all(images.map(async img => { try { await img.decode(); return img.naturalWidth > 0; } catch { return false; } })));
            assert.ok(icons.every(Boolean), path + " all navigation icons load");
            assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 2), path + " no horizontal overflow");
          }
          await captureResponsiveEvidence(page,"panels","shell-preview",path);
          console.log("Panel layout:",path,width);
        } finally {await page.close();}
      }
    }
  }
  // Startup list with an authorized, read-only empty fixture; no real project creation.
  for(const width of [320,360,390,430,768,1024,1440]){
    const page=await browser.newPage({viewport:{width,height:900}});
    const id="00000000-0000-0000-0000-000000000301";
    const project={projectId:id,organizationId:"fixture-startup",status:"draft",currentVersionNumber:1,createdAtUtc:"2026-12-01T04:30:00Z",versions:[{versionId:"00000000-0000-0000-0000-000000000302",versionNumber:1,title:"طرح آزمایشی ریسپانسیو",description:"شرح آزمایشی",isLocked:false,createdAtUtc:"2026-12-01T04:30:00Z",proposalData:{planSchemaVersion:2,scheduleReferenceDate:"2026-12-01",steps:{"1":{"عنوان پروژه":["طرح آزمایشی ریسپانسیو"],"مسئله مشخص":["شرح آزمایشی"]},"2":{"راهکار اجرایی":["راهکار آزمایشی"],"تاریخ شروع":["0"],"تاریخ پایان":["7"]}}}}]};
    let writes=0,populated=false,denied=false;
    const longText="شرح آزمایشی "+"متن‌بلندبدون‌فاصله".repeat(16);
    const version=project.versions[0];
    const lifecycle={projectId:id,title:version.title,status:"draft",fundingStatus:"not_closed",receivingOrganization:null,startedAtUtc:null,stoppedAtUtc:null,completedAtUtc:null,publicationStatus:"not_queued",reports:[{stage:1,status:"SUBMITTED",revision:1,reportId:"fixture-report",canSubmit:false,canApprove:false,canReject:false,stageTerms:{deliverable:longText,indicator:"شاخص آزمایشی",targetAndUnit:"۱۰ نفر",measurementMethod:"شمارش"},history:[{revision:1,status:"SUBMITTED"}]}]};
    try{
      await page.addInitScript(()=>{sessionStorage.setItem("moon.auth.dev-panel-preview","startup");sessionStorage.setItem("moon.auth.session",JSON.stringify({accessToken:"fixture-startup-token",expiresAt:Date.now()+600000,roles:["startup"]}));});
      await page.route("**/*",route=>{
        const url=new URL(route.request().url());if(url.origin!==base)return route.abort();
        if(url.pathname==="/api/v1/me")return route.fulfill({json:{userId:"fixture-startup-user",externalSubject:"fixture",isActive:true,identityRoles:["startup"],memberships:[{membershipId:"fixture-membership",organizationId:"fixture-startup",organizationName:"استارتاپ آزمایشی",organizationType:"startup",roleCode:"startup",roleName:"Startup"}]}});
        // The shared API client prefixes relative paths with its configured base.
        // Local preview defaults to /api/v1; deployed builds may use an origin base.
        // Mock only the exact organization-scoped GET for these two configurations.
        if(["/api/v1/projects/organization/fixture-startup","/api/v1/api/v1/projects/organization/fixture-startup"].includes(url.pathname)){
          assert.equal(route.request().method(),"GET");
          assert.equal(route.request().headers().authorization,"Bearer fixture-startup-token");
          return route.fulfill({json:populated?[project]:[]});
        }
        if(url.pathname.startsWith("/api/")&&route.request().method()!=="GET"){writes++;return route.fulfill({status:503,body:""});}
        if(["/api/v1/projects/"+id,"/api/v1/api/v1/projects/"+id].includes(url.pathname)){
          assert.equal(route.request().headers().authorization,"Bearer fixture-startup-token");
          return denied?route.fulfill({status:403,body:""}):route.fulfill({json:project});
        }
        const api=url.pathname.replace(/^\/api\/v1\/api\/v1\//,"/api/v1/");
        const mocks={
          ["/api/v1/startup-panel/projects/"+id+"/lifecycle"]:lifecycle,
          ["/api/v1/startup-panel/projects/"+id+"/finance"]:{status:"recorded",organizationName:"سازمان آزمایشی",feeToman:"123456789",receiptsRial:"1234567890",payoutsRial:"123456789",corrections:[{kind:"RECEIPT",originalRial:"1234567890",correctedRial:"1234567899"}]},
          "/api/v1/startup-panel/profile":{name:"استارتاپ آزمایشی",contactName:"نماینده آزمایشی",email:"fixture@example.invalid",description:longText,product:"محصول آزمایشی",hasPitchDeck:false,hasLegalDocument:false,hasIdentityDocument:false},
          "/api/v1/startup-panel/organizations/fixture-startup/sheba":{lastFour:"1234"}
        };
        if(Object.hasOwn(mocks,api)){assert.equal(route.request().headers().authorization,"Bearer fixture-startup-token");return route.fulfill({json:mocks[api]});}
        if(url.pathname.startsWith("/api/"))return route.fulfill({status:503,body:""});return route.continue();
      });
      await page.goto(base+"/panel/startup/projects",{waitUntil:"domcontentloaded"});
      await page.getByText("هنوز پروژه‌ای ثبت نکرده‌اید",{exact:true}).waitFor();
      const filters=page.locator(".startup-filters");
      if(width<=768){
        const fields=await filters.locator("input,select").evaluateAll(nodes=>nodes.map(el=>{const r=el.getBoundingClientRect();return {w:r.width,h:r.height,left:r.left,right:r.right,font:parseFloat(getComputedStyle(el).fontSize)};}));
        assert.ok(fields.length===2&&fields.every(r=>r.w>=44&&r.h>=44&&r.font>=16&&r.left>=-1&&r.right<=width+1),"startup mobile filters "+width);
      }
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"startup list bounds "+width);
      await captureResponsiveEvidence(page,"panels","startup-list",new URL(page.url()).pathname);
      // Resume an authorized synthetic draft; exercise all four existing route entry points.
      for(const [index,suffix] of ["","/step-2","/step-3","/step-4"].entries()){
        await page.goto(base+"/panel/startup/projects/new"+suffix+"?projectId="+id,{waitUntil:"domcontentloaded"});
        const editor=page.locator(".startup-editor");
        await editor.getByRole("heading",{name:"ویرایش پیش‌نویس",exact:true}).waitFor();
        const stepper=editor.locator(".startup-editor-stepper");
        assert.equal(await stepper.locator("button[aria-current=step]").count(),1);
        assert.equal(await stepper.locator("button").nth(index).getAttribute("aria-current"),"step");
        await editor.locator(".startup-editor-fields").waitFor();
        if(index===0)assert.equal(await editor.getByLabel("عنوان پروژه",{exact:true}).inputValue(),project.versions[0].title);
        if(index===1){
          const trigger=editor.getByRole("button",{name:/^تاریخ شروع،/});
          await trigger.click();
          const calendar=editor.locator(".startup-date-calendar");await calendar.waitFor();
          assert.ok(await calendar.evaluate(el=>{const r=el.getBoundingClientRect();return r.left>=-1&&r.right<=innerWidth+1;}),"startup calendar bounds "+width);
          await trigger.press("Escape");await calendar.waitFor({state:"hidden"});
          await editor.getByRole("button",{name:"افزودن مرحله",exact:true}).click();
          assert.equal(await editor.locator(".startup-editor-rows .startup-editor-row").count(),2);
          await editor.getByRole("button",{name:"حذف مرحله",exact:true}).last().click();
          assert.equal(await editor.locator(".startup-editor-rows .startup-editor-row").count(),1);
        }
        if(index===3){
          await editor.getByRole("heading",{name:"پیش‌نمایش اطلاعات عمومی",exact:true}).waitFor();
          assert.equal(await editor.locator('input[type=file]:visible').count(),1);
        }
        if(width<=768){
          const fields=await editor.locator(".startup-editor-field input:visible,.startup-editor-field textarea:visible,.startup-date-trigger:visible").evaluateAll(nodes=>nodes.map(el=>{const r=el.getBoundingClientRect();return {w:r.width,h:r.height,left:r.left,right:r.right};}));
          assert.ok(fields.length>0&&fields.every(r=>r.w>=44&&r.h>=44&&r.left>=-1&&r.right<=width+1),"startup editor fields "+width+" step "+(index+1));
        }
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"startup editor bounds "+width+" step "+(index+1));
        await captureResponsiveEvidence(page,"panels","startup-editor-step-"+(index+1),new URL(page.url()).pathname);
      }
      populated=true;
      version.description=longText;
      version.proposalData.steps["2"]["عنوان فاز"]=[longText];
      version.proposalData.steps["3"]={"عنوان شاخص":[longText],"مقدار هدف":["10"],"واحد سنجش":["نفر"],"روش سنجش":[longText]};
      const root="/panel/startup";
      const go=path=>page.goto(base+root+path,{waitUntil:"domcontentloaded"});
      const bounds=async(label,selector)=>{
        if(width>768)return;
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),label+" document bounds "+width);
        if(selector){const nodes=page.locator(selector);assert.ok(await nodes.count()>0,label+" has content");assert.ok(await nodes.evaluateAll(els=>els.every(el=>{const r=el.getBoundingClientRect();return r.width>0&&r.left>=-1&&r.right<=innerWidth+1;})),label+" content bounds "+width);}
      };
      await go("");
      await page.getByRole("link",{name:/مشاهده پرونده/}).waitFor();
      await bounds("startup dashboard",".startup-dashboard-metric");
      await go("/projects/submitted");
      await page.waitForURL("**/panel/startup/projects");
      await page.locator(".startup-table").getByText(version.title,{exact:true}).waitFor();
      await bounds("startup populated list",".startup-view .aineh-table-wrap");
      await go("/projects/"+id);
      await page.locator(".startup-project-detail-summary").getByRole("heading",{name:version.title,exact:true}).waitFor();
      await page.locator(".startup-project-detail-evaluation").getByText("سازمان دریافت‌کننده",{exact:true}).waitFor();
      await bounds("startup detail",".startup-project-detail-summary,.startup-project-detail-row,.startup-project-detail-problem,.startup-project-detail-execution");
      for(const path of ["/stages","/projects/"+id+"/stages","/reports?projectId="+id]){
        await go(path);
        await page.locator(".startup-lifecycle-view").getByText("شاخص آزمایشی · ۱۰ نفر",{exact:true}).waitFor();
        await bounds("startup lifecycle "+path,".startup-lifecycle-view");
      }
      await go("/financing-fee?projectId="+id);
      await page.getByRole("heading",{name:"سوابق اصلاح مالی",exact:true}).waitFor();
      await bounds("startup finance",".startup-view .aineh-project-table");
      for(const path of ["/profile","/profile/edit","/profile/edit/product-team","/profile/edit/impact-documents"]){
        await go(path);await page.waitForURL("**/panel/startup/settings");
        await page.getByRole("button",{name:"تغییر شماره شبا",exact:true}).waitFor();
        await bounds("startup settings",".startup-settings-card");
      }
      await page.getByRole("button",{name:"تغییر شماره شبا",exact:true}).click();
      const sheba=page.getByLabel("شماره شبا",{exact:true});
      await sheba.waitFor();
      if(width<=768)assert.ok(await sheba.evaluate(el=>{const r=el.getBoundingClientRect();return r.width>=44&&r.height>=44&&r.left>=-1&&r.right<=innerWidth+1;}),"startup sheba field "+width);
      await page.getByRole("button",{name:"لغو",exact:true}).click();
      // Retired/unavailable detail routes must stay unavailable, never expose mutation controls.
      const legacy="/projects/"+id+"/stages/00000000-0000-0000-0000-000000000303";
      for(const path of ["/reports/00000000-0000-0000-0000-000000000304",legacy,legacy+"/in-progress",legacy+"/report",legacy+"/report/submitted",legacy+"/report/evaluation/approved",legacy+"/report/fund-released"]){
        await go(path);
        const card=page.locator(".moon-operation-card");
        await card.getByText("اطلاعات و عملیات معتبر: ناموجود",{exact:true}).waitFor();
        assert.equal(await card.locator("form,input,button").count(),0);
        assert.equal(await page.locator(".startup-shared-workspace").count(),1);
        await bounds("startup unavailable "+path,".moon-operation-card");
      }
      denied=true;
      await go("/projects/"+id);
      await page.getByRole("alert").filter({hasText:"جزئیات پروژه دریافت نشد. دسترسی حساب استارتاپ را بررسی کنید."}).waitFor();
      assert.equal(await page.locator(".startup-project-detail-summary").count(),0);
      assert.equal(writes,0,"startup responsive regression must remain read-only");
    }finally{await page.close();}
  }
  // The Emdad workspace must preserve readable tiles and review tables independently of data state.
  for (const width of [1440, 1024, 768, 430, 390, 360, 320]) {
    const page = await browser.newPage({ viewport: { width, height: 900 } });
    try {
      await page.addInitScript(() => {
        sessionStorage.setItem("moon.auth.dev-panel-preview", "internal");
        sessionStorage.setItem("moon.auth.session", JSON.stringify({
          accessToken: "fixture-token", expiresAt: Date.now() + 600000, roles: ["organization_manager"],
        }));
      });
      const project = {
        projectId: "fixture-project", title: "پروژه آزمایشی", status: "published",
        createdAtUtc: "2026-12-01T04:30:00Z",
      };
      const api = "/api/v1/organization-panel";
      const workspace = api + "/fixture-org/workspace";
      let releaseRequests = [];
      let financeDenied = true;
      let projectFinanceAvailable = true;
      let projectFinanceEntries = [];
      let receivedMinor = 30000;
      let expectedBankUtc;
      let organizationName = "کمیته امداد";
      let accountRegistered = false;
      let issuedLetter;
      const certificate = {
        receiptId: "fixture-receipt", companyName: "شرکت آزمایشی", nationalIdentifier: "00123456789",
        organizationName: "کمیته امداد", projectTitle: project.title, amountRial: "1000",
        requestedAtUtc: project.createdAtUtc, receiptUnderCorrection: false,
      };
      await page.route("**/*", route => {
        const url = new URL(route.request().url());
        if (url.origin !== base) return route.abort();
        if (url.pathname === api + "/contexts")
          return route.fulfill({ json: [{ organizationId: "fixture-org", name: organizationName }] });
        if (url.pathname === workspace + "/projects")
          return route.fulfill({ json: [project] });
        if (url.pathname === workspace + "/projects/fixture-project")
          return route.fulfill({ json: {
            project, description: "شرح آزمایشی", startupName: "استارتاپ آزمایشی", hasCoverImage: false,
            fundingTargetMinor: 100000, fundingCurrency: "IRR", receivedMinor, paidMinor: 5000,
            financeEntries: projectFinanceEntries, financeAvailable: projectFinanceAvailable, canRecordReceipt: true,
          } });
        if (url.pathname === workspace + "/projects/fixture-project/record-receipt") {
          const wire = route.request().postDataJSON();
          assert.equal(wire.contributorKind, "INDIVIDUAL");
          assert.equal(wire.mobile, "09120000000");
          assert.equal(wire.evidence.amountRial, 1000);
          assert.equal(wire.evidence.occurredAtUtc, expectedBankUtc,"Persian selection must retain exact local-day-to-UTC contract");
          assert.equal(wire.evidence.statementMatched, true);
          receivedMinor += 1000;
          return route.fulfill({ json: { code: "recorded" } });
        }
        if (url.pathname === workspace + "/profile") {
          const wire = route.request().postDataJSON();
          assert.equal(wire.expectedName, organizationName);
          organizationName = wire.name;
          return route.fulfill({ json: { organizationId: "fixture-org", name: organizationName } });
        }
        if (url.pathname === workspace + "/certificate-issuer")
          return route.fulfill({ json: { supported: true, hasIssuer: true, issuerName: "صادرکننده آزمایشی" } });
        if (url.pathname === api + "/fixture-org/official-account") {
          return route.fulfill({ json: { organizationId: "fixture-org", revision: accountRegistered ? 1 : 0,
            status: accountRegistered ? "registration_recorded" : "not_recorded",
            lastFour: accountRegistered ? "1001" : null } });
        }
        if (url.pathname === api + "/fixture-org/official-account/document") {
          const wire = route.request().postDataJSON();
          assert.equal(wire.expectedRevision, 0);
          assert.equal(wire.confirmed, true);
          accountRegistered = true;
          return route.fulfill({ json: { revision: 1 } });
        }
        if (url.pathname === workspace + "/certificates") {
          return route.fulfill({ json: { canIssue: true, automaticNumbering: true, automaticNumberingReady: true, items: [{
            ...certificate, letterNumber: issuedLetter, issuedAtUtc: issuedLetter ? project.createdAtUtc : null,
          }] } });
        }
        if (url.pathname === workspace + "/certificates/fixture-receipt/issue") {
          assert.deepEqual(route.request().postDataJSON(), {});
          issuedLetter = "FIXTURE-00000001";
          return route.fulfill({ status: 200, body: "" });
        }
        if (url.pathname === workspace + "/transactions") return route.fulfill({ json: [] });
        if ([api+"/fixture-org/receipts",api+"/fixture-org/pending-reservations"].includes(url.pathname)) return financeDenied?route.fulfill({status:403,body:""}):route.fulfill({json:{items:[],hasNextPage:false}});
        if (url.pathname === "/api/v1/panel-access/principal-acceptance/organization") return route.fulfill({status:404,body:""});
        if (url.pathname === workspace + "/release-requests")
          return route.fulfill({ json: releaseRequests });
        if (url.pathname.startsWith("/api/")) return route.fulfill({ status: 503, body: "" });
        return route.continue();
      });

      await page.goto(base + "/panel/organization", { waitUntil: "domcontentloaded" });
      const tiles = page.locator(".aineh-operation-tile");
      await tiles.first().waitFor();
      assert.equal(await tiles.count(), 6);
      assert.match(await tiles.first().evaluate(tile => getComputedStyle(tile).backgroundImage), /249, 251, 254/);
      const sidebar = page.locator(".moon-organization-sidebar");
      assert.equal(await sidebar.locator("nav a img").count(), 7);

      await sidebar.getByRole("link", { name: "پروژه‌ها", exact: true }).click();
      await page.getByRole("button", { name: "مشاهدهٔ پروژه" }).click();
      const overview = page.locator(".moon-organization-project-overview");
      await overview.getByText("شرح آزمایشی").waitFor();
      assert.equal(await page.locator("progress").evaluate(progress => progress.value), 30);
      const projectPayments = page.getByRole("table", { name: "پرداخت‌های پروژه", exact: true });
      await projectPayments.getByText("سابقهٔ مالی ثبت‌شده‌ای برای این پروژه وجود ندارد.").waitFor();
      assert.equal(await projectPayments.getByRole("columnheader").count(), 5);
      assert.equal(await page.getByText("ثبت پرداخت انجام‌شده", { exact: true }).count(), 0);
      assert.equal(await page.getByText("ثبت پرداخت آزادسازی", { exact: true }).count(), 0);
      if(width<=768){
        await page.getByText("ثبت دریافت مشارکت",{exact:true}).click();
        const form=page.locator(".moon-organization-bank-entry");
        await form.locator("form").waitFor();
        assert.ok(await form.locator("input:not([type=checkbox]),select").evaluateAll(els=>els.length>0&&els.every(el=>{const r=el.getBoundingClientRect();return r.height>=44&&r.left>=-1&&r.right<=innerWidth+1&&parseFloat(getComputedStyle(el).fontSize)>=16;})),"organization bank controls "+width);
        const trigger=form.getByRole("button",{name:"تاریخ بانکی، انتخاب تاریخ",exact:true});
        await trigger.click();
        await form.locator(".startup-date-calendar").waitFor();
        assert.ok(await form.locator(".startup-date-calendar").evaluate(el=>{const r=el.getBoundingClientRect();return r.left>=-1&&r.right<=innerWidth+1;}),"organization calendar bounds "+width);
        await trigger.press("Escape");
        await form.locator("summary").click();
      }
      if (width === 1440) {
        await page.getByText("ثبت دریافت مشارکت", { exact: true }).click();
        const form = page.locator(".moon-organization-bank-entry");
        await form.getByLabel("موبایل مشارکت‌کننده").fill("۰۹۱۲۰۰۰۰۰۰۰");
        await form.getByLabel("مبلغ به ریال").fill("۱۰۰۰");
        const currentCalendarDay=await page.evaluate(()=>new Date().toISOString().slice(0,10));
        const persianDay=new Intl.DateTimeFormat("fa-IR-u-ca-persian-nu-arabext",{dateStyle:"long",timeZone:"UTC"}).format(Date.parse(currentCalendarDay));
        await form.getByRole("button",{name:"تاریخ بانکی، انتخاب تاریخ",exact:true}).click();
        await form.locator(".startup-date-calendar-grid").getByRole("button",{name:persianDay,exact:true}).click();
        await form.getByLabel("ساعت بانکی (به وقت دستگاه)").fill("10:00");
        expectedBankUtc=await page.evaluate(day=>new Date(day+"T10:00").toISOString(),currentCalendarDay);
        assert.equal(await form.locator('input[type="datetime-local"]').count(),0);
        await form.getByRole("button",{name:"تاریخ بانکی، "+persianDay,exact:true}).waitFor();
        await form.getByLabel("شمارهٔ پیگیری تراکنش").fill("RECEIPT-1");
        await form.getByLabel("مرجع مدرک بانکی").fill("STATEMENT-1");
        await form.getByRole("checkbox").check();
        await form.getByRole("button", { name: "ثبت در سوابق مالی" }).click();
        await page.getByText("دریافت مشارکت در سوابق پروژه ثبت شد.").waitFor();
        assert.equal(await page.locator("progress").evaluate(progress => progress.value), 31);
      }

      projectFinanceEntries = [{
        occurredAtUtc: project.createdAtUtc, amountMinor: 5000, currency: "IRR",
        kind: "stage_release", status: "posted", stageNumber: 1, contributorType: null,
      }];
      await page.getByRole("button", { name: "بستن جزئیات", exact: true }).click();
      await page.getByRole("button", { name: "مشاهدهٔ پروژه" }).click();
      await projectPayments.getByText("پرداخت ثبت‌شده", { exact: true }).waitFor();
      assert.equal(await projectPayments.getByText("استارتاپ", { exact: true }).count(), 1);
      projectFinanceAvailable = false;
      await page.getByRole("button", { name: "بستن جزئیات", exact: true }).click();
      await page.getByRole("button", { name: "مشاهدهٔ پروژه" }).click();
      await projectPayments.getByRole("alert").getByText("سوابق مالی در دسترس نیست.").waitFor();
      assert.equal(await projectPayments.getByRole("columnheader").count(), 5);
      assert.equal(await projectPayments.getByText("پرداخت ثبت‌شده", { exact: true }).count(), 0);
      assert.equal(await page.getByText("ثبت پرداخت انجام‌شده", { exact: true }).count(), 0);
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 2));

      await sidebar.getByRole("link", { name: "درخواست آزادسازی", exact: true }).click();
      const queue = page.locator(".moon-organization-release-table");
      await queue.getByText("گزارش مرحله‌ای تأییدشده‌ای برای بررسی آزادسازی وجود ندارد.").waitFor();
      assert.equal(await queue.getByRole("columnheader", { name: "درخواست آزادسازی آینه" }).count(), 1);
      releaseRequests = [{
        reportId: "fixture-report", projectId: project.projectId, projectTitle: project.title, stageNumber: 1, stageTitle: "مرحله اول",
        performanceSummary: "گزارش نمونه", approvedAtUtc: project.createdAtUtc, stageLimitMinor: null, currency: null,
      }];
      await page.getByRole("button", { name: "به‌روزرسانی" }).click();
      await queue.getByText("مشاهدهٔ گزارش", { exact: true }).click();
      await queue.getByText("گزارش نمونه", { exact: true }).waitFor();
      assert.equal(await queue.getByText("تأییدشده", { exact: true }).count(), 1);
      assert.equal(await queue.getByText("درخواستی ثبت نشده", { exact: true }).count(), 1);
      releaseRequests = [{ ...releaseRequests[0], requestedAtUtc: "2026-12-02T04:30:00Z" }];
      await page.getByRole("button", { name: "به‌روزرسانی" }).click();
      await queue.getByText("ثبت‌شده", { exact: true }).waitFor();
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 2));
      await sidebar.getByRole("link",{name:"گواهی مالیاتی",exact:true}).click();
      await page.getByText("شمارهٔ نامه هنگام صدور در ماه تولید می‌شود.").waitFor();
      if(width<=768){
        assert.ok(await page.locator(".mah-tax-table").evaluate(el=>{const r=el.getBoundingClientRect();return r.left>=-1&&r.right<=innerWidth+1;}),"organization certificate table "+width);
        assert.ok(await page.getByRole("button",{name:"صدور گواهی"}).evaluate(el=>el.getBoundingClientRect().height>=44),"organization certificate control "+width);
      }
      if (width === 1440) {
        assert.equal(await page.getByLabel("شمارهٔ نامهٔ بیرونی").count(), 0);
        await page.getByText("شمارهٔ نامه هنگام صدور در ماه تولید می‌شود.").waitFor();
        await page.getByRole("button", { name: "صدور گواهی" }).click();
        await page.getByText("گواهی صادر شد و در پنل شرکت قرار گرفت.").waitFor();
        await page.getByText("FIXTURE-00000001", { exact: true }).waitFor();
      }
      await sidebar.getByRole("link", { name: "سوابق دریافت و پرداخت", exact: true }).click();
      const transactions=page.getByRole("table",{name:"سوابق دریافت و پرداخت",exact:true});
      const receipts=page.getByRole("table",{name:"رسیدهای ثبت‌شده",exact:true});
      const pending=page.getByRole("table",{name:"رزروهای در انتظار تطبیق",exact:true});
      await transactions.getByText("برای پروژه‌های این سازمان سابقه‌ای در دفتر مالی ماه ثبت نشده است.").waitFor();
      await receipts.getByRole("alert").waitFor();
      await pending.getByRole("alert").waitFor();
      assert.equal(await transactions.getByRole("columnheader").count(),6);
      assert.equal(await receipts.getByRole("columnheader").count(),5);
      assert.equal(await pending.getByRole("columnheader").count(),3);
      assert.equal(await receipts.getByText("رسیدی برای نمایش وجود ندارد.").count(),0);
      assert.equal(await pending.getByText("رزروی در انتظار تطبیق نیست.").count(),0);
      financeDenied=false;
      await receipts.getByRole("button",{name:"تلاش مجدد"}).click();
      await pending.getByRole("button",{name:"تلاش مجدد"}).click();
      await receipts.getByText("رسیدی برای نمایش وجود ندارد.").waitFor();
      await pending.getByText("رزروی در انتظار تطبیق نیست.").waitFor();
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2));
      await sidebar.getByRole("link", { name: "تنظیمات", exact: true }).click();
      const settings = page.locator(".moon-organization-settings-layout");
      await settings.getByText("صادرکننده آزمایشی", { exact: true }).waitFor();
      await settings.getByText("حکمی برای حساب شما ثبت نشده است.",{exact:true}).waitFor();
      assert.equal(await settings.getByRole("button",{name:"پذیرش صریح حکم"}).count(),0);
      assert.equal(await settings.locator(".moon-organization-settings-grid > section").count(), 6);
      const geometry = await settings.evaluate(layout => {
        const bounds = layout.getBoundingClientRect();
        const cards = [...layout.querySelectorAll(".moon-organization-settings-grid > section")];
        const rightEdges = [...layout.querySelectorAll(".moon-organization-settings-grid-profile > section")]
          .map(card => card.getBoundingClientRect().right);
        return {
          cardsInside: cards.every(card => {
            const box = card.getBoundingClientRect();
            return box.left >= bounds.left - 1 && box.right <= bounds.right + 1
              && box.top >= bounds.top - 1 && box.bottom <= bounds.bottom + 1;
          }),
          columns: new Set(rightEdges.map(Math.round)).size,
        };
      });
      assert.ok(geometry.cardsInside, "settings card content inside its layout");
      if(width<=430||width===1440)assert.equal(geometry.columns, width <= 430 ? 1 : 3);
      if (width === 1440) {

        await page.getByLabel("نام سازمان", { exact: true }).fill("امداد آزمایشی");
        await page.getByRole("button", { name: "ذخیرهٔ نام سازمان" }).click();
        await sidebar.getByText("امداد آزمایشی", { exact: true }).waitFor();
        await page.getByText("ثبت حساب رسمی", { exact: true }).click();
        await page.getByLabel("شماره شبا", { exact: true }).fill("IR710570029971601460641001");
        await page.getByLabel("شمارهٔ مرجع گواهی حساب از بانک").fill("FIXTURE-ACCOUNT");
        await page.getByRole("checkbox", { name: "شبا را از مستند رسمی حسابِ به‌نام سازمان وارد کردم." }).check();
        await page.getByRole("button", { name: "ثبت برای تأیید" }).click();
        await page.getByText("در انتظار تأیید مدیر ماه", { exact: true }).waitFor();
        assert.equal(await page.getByText("۱۰۰۱", { exact: true }).count(), 1);

      }
      await sidebar.getByRole("link",{name:"گزارش‌ها",exact:true}).click();
      const filters=page.locator(".moon-organization-report-filters");
      await filters.waitFor({state:"visible"});
      if(width<=768){
        const fields=await filters.locator("select").evaluateAll(nodes=>nodes.map(el=>{const r=el.getBoundingClientRect();return {h:r.height,w:r.width,left:r.left,right:r.right,font:parseFloat(getComputedStyle(el).fontSize)};}));
        assert.ok(fields.length===3&&fields.every(r=>r.h>=44&&r.w>=44&&r.font>=16&&r.left>=-1&&r.right<=width+1),"organization mobile report filters "+width);
      }
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"organization report document bounds "+width);
      const aliases=[["",""],["/release-requests","/release-requests"],["/release-requests/detail","/release-requests"],["/release-requests/success","/release-requests"],["/article172-approvals","/certificates"],["/article172-approvals/detail","/certificates"],["/article172-approvals/success","/certificates"],["/payment-history","/transactions"],["/payment-history/detail","/transactions"],["/financial-reports","/reports"],["/fund-payments","/retired-fund"],["/fund-synergy","/retired-fund"],["/fund-synergy/allocation","/retired-fund"],["/fund-synergy/success","/retired-fund"],["/fund-synergy/history","/retired-fund"],["/fund-returns","/retired-fund"],["/unknown-fixture","/unavailable"]];
      for(const [old,target] of aliases){
        await page.goto(base+"/panel/emdad"+old,{waitUntil:"domcontentloaded"});
        await page.waitForURL(url=>url.pathname==="/panel/organization"+target);
        await page.locator(".moon-organization-main .aineh-page-header h1").waitFor();
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"organization alias "+old+" "+width);
        if(target==="/retired-fund"||target==="/unavailable")assert.equal(await page.locator(".moon-organization-section-card form").count(),0);
      }
      for(const [alias,title] of [["payouts","درخواست آزادسازی"],["receipts","سوابق دریافت و پرداخت"],["profile","تنظیمات"],["access","تنظیمات"]]){
        await page.goto(base+"/panel/organization/"+alias,{waitUntil:"domcontentloaded"});
        await page.getByRole("heading",{name:title,exact:true,level:1}).waitFor();
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"organization section alias "+alias+" "+width);
      }
      await captureResponsiveEvidence(page,"panels","organization-settings-alias",new URL(page.url()).pathname);
      console.log("Emdad organization review tables:", width);
    } finally { await page.close(); }
  }


  // Connected company-to-Emdad certificate browser regression with shared mock API state.
  // This is a UI contract test, not real bank settlement or official issuance evidence.
  for (const width of [320,360,390,430,768,1024,1440]) {
    const company = await browser.newPage({ viewport: { width, height: 900 } });
    const emdad = await browser.newPage({ viewport: { width, height: 900 } });
    const receiptId = "00000000-0000-0000-0000-000000000101";
    const blockedId = "00000000-0000-0000-0000-000000000102";
    const when = "2026-12-01T04:30:00Z";
    const letter = "۱۴۰۵/۱۲۳۴";
    const receipt = { receiptId, projectTitle: "پروژه گواهی آزمایشی", organizationName: "کمیته امداد", amountRial: "9007199254740993", receivedAtUtc: when, correctionStatus: "none" };
    const snapshot = { receiptId, companyName: "شرکت گواهی آزمایشی", nationalIdentifier: "00123456789", organizationName: receipt.organizationName, projectTitle: receipt.projectTitle, amountRial: receipt.amountRial, requestedAtUtc: when, receiptUnderCorrection: false };
    let requested = false, issued = false, corrected = false, denyRead = false, canIssue = false, companyPosts = 0, issuerPosts = 0;
    const rows = () => requested ? [{ ...snapshot, receiptUnderCorrection: corrected, letterNumber: issued ? letter : null, issuedAtUtc: issued ? when : null }] : [];
    const companyApi = "/api/v1/company-panel/certificates";
    const orgApi = "/api/v1/organization-panel";
    const queueApi = orgApi + "/fixture-org/workspace/certificates";
    try {
      await company.addInitScript(() => {
        sessionStorage.setItem("moon.auth.dev-panel-preview", "company");
        sessionStorage.setItem("moon.auth.session", JSON.stringify({ accessToken: "fixture-company-token", expiresAt: Date.now()+600000, roles: ["company"] }));
        window.__certificatePrintCount = 0;
        window.print = () => { window.__certificatePrintCount++; };
      });
      await emdad.addInitScript(() => {
        sessionStorage.setItem("moon.auth.dev-panel-preview", "internal");
        sessionStorage.setItem("moon.auth.session", JSON.stringify({ accessToken: "fixture-issuer-token", expiresAt: Date.now()+600000, roles: ["organization_manager"] }));
      });
      await company.route("**/*", route => {
        const url = new URL(route.request().url());
        if (url.origin !== base) return route.abort();
        if (url.pathname === "/api/v1/me") return route.fulfill({ json: { userId: "fixture-user", externalSubject: "fixture", isActive: true, identityRoles: [], memberships: [{ membershipId: "fixture-membership", organizationId: "fixture-company", organizationName: snapshot.companyName, organizationType: "company", roleCode: "company", roleName: "Company" }] } });
        if (url.pathname === companyApi) {
          assert.equal(route.request().headers().authorization, "Bearer fixture-company-token");
          if (route.request().method() === "POST") {
            companyPosts++;
            assert.deepEqual(route.request().postDataJSON(), { receiptId });
            requested = true;
            return route.fulfill({ status: 200, body: "" });
          }
          return denyRead ? route.fulfill({ status: 403, body: "" }) : route.fulfill({ json: rows() });
        }
        if (url.pathname === companyApi + "/" + receiptId) {
          assert.equal(route.request().headers().authorization,"Bearer fixture-company-token");
          if(denyRead)return route.fulfill({status:403,body:""});
          const row=rows()[0];
          return route.fulfill({json:{...row,document:issued&&!corrected?{taxOffice:"شمال تهران",taxOfficeCode:"4005",receivedAtUtc:when,signerName:"مسئول آزمایشی",signerTitle:"سمت آزمایشی",signatureRevision:"fixture",signatureDigest:"fixture",signaturePngBase64:"iVBORw0KGgoAAAANSUhEUgAAACAAAAAQCAYAAAB3AH1ZAAAAV0lEQVR4nGNgGAUI8H8gLGXE4wBGBjoAXJb8J0INTR2AzSHEqKe6A5ABTUKFHIOoGiqU+oRix1AzTsmKIlqkcJJChdZ5nWCo0KWwYRigQg4XGJAif/ACAMcUDAkroAQMAAAAAElFTkSuQmCC",templateVersion:"emdad-a4-v1"}:null}});
        }
        if (url.pathname === "/api/v1/company-panel/receipts") return route.fulfill({ json: { items: [receipt, { ...receipt, receiptId: blockedId, projectTitle: "رسید در اصلاح", correctionStatus: "pending" }], hasNextPage: false } });
        if (url.pathname.startsWith("/api/")) return route.fulfill({ status: 503, body: "" });
        return route.continue();
      });
      await emdad.route("**/*", route => {
        const url = new URL(route.request().url());
        if (url.origin !== base) return route.abort();
        if (url.pathname === orgApi + "/contexts") return route.fulfill({ json: [{ organizationId: "fixture-org", name: receipt.organizationName }] });
        if (url.pathname === queueApi) return route.fulfill({ json: { canIssue, items: rows() } });
        if (url.pathname === queueApi + "/" + receiptId + "/issue") {
          assert.equal(route.request().headers().authorization, "Bearer fixture-issuer-token");
          assert.ok(canIssue && requested && !corrected);
          assert.deepEqual(route.request().postDataJSON(), { letterNumber: letter });
          issuerPosts++;
          issued = true;
          return route.fulfill({ status: 200, body: "" });
        }
        if (url.pathname.startsWith("/api/")) return route.fulfill({ status: 503, body: "" });
        return route.continue();
      });
      const root = "/panel/company/certificates";
      denyRead = true;
      await company.goto(base + root, { waitUntil: "domcontentloaded" });
      const certificateTable=company.getByRole("table",{name:"گواهی مالیاتی پرداخت‌ها"});
      await certificateTable.getByRole("alert").waitFor();
      assert.equal(await certificateTable.getByRole("columnheader").count(),8);
      assert.equal(await certificateTable.getByRole("button",{name:"درخواست گواهی",exact:true}).count(),0);
      assert.equal(await certificateTable.getByRole("link",{name:"دریافت گواهی"}).count(),0);
      assert.equal(await certificateTable.getByText("هنوز پرداخت تطبیق‌شده‌ای برای شرکت ثبت نشده است.").count(),0);
      assert.equal(companyPosts,0);
      denyRead = false;
      await certificateTable.getByRole("button",{name:"تلاش مجدد"}).click();
      await certificateTable.getByRole("row").filter({ hasText: "رسید در اصلاح" }).getByText("نیازمند بررسی مالی").waitFor();
      assert.equal(await certificateTable.getByRole("columnheader").count(),8);
      assert.equal(await company.getByRole("row").filter({ hasText: "رسید در اصلاح" }).getByRole("button").count(), 0);
      await certificateTable.getByRole("row").filter({hasText:snapshot.projectTitle}).getByRole("button", { name: "درخواست گواهی", exact: true }).click();
      await company.getByText("در انتظار بررسی و صدور امداد", { exact: true }).waitFor();
      await company.getByRole("link", { name: "مشاهده درخواست" }).click();
      await company.getByText(/در انتظار بررسی و صدور امداد/).waitFor();
      assert.equal(await company.locator(".mah-tax-letter").count(), 0);
      await emdad.goto(base + "/panel/organization/certificates", { waitUntil: "domcontentloaded" });
      await emdad.getByText("صدور گواهی با حساب صادرکنندهٔ مجاز امداد انجام می‌شود.").waitFor();
      assert.equal(await emdad.getByRole("button", { name: "صدور گواهی", exact: true }).count(), 0);
      canIssue = true;
      await emdad.getByRole("button", { name: "به‌روزرسانی درخواست‌ها" }).click();
      await emdad.getByLabel("شمارهٔ نامهٔ بیرونی").fill(letter);
      await emdad.getByRole("button", { name: "صدور گواهی", exact: true }).click();
      await emdad.getByText(letter, { exact: true }).waitFor();
      await company.getByRole("link", { name: "بازگشت به فهرست" }).click();
      await certificateTable.getByRole("row").filter({hasText:snapshot.projectTitle}).getByText(letter,{exact:true}).waitFor();
      await certificateTable.getByRole("link", { name: "دریافت گواهی" }).click();
      await company.locator(".mah-tax-letter").getByText(letter, { exact: true }).waitFor();
      await company.locator(".mah-tax-letter").getByText(/شمال تهران.*۴۰۰۵/).waitFor();
      await company.locator(".mah-tax-letter").getByText("مسئول آزمایشی",{exact:true}).waitFor();
      assert.equal(await company.locator(".mah-tax-signature-image").count(),1);
      await company.goto(base+root+"/"+receiptId+"/issued",{waitUntil:"domcontentloaded"});
      await company.locator(".mah-tax-letter").getByText(letter,{exact:true}).waitFor();
      assert.equal(await company.locator(".mah-tax-signature-image").count(),1);
      assert.ok(await company.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"issued certificate document bounds "+width);
      await captureResponsiveEvidence(company,"panels","synthetic-certificate-preview",new URL(company.url()).pathname);
      await company.getByRole("button", { name: "چاپ / ذخیره گواهی به صورت PDF" }).click();
      await company.waitForFunction(() => window.__certificatePrintCount === 1);
      assert.equal(companyPosts, 1);
      assert.equal(issuerPosts, 1);
      denyRead = true;
      await company.getByRole("button", { name: "چاپ / ذخیره گواهی به صورت PDF" }).click();
      await company.getByRole("alert").getByText("دسترسی به این عملیات تأیید نشد.").waitFor();
      assert.equal(await company.locator(".mah-tax-letter").count(), 0);
      assert.equal(await company.evaluate(() => window.__certificatePrintCount), 1);
      denyRead = false;
      await company.getByRole("button", { name: "به‌روزرسانی", exact: true }).click();
      await company.locator(".mah-tax-letter").waitFor();
      corrected = true;
      await company.getByRole("button", { name: "چاپ / ذخیره گواهی به صورت PDF" }).click();
      await company.getByText(/نیازمند بررسی مالی/).waitFor();
      assert.equal(await company.locator(".mah-tax-letter").count(), 0);
      assert.equal(await company.evaluate(() => window.__certificatePrintCount), 1);
      console.log("Company certificate two-actor mock browser workflow:", width);
    } finally { await company.close(); await emdad.close(); }
  }


  // Real browser UI with mocked published catalog and company-scoped receipt API.
  for(const width of [320,360,390,430,768,1024,1440]){
    const page=await browser.newPage({viewport:{width,height:900}});
    const id="00000000-0000-0000-0000-000000000201",receiptId="00000000-0000-0000-0000-000000000202";
    const project={projectId:id,title:"پروژه کارت آزمایشی",description:"شرح پروژه",startup:"استارتاپ آزمایشی",receivingOrganization:"کمیته امداد",impactArea:"آموزش",region:"تهران",targetGroup:"خانواده",publishedAtUtc:"2026-12-01T04:30:00Z",isClosed:false,fundingCurrency:"IRR",targetMinor:"10000000",raisedMinor:"2500000",fundingPercent:25,hasCoverImage:false};
    let empty=true,posts=0,receiptDenied=true,reportDenied=true,settingsDenied=true,dashboardEmpty=true,certificateDenied=true;
    try{
      await page.addInitScript(()=>{sessionStorage.setItem("moon.auth.dev-panel-preview","company");sessionStorage.setItem("moon.auth.session",JSON.stringify({accessToken:"fixture-company-token",expiresAt:Date.now()+600000,roles:["company"]}));});
      await page.route("**/*",route=>{
        const url=new URL(route.request().url());if(url.origin!==base)return route.abort();
        if(url.pathname==="/api/v1/me")return route.fulfill({json:{userId:"fixture-user",externalSubject:"fixture",isActive:true,identityRoles:[],memberships:[{membershipId:"fixture-membership",organizationId:"fixture-company",organizationName:"شرکت آزمایشی",organizationType:"company",roleCode:"company",roleName:"Company"}]}});
        if(url.pathname==="/api/v1/public/projects")return route.fulfill({json:[project]});
        if(url.pathname.endsWith("/contribution-options"))return route.fulfill({json:{projectId:id,status:"payment_source_unavailable",minimumRial:"1000000",incrementRial:"1000000",targetRial:"10000000",recordedRemainingRial:"7500000",canInitiate:false}});
        if(url.pathname.endsWith("/contribution-checkout")){posts++;return route.fulfill({status:503,body:""});}
        if(url.pathname==="/api/v1/company-panel/settings")return settingsDenied?route.fulfill({status:403,body:""}):route.fulfill({json:{profile:{name:"شرکت آزمایشی",nationalIdentifier:"12345678901",registrationNumber:"12",legalForm:"سهامی",registrationDate:"1405/01/01",activityField:"آموزش",province:"تهران",city:"تهران",address:"آزمایشی",email:"test@example.invalid",representativeFirstName:"نماینده",representativeLastName:"آزمایشی",representativeNationalId:"1234567890",representativePosition:"مدیر",mobile:"09123456789",taxFileStatus:"ثبت شده",economicCode:"123",taxIdentifier:"456",submittedAtUtc:project.publishedAtUtc,hasRepresentativeLetter:true,hasEstablishmentNotice:true,hasArticles:true,hasLatestChanges:true}}});
        if(url.pathname==="/api/v1/company-panel/certificates"){assert.equal(route.request().headers().authorization,"Bearer fixture-company-token");return certificateDenied?route.fulfill({status:403,body:""}):route.fulfill({json:dashboardEmpty?[]:[{receiptId,letterNumber:"FIXTURE-1",issuedAtUtc:project.publishedAtUtc,receiptUnderCorrection:false}]});}
        if(url.pathname==="/api/v1/company-panel/financial-report"){assert.equal(route.request().headers().authorization,"Bearer fixture-company-token");if(reportDenied)return route.fulfill({status:403,body:""});return route.fulfill({json:{snapshotAtUtc:project.publishedAtUtc,items:dashboardEmpty?[]:[{receiptId,projectId:id,projectTitle:project.title,organizationName:project.receivingOrganization,amountRial:"2500000",receivedAtUtc:project.publishedAtUtc,correctionStatus:"none"},{receiptId:"00000000-0000-0000-0000-000000000203",projectId:"other",projectTitle:"پروژه دیگر",organizationName:"سازمان دیگر",amountRial:"1000000",receivedAtUtc:project.publishedAtUtc,correctionStatus:"pending"}]}});}
        if(url.pathname==="/api/v1/company-panel/access-status")return route.fulfill({json:{code:"company_token_role_missing"}});
        if(url.pathname==="/api/v1/company-panel/receipts/"+receiptId){assert.equal(route.request().headers().authorization,"Bearer fixture-company-token");assert.equal(route.request().method(),"GET");return receiptDenied?route.fulfill({status:403,body:""}):empty?route.fulfill({status:404,body:""}):route.fulfill({json:{receiptId,projectId:id,projectTitle:project.title,organizationName:project.receivingOrganization,amountRial:"2500000",receivedAtUtc:project.publishedAtUtc,correctionStatus:"none"}});}
        if(url.pathname==="/api/v1/company-panel/receipts"){assert.equal(route.request().headers().authorization,"Bearer fixture-company-token");if(receiptDenied)return route.fulfill({status:403,body:""});return route.fulfill({json:{items:empty?[]:[{receiptId,projectId:id,projectTitle:project.title,organizationName:project.receivingOrganization,amountRial:"2500000",receivedAtUtc:project.publishedAtUtc,correctionStatus:"none"}],hasNextPage:false}});}
        if(url.pathname.startsWith("/api/"))return route.fulfill({status:503,body:""});return route.continue();
      });
      await page.goto(base+"/panel/company",{waitUntil:"domcontentloaded"});
      await page.locator(".company-quick-card").first().waitFor();
      assert.equal(await page.locator(".company-quick-card").count(),3);
      assert.equal(await page.getByText("مسیر پیگیری",{exact:true}).count(),0);
      const values=()=>page.locator(".company-live-metric > strong").allTextContents();
      await page.getByRole("alert").filter({hasText:"علامت خط تیره به معنی صفر نیست."}).waitFor();
      assert.deepEqual(await values(),["۱","—","—","—"]);
      reportDenied=false;certificateDenied=false;
      await page.getByRole("button",{name:"به‌روزرسانی",exact:true}).click();
      await page.waitForFunction(()=>Array.from(document.querySelectorAll(".company-live-metric > strong"),el=>el.textContent).join("|")==="۱|۰|۰|۰");
      dashboardEmpty=false;
      await page.getByRole("button",{name:"به‌روزرسانی",exact:true}).click();
      await page.waitForFunction(()=>Array.from(document.querySelectorAll(".company-live-metric > strong"),el=>el.textContent).join("|")==="۱|۲|۳٬۵۰۰٬۰۰۰|۱");
      reportDenied=true;
      await page.locator(".company-quick-card").first().click();
      const card=page.locator(".company-project-grid .mah-project-list-card");await card.waitFor();
      assert.equal(await card.count(),1);
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"company catalog bounds "+width);
      await captureResponsiveEvidence(page,"panels","company-catalog",new URL(page.url()).pathname);
      if(width<=768){
        const search=page.locator(".company-catalog-toolbar input");
        assert.equal(await search.count(),1);
        assert.ok(await search.evaluate(el=>{const r=el.getBoundingClientRect();return r.height>=44&&r.width>=44&&r.left>=-1&&r.right<=innerWidth+1&&parseFloat(getComputedStyle(el).fontSize)>=16;}),"company catalog search touch target "+width);
      }
      await card.getByRole("link",{name:"مشاهده پروژه و انتخاب مبلغ"}).click();
      await page.getByText("منبع معتبر پرداخت هنوز فعال نیست.").waitFor();
      const payment=page.locator(".company-project-payment");
      assert.equal(await payment.locator(".mah-funding-amounts.is-detail>span").count(),3);
      assert.equal(await payment.getByRole("meter").getAttribute("aria-valuenow"),"25");
      assert.equal(await payment.locator(".company-contribution-facts>div").count(),4);
      assert.equal(await payment.getByRole("button",{name:"مشارکت در پروژه",exact:true}).isDisabled(),true);
      assert.equal(await payment.getByRole("button",{name:"بررسی مجدد",exact:true}).isEnabled(),true);
      if(width<=768){const refresh=await payment.getByRole("button",{name:"بررسی مجدد",exact:true}).boundingBox();assert.ok(refresh&&refresh.height>=44&&refresh.width>=44,"company refresh touch target "+width);}
      if(width<=430){assert.equal(await payment.locator(".mah-funding-amounts.is-detail").evaluate(el=>getComputedStyle(el).gridTemplateColumns.split(" ").length),1,"company amount column "+width);}
      if(width<=768)assert.ok(await payment.getByRole("button",{name:"بررسی مجدد",exact:true}).evaluate(el=>{const r=el.getBoundingClientRect();return r.height>=44&&r.width>=44;}),"company payment retry touch target "+width);
      await payment.getByRole("button",{name:"بررسی مجدد",exact:true}).click();
      await payment.getByText("منبع معتبر پرداخت هنوز فعال نیست.").waitFor();
      assert.equal(await payment.getByRole("button",{name:"مشارکت در پروژه",exact:true}).isDisabled(),true);
      assert.equal(await payment.getByRole("link",{name:/سوابق مشارکت شرکت/}).count(),1);
      assert.ok(await payment.evaluate(el=>el.scrollWidth<=el.clientWidth+2));
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2));
      assert.equal(await page.getByRole("button",{name:"ادامه و پرداخت",exact:true}).count(),0);
      assert.equal(posts,0);
      await page.locator(".company-nav a[href='/panel/company/participations']").click();
      const table=page.getByRole("table",{name:"پرداخت‌های شرکت"});
      await table.getByRole("alert").waitFor();
      assert.equal(await table.getByRole("columnheader").count(),7);
      assert.match(await table.getByRole("alert").innerText(),/نقش شرکت در توکن ورود تأیید نشد/);
      assert.equal(await table.getByText("هنوز پرداخت تطبیق‌شده‌ای برای شرکت ثبت نشده است.").count(),0);
      receiptDenied=false;
      await table.getByRole("button",{name:"تلاش مجدد"}).click();
      await table.getByText("هنوز پرداخت تطبیق‌شده‌ای برای شرکت ثبت نشده است.").waitFor();
      assert.equal(await table.getByRole("columnheader").count(),7);
      empty=false;
      await page.reload({waitUntil:"domcontentloaded"});
      const receiptLink=table.getByRole("link",{name:"مشاهده رسید",exact:true});
      await receiptLink.waitFor();
      if(width<=768){const box=await receiptLink.boundingBox();assert.ok(box&&box.height>=44,"receipt link touch height "+width);}
      await receiptLink.click();
      await page.waitForURL("**/panel/company/participations/"+receiptId);
      await table.getByText(receiptId,{exact:true}).waitFor();
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"company receipt detail document bounds "+width);
      await page.locator(".company-nav a[href='/panel/company/reports']").click();
      await table.getByRole("alert").waitFor();
      assert.equal(await table.getByRole("columnheader").count(),6);
      assert.match(await table.getByRole("alert").innerText(),/نقش شرکت در توکن ورود تأیید نشد/);
      assert.equal(await page.getByLabel("وضعیت پرداخت").isDisabled(),true);
      assert.equal(await page.getByRole("button",{name:"خروجی CSV (Excel)"}).isDisabled(),true);
      assert.equal(await page.getByRole("button",{name:"چاپ / ذخیره PDF"}).isDisabled(),true);
      assert.equal(await page.locator(".company-financial-report .company-live-grid strong").allTextContents().then(x=>x.every(v=>v==="—")),true);
      reportDenied=false;
      await table.getByRole("button",{name:"تلاش مجدد"}).click();
      await table.getByText(project.title,{exact:true}).waitFor();
      if(width<=768){
        const fields=await page.locator(".company-report-filter-grid select").evaluateAll(nodes=>nodes.map(el=>{const r=el.getBoundingClientRect();return {h:r.height,w:r.width,left:r.left,right:r.right,font:parseFloat(getComputedStyle(el).fontSize)};}));
        assert.ok(fields.length===3&&fields.every(r=>r.h>=44&&r.w>=44&&r.font>=16&&r.left>=-1&&r.right<=width+1),"company mobile report fields "+width);
        const actions=await page.locator(".company-report-export button").evaluateAll(nodes=>nodes.map(el=>el.getBoundingClientRect().height));
        assert.ok(actions.length===2&&actions.every(h=>h>=44),"company report export touch targets "+width);
      }
      await page.getByLabel("وضعیت پرداخت").selectOption("none");
      await table.getByText("تطبیق‌شده",{exact:true}).waitFor();
      assert.equal(await table.getByText("پروژه دیگر",{exact:true}).count(),0);
      assert.equal(await table.getByRole("link",{name:"مشاهده رسید"}).getAttribute("href"),"/panel/company/participations/"+receiptId);
      await page.getByRole("button",{name:"پاک کردن فیلترها"}).click();
      await table.getByText("پروژه دیگر",{exact:true}).waitFor();
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2));
      if(width<=768){
        const wrapper=page.locator(".company-financial-report .company-payment-table-wrap").first();
        assert.ok(await wrapper.evaluate(el=>{const r=el.getBoundingClientRect();return r.left>=-1&&r.right<=innerWidth+1&&["auto","scroll"].includes(getComputedStyle(el).overflowX);}),"company financial table scroll stays local "+width);
        assert.ok(await table.getByRole("link",{name:"مشاهده رسید"}).first().evaluate(el=>el.getBoundingClientRect().height>=44),"receipt touch target "+width);
      }
      await page.locator(".company-nav a[href='/panel/company/account']").click();
      const settings=page.locator(".company-settings");
      await settings.getByRole("alert").waitFor();
      assert.equal(await settings.getByRole("heading",{name:"اطلاعات حقوقی شرکت"}).count(),1);
      assert.equal(await settings.getByRole("heading",{name:"نماینده ثبت‌شده شرکت"}).count(),1);
      assert.equal(await settings.getByRole("heading",{name:"اسناد و اطلاعات مالیاتی"}).count(),1);
      assert.equal(await settings.locator("dd").allTextContents().then(x=>x.length===22&&x.every(v=>v==="—")),true);
      assert.equal(await settings.getByText("عضویت فعال",{exact:true}).count(),0);
      assert.equal(await settings.getByText("ثبت نشده",{exact:true}).count(),0);
      settingsDenied=false;
      await settings.getByRole("button",{name:"تلاش مجدد"}).click();
      await page.getByText("نماینده آزمایشی",{exact:true}).waitFor();
      await settings.getByText("دسترسی پرونده تأیید شد",{exact:true}).waitFor();
      const fields=Object.fromEntries(await settings.locator("dl > div").evaluateAll(nodes=>nodes.map(el=>[el.querySelector("dt").textContent,el.querySelector("dd").textContent])));
      assert.equal(fields["شناسه ملی"],"۱۲۳۴۵۶۷۸۹۰۱");
      assert.equal(fields["شماره موبایل"],"۰۹۱۲۳۴۵۶۷۸۹");
      assert.equal(fields["تاریخ ثبت"],"۱۴۰۵/۰۱/۰۱");
      assert.equal(fields["کد ملی"],"۱۲۳۴۵۶۷۸۹۰");
      assert.equal(fields["ایمیل"],"test@example.invalid");
      assert.equal(await page.getByRole("button",{name:"درخواست تغییر نماینده شرکت"}).count(),0);
      assert.equal(await page.locator(".company-settings").getByText("fixture-company",{exact:true}).count(),0);
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2));
      await page.goto(base+"/panel/company/participations/"+receiptId,{waitUntil:"domcontentloaded"});
      await page.getByRole("heading",{name:"جزئیات رسید ثبت‌شده",exact:true}).waitFor();
      await page.getByRole("table",{name:"پرداخت‌های شرکت"}).getByText(project.title,{exact:true}).waitFor();
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"company receipt detail "+width);
      receiptDenied=true;
      await page.reload({waitUntil:"domcontentloaded"});
      await page.getByRole("table",{name:"پرداخت‌های شرکت"}).getByRole("alert").waitFor();
      assert.equal(await page.getByRole("table",{name:"پرداخت‌های شرکت"}).getByText(project.title,{exact:true}).count(),0);
      for(const path of ["/projects/"+id+"/participate","/projects/"+id+"/participate/success","/projects/"+id+"/participate/success/receipt","/reports/"+receiptId,"/account/edit/organization","/account/edit/representative","/account/edit/tax-documents"]){
        await page.goto(base+"/panel/company"+path,{waitUntil:"domcontentloaded"});
        const unavailable=page.locator(".company-live-card").filter({has:page.getByRole("heading",{name:"این عملیات هنوز فعال نیست",exact:true})});
        await unavailable.waitFor();
        assert.equal(await unavailable.locator("form,input,button").count(),0);
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"company unavailable "+path+" "+width);
      }
      assert.equal(posts,0);
      console.log("Company cards, payment history and read-only settings:",width);
    }finally{await page.close();}
  }

  // Legacy central-admin pages must share the same shell and remain within the viewport.
  const adminPages = [
    ["/panel/admin/individual-participations", "پایش تأمین مالی", "funding"],
    ["/panel/admin/support-requests", "درخواست‌های پشتیبانی", "support"],
    ["/panel/admin/content", "تنظیمات سامانه", "settings"],
    ["/panel/admin/settings/access-policy", "سیاست سطح دسترسی", "settings"],
    ["/panel/admin/settings", "تنظیمات سامانه", "settings"],
    ["/panel/admin/users", "کاربران و نقش‌ها", "users"],
    ["/panel/admin/users/new", "تعریف کاربر", "users"],
  ];
  for (const width of [1440, 1024, 768, 430, 390, 360, 320]) {
    for (const [path, heading, active] of adminPages) {
      const page = await browser.newPage({ viewport: { width, height: 900 } });
      try {
        await page.addInitScript(() => sessionStorage.setItem("moon.auth.dev-panel-preview", "internal"));
        await page.route("**/*", route => {
          const url = new URL(route.request().url());
          if (url.origin !== base) return route.abort();
          if (url.pathname.startsWith("/api/")) return route.fulfill({ status: 503, body: "" });
          return route.continue();
        });
        await page.goto(base + path, { waitUntil: "domcontentloaded" });
        await page.getByRole("heading", { name: heading, exact: true }).waitFor({ state: "visible" });
        const side = page.locator(".admin-shared-sidebar");
        const main = page.locator('[data-name="Main Content"]');
        await side.waitFor({ state: "visible" });
        await main.waitFor({ state: "visible" });
        await side.locator('a[aria-current="page"]').waitFor({ state: "visible" });
        const geometry = await page.evaluate(() => {
          const main = document.querySelector('[data-name="Main Content"]');
          const sidebar = document.querySelector(".admin-shared-sidebar");
          const rect = (element) => {
            const value = element.getBoundingClientRect();
            return { left: value.left, right: value.right, width: value.width };
          };
          return {
            viewport: window.innerWidth,
            scrollWidth: document.documentElement.scrollWidth,
            main: rect(main),
            sidebar: rect(sidebar),
          };
        });
        assert.ok(geometry.main.width > 0, path + " main has layout width");
        assert.ok(geometry.main.left >= -1 && geometry.main.right <= width + 1, path + " main stays inside viewport " + JSON.stringify(geometry));
        assert.ok(geometry.sidebar.left >= -1 && geometry.sidebar.right <= width + 1, path + " sidebar stays inside viewport " + JSON.stringify(geometry));
        assert.ok(geometry.scrollWidth <= width + 2, path + " no document horizontal overflow " + JSON.stringify(geometry));
        if(path==="/panel/admin/users") {
          await page.getByRole("table",{name:"فهرست کاربران سامانه",exact:true}).waitFor();
          assert.deepEqual(await page.getByRole("table",{name:"فهرست کاربران سامانه",exact:true}).locator("thead th").allTextContents(),["کاربر / سازمان","نقش","وضعیت","شماره موبایل","دسترسی","اقدام"]);
        }
        if(width<=768&&(path==="/panel/admin/users"||path==="/panel/admin/users/new")){
          const fields=await main.locator(".moon-users-filters input,.moon-users-filters select,.moon-user-form-step .admin-form-input").evaluateAll(nodes=>nodes.filter(el=>el.getBoundingClientRect().width>0).map(el=>{const r=el.getBoundingClientRect();return {h:r.height,w:r.width,left:r.left,right:r.right,font:parseFloat(getComputedStyle(el).fontSize)};}));
          assert.ok(fields.length>0&&fields.every(r=>r.h>=44&&r.w>=44&&r.font>=16&&r.left>=-1&&r.right<=width+1),"admin mobile form geometry "+path+" "+width);
        }
        if(path==="/panel/admin/users/new") {
          assert.equal(await page.locator(".moon-user-form-step").count(),3);
          await page.getByLabel("نام و نام خانوادگی",{exact:true}).fill("کاربر آزمایشی");
          await page.getByLabel("شماره موبایل",{exact:true}).fill("۰۹۱۲۳۴۵۶۷۸۹");
          assert.equal(await page.locator(".moon-user-review-summary dd").first().textContent(),"کاربر آزمایشی");
          assert.equal(await page.getByRole("button",{name:"ثبت و تأیید دسترسی",exact:true}).isDisabled(),true);
          assert.equal(await page.getByLabel("سازمان / مجموعه",{exact:true}).isDisabled(),true);
        }
        await captureResponsiveEvidence(page,"panels","admin-workspace",path);
        console.log("Admin shared workspace:", path, width);
      } finally { await page.close(); }
    }
  }

  // Admin directory and project oversight: mock-only authorized read paths.
  for(const width of [320,360,390,430,768,1024,1440]){
    const page=await browser.newPage({viewport:{width,height:900}});
    const oid="00000000-0000-0000-0000-000000000401",pid="00000000-0000-0000-0000-000000000402";
    const date="2026-12-01T04:30:00Z";
    const long="متن‌آزمایشی‌طولانی‌".repeat(12);
    const orgs=[{organizationId:oid,name:"شرکت آزمایشی",type:"company",status:"active",activeMemberCount:1,createdAtUtc:date},{organizationId:"fixture-startup",name:"استارتاپ آزمایشی",type:"startup",status:"active",activeMemberCount:1,createdAtUtc:date},{organizationId:"fixture-organization",name:"سازمان آزمایشی",type:"supervisor",status:"inactive",activeMemberCount:0,createdAtUtc:date}];
    const project={projectId:pid,startupId:"fixture-startup",startupName:"استارتاپ آزمایشی",status:"draft",currentVersionNumber:1,versionId:"fixture-version",title:"پروژه آزمایشی",isLocked:false,fundingTargetMinor:"123456789",fundingTargetCurrency:"IRR",createdAtUtc:date,description:long,planSections:[{title:"طرح آزمایشی",fields:[{label:"شرح",value:long}],rows:[]}]};
    let writes=0,denied=false;
    try{
      await page.addInitScript(()=>{sessionStorage.setItem("moon.auth.dev-panel-preview","internal");sessionStorage.setItem("moon.auth.session",JSON.stringify({accessToken:"fixture-admin-token",expiresAt:Date.now()+600000,roles:["system_admin"]}));});
      await page.route("**/*",route=>{
        const url=new URL(route.request().url());if(url.origin!==base)return route.abort();
        if(url.pathname.startsWith("/api/")&&route.request().method()!=="GET"){writes++;return route.fulfill({status:503,body:""});}
        if(url.pathname==="/api/v1/me")return route.fulfill({json:{userId:"fixture-admin",externalSubject:"fixture",isActive:true,identityRoles:["system_admin"],memberships:[]}});
        if(url.pathname==="/api/v1/admin/organization-directory")return route.fulfill({json:orgs});
        if(url.pathname==="/api/v1/admin/management/projects")return route.fulfill({json:{items:[project],page:1,pageSize:50,total:1}});
        if(url.pathname==="/api/v1/admin/management/projects/"+pid)return denied?route.fulfill({status:403,body:""}):route.fulfill({json:project});
        if(url.pathname.startsWith("/api/"))return route.fulfill({status:503,body:""});return route.continue();
      });
      const go=path=>page.goto(base+"/panel/admin"+path,{waitUntil:"domcontentloaded"});
      const bounds=async(label,selector)=>{
        if(width>768)return;
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),label+" document bounds "+width);
        const nodes=page.locator(selector);assert.ok(await nodes.count()>0,label+" present");
        assert.ok(await nodes.evaluateAll(els=>els.every(el=>{const r=el.getBoundingClientRect();return r.width>0&&r.left>=-1&&r.right<=innerWidth+1;})),label+" viewport bounds "+width);
      };
      for(const [suffix,name] of [["/companies","شرکت آزمایشی"],["/startups","استارتاپ آزمایشی"],["/organizations","سازمان آزمایشی"]]){
        await go(suffix);
        await page.locator(".moon-directory-table").getByRole("rowheader",{name,exact:true}).waitFor();
        await bounds("admin directory "+suffix,".moon-directory-filters,.moon-directory-table");
        const search=page.getByLabel("نام مجموعه",{exact:true});
        await search.fill("نام ناموجود");
        await page.getByText("نتیجه‌ای مطابق فیلترها یافت نشد.",{exact:true}).waitFor();
        await search.fill("");
        await page.locator(".moon-directory-table").getByRole("rowheader",{name,exact:true}).waitFor();
        if(width<=768){const fields=await page.locator(".moon-directory-filters input,.moon-directory-filters select").evaluateAll(els=>els.map(el=>{const r=el.getBoundingClientRect();return r.height>=44&&r.left>=-1&&r.right<=innerWidth+1&&parseFloat(getComputedStyle(el).fontSize)>=16;}));assert.ok(fields.length===2&&fields.every(Boolean),"admin directory controls "+width);}
      }
      await go("/organizations/"+oid);
      await page.getByRole("heading",{name:"شرکت آزمایشی",exact:true}).waitFor();
      await bounds("admin organization detail",".admin-form-grid");
      for(const suffix of ["/projects","/funding"]){
        await go(suffix);
        await page.locator(".moon-directory-table").getByRole("rowheader",{name:project.title,exact:true}).waitFor();
        await bounds("admin project list "+suffix,".moon-directory-filters,.moon-directory-table");
        await go(suffix+"/"+pid);
        await page.getByRole("heading",{name:project.title,exact:true}).waitFor();
        await bounds("admin project detail "+suffix,".moon-project-facts,.moon-project-description");
      }
      denied=true;await go("/projects/"+pid);
      await page.getByRole("alert").filter({hasText:"دریافت اطلاعات پروژه انجام نشد."}).waitFor();
      assert.equal(await page.locator(".moon-project-facts").count(),0);
      assert.equal(writes,0,"admin layout fixtures remain read-only");
    }finally{await page.close();}
  }

  // Admin finance, records, support and company applications: mock-only read paths.
  for(const width of [320,360,390,430,768,1024,1440]){
    const page=await browser.newPage({viewport:{width,height:900}});
    const id="00000000-0000-0000-0000-000000000501",date="2026-12-01T04:30:00Z";
    const long="شرح‌آزمایشی‌طولانی‌".repeat(12);
    const entry=category=>({id,submission:{commandId:"fixture-command",category,amount:"123456789",currency:"IRR",occurredOn:"2026-12-01",sourceRef:long,transactionRef:"fixture-transaction",evidenceRef:"fixture-evidence",description:long,projectId:null},recordedAtUtc:date,status:"submitted_unverified"});
    const record={id,projectId:"fixture-project",projectTitle:"پروژه آزمایشی سوابق",action:"project.submitted",occurredAtUtc:date};
    const ticket={id,trackingCode:"123456",title:"درخواست آزمایشی پشتیبانی",topic:"general",audience:"company",status:"received",submittedAtUtc:date,name:"نماینده آزمایشی",mobile:"09123456789",email:null,description:long,responseNote:null,assignedToSubject:null,revision:1,updatedAtUtc:date};
    const company={id,name:"شرکت آزمایشی ثبت‌نام",trackingCode:"123456",status:"pending_review",submittedAtUtc:date,representativeFirstName:"نماینده",representativeLastName:"آزمایشی",mobile:"09123456789",address:long};
    let writes=0,deny=false;
    try{
      await page.addInitScript(()=>{sessionStorage.setItem("moon.auth.dev-panel-preview","internal");sessionStorage.setItem("moon.auth.session",JSON.stringify({accessToken:"fixture-admin-token",expiresAt:Date.now()+600000,roles:["system_admin"]}));});
      await page.route("**/*",route=>{
        const url=new URL(route.request().url());if(url.origin!==base)return route.abort();
        if(url.pathname.startsWith("/api/")&&route.request().method()!=="GET"){writes++;return route.fulfill({status:503,body:""});}
        const api=url.pathname;
        if(api==="/api/v1/me")return route.fulfill({json:{userId:"fixture-admin",externalSubject:"fixture",isActive:true,identityRoles:["system_admin"],memberships:[]}});
        for(const [domain,category] of [["revenues","MOON_REVENUE_EMDAD"],["fund","FUND_CAPITAL_FROM_MOON"]]){
          const root="/api/v1/admin-panel/own-finance/"+domain;
          if(api===root)return route.fulfill({json:{items:[entry(category)],hasNextPage:false,canRecord:true}});
          if(api===root+"/"+id)return deny?route.fulfill({status:403,body:""}):route.fulfill({json:entry(category)});
        }
        if(api==="/api/v1/admin/project-records")return route.fulfill({json:{items:[record],hasNextPage:false}});
        if(api==="/api/v1/admin/project-records/"+id)return route.fulfill({json:record});
        if(api==="/api/v1/admin/support-requests")return route.fulfill({json:[ticket]});
        if(api==="/api/v1/admin/support-requests/"+id)return route.fulfill({json:ticket});
        if(api==="/api/v1/admin/company-applications")return route.fulfill({json:[company]});
        if(api==="/api/v1/admin/company-applications/"+id)return route.fulfill({json:company});
        if(api==="/api/v1/admin/settings/footer-contact")return route.fulfill({json:{revision:1,phone:"",email:"fixture@example.invalid",address:long,instagramUrl:null,linkedInUrl:null,telegramUrl:null,baleUrl:null,updatedAtUtc:date}});
        if(api==="/api/v1/admin/management/content/news"||api==="/api/v1/admin/management/content/trusted-companies")return route.fulfill({json:[]});
        if(api==="/api/v1/admin/management/content/hero/meta")return route.fulfill({json:null});
        if(api==="/api/v1/admin/users/"+id)return route.fulfill({json:{userId:id,externalSubject:"fixture",displayName:long,mobile:"09123456789",isActive:true,isSystemAdmin:false,createdAtUtc:date,memberships:[{membershipId:id,organizationId:"fixture-company",organizationName:"شرکت آزمایشی",organizationType:"company",roleId:"fixture-role",roleCode:"company",roleName:"Company",isActive:true}]}});
        if(api.startsWith("/api/"))return route.fulfill({status:503,body:""});return route.continue();
      });
      const go=path=>page.goto(base+"/panel/admin"+path,{waitUntil:"domcontentloaded"});
      const bounds=async(label,selector)=>{
        if(width>768)return;
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),label+" document bounds "+width);
        const nodes=page.locator(selector);assert.ok(await nodes.count()>0,label+" present");
        assert.ok(await nodes.evaluateAll(els=>els.every(el=>{const r=el.getBoundingClientRect();return r.width>0&&r.left>=-1&&r.right<=innerWidth+1;})),label+" viewport bounds "+width);
      };
      const controls=async(label,selector)=>{
        if(width>768)return;
        const nodes=page.locator(selector);
        assert.ok(await nodes.count()>0,label+" present");
        assert.ok(await nodes.evaluateAll(els=>els.every(el=>{const r=el.getBoundingClientRect();return r.height>=44&&r.left>=-1&&r.right<=innerWidth+1&&parseFloat(getComputedStyle(el).fontSize)>=16;})),label+" controls "+width);
      };
      for(const suffix of ["/revenues","/fund"]){
        await go(suffix);
        await page.getByRole("table",{name:"سوابق مالی"}).waitFor();
        await controls("admin finance "+suffix,".admin-own-finance fieldset input,.admin-own-finance fieldset select,.admin-own-finance fieldset textarea");
        await bounds("admin finance "+suffix,".admin-own-finance fieldset,.admin-own-finance .moon-directory-table");
        const trigger=page.locator(".admin-own-finance .startup-date-trigger");await trigger.click();
        await page.locator(".startup-date-calendar").waitFor();
        await bounds("admin finance calendar",".admin-own-finance .startup-date-calendar");
        await trigger.press("Escape");
        await page.getByRole("link",{name:"مشاهدهٔ سابقه",exact:true}).click();
        await page.getByText("مبلغ ثبت‌شده",{exact:true}).waitFor();
        await bounds("admin finance detail",".admin-own-finance .aineh-review-card");
      }
      await go("/reports");
      await page.getByRole("rowheader",{name:record.projectTitle}).waitFor();
      await controls("admin report filters",".moon-directory-filters input,.moon-directory-filters select");
      await bounds("admin records",".moon-directory-table");
      await page.getByRole("link",{name:"مشاهدهٔ سابقه",exact:true}).click();
      await page.getByRole("heading",{name:"ارسال پروژه به آینه",exact:true}).waitFor();
      await bounds("admin record detail",".aineh-review-main .aineh-review-card");
      await go("/support-requests");
      await page.getByRole("button",{name:new RegExp(ticket.title)}).click();
      await page.locator(".admin-support-detail").waitFor();
      await controls("admin support",".admin-support-detail select,.admin-support-detail textarea");
      await bounds("admin support",".admin-support-detail");
       if(width<=768){
         const support=page.locator(".admin-support-detail");
         const paragraph=support.getByText("توضیحات: "+long,{exact:true});
         await paragraph.waitFor();
         assert.ok(await paragraph.evaluate(el=>{
           const card=el.closest(".admin-support-detail").getBoundingClientRect();
           const range=document.createRange();range.selectNodeContents(el);
           return Array.from(range.getClientRects()).every(r=>r.left>=card.left-1&&r.right<=card.right+1&&r.left>=-1&&r.right<=innerWidth+1);
         }),"long support ticket text stays readable "+width);
         assert.ok(await support.evaluate(el=>el.scrollWidth<=el.clientWidth+2),"support card has no clipped content "+width);
       }
      await go("/company-applications");
      await page.getByRole("rowheader",{name:company.name}).waitFor();
      await page.getByRole("button",{name:"بررسی و تصمیم",exact:true}).click();
      const dossier=page.locator('section[aria-label="پروندهٔ ثبت‌نام شرکت"]');
      await dossier.waitFor();
      assert.equal(await dossier.getByRole("button",{name:"تأیید و فعال‌سازی حساب",exact:true}).isDisabled(),true);
      await dossier.getByRole("button",{name:"رد درخواست",exact:true}).click();
      await controls("admin rejection",".aineh-review-card[aria-label] textarea");
      assert.equal(await dossier.getByRole("button",{name:"ثبت رد درخواست",exact:true}).isDisabled(),true);
      await bounds("admin company dossier",'section[aria-label="پروندهٔ ثبت‌نام شرکت"]');
      await dossier.getByRole("button",{name:"بازگشت",exact:true}).click();
      await go("/settings");
      await page.locator(".admin-content-editor").waitFor();
      await controls("admin news editor",".admin-content-editor .admin-content-input");
      await bounds("admin news editor",".admin-content-row,.admin-content-editor,.admin-content-list");
      await page.getByRole("button",{name:"ویدئوی هیرو",exact:true}).click();
      await page.locator(".admin-content-video-preview").waitFor();
      await bounds("admin hero",".admin-content-hero,.admin-content-video-preview");
      await page.getByRole("button",{name:"شرکت‌های همراه",exact:true}).click();
      await page.locator(".moon-settings-content .admin-content-row").waitFor();
      await bounds("admin trusted companies",".moon-settings-content .admin-content-row");
      await page.getByRole("button",{name:"اطلاعات تماس فوتر",exact:true}).click();
      await page.locator(".footer-contact-editor form").waitFor();
      await controls("admin footer",".footer-contact-editor input,.footer-contact-editor textarea");
      await bounds("admin footer",".footer-contact-editor");
      await page.getByRole("button",{name:"کاربران داخلی",exact:true}).click();
      assert.equal(await page.getByRole("button",{name:"کاربران داخلی",exact:true}).getAttribute("aria-pressed"),"true");
      await go("/users/"+id);
      await page.getByRole("heading",{name:"عضویت‌ها و نقش‌ها",exact:true}).waitFor();
      await bounds("admin user detail",".admin-form-grid,.admin-users-table");
      await go("/roles");await page.waitForURL("**/panel/admin/users");
      await go("/settings/principal-appointments");await page.waitForURL("**/panel/admin/users#manager-appointments");
      deny=true;await go("/fund/"+id);
      await page.getByRole("alert").filter({hasText:"مجوز عملیات تأیید نشد."}).waitFor();
      assert.equal(await page.locator(".admin-own-finance .aineh-review-facts").count(),0);
      assert.equal(writes,0,"admin finance/support responsive fixtures remain read-only");
    }finally{await page.close();}
  }

  // Retired independent fund panel stays unavailable, including unmatched descendants.
  for(const width of [320,360,390,430,768,1024,1440]){
    const page=await browser.newPage({viewport:{width,height:900}});
    try{
      await page.addInitScript(()=>sessionStorage.setItem("moon.auth.dev-panel-preview","internal"));
      let writes=0;
      await page.route("**/*",route=>{
        const url=new URL(route.request().url());if(url.origin!==base)return route.abort();
        if(url.pathname.startsWith("/api/")){if(route.request().method()!=="GET")writes++;return route.fulfill({status:503,body:""});}
        return route.continue();
      });
      for(const path of ["","/unknown-fixture","/resources","/resources/detail","/investments","/investments/detail","/profit-returns","/profit-returns/detail","/cycle-returns","/cycle-returns/detail","/profit-split","/profit-split/detail","/reports"]){
        await page.goto(base+"/panel/fund-manager"+path,{waitUntil:"domcontentloaded"});
        const card=page.locator(".moon-operation-retired .moon-operation-card");
        await card.getByRole("heading",{name:"مسیر قدیمی صندوق",exact:true}).waitFor();
        await card.getByText("اطلاعات و عملیات معتبر: ناموجود",{exact:true}).waitFor();
        assert.equal(await card.locator("form,input,button").count(),0);
        assert.equal(await page.locator(".moon-operation-retired button").count(),1);
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"retired fund document bounds "+path+" "+width);
        assert.ok(await card.evaluate(el=>{const r=el.getBoundingClientRect();return r.left>=-1&&r.right<=innerWidth+1;}),"retired fund card bounds "+width);
      }
      assert.equal(writes,0);
    }finally{await page.close();}
  }

  // Aineh desktop sidebar must keep identical viewport geometry across short/long pages.
  const ainehPage=await browser.newPage({viewport:{width:1440,height:900}});
  try{
    await ainehPage.addInitScript(()=>sessionStorage.setItem("moon.auth.dev-panel-preview","internal"));
    await ainehPage.route("**/*",route=>{
      const url=new URL(route.request().url());
      if(url.origin!==base)return route.abort();
      if(url.pathname.startsWith("/api/"))return route.fulfill({status:503,body:""});
      return route.continue();
    });
    let baseline;
    for(const suffix of ["","/startup-evaluations","/project-evaluations","/milestone-evaluations","/reports","/evaluation-history","/settings","/delegation"]){
      await ainehPage.goto(base+"/panel/creative-house"+suffix,{waitUntil:"domcontentloaded"});
      const side=ainehPage.locator(".aineh-sidebar");
      await side.waitFor({state:"visible"});
      await ainehPage.locator(".aineh-page-header h1").waitFor({state:"visible"});
      await ainehPage.evaluate(()=>document.fonts.ready);
      const geometry=await side.boundingBox();
      if(!baseline)baseline=geometry;
      else for(const key of ["x","y","width","height"])assert.ok(Math.abs(geometry[key]-baseline[key])<=1,"Aineh stable "+suffix+" "+key);
      if(!suffix){
        const arrows=ainehPage.locator(".aineh-operation-arrow path");
        assert.equal(await arrows.count(),3);
        assert.equal(await arrows.first().getAttribute("d"),"m15 6-6 6 6 6");
      }
      const main=ainehPage.locator(".aineh-workspace > main");
      await main.evaluate(el=>{const spacer=document.createElement("div");spacer.style.cssText="height:2000px;flex-shrink:0";el.append(spacer);el.scrollTop=500;});
      assert.ok(await main.evaluate(el=>el.scrollTop)>0,"main scrolls independently");
      const after=await side.boundingBox();
      assert.ok(Math.abs(after.y-geometry.y)<=1,"sidebar stays anchored on scroll");
    }
  }finally{await ainehPage.close();}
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

  // Aineh browser contract: all seven tabs mount their own workspace, use one sidebar,
  // and display API-backed data or explicit failures (mock transport, not production QA).
  const aineh = await browser.newPage({viewport:{width:1440,height:900}});
  try {
    await aineh.addInitScript(()=>{
      sessionStorage.setItem("moon.auth.session",JSON.stringify({accessToken:"fixture-token",expiresAt:Date.now()+600000,roles:["creative_house_manager"]}));
    });
    let denyDashboard=false;
    let holdIdentity=null;
    const projectId="00000000-0000-4000-8000-000000000123";
    const identity={userId:"fixture-user",externalSubject:"fixture",displayName:"Fixture Aineh",isActive:true,identityRoles:["creative_house_manager"],memberships:[{membershipId:"fixture-membership",organizationId:"fixture-house",organizationName:"Fixture house",organizationType:"creative_house",roleCode:"creative_house_manager",roleName:"مدیر خانه خلاق"}]};
    await aineh.route("**/*",async route=>{
      const url=new URL(route.request().url()), path=url.pathname;
      if(url.origin!==base)return route.abort();
      if(path==="/api/v1/me"){if(holdIdentity)await holdIdentity;return route.fulfill({json:identity});}
      if(path==="/api/v1/creative-house/project-access")return route.fulfill({json:{productOwnerRole:false,activeAinehProductOwnerMembership:false,creativeHouseManagerRole:true,effectiveCreativeHouseManager:true,canReadProjectWorkspaces:true,canApproveStartupRepresentative:true}});
      if(path==="/api/v1/creative-house/dashboard")return denyDashboard?route.fulfill({status:403,body:""}):route.fulfill({json:{activeRegisteredStartups:7,pendingStartupApplications:2,pendingStartupActivations:1,submittedProjectReviewQueue:3,publishedProjects:4,accessScope:"full",asOfUtc:"2026-11-30T12:00:00Z"}});
      if(path==="/api/v1/creative-house/startup-applications")return route.fulfill({json:[]});
      if(path==="/api/v1/creative-house/project-review-queue")return route.fulfill({json:{items:[],total:0,page:1,pageSize:30}});
      if(path==="/api/v1/creative-house/project-followup")return route.fulfill({json:{items:[{projectId,title:"Fixture project",startupName:"Fixture startup"}],hasNextPage:false}});
      if(path==="/api/v1/creative-house/evaluation-history")return route.fulfill({json:{items:[],hasNextPage:false}});
      if(path.startsWith("/api/"))return route.fulfill({status:503,body:""});
      return route.continue();
    });
    const root="/panel/creative-house";
    const cases=[
      ["","داشبورد خانه خلاق آینه","استارتاپ‌های ثبت‌شده فعال"],
      ["/startup-evaluations","ارزیابی استارتاپ‌ها","در این صفحه پرونده‌ای وجود ندارد."],
      ["/project-evaluations","ارزیابی پروژه‌ها","پرونده‌ای در این فهرست یافت نشد."],
      ["/milestone-evaluations","ارزیابی مراحل پروژه","مشاهده مراحل"],
      ["/reports","گزارش‌ها","مشاهده گزارش‌ها"],
      ["/evaluation-history","سوابق ارزیابی","تصمیم اولیه‌ای در این فهرست ثبت نشده است."],
      ["/settings","تنظیمات حساب","حساب فعال"]
    ];
    for(const [suffix,heading,content] of cases){
      await aineh.goto(base+root+suffix,{waitUntil:"domcontentloaded"});
      await aineh.getByRole("heading",{name:heading,exact:true}).waitFor({state:"visible"});
      if(suffix==="/milestone-evaluations"||suffix==="/reports"){
        const action=aineh.getByRole("table").getByRole("link",{name:content,exact:true});
        await action.waitFor({state:"visible"});
        assert.equal(await action.getAttribute("href"),root+suffix+"?"+new URLSearchParams({project:projectId}));
      }else{
        await aineh.getByText(content,{exact:true}).first().waitFor({state:"visible"});
      }
      assert.equal(await aineh.locator(".aineh-sidebar").count(),1);
      assert.equal(await aineh.locator(".aineh-sidebar nav a[aria-current=page]").getAttribute("href"),root+suffix);
      console.log("Aineh workspace:",suffix||"/");
    }
    // Check each existing authorized workspace, not only the dashboard, on narrow screens.
    for(const width of [320,360,390,430,768]){
      await aineh.setViewportSize({width,height:900});
      for(const [suffix,heading] of cases){
        await aineh.goto(base+root+suffix,{waitUntil:"domcontentloaded"});
        await aineh.getByRole("heading",{name:heading,exact:true}).waitFor({state:"visible"});
        const scope=aineh.locator(".moon-creative-house-mobile-scope");
        await scope.waitFor({state:"visible"});
        const box=await scope.locator('[data-name="Main Content"]').boundingBox();
        assert.ok(box&&box.width>0&&box.x>=-1&&box.x+box.width<=width+1,"creative-house main bounds "+suffix+" "+width);
        assert.ok(await aineh.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"creative-house document bounds "+suffix+" "+width);
        const actions=await scope.locator(".aineh-header-actions button,.aineh-header-actions .aineh-action").evaluateAll(nodes=>nodes.filter(el=>el.getBoundingClientRect().width>0).map(el=>el.getBoundingClientRect().height));
        assert.ok(actions.every(h=>h>=44),"creative-house header touch targets "+suffix+" "+width);
      }
    }
    // Legacy routes preserve their existing redirect/list/unavailable contracts.
    for(const width of [320,360,390,430,768,1024,1440]){
      await aineh.setViewportSize({width,height:900});
      await aineh.goto(base+root+"/startup-evaluations/detail",{waitUntil:"domcontentloaded"});
      await aineh.waitForURL(url=>url.pathname===root+"/startup-evaluations");
      await aineh.getByRole("heading",{name:"ارزیابی استارتاپ‌ها",exact:true}).waitFor();
      await aineh.goto(base+root+"/project-evaluations/detail",{waitUntil:"domcontentloaded"});
      await aineh.getByRole("heading",{name:"ارزیابی پروژه‌ها",exact:true}).waitFor();
      for(const suffix of ["/milestone-evaluations/detail","/reports/detail"]){
        await aineh.goto(base+root+suffix,{waitUntil:"domcontentloaded"});
        const card=aineh.locator(".moon-operation-card");
        await card.getByText("اطلاعات و عملیات معتبر: ناموجود",{exact:true}).waitFor();
        assert.equal(await card.locator("form,input,button").count(),0);
        assert.ok(await aineh.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"legacy Aineh document bounds "+suffix+" "+width);
        assert.ok(await card.evaluate(el=>{const r=el.getBoundingClientRect();return r.left>=-1&&r.right<=innerWidth+1;}),"legacy Aineh card bounds "+width);
      }
    }
    await aineh.setViewportSize({width:1440,height:900});
    await aineh.goto(base+root+"/settings",{waitUntil:"domcontentloaded"});
    await aineh.getByText("شرایط پایه مشاهده اطلاعات پروژه‌ها",{exact:true}).waitFor({state:"visible"});
    await aineh.locator(".aineh-access-checks .aineh-setting-flag.yes").last().waitFor({state:"visible"});
    assert.equal(await aineh.locator(".aineh-access-checks .aineh-setting-flag.yes").count(),3);
    assert.equal(await aineh.getByRole("link",{name:/مدیریت اختیارات و پذیرش انتصاب/}).getAttribute("href"),root+"/delegation");
    // Real protected navigation (not dev bypass): keep the very same sidebar DOM node
    // and geometry while the next route is blocked on authoritative identity.
    for(const viewport of [{width:1440,height:900},{width:1366,height:768}]){
      await aineh.setViewportSize(viewport);
      const side=aineh.locator(".aineh-sidebar");
      await aineh.evaluate(()=>document.fonts.ready);
      const node=await side.elementHandle();
      assert.ok(node,"persistent sidebar node exists");
      const baseline=await side.boundingBox();
      const sameSidebar=async()=>{
        assert.equal(await node.evaluate(el=>el===document.querySelector(".aineh-sidebar")),true,"sidebar must not remount");
        const rect=await side.boundingBox();
        assert.ok(rect&&baseline);
        for(const key of ["x","y","width","height"])assert.ok(Math.abs(rect[key]-baseline[key])<=1,"sidebar geometry during client navigation: "+key);
      };
      let releaseIdentity;
      holdIdentity=new Promise(resolve=>{releaseIdentity=resolve;});
      try{
        await side.locator('nav a[href="'+root+'"]').click();
        await aineh.locator(".aineh-route-loading").waitFor({state:"visible"});
        assert.equal(await aineh.getByRole("heading",{name:cases[0][1],exact:true}).count(),0,"new protected content stays closed during identity check");
        await sameSidebar();
      }finally{holdIdentity=null;releaseIdentity();}
      await aineh.getByRole("heading",{name:cases[0][1],exact:true}).waitFor({state:"visible"});
      await sameSidebar();
      for(const [suffix,heading] of cases.slice(1)){
        await side.locator('nav a[href="'+root+suffix+'"]').click();
        await aineh.getByRole("heading",{name:heading,exact:true}).waitFor({state:"visible"});
        await sameSidebar();
      }
      await aineh.getByRole("link",{name:/مدیریت اختیارات و پذیرش انتصاب/}).click();
      await aineh.getByRole("heading",{name:"مدیریت کاربران آینه",exact:true}).waitFor({state:"visible"});
      await sameSidebar();
      await side.locator('nav a[href="'+root+'/settings"]').click();
      await aineh.getByRole("heading",{name:"تنظیمات حساب",exact:true}).waitFor({state:"visible"});
      await sameSidebar();
      await node.dispose();
    }
    // Real component / mocked API: separate dossier, explicit OTP approval, persisted readback.
    const caseId="00000000-0000-4000-8000-000000000456";
    let caseStatus="pending_review", approvalPosts=0;
    await aineh.route("**/api/v1/creative-house/startup-applications**",route=>{
      const url=new URL(route.request().url());
      if(url.pathname.endsWith("/approve")){
        assert.equal(route.request().method(),"POST");
        assert.deepEqual(route.request().postDataJSON(),{confirmReview:true});
        approvalPosts++;caseStatus="approved";return route.fulfill({status:204});
      }
      return route.fulfill({json:[{id:caseId,name:"Fixture startup",contactName:"Fixture representative",mobile:"09000000000",email:"fixture@example.invalid",description:"Fixture solution",team:"Fixture team",product:"Fixture product",audience:"Fixture audience",hasPitchDeck:true,status:caseStatus,rejectionReason:null,submittedAtUtc:"2026-11-30T12:00:00Z"}]});
    });
    await aineh.goto(base+root+"/startup-evaluations",{waitUntil:"domcontentloaded"});
    await aineh.getByRole("link",{name:"مشاهده پرونده"}).waitFor({state:"visible"});
    await aineh.getByPlaceholder("نام استارتاپ یا نماینده").fill("not present");
    await aineh.getByText("پرونده‌ای مطابق فیلترهای این صفحه یافت نشد.",{exact:true}).waitFor({state:"visible"});
    await aineh.getByRole("button",{name:"پاک کردن فیلتر"}).click();
    await aineh.getByRole("link",{name:"مشاهده پرونده"}).click();
    await aineh.getByRole("heading",{name:"بررسی پرونده استارتاپ",exact:true}).waitFor({state:"visible"});
    await aineh.getByText("Fixture solution",{exact:true}).waitFor({state:"visible"});
    const approveButton=aineh.getByRole("button",{name:"تأیید و فعال‌سازی ورود پیامکی"});
    await approveButton.waitFor({state:"visible"});
    assert.equal(await approveButton.isDisabled(),true);
    assert.equal(await aineh.locator('input[type="password"]').count(),0);
    // Populated dossier must fit every supported narrow viewport before any mocked decision.
    const dossierBounds=async(label,selector,width)=>{
      assert.ok(await aineh.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),label+" document bounds "+width);
      const nodes=aineh.locator(selector);assert.ok(await nodes.count()>0,label+" present");
      assert.ok(await nodes.evaluateAll(els=>els.every(el=>{const r=el.getBoundingClientRect();return r.width>0&&r.left>=-1&&r.right<=innerWidth+1;})),label+" viewport bounds "+width);
    };
    for(const width of [320,360,390,430,768]){
      await aineh.setViewportSize({width,height:900});
      await dossierBounds("startup evaluation detail",".aineh-case-hero,.aineh-case-detail-grid,.aineh-case-decision-form,.aineh-case-rejection-form",width);
      assert.equal(await approveButton.isDisabled(),true);
      assert.ok(await approveButton.evaluate(el=>el.getBoundingClientRect().height>=44),"startup approval target "+width);
      const reason=aineh.locator('select[name="rejectionReason"]');
      assert.ok(await reason.evaluate(el=>{const r=el.getBoundingClientRect();return r.height>=44&&r.left>=-1&&r.right<=innerWidth+1&&parseFloat(getComputedStyle(el).fontSize)>=16;}),"startup rejection field "+width);
    }
    assert.equal(approvalPosts,0);
    await aineh.setViewportSize({width:1440,height:900});
    await aineh.locator('input[name="confirmReview"]').check();
    await approveButton.click();
    await aineh.getByText("حساب استارتاپ تأیید و فعال شده است.",{exact:true}).waitFor({state:"visible"});
    assert.equal(approvalPosts,1);
    await aineh.getByRole("link",{name:"بازگشت به فهرست"}).click();
    await aineh.getByRole("heading",{name:"ارزیابی استارتاپ‌ها",exact:true}).waitFor({state:"visible"});
    await aineh.getByRole("table").getByText("تأیید و فعال شده",{exact:true}).waitFor({state:"visible"});
    await aineh.unroute("**/api/v1/creative-house/startup-applications**");
    // Rejection is a real manager-authorized command: reason and explicit confirmation are required.
    const rejectedCaseId="00000000-0000-4000-8000-000000000457";
    let rejectedStatus="pending_review", rejectionPosts=0, savedRejectionReason=null;
    await aineh.route("**/api/v1/creative-house/startup-applications**",route=>{
      const url=new URL(route.request().url());
      if(url.pathname.endsWith("/reject")){
        assert.equal(route.request().method(),"POST");
        const body=route.request().postDataJSON();
        assert.equal(body.confirmReview,true);
        assert.equal(body.reason,"INSUFFICIENT_DOCUMENTS");
        assert.match(body.commandId,/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i);
        rejectionPosts++;savedRejectionReason="ناکافی بودن مستندات";rejectedStatus="rejected";
        return route.fulfill({status:204});
      }
      return route.fulfill({json:[{id:rejectedCaseId,name:"Fixture rejected startup",contactName:"Fixture representative",mobile:"09000000000",email:"fixture@example.invalid",description:"Fixture solution",team:"Fixture team",product:"Fixture product",audience:"Fixture audience",hasPitchDeck:true,status:rejectedStatus,rejectionReason:savedRejectionReason,submittedAtUtc:"2026-11-30T12:00:00Z"}]});
    });
    await aineh.goto(base+root+"/startup-evaluations",{waitUntil:"domcontentloaded"});
    await aineh.getByRole("link",{name:"مشاهده پرونده"}).waitFor({state:"visible"});
    await aineh.getByRole("link",{name:"مشاهده پرونده"}).click();
    await aineh.getByRole("heading",{name:"بررسی پرونده استارتاپ",exact:true}).waitFor({state:"visible"});
    const rejectButton=aineh.getByRole("button",{name:"رد درخواست استارتاپ",exact:true});
    await rejectButton.waitFor({state:"visible"});
    assert.equal(await rejectButton.isDisabled(),true);
    const reasons=aineh.locator('select[name="rejectionReason"]');
    assert.deepEqual(await reasons.locator("option").allTextContents(), ["انتخاب دلیل رد","فعالیت خارج از حوزه مأموریت آینه","نداشتن محصول یا نمونه اولیه","نداشتن تیم اجرایی مناسب","مشخص نبودن مدل کسب‌وکار","نداشتن جنبه نوآورانه","ناکافی بودن مستندات","تکراری بودن درخواست"]);
    assert.equal(await aineh.locator('textarea[name="rejectionReason"]').count(),0);
    await reasons.selectOption("INSUFFICIENT_DOCUMENTS");
    await aineh.locator('input[name="confirmReject"]').check();
    await rejectButton.click();
    await aineh.getByText("درخواست رد شده است.",{exact:true}).waitFor({state:"visible"});
    await aineh.getByText("ناکافی بودن مستندات",{exact:false}).waitFor({state:"visible"});
    assert.equal(rejectionPosts,1);
    await aineh.getByRole("link",{name:"بازگشت به فهرست"}).click();
    await aineh.getByRole("heading",{name:"ارزیابی استارتاپ‌ها",exact:true}).waitFor({state:"visible"});
    await aineh.getByRole("table").getByText("رد شده",{exact:true}).waitFor({state:"visible"});
    // Applications already in Keycloak activation are not eligible for initial-review rejection.
    rejectedStatus="pending_activation";savedRejectionReason=null;
    await aineh.goto(base+root+"/startup-evaluations",{waitUntil:"domcontentloaded"});
    await aineh.getByRole("link",{name:"مشاهده پرونده"}).click();
    await aineh.getByRole("heading",{name:"بررسی پرونده استارتاپ",exact:true}).waitFor({state:"visible"});
    assert.equal(await aineh.getByRole("button",{name:"رد درخواست استارتاپ",exact:true}).count(),0);
    await aineh.unroute("**/api/v1/creative-house/startup-applications**");
    // Initial review is distinct from follow-up. Read-only synthetic dossier; never post a decision.
    {
      const versionId="00000000-0000-4000-8000-000000000323";
      const startupId="00000000-0000-4000-8000-000000000324";
      const orgId="00000000-0000-4000-8000-000000000325";
      const title="پرونده آزمایشی ارزیابی اولیه";
      const row={projectId,versionId,versionNumber:2,title,description:"شرح آزمایشی ".repeat(24),startupId,startupName:"استارتاپ آزمایشی",submittedAtUtc:"2026-12-01T04:30:00Z",fundingTargetMinor:10000000,fundingTargetCurrency:"IRR",status:"submitted"};
      const review={projectId,startupOrganizationId:startupId,projectStatus:"submitted",actions:{canApprove:true,canReject:true},candidates:[{organizationId:orgId,name:"سازمان دریافت‌کننده آزمایشی"}],legacyEvidence:{hasCommitments:false,hasPaymentRecords:false,hasVerifiedStateOrTimestamp:false,hasReconciledStateOrTimestamp:false},assignmentEnabled:false,recordedAssociation:null,currentVersion:{versionId,versionNumber:2,isLocked:true},assignmentBlockers:[],submittedPlan:{versionId,versionNumber:2,structurallyComplete:true,validationMessage:null,planDigest:"c".repeat(64),sections:[{title:"برنامه آزمایشی اجرا",fields:[{label:"شرح فعالیت",value:"شرح بلند آزمایشی ".repeat(24)},{label:"مبلغ پیشنهادی",value:"10000000"}],rows:[{number:1,fields:[{label:"شاخص آزمایشی",value:"نمونه".repeat(40)},{label:"روش اندازه‌گیری",value:"روش آزمایشی"}]}]}]},decisionAdmission:{approvalEnabled:false,publicationEnabled:false,associationMatchesVersion:false,blockers:[]}};
      let mode="normal",writes=0;
      const queue="/api/v1/creative-house/project-review-queue";
      const detail="/api/v1/creative-house/project-organization-review/"+projectId;
      await aineh.route("**"+queue+"**",route=>{
        assert.equal(route.request().method(),"GET");
        assert.equal(route.request().headers().authorization,"Bearer fixture-token");
        const query=new URL(route.request().url()).searchParams;
        const items=query.get("q")==="بدون نتیجه"?[]:[row];
        return route.fulfill({json:{items,total:items.length,page:1,pageSize:30}});
      });
      await aineh.route("**"+detail+"**",route=>{
        if(route.request().method()!=="GET"){writes++;return route.fulfill({status:403,body:""});}
        assert.equal(route.request().headers().authorization,"Bearer fixture-token");
        if(mode==="denied")return route.fulfill({status:403,body:""});
        if(mode==="stale")return route.fulfill({json:{...review,currentVersion:{...review.currentVersion,isLocked:false}}});
        return route.fulfill({json:review});
      });
      for(const width of [320,360,390,430,768,1024,1440]){
        await aineh.setViewportSize({width,height:900});
        mode="normal";
        await aineh.goto(base+root+"/project-evaluations",{waitUntil:"domcontentloaded"});
        const table=aineh.locator(".aineh-project-table");
        await table.getByText(title,{exact:true}).waitFor();
        await dossierBounds("initial review queue",".aineh-project-table,.aineh-review-search",width);
        assert.ok(await table.evaluate(el=>el.scrollWidth>=el.clientWidth),"table owns any horizontal overflow");
        if(width<=768)assert.ok(await aineh.getByPlaceholder("نام پروژه یا استارتاپ").evaluate(el=>el.getBoundingClientRect().height>=44&&parseFloat(getComputedStyle(el).fontSize)>=16));
        await aineh.getByPlaceholder("نام پروژه یا استارتاپ").fill("بدون نتیجه");
        await aineh.getByRole("button",{name:"جست‌وجو",exact:true}).click();
        await aineh.getByText("پرونده‌ای در این فهرست یافت نشد.",{exact:true}).waitFor();
        await aineh.getByRole("button",{name:"پاک کردن",exact:true}).click();
        await table.getByRole("link",{name:"مشاهده پرونده"}).click();
        const dossier=aineh.locator(".aineh-review-dossier");
        await dossier.getByRole("heading",{name:title}).waitFor();
        await dossier.getByRole("heading",{name:"برنامه آزمایشی اجرا"}).waitFor();
        await dossierBounds("initial review dossier",".aineh-review-dossier,.aineh-plan,.aineh-plan-section,.aineh-plan-fields,.aineh-plan-row,.aineh-review-decision",width);
        await captureResponsiveEvidence(aineh,"panels","aineh-initial-dossier",new URL(aineh.url()).pathname);
        await dossier.getByRole("button",{name:"تأیید پروژه",exact:true}).click();
        const select=dossier.getByLabel("سازمان دریافت‌کننده");
        const submit=dossier.getByRole("button",{name:"ثبت تأیید و ارسال برای انتشار"});
        assert.equal(await submit.isDisabled(),true);
        await select.selectOption(orgId);
        assert.equal(await submit.isEnabled(),true);
        await dossierBounds("initial approval form",".aineh-review-decision-fields,.aineh-review-decision-actions,.aineh-review-decision select",width);
        await captureResponsiveEvidence(aineh,"panels","aineh-approval-form",new URL(aineh.url()).pathname);
        if(width<=768)assert.ok(await select.evaluate(el=>el.getBoundingClientRect().height>=44&&parseFloat(getComputedStyle(el).fontSize)>=16));
        await dossier.getByRole("button",{name:"بازگشت",exact:true}).click();
        await dossier.getByRole("button",{name:"رد پروژه",exact:true}).click();
        const reason=dossier.getByLabel("دلیل رد پروژه");
        assert.equal(await dossier.getByRole("button",{name:"ثبت رد پروژه",exact:true}).isDisabled(),true);
        await reason.fill("دلیل آزمایشی بدون ثبت تصمیم");
        await dossierBounds("initial rejection form",".aineh-review-decision-fields,.aineh-review-decision-actions,.aineh-review-decision textarea",width);
        if(width<=768)assert.ok(await reason.evaluate(el=>parseFloat(getComputedStyle(el).fontSize)>=16));
        await dossier.getByRole("button",{name:"بازگشت",exact:true}).click();
        assert.equal(writes,0);
        mode="stale";await aineh.reload({waitUntil:"domcontentloaded"});
        await dossier.getByText("پرونده در صف بررسی یافت نشد یا دریافت اطلاعات ناموفق بود.",{exact:true}).waitFor();
        assert.equal(await dossier.locator("form").count(),0);
        mode="denied";await aineh.reload({waitUntil:"domcontentloaded"});
        await dossier.getByRole("heading",{name:"دسترسی به اطلاعات پروژه تأیید نشده است"}).waitFor();
        assert.equal(await dossier.locator("form").count(),0);
        await dossierBounds("denied initial dossier",".aineh-review-dossier,.aineh-workspace-state",width);
      }
      assert.equal(writes,0);
      await aineh.unroute("**"+queue+"**");
      await aineh.unroute("**"+detail+"**");
      await aineh.setViewportSize({width:1440,height:900});
    }
    // Independent stop action in the project dossier: mock transport, no real project mutation.
    const lifecyclePath="/api/v1/creative-house/project-followup/"+projectId;
    const lineage={versionId:"00000000-0000-4000-8000-000000000321",planDigest:"a".repeat(64),associationId:"00000000-0000-4000-8000-000000000654"};
    let projectState="published",stopAllowed=false,stopPosts=0,denyStop=false;
    await aineh.route("**"+lifecyclePath,route=>route.fulfill({json:{projectId,title:"Fixture project",status:projectState,fundingStatus:"not_closed",receivingOrganization:"Fixture organization",startedAtUtc:null,stoppedAtUtc:projectState==="stopped"?"2026-12-07T08:00:00Z":null,completedAtUtc:null,reports:[],publicationStatus:"published",executionActions:projectState==="stopped"?null:{...lineage,canStart:false,canStop:stopAllowed}}}));
    await aineh.route("**"+lifecyclePath+"/stop",route=>{
      assert.equal(route.request().method(),"POST");
      assert.equal(route.request().headers().authorization,"Bearer fixture-token");
      const body=route.request().postDataJSON();
      for(const [key,value] of Object.entries(lineage))assert.equal(body[key],value);
      assert.equal(body.reason,"Fixture reason");assert.equal(body.publicNotice,"Fixture public notice");assert.equal(body.privacyReviewed,true);
      assert.match(body.commandId,/^[0-9a-f-]{36}$/i);
      stopPosts++;
      if(denyStop)return route.fulfill({status:403,body:""});
      projectState="stopped";return route.fulfill({json:{code:"applied"}});
    });
    const dossier=base+root+"/project-evaluations/"+projectId+"?view=followup";
    await aineh.goto(dossier,{waitUntil:"domcontentloaded"});
    await aineh.getByRole("heading",{name:"Fixture project",exact:true}).waitFor();
    assert.equal(await aineh.getByRole("button",{name:"توقف قطعی پروژه",exact:true}).count(),0);
    stopAllowed=true;
    const openStop=async()=>{await aineh.getByRole("button",{name:"توقف قطعی پروژه",exact:true}).click();};
    const fillStop=async()=>{
      await aineh.getByLabel("دلیل توقف",{exact:true}).fill("Fixture reason");
      await aineh.getByLabel("متن عمومی اعلام توقف",{exact:true}).fill("Fixture public notice");
      await aineh.getByLabel("متن عمومی را از نظر حریم خصوصی بازبینی کرده‌ام.").check();
      const submit=aineh.getByRole("button",{name:"ثبت توقف قطعی",exact:true});
      assert.equal(await submit.isDisabled(),true);
      await aineh.getByLabel("تأیید می‌کنم توقف پروژه قطعی است.").check();
      return submit;
    };
    await aineh.goto(dossier,{waitUntil:"domcontentloaded"});
    await openStop();await fillStop();
    for(const width of [320,360,390,430,768]){
      await aineh.setViewportSize({width,height:900});
      await dossierBounds("project lifecycle stop",".aineh-lifecycle-workspace,.aineh-project-stop-action,.aineh-project-stop-action form",width);
      assert.ok(await aineh.locator(".aineh-project-stop-action textarea").evaluateAll(els=>els.length>0&&els.every(el=>{const r=el.getBoundingClientRect();return r.left>=-1&&r.right<=innerWidth+1&&parseFloat(getComputedStyle(el).fontSize)>=16;})),"project stop fields "+width);
    }
    await aineh.setViewportSize({width:1440,height:900});
    await aineh.getByRole("button",{name:"انصراف",exact:true}).click();
    assert.equal(stopPosts,0);
    await openStop();denyStop=true;
    await (await fillStop()).click();
    await aineh.getByRole("alert").getByText("اختیار ثبت این اقدام تأیید نشد.").waitFor();
    assert.equal(await aineh.getByRole("button",{name:"ثبت توقف قطعی",exact:true}).isDisabled(),true);
    assert.equal(stopPosts,1);
    denyStop=false;
    await aineh.getByRole("button",{name:"بررسی مجدد وضعیت پروژه",exact:true}).click();
    await openStop();await (await fillStop()).click();
    await aineh.getByText("متوقف‌شده",{exact:true}).waitFor();
    assert.equal(await aineh.getByRole("button",{name:"توقف قطعی پروژه",exact:true}).count(),0);
    assert.equal(stopPosts,2);
    await aineh.unroute("**"+lifecyclePath);await aineh.unroute("**"+lifecyclePath+"/stop");
    // Stage actions are discoverable before start, after start without report,
    // and when a real report is reviewable; no production requests.
    let stageStarted=false, stageSubmitted=false;
    await aineh.route("**"+lifecyclePath,route=>route.fulfill({json:{
      projectId,title:"Fixture project",status:stageStarted?"started":"published",
      fundingStatus:stageStarted?"FULL":"not_closed",receivingOrganization:"Fixture organization",
      startedAtUtc:stageStarted?"2026-12-07T08:00:00Z":null,stoppedAtUtc:null,completedAtUtc:null,
      publicationStatus:"published",reportVersionId:lineage.versionId,reportPlanDigest:lineage.planDigest,
      reports:[{stage:1,status:stageSubmitted?"SUBMITTED":"EMPTY",revision:stageSubmitted?1:0,
        reportId:stageSubmitted?caseId:undefined,reportDigest:stageSubmitted?"b".repeat(64):undefined,
        canSubmit:false,canApprove:false,canReject:stageSubmitted,canDownloadArtifact:stageSubmitted,
        stageTerms:{deliverable:"Fixture deliverable",indicator:"Fixture metric",targetAndUnit:"50",measurementMethod:"Fixture method"}}]
    }}));
    const milestoneUrl=base+root+"/milestone-evaluations?project="+projectId;
    await aineh.goto(milestoneUrl,{waitUntil:"domcontentloaded"});
    const operations=aineh.getByRole("region",{name:"عملیات ارزیابی مرحله"});
    await operations.waitFor();
    assert.equal(await operations.getByRole("button",{name:"بررسی و ارزیابی مرحله",exact:true}).isDisabled(),true);
    await operations.getByText("ابتدا باید مجوز شروع پروژه ثبت شود؛ ارزیابی پس از دریافت گزارش مرحله امکان‌پذیر است.",{exact:true}).waitFor();
    stageStarted=true;
    await aineh.goto(milestoneUrl,{waitUntil:"domcontentloaded"});
    await operations.getByText("در انتظار دریافت گزارش این مرحله از استارتاپ.",{exact:true}).waitFor();
    assert.equal(await operations.getByRole("button",{name:"بررسی و ارزیابی مرحله",exact:true}).isDisabled(),true);
    stageSubmitted=true;
    await aineh.goto(milestoneUrl,{waitUntil:"domcontentloaded"});
    await operations.getByText("اقدام مجاز",{exact:true}).waitFor();
    await operations.locator("summary").filter({hasText:"بررسی و ارزیابی مرحله"}).click();
    await operations.getByRole("button",{name:"دریافت فایل خصوصی گزارش",exact:true}).waitFor();
    await operations.getByRole("button",{name:"ثبت نتیجهٔ بررسی",exact:true}).waitFor();
    assert.equal(await operations.getByRole("button",{name:"بررسی و ارزیابی مرحله",exact:true}).count(),0);
    for(const width of [320,360,390,430,768]){
      await aineh.setViewportSize({width,height:900});
      await dossierBounds("stage evaluation",".aineh-lifecycle-workspace,.aineh-stage-actions,.aineh-stage-actions form",width);
      assert.ok(await operations.getByRole("button",{name:"دریافت فایل خصوصی گزارش",exact:true}).evaluate(el=>el.getBoundingClientRect().height>=44),"stage download target "+width);
    }
    await aineh.goto(base+root+"/reports?project="+projectId,{waitUntil:"domcontentloaded"});
    await aineh.getByRole("heading",{name:"گزارش‌ها",exact:true}).waitFor();
    await aineh.getByText("Fixture deliverable",{exact:true}).waitFor();
    for(const width of [320,360,390,430,768]){
      await aineh.setViewportSize({width,height:900});
      await dossierBounds("report dossier",".aineh-lifecycle-workspace",width);
    }
    await aineh.setViewportSize({width:1440,height:900});
    await aineh.unroute("**"+lifecyclePath);
    // History filters use server query parameters; denied access remains distinct from empty data.
    await aineh.route("**/api/v1/creative-house/evaluation-history**",route=>{
      const q=new URL(route.request().url()).searchParams;
      return route.fulfill({json:{items:q.get("category")==="FINAL"?[]:[{id:caseId,projectId,projectTitle:"Current title",startupName:"Fixture startup",decision:"REJECT",category:"STAGE",stageSequence:2,revision:3,reviewedVersionNumber:1,reviewedTitle:"Locked title",occurredAtUtc:"2026-11-30T12:00:00Z"}],hasNextPage:false}});
    });
    await aineh.goto(base+root+"/evaluation-history",{waitUntil:"domcontentloaded"});
    await aineh.getByRole("table").getByText("Locked title",{exact:true}).waitFor({state:"visible"});
    for(const width of [320,360,390,430,768]){
      await aineh.setViewportSize({width,height:900});
      await dossierBounds("evaluation history",".aineh-workspace-toolbar,.aineh-workspace-table",width);
      assert.ok(await aineh.locator(".aineh-workspace-toolbar select").evaluateAll(els=>els.length===2&&els.every(el=>{const r=el.getBoundingClientRect();return r.height>=44&&r.left>=-1&&r.right<=innerWidth+1&&parseFloat(getComputedStyle(el).fontSize)>=16;})),"history filters "+width);
    }
    await aineh.setViewportSize({width:1440,height:900});
    await aineh.getByLabel("نوع ارزیابی").selectOption("FINAL");
    await aineh.getByText("تصمیم اولیه‌ای در این فهرست ثبت نشده است.",{exact:true}).waitFor({state:"visible"});
    await aineh.unroute("**/api/v1/creative-house/evaluation-history**");
    await aineh.route("**/api/v1/creative-house/project-followup?*",route=>route.fulfill({status:403,body:""}));
    await aineh.route("**/api/v1/creative-house/project-access?*",route=>route.fulfill({json:{productOwnerRole:false,activeAinehProductOwnerMembership:false,creativeHouseManagerRole:true,effectiveCreativeHouseManager:false,canReadProjectWorkspaces:false,canApproveStartupRepresentative:false}}));
    await aineh.goto(base+root+"/reports",{waitUntil:"domcontentloaded"});
    await aineh.getByRole("alert").getByText("اختیار فعال مدیر خانه خلاق برای مشاهده پروژه‌ها تأیید نشده است.",{exact:true}).waitFor({state:"visible"});
    assert.equal(await aineh.getByRole("link",{name:"بررسی اطلاعات حساب"}).count(),1);
    await aineh.unroute("**/api/v1/creative-house/project-followup?*");
    await aineh.route("**/api/v1/creative-house/project-review-queue?*",route=>route.fulfill({status:403,body:""}));
    await aineh.goto(base+root+"/project-evaluations",{waitUntil:"domcontentloaded"});
    await aineh.getByRole("alert").getByText("اختیار فعال مدیر خانه خلاق برای مشاهده پروژه‌ها تأیید نشده است.",{exact:true}).waitFor({state:"visible"});
    assert.equal(await aineh.locator(".aineh-project-metrics strong").filter({hasText:/^—$/}).count(),2);
    assert.equal(await aineh.locator(".aineh-project-metrics strong").filter({hasText:/^۰$/}).count(),0);
    await aineh.unroute("**/api/v1/creative-house/project-review-queue?*");
    await aineh.unroute("**/api/v1/creative-house/project-access?*");
    await aineh.goto(base+root+"/project-evaluations",{waitUntil:"domcontentloaded"});
    await aineh.getByText("پرونده‌ای در این فهرست یافت نشد.",{exact:true}).waitFor({state:"visible"});
    assert.equal(await aineh.locator(".aineh-project-metrics strong").filter({hasText:/^۰$/}).count(),2);
    for(const width of [1440,1024,390]){
      await aineh.setViewportSize({width,height:900});
      await aineh.goto(base+root,{waitUntil:"domcontentloaded"});
      await aineh.locator(".aineh-dashboard-metrics .aineh-metric strong").filter({hasText:/^۷$/}).waitFor({state:"visible"});
      const geometry=await aineh.evaluate(()=>{
        const cards=[...document.querySelectorAll(".aineh-dashboard-metrics .aineh-metric")].map(el=>{const r=el.getBoundingClientRect();return {x:r.x,y:r.y,w:r.width,h:r.height};});
        return {cards,scroll:document.documentElement.scrollWidth,viewport:innerWidth,tiles:document.querySelectorAll("a.aineh-operation-tile").length};
      });
      assert.equal(geometry.cards.length,5);
      assert.equal(geometry.tiles,3);
      assert.ok(geometry.scroll<=geometry.viewport+2,"Aineh dashboard must not overflow");
      if(width===1440){
        assert.ok(geometry.cards.every(c=>Math.abs(c.y-geometry.cards[0].y)<2),"all five desktop metrics must share a row");
        assert.ok(geometry.cards.every(c=>Math.abs(c.w-geometry.cards[0].w)<2&&Math.abs(c.h-geometry.cards[0].h)<2),"equal desktop cards");
      }
    }
    await aineh.route("**/api/v1/creative-house/dashboard",route=>route.fulfill({json:{activeRegisteredStartups:null,pendingStartupApplications:2,pendingStartupActivations:1,submittedProjectReviewQueue:null,publishedProjects:null,accessScope:"applications_only",asOfUtc:"2026-11-30T12:00:00Z"}}));
    await aineh.goto(base+root,{waitUntil:"domcontentloaded"});
    await aineh.locator(".aineh-scope-note").waitFor({state:"visible"});
    assert.equal(await aineh.locator(".aineh-dashboard-metrics strong").filter({hasText:/^—$/}).count(),3);
    assert.equal(await aineh.locator(".aineh-dashboard-metrics strong").filter({hasText:/^۰$/}).count(),0);
    assert.equal(await aineh.locator(".aineh-dashboard-metrics .aineh-metric-foot a span").count(),0);
    assert.equal(await aineh.locator(".aineh-readiness-art").count(),0);
    assert.equal(await aineh.locator("a.aineh-operation-tile").count(),3);
    for(const [suffix,heading] of [["/milestone-evaluations","ارزیابی مراحل پروژه"],["/reports","گزارش‌ها"],["/evaluation-history","سوابق ارزیابی"]]){
      await aineh.goto(base+root,{waitUntil:"domcontentloaded"});
      await aineh.locator(".aineh-scope-note").waitFor({state:"visible"});
      const tile=aineh.locator("a.aineh-operation-tile").filter({hasText:heading});
      assert.equal(await tile.getAttribute("href"),root+suffix);
      await tile.click();
      await aineh.getByRole("heading",{name:heading,exact:true}).waitFor({state:"visible"});
      assert.equal(new URL(aineh.url()).pathname,root+suffix);
    }
    await aineh.unroute("**/api/v1/creative-house/dashboard");
    await aineh.route("**/api/v1/creative-house/dashboard",route=>route.fulfill({json:{activeRegisteredStartups:0,pendingStartupApplications:5,pendingStartupActivations:0,submittedProjectReviewQueue:0,publishedProjects:0,accessScope:"full",asOfUtc:"2026-11-30T12:00:00Z"}}));
    await aineh.goto(base+root,{waitUntil:"domcontentloaded"});
    await aineh.locator(".aineh-dashboard-metrics strong").filter({hasText:/^۵$/}).waitFor({state:"visible"});
    assert.equal(await aineh.locator(".aineh-dashboard-metrics strong").filter({hasText:/^۰$/}).count(),4);
    assert.equal(await aineh.locator(".aineh-dashboard-metrics strong").filter({hasText:/^—$/}).count(),0);
    await aineh.unroute("**/api/v1/creative-house/dashboard");
    denyDashboard=true;
    await aineh.goto(base+root,{waitUntil:"domcontentloaded"});
    await aineh.getByRole("alert").filter({hasText:"عضویت فعال آینه"}).waitFor({state:"visible"});
    // An inactive identity on the next tab must still cause a hard redirect.
    await aineh.route("**/api/v1/me",route=>route.fulfill({json:{...identity,isActive:false}}));
    await aineh.locator('.aineh-sidebar nav a[href="'+root+'/reports"]').click();
    await aineh.waitForURL(url=>url.pathname==="/auth"&&url.searchParams.get("error")==="forbidden");
    assert.equal(await aineh.locator(".aineh-sidebar").count(),0);
  } finally {await aineh.close();}

  // Manager onboarding through each panel with scoped mock transport.
  for (const [panel, path, role, organizationType] of [
    ["moon", "/panel/admin/settings", "system_admin", null],
    ["aineh", "/panel/creative-house/delegation", "creative_house_manager", "creative_house"],
    ["organization", "/panel/organization/access", "organization_manager", "emdad"],
  ]) {
    const page = await browser.newPage({ viewport: { width: panel === "aineh" ? 390 : 1440, height: 900 } });
    try {
      const org = "00000000-0000-4000-8000-000000000910";
      const id = "00000000-0000-4000-8000-000000000911";
      const mobile = "09123456789";
      let state;
      let denied = false;
      const posts = [];
      const workerId="00000000-0000-4000-8000-000000000912";
      const legacyId="00000000-0000-4000-8000-000000000913";
      let legacyState="active";
      const operations=["project.stop","project.reject"];
      let unifiedId,recordedGrant=true,revision=1;
      let moonUserId;
      let moonCreateAttempts=0;
      let moonFirstCommandId;
      let moonActive=true;
      let footerSettings={phone:"021-66485374",email:"info@mahcsr.ir",address:"نشانی فعلی",instagramUrl:null,linkedInUrl:null,telegramUrl:null,baleUrl:null,revision:1,updatedAtUtc:"2026-12-03T10:00:00Z"};
      const identity = {
        userId: "fixture-manager", externalSubject: "fixture-manager", isActive: true, identityRoles: [role],
        memberships: organizationType ? [{
          membershipId: "fixture-membership", organizationId: org, organizationName: "Fixture organization",
          organizationType, roleCode: role, roleName: role,
        }] : [],
      };
      await page.addInitScript(role => sessionStorage.setItem("moon.auth.session", JSON.stringify({
        accessToken: "fixture-token", expiresAt: Date.now() + 600000, roles: [role],
      })), role);
      const api = "/api/v1/panel-access/" + panel + "/internal-user-requests";
      let cancelledFixture=false;
      await page.route("**/*", route => {
        const url = new URL(route.request().url());
        if (url.origin !== base) return route.abort();
        if (url.pathname === "/api/v1/me") return route.fulfill({ json: identity });
        if (url.pathname === "/api/v1/organization-panel/contexts") {
          return route.fulfill({ json: [{ organizationId: org, name: "Fixture organization" }] });
        }
        if(panel==="aineh"&&url.pathname==="/api/v1/panel-access/principal-acceptance/aineh")return route.fulfill({json:{organizationId:org,revision:2,state:"ACCEPTED_RECORD",displayName:"مدیر آزمایشی",managementStartedAtUtc:"2026-12-01T10:00:00Z"}});
        if(panel==="aineh"&&url.pathname==="/api/v1/panel-access/aineh/delegation/permission"){
          if(route.request().method()==="GET"){
            const operation=url.searchParams.get("operation");
            assert.equal(url.searchParams.get("targetUserId"),workerId);
            return route.fulfill({json:{userId:workerId,operation,revision:operation==="project.stop"?revision:0,recordedGrant:operation==="project.stop"&&recordedGrant}});
          }
          const body=route.request().postDataJSON();assert.equal(body.targetUserId,workerId);assert.equal(body.operation,"project.stop");assert.equal(body.expectedRevision,revision);assert.equal(body.grant,false);
          recordedGrant=false;revision++;return route.fulfill({json:{code:"applied",revision}});
        }
        if(url.pathname==="/api/v1/public/footer-contact") return route.fulfill({json:footerSettings});
        if(url.pathname==="/api/v1/admin/settings/footer-contact"){
          if(route.request().method()==="GET")return route.fulfill({json:footerSettings});
          assert.equal(route.request().method(),"PUT");
          const body=route.request().postDataJSON();
          assert.equal(body.revision,footerSettings.revision);
          assert.equal(body.email,"admin@example.org");
          assert.equal(body.instagramUrl,"https://www.instagram.com/fixture");
          assert.equal(body.linkedInUrl,"https://www.linkedin.com/company/fixture");
          assert.equal(body.telegramUrl,"https://t.me/fixture");
          assert.equal(body.baleUrl,"https://ble.ir/fixture");
          footerSettings={...footerSettings,...body,revision:footerSettings.revision+1,updatedAtUtc:"2026-12-03T11:00:00Z"};
          return route.fulfill({json:footerSettings});
        }
        if(url.pathname==="/api/v1/admin/users/"+workerId+"/status"){
          assert.equal(route.request().method(),"PATCH");
          assert.deepEqual(route.request().postDataJSON(),{isActive:false});
          moonActive=false;
          return route.fulfill({status:204});
        }
        if (url.pathname.startsWith(api)) {
          assert.equal(url.searchParams.get("organizationId"), organizationType ? org : null);
          if (denied) return route.fulfill({ status: 403, body: "" });
          if (route.request().method() === "GET") {
            if(panel==="aineh"&&url.pathname===api+"/workspace")return route.fulfill({json:{items:[
              ...(state?[{id:unifiedId,mobile,state,userId:workerId,firstName:"نام",lastName:"خانوادگی",initialOperations:["project.stop"],canDeactivate:true}]:[]),
              {id:legacyId,mobile:"09123456788",state:legacyState,userId:legacyId,displayName:"کاربر قدیمی",canDeactivate:legacyState==="active"},
              {id:"00000000-0000-4000-8000-000000000987",mobile:"09123456787",state:cancelledFixture?"cancelled":"creation_unconfirmed",firstName:"ثبت",lastName:"ناقص",canCancel:!cancelledFixture}
            ],hasNextPage:false,operations}});
            if(panel==="moon")return route.fulfill({json:{items:state&&moonUserId?[{id:moonUserId,mobile,state:moonActive?state:"inactive",firstName:"نام",lastName:"خانوادگی",userId:workerId}]:[],hasNextPage:false}});
            return route.fulfill({ json: { items: state ? [{ id, mobile, state }] : [], hasNextPage: false } });
          }
          const end = url.pathname.slice(api.length);
          posts.push(end);
          if(panel==="moon"){
            assert.equal(end,"/unified-moon");
            const body=route.request().postDataJSON();
            assert.equal(body.mobile,mobile);assert.equal(body.firstName,"نام");assert.equal(body.lastName,"خانوادگی");
            assert.match(body.commandId,/^[0-9a-f-]{36}$/);
            moonCreateAttempts++;
            if(moonCreateAttempts===1){
              moonFirstCommandId=body.commandId;moonUserId=body.commandId;state="creation_unconfirmed";
              return route.fulfill({status:503,body:""});
            }
            assert.equal(body.commandId,moonFirstCommandId,"retry must reuse the exact original command");
            moonUserId=body.commandId;state="active";
            return route.fulfill({json:{id:moonUserId,mobile,state,firstName:body.firstName,lastName:body.lastName,userId:workerId}});
          }
          if(panel==="aineh"){
            if(end==="/unified"){
              const body=route.request().postDataJSON();
              assert.equal(body.mobile,mobile);assert.equal(body.firstName,"نام");assert.equal(body.lastName,"خانوادگی");
              assert.deepEqual(body.operations,["project.stop"]);assert.match(body.commandId,/^[0-9a-f-]{36}$/);
              unifiedId=body.commandId;state="active";
              return route.fulfill({json:{id:unifiedId,mobile,state,userId:workerId,firstName:body.firstName,lastName:body.lastName}});
            }
            if(end==="/00000000-0000-4000-8000-000000000987/cancel"){
              assert.match(route.request().postDataJSON().commandId,/^[0-9a-f-]{36}$/);
              cancelledFixture=true;return route.fulfill({json:{code:"applied",id:"00000000-0000-4000-8000-000000000987",state:"cancelled"}});
            }
            const match=end.match(/^\/users\/([^/]+)\/deactivate$/);
            assert.ok(match);assert.equal(match[1],legacyId);
            assert.match(route.request().postDataJSON().commandId,/^[0-9a-f-]{36}$/);
            legacyState="inactive";
            return route.fulfill({json:{code:"applied",userId:legacyId,active:false}});
          }
          if (end === "/") {
            assert.equal(route.request().postDataJSON().mobile, mobile);
            assert.match(route.request().postDataJSON().commandId, /^[0-9a-f-]{36}$/);
            state = "defined";
          } else if (end === "/" + id + "/approve") {
            assert.equal(state, "defined");
            state = "approved_pending_provisioning";
          } else if (end === "/" + id + "/provision-disabled") {
            assert.equal(state, "approved_pending_provisioning");
            state = "disabled_account_verified";
          } else {
            assert.equal(end, "/" + id + "/activate");
            assert.equal(state, "disabled_account_verified");
            state = "active";
          }
          return route.fulfill({ json: { id, mobile, state } });
        }
        if (url.pathname.startsWith("/api/")) return route.fulfill({ status: 503, body: "" });
        return route.continue();
      });
      await page.goto(base + path, { waitUntil: "domcontentloaded" });
      const users = page.getByRole("region", { name: "کاربران داخلی", exact: true });
      if(panel==="aineh"){
        await page.getByText("مدیر آزمایشی",{exact:true}).waitFor({state:"visible"});
        const primary=users.getByRole("button",{name:"افزودن کاربر",exact:true});
        await primary.waitFor({state:"visible"});
        assert.equal(await primary.evaluate(el=>getComputedStyle(el).color),"rgb(255, 255, 255)");
        assert.match(await primary.evaluate(el=>getComputedStyle(el).backgroundImage),/linear-gradient/);
        for(const width of [320,360,390,430,768]){
          await page.setViewportSize({width,height:900});
          assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"delegation document bounds "+width);
          assert.ok(await users.locator(".aineh-user-fields input").evaluateAll(els=>els.length===3&&els.every(el=>{const r=el.getBoundingClientRect();return r.height>=44&&r.left>=-1&&r.right<=innerWidth+1&&parseFloat(getComputedStyle(el).fontSize)>=16;})),"delegation fields "+width);
          assert.ok(await primary.evaluate(el=>el.getBoundingClientRect().height>=44),"delegation action "+width);
        }
        await page.setViewportSize({width:390,height:900});
        await users.getByLabel("نام",{exact:true}).fill("نام");
        await users.getByLabel("نام خانوادگی",{exact:true}).fill("خانوادگی");
        await users.getByLabel("شماره موبایل",{exact:true}).fill("۰۹۱۲۳۴۵۶۷۸۹");
        await users.getByRole("checkbox",{name:"توقف پروژه",exact:true}).check();
        await users.getByRole("button",{name:"افزودن کاربر",exact:true}).click();
        await users.getByRole("cell",{name:"نام خانوادگی",exact:true}).waitFor({state:"visible"});
        assert.deepEqual(posts,["/unified"]);
        const createdRow=users.getByRole("row").filter({hasText:"نام خانوادگی"});
        await createdRow.getByRole("button",{name:"ویرایش اختیارات"}).click();
        const editor=users.locator(".aineh-user-editor");
        // Controlled checkbox reflects authoritative readback, not an optimistic
        // change at click time. Verify the initial grant, exact POST (above),
        // then the reloaded unchecked state.
        const stop=editor.getByRole("checkbox",{name:"توقف پروژه",exact:true});
        await stop.waitFor({state:"visible"});
        assert.equal(await stop.isChecked(),true);
        for(const width of [320,360,390,430,768]){
          await page.setViewportSize({width,height:900});
          assert.ok(await editor.evaluate(el=>{const r=el.getBoundingClientRect();return r.left>=-1&&r.right<=innerWidth+1;}),"delegation permission editor "+width);
          assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"delegation editor document bounds "+width);
        }
        assert.equal(recordedGrant,true);assert.equal(revision,1);
        await page.setViewportSize({width:390,height:900});
        await stop.click();
        await users.getByText("اختیار به‌روزرسانی شد.",{exact:true}).waitFor({state:"visible"});
        await editor.getByRole("checkbox",{name:"توقف پروژه",exact:true,checked:false}).waitFor({state:"visible"});
        assert.equal(recordedGrant,false);
        assert.equal(revision,2);
        const legacyRow=users.getByRole("row").filter({hasText:"کاربر قدیمی"});
        await legacyRow.getByRole("button",{name:"حذف دسترسی از آینه"}).click();
        await legacyRow.getByRole("button",{name:"تأیید غیرفعال‌سازی"}).click();
        await legacyRow.getByText("غیرفعال",{exact:true}).waitFor({state:"visible"});
        assert.equal(legacyState,"inactive");
        assert.deepEqual(posts,["/unified","/users/"+legacyId+"/deactivate"]);
        const incomplete=users.getByRole("row").filter({hasText:"ثبت ناقص"});
        await incomplete.getByRole("button",{name:"لغو ثبت کاربر",exact:true}).click();
        await incomplete.getByRole("button",{name:"تأیید لغو ثبت",exact:true}).click();
        await incomplete.getByText("ثبت لغوشده",{exact:true}).waitFor({state:"visible"});
        assert.equal(await incomplete.getByRole("button").count(),0);
        assert.deepEqual(posts,["/unified","/users/"+legacyId+"/deactivate","/00000000-0000-4000-8000-000000000987/cancel"]);
        denied=true;await page.reload({waitUntil:"domcontentloaded"});
        await users.getByRole("alert").waitFor({state:"visible"});
        assert.equal(await users.getByRole("button",{name:"افزودن کاربر",exact:true}).count(),0);
        console.log("Unified Aineh user creation and permission editing");
        continue;
      }
      if(panel==="moon"){
        await page.getByRole("heading",{name:"تنظیمات سامانه",exact:true}).waitFor({state:"visible"});
        await page.getByRole("button",{name:"اطلاعات تماس فوتر",exact:true}).click();
        const footerEmail=page.getByLabel("ایمیل",{exact:true});
        await footerEmail.fill("admin@example.org");
        await page.getByLabel("اینستاگرام",{exact:true}).fill("https://www.instagram.com/fixture");
        await page.getByLabel("لینکدین",{exact:true}).fill("https://www.linkedin.com/company/fixture");
        await page.getByLabel("تلگرام",{exact:true}).fill("https://t.me/fixture");
        await page.getByLabel("بله",{exact:true}).fill("https://ble.ir/fixture");
        await page.getByRole("button",{name:"ذخیره اطلاعات فوتر",exact:true}).click();
        await page.getByRole("status").filter({hasText:"اطلاعات تماس فوتر ذخیره شد"}).waitFor({state:"visible"});
        assert.equal(footerSettings.email,"admin@example.org");
        assert.equal(footerSettings.revision,2);
        for (const [label,url] of [["اینستاگرام","https://www.instagram.com/fixture"],["لینکدین","https://www.linkedin.com/company/fixture"],["تلگرام","https://t.me/fixture"],["بله","https://ble.ir/fixture"]]) {
          assert.equal(await page.getByLabel(label,{exact:true}).inputValue(),url);
        }
        await page.reload({waitUntil:"domcontentloaded"});
        await page.getByRole("button",{name:"اطلاعات تماس فوتر",exact:true}).click();
        await page.getByLabel("تلگرام",{exact:true}).waitFor();
        for (const [label,url] of [["اینستاگرام","https://www.instagram.com/fixture"],["لینکدین","https://www.linkedin.com/company/fixture"],["تلگرام","https://t.me/fixture"],["بله","https://ble.ir/fixture"]]) {
          assert.equal(await page.getByLabel(label,{exact:true}).inputValue(),url);
        }
        await page.getByRole("button",{name:"کاربران داخلی",exact:true}).click();
        await users.getByLabel("نام",{exact:true}).fill("نام");
        await users.getByLabel("نام خانوادگی",{exact:true}).fill("خانوادگی");
        await users.getByLabel("شماره موبایل کاربر").fill("۰۹۱۲۳۴۵۶۷۸۹");
        await users.getByRole("button",{name:"ایجاد کاربر داخلی",exact:true}).click();
        await users.getByText("نتیجه ساخت حساب نامشخص است",{exact:true}).waitFor({state:"visible"});
        await users.getByRole("button",{name:"بررسی نتیجه ساخت حساب",exact:true}).click();
        await users.getByText("فعال",{exact:true}).waitFor({state:"visible"});
        assert.equal(moonCreateAttempts,2);
        assert.deepEqual(posts,["/unified-moon","/unified-moon"]);
        await users.getByRole("button",{name:"غیرفعال‌سازی",exact:true}).click();
        await users.getByRole("button",{name:"تأیید غیرفعال‌سازی",exact:true}).click();
        await users.getByText("غیرفعال",{exact:true}).waitFor({state:"visible"});
        assert.equal(moonActive,false);
        denied=true;await page.reload({waitUntil:"domcontentloaded"});
        await page.getByRole("button",{name:"کاربران داخلی",exact:true}).click();
        await users.getByRole("alert").waitFor({state:"visible"});
        assert.equal(await users.getByRole("button",{name:"ایجاد کاربر داخلی",exact:true}).count(),0);
        console.log("Unified Moon internal user creation");
        continue;
      }
      await users.getByLabel("شماره موبایل کاربر").fill("۰۹۱۲۳۴۵۶۷۸۹");
      await users.getByRole("button", { name: "ثبت درخواست" }).click();
      await users.getByRole("button", { name: "تأیید درخواست" }).click();
      await users.getByRole("button", { name: "تأیید نهایی" }).click();
      await users.getByRole("button", { name: "فعال‌سازی حساب" }).click();
      await users.getByRole("button", { name: "تأیید نهایی" }).click();
      await users.getByText("فعال", { exact: true }).waitFor({ state: "visible" });
      assert.deepEqual(posts, ["/", "/" + id + "/approve", "/" + id + "/provision-disabled", "/" + id + "/activate"]);
      denied = true;
      await page.reload({ waitUntil: "domcontentloaded" });
      await users.getByRole("alert").waitFor({ state: "visible" });
      assert.equal(await users.getByRole("button", { name: "ثبت درخواست" }).count(), 0);
      console.log("Internal user requests:", panel);
    } finally { await page.close(); }
  }

} finally {await browser.close();}

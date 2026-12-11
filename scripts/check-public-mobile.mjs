import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { resolve } from "node:path";
import { captureResponsiveEvidence } from "./responsive-evidence.mjs";

const require = createRequire(resolve(process.env.MOON_BROWSER_TOOLS, "package.json"));
const { chromium } = require("playwright");
const browser = await chromium.launch({ headless: true });
const base = process.env.MOON_TEST_URL || "http://127.0.0.1:4173";
const marketingPages = ["/", "/startups", "/companies", "/about"];
const extraPages = { "/projects": ".mah-projects-page", "/projects/layout-fixture": ".mah-live-project-detail", "/news": ".mah-live-news", "/news/layout-fixture": ".mah-live-news", "/contact": ".mah-contact-page", "/faq": ".faq-page", "/privacy-policy": ".mah-legal-page", "/terms": ".mah-legal-page", "/how-it-works": ".mah-how-it-works-page", "/article-172-guide": ".article-172-page", "/impact": ".mah-live-impact-page", "/impact-reports": ".mah-live-impact-page", "/projects/layout-fixture/impact-report?reportId=layout-report": ".mah-live-impact-page", "/startups-directory": ".mah-startups-directory-page", "/startups-directory/family-health": "main", "/startups/layout-fixture": ".main-container", "/startups/profile/states/no-projects": ".main-container", "/startups/profile/states/unavailable": ".main-container", "/search": ".main-container", "/search/states/initial": ".main-container", "/search/states/loading": ".main-container", "/search/states/error": ".main-container", "/search/states/empty": ".main-container", "/404": ".main-container" };
const pages = [...marketingPages, ...Object.keys(extraPages)];
try {
  for (const width of [320, 360, 390, 430, 768, 1024, 1440]) {
    for (const path of pages) {
      const page = await browser.newPage({ viewport: { width, height: 900 } });
      try {
        // Layout-only check: no production calls and no invented business data.
        await page.route("**/api/**", route => route.fulfill({ status: 503, body: "" }));
        await page.route("https://mahcsr.ir/**", route => route.abort());
        // Local synthetic fixture to exercise long numbers; never a production value.
        const kpis = { startupCount: 1234567, activeProjectCount: 12345,
          beneficiaryCount: 1234567, jobsCreated: 123456,
          funding: [{ currency: "IRR", amountMinor: 1234567000000000 }] };
        if (path === "/") {
          await page.route("**/api/v1/public/landing-kpis", route =>
            route.fulfill({ json: kpis }));
        }
        // Synthetic read-only fixtures exercise populated catalog/news layouts in CI.
        const project = { projectId: "layout-fixture", title: "پروژه آزمایشی چیدمان با عنوان طولانی",
          description: "متن آزمایشی برای بررسی چیدمان در نمایشگر کوچک", startup: "استارتاپ آزمایشی",
          receivingOrganization: "سازمان آزمایشی", impactArea: "اشتغال", region: "منطقه آزمایشی",
          targetGroup: "گروه آزمایشی", publishedAtUtc: "2026-01-01T00:00:00Z", isClosed: false,
          fundingCurrency: "IRR", targetMinor: "1234567890000", raisedMinor: "123456789000",
          fundingPercent: 10, hasCoverImage: false, metrics: [{label:"افراد بهره‌مند",value:"450 نفر"},{label:"فرصت شغلی",value:"120 فرصت"},{label:"توسعه درآمدی",value:"30 درصد"},{label:"پوشش جغرافیایی",value:"25 روستا"}] };
        const news = { id: "layout-fixture", title: "خبر آزمایشی با عنوان طولانی برای چیدمان موبایل",
          summary: "متن آزمایشی چیدمان خبر در نمایشگر کوچک", body: "شرح کامل مستقل خبر\nبند دوم متن خبر", status: "published", updatedAtUtc: "2026-01-01T00:00:00Z" };
        if (path.startsWith("/projects")) {
          const projectApi = "/api/v1/public/projects";
          const detailApi = `${projectApi}/${project.projectId}`;
          await page.route(url => url.pathname === projectApi, route =>
            route.fulfill({ json: [project] }));
          await page.route(url => url.pathname === detailApi, route =>
            route.fulfill({ json: project }));
          await page.route(url => url.pathname === `${detailApi}/approved-reports`, route =>
            route.fulfill({ json: [] }));
          await page.route(url => url.pathname === `${detailApi}/contribution-options`, route =>
            route.fulfill({ json: {projectId:project.projectId,status:"official_account_unverified",minimumRial:"100000",incrementRial:"50000",targetRial:project.targetMinor,recordedRemainingRial:null,canInitiate:false} }));
        }
        if (path.startsWith("/news")) {
          await page.route("**/api/v1/public/content/news", route => route.fulfill({ json: [news] }));
          await page.route("**/api/v1/public/content/news/layout-fixture/gallery",route=>route.fulfill({json:[{slot:2},{slot:3}]}));
          for(const suffix of ["image","gallery/2","gallery/3"]) await page.route("**/api/v1/public/content/news/layout-fixture/"+suffix,route=>route.fulfill({contentType:"image/svg+xml",body:`<svg xmlns="http://www.w3.org/2000/svg" width="160" height="90"><rect width="160" height="90" fill="navy"/></svg>`}));
        }
        const metric = { metricId: "layout-metric", key: "layout_test_metric_long_identifier",
          label: "شاخص آزمایشی چیدمان", unit: "نفر", aggregation: "sum", targetValue: 123456789,
          actualValue: 12345678, sortOrder: 1 };
        const report = { impactReportId: "layout-report", projectId: "layout-fixture", stageId: "layout-stage",
          stageSequenceNumber: 1, stageTitle: "مرحله آزمایشی", title: "گزارش آزمایشی چیدمان",
          summary: "متن آزمایشی گزارش", methodology: "روش آزمایشی", geography: "منطقه آزمایشی",
          publishedAtUtc: "2026-01-01T00:00:00Z", metrics: [metric],
          financialSnapshots: [{ currency: "IRR", approvedExpenseMinor: 123456789000, releasedMinor: 12345678900, capturedAtUtc: "2026-01-01T00:00:00Z" }] };
        await page.route("**/api/v1/public/impact-overview", route => route.fulfill({ json: {
          projectCount: 1234567, reportCount: 1234567, lastPublishedAtUtc: report.publishedAtUtc,
          metrics: [{ ...metric, reportCount: 1 }]
        } }));
        await page.route("**/api/v1/public/impact-reports", route => route.fulfill({ json: [report] }));
        await page.route("**/api/v1/public/impact-reports/layout-report", route => route.fulfill({ json: report }));
        await page.goto(base + path, { waitUntil: "domcontentloaded" });
        const hero = page.locator(".mah-mobile-hero-row");
        const marketing = marketingPages.includes(path);
        const root = marketing ? hero : page.locator(extraPages[path]);
        await root.waitFor({ state: "visible" });
        await page.locator("body.mah-public-rtl").waitFor({ state: "attached" });
        if(width<=768&&["/startups","/companies","/about"].includes(path)){
          const marketingRoot=page.locator({"/startups":".mah-startups-page","/companies":".mah-companies-page","/about":".mah-about-page"}[path]);
          await page.evaluate(async()=>{await document.fonts.ready;});
          const failures=await marketingRoot.evaluate(el=>{
            const fail=[];
            for(const row of el.querySelectorAll(".mah-mobile-section-stack")){
              const rr=row.getBoundingClientRect();
              if(!rr.width||!rr.height)continue;
              if(rr.left<-1||rr.right>innerWidth+1||row.scrollWidth>row.clientWidth+2)fail.push({kind:"row",class:row.className});
              const children=Array.from(row.children).filter(n=>n.getBoundingClientRect().height>0);
              for(let i=0;i<children.length;i++){
                const c=children[i].getBoundingClientRect();
                if(c.left<rr.left-1||c.right>rr.right+1||c.bottom>rr.bottom+1)fail.push({kind:"card",class:children[i].className});
                if(i&&children[i-1].getBoundingClientRect().bottom>c.top+1)fail.push({kind:"overlap",class:row.className});
              }
              for(const node of row.querySelectorAll("span,p,a,button")){
                if(node.closest(".mah-trusted-carousel-track")||!node.getClientRects().length||getComputedStyle(node).visibility==="hidden"||node.children.length||!node.textContent.trim())continue;
                const range=document.createRange();range.selectNodeContents(node);
                if(Array.from(range.getClientRects()).some(r=>r.left<rr.left-1||r.right>rr.right+1||r.left<-1||r.right>innerWidth+1))
                  fail.push({kind:"text",text:node.textContent.trim().slice(0,80),class:node.className});
              }
            }
            return fail.slice(0,20);
          });
          assert.ok(await marketingRoot.locator(".mah-mobile-section-stack").count()>=8,"all reported pages contain explicit responsive sections");
          assert.deepEqual(failures,[],path+" mobile content clipping "+width+" "+JSON.stringify(failures));
        }
        if (path === "/projects/layout-fixture") {
          await root.getByRole("heading", { name: project.title, exact: true }).waitFor();
          await root.getByText("هنوز گزارشی برای انتشار تأیید نشده است.").waitFor();
          assert.equal(await root.locator(".mah-project-impact-metrics dl > div").count(),4);
          assert.equal(await root.locator(".mah-public-contribution-status").count(),0,"no duplicate financial transparency panel");
          assert.equal(await root.locator(".mah-project-all-reports").count(),0,"no all-impact-reports link in project detail");
          assert.equal(await root.locator(".mah-project-jump-link").count(),0,"no redundant participation jump link");
          assert.equal(await root.locator("#project-contribution").count(),1,"participation section preserved");
          assert.equal(await root.getByText("شفافیت مالی",{exact:true}).count(),0);
          assert.equal(await root.locator("[data-mah-contribution-form]").count(),1);
          assert.equal(await root.locator(".mah-project-image-recipient").textContent(),"سازمان آزمایشی");
          assert.equal(await root.getByRole("button",{name:"ادامه و پرداخت",exact:true}).count(),0);
          const layout = await root.evaluate(el=>{
            const bounds=selector=>{const r=el.querySelector(selector).getBoundingClientRect();return {x:r.x,y:r.y,right:r.right,bottom:r.bottom,w:r.width,h:r.height};};
            return {cover:bounds(".mah-project-detail-cover"),hero:bounds(".mah-project-detail-summary"),
              metrics:bounds(".mah-project-impact-metrics"),contribution:bounds(".mah-project-contribution-panel"),
              story:bounds(".mah-project-story"),reports:bounds(".mah-project-report-section"),
              badge:bounds(".mah-project-detail-cover > .mah-project-image-recipient")};
          });
          assert.ok(Math.abs(layout.cover.w/layout.cover.h-16/9)<0.035,"detail cover ratio "+width);
          if(width<=430){const amounts=root.locator(".mah-funding-amounts.is-detail");assert.equal(await amounts.evaluate(el=>getComputedStyle(el).gridTemplateColumns.split(" ").length),1,"detail amounts single column "+width);}
          for(const rect of Object.values(layout)) assert.ok(rect.x>=-1&&rect.right<=width+1,"detail viewport "+width);
          if(width>900) assert.ok(layout.contribution.right<=layout.metrics.x+1,"desktop participation column "+width);
          else assert.ok(layout.metrics.bottom<=layout.contribution.y+1&&layout.contribution.bottom<=layout.story.y+1,"mobile section order "+width);
          assert.ok(layout.story.bottom<=layout.reports.y+1,"detail section order "+width);
          assert.ok(layout.badge.w>0 && layout.badge.h>0 && layout.badge.x>=layout.cover.x+10 && layout.badge.right<=layout.cover.right-10 && layout.badge.y>=layout.cover.y+10 && layout.badge.bottom<=layout.cover.bottom-10,"recipient badge fully inside cover "+width);
          assert.ok(Math.abs(layout.cover.bottom-layout.badge.bottom-12)<=1.5,"recipient badge bottom inset "+width);
          assert.equal(await root.locator(".mah-project-detail-cover > .mah-project-image-recipient").evaluate(el=>getComputedStyle(el).position),"absolute");
          await root.getByRole("button",{name:"مشارکت سازمانی",exact:true}).click();
          await root.getByText("برای مشارکت سازمانی به پنل شرکت منتقل می‌شوید.").waitFor();
          await root.getByRole("button",{name:"مشارکت فردی",exact:true}).click();
          await root.getByRole("button",{name:"۵۰۰ هزار تومان",exact:true}).click();
          assert.equal(await root.getByLabel("مبلغ دلخواه").inputValue(),"۵۰۰٬۰۰۰");
        }
        if (path === "/news/layout-fixture") {
          await root.getByRole("heading",{name:news.title,exact:true}).waitFor();
          await root.getByText(news.summary,{exact:true}).waitFor();
          assert.equal(await root.getByRole("region",{name:"شرح خبر"}).textContent(),news.body);
          const gallery=root.getByRole("region",{name:"تصاویر خبر"});
          await gallery.getByRole("img",{name:"تصویر ۳ خبر"}).waitFor();
          assert.equal(await gallery.locator("img").count(),3);
          const frames=await gallery.locator(".mah-live-news-image").evaluateAll(nodes=>nodes.map(el=>{const r=el.getBoundingClientRect();return {w:r.width,h:r.height};}));
          for(const frame of frames){assert.ok(frame.w<=385&&frame.w>0);assert.ok(Math.abs(frame.w/frame.h-16/9)<0.04); }
        }
        if (path === "/news") {
          await root.locator(".mah-live-news-card").first().waitFor();
          assert.equal(await root.getByText("شرح کامل مستقل خبر",{exact:false}).count(),0);
          if(width<=768){
            const filter=root.locator(".mah-live-news-filter");
            const controls=await filter.locator("input,select,button").evaluateAll(nodes=>nodes.map(el=>{const r=el.getBoundingClientRect();return {w:r.width,h:r.height,left:r.left,right:r.right,font:parseFloat(getComputedStyle(el).fontSize),tag:el.tagName};}));
            assert.ok(controls.length===4&&controls.every(r=>r.w>=44&&r.h>=44&&r.left>=-1&&r.right<=width+1),"news filter geometry "+width);
            assert.ok(controls.filter(r=>r.tag!=="BUTTON").every(r=>r.font>=16),"news mobile input font "+width);
            await filter.getByRole("searchbox").fill("no-match-qa-98765");
            await root.getByText("خبری مطابق فیلترها پیدا نشد.",{exact:true}).waitFor();
            await filter.getByRole("button",{name:"پاک کردن فیلترها",exact:true}).click();
            await root.locator(".mah-live-news-card").first().waitFor();
          }
        }
        const header = page.locator(".mah-mobile-public-header");
        assert.equal(await header.isVisible(), width <= 1024, path + " header " + width);
        if (width <= 1024) {
          const summary = header.locator("summary");
          await summary.click();
          assert.equal(await header.getByRole("navigation").isVisible(), true);
          assert.equal(await header.getByRole("navigation").locator("a").count(), 6);
          await summary.press("Escape");
          assert.equal(await header.getByRole("navigation").isVisible(), false);
          if (marketing) {
          const boxes = await hero.evaluate(el => {
            const media = el.querySelector(".mah-mobile-hero-media");
            const copy = el.querySelector(".mah-mobile-hero-copy");
            return [el, media, copy].map(n => {
              const r = n.getBoundingClientRect();
              return { x: r.x, right: r.right, top: r.top, bottom: r.bottom, width: r.width };
            });
          });
          for (const box of boxes) assert.ok(box.x >= -1 && box.right <= width + 1 && box.width > 0, path + " hero bounds " + width + JSON.stringify(box));
          assert.ok(boxes[2].bottom <= boxes[1].top + 1, path + " hero copy above media " + width);
          } else {
            const desktop = root.locator(":scope > header, :scope > .faq-header");
            assert.equal(await desktop.isVisible(), false, path + " duplicate header");
            if (path === "/projects")
              await root.locator(".mah-public-project-card").first().waitFor();
            if (path === "/news")
              await root.locator(".mah-live-news-card").first().waitFor();
            if (path === "/news/layout-fixture")
              await root.locator(".mah-live-news-article").waitFor();
            if (path === "/contact")
              await root.locator("#mah-support-form").waitFor();
            if (path === "/impact" || path === "/impact-reports" || path.includes("/impact-report?"))
              await root.locator("article").first().waitFor();
            const bad = await root.evaluate(el => {
              const selectors = "section,article,form,input,select,textarea,.mah-directory-card,.mah-directory-intro,.mah-directory-kpis,.mah-directory-process-row,.mah-mobile-support-topics > div,.mah-contact-info,.mah-live-news-feature,.mah-projects-hero-row,.mah-projects-hero-stats,.mah-how-it-works-page > div,.article-172-page > div";
              return [el, ...el.querySelectorAll(selectors)].flatMap(n => {
                const r = n.getBoundingClientRect();
                return r.width > 0 && (r.left < -1 || r.right > innerWidth + 1)
                  ? [{ class: n.className, left: r.left, right: r.right }] : [];
              });
            });
            assert.deepEqual(bad, [], path + " viewport overflow " + width);
          }
        }
        if (path === "/" && width <= 1024) {
          const numbers = page.locator(".mah-impact-number");
          const fmt = new Intl.NumberFormat("fa-IR", { maximumFractionDigits: 0 });
          const money = new Intl.NumberFormat("fa-IR", { maximumFractionDigits: 1 });
          const expected = [money.format(123456.7), fmt.format(kpis.activeProjectCount),
            fmt.format(kpis.jobsCreated), fmt.format(kpis.beneficiaryCount), fmt.format(kpis.startupCount)];
          await page.waitForFunction(values =>
            Array.from(document.querySelectorAll(".mah-impact-number"), el => el.textContent.trim()).join("|") === values.join("|"), expected);
          assert.equal(await numbers.count(), 5);
          const clipped = await page.locator(".mah-impact-card").evaluateAll(cards =>
            cards.flatMap((card, i) => {
              const bounds = card.getBoundingClientRect();
              const problems = [];
              for (const el of card.querySelectorAll(".mah-impact-number, .mah-impact-unit, .mah-impact-label")) {
                const range = document.createRange();
                range.selectNodeContents(el);
                for (const rect of range.getClientRects()) {
                  if (rect.left < bounds.left - 1 || rect.right > bounds.right + 1 ||
                      rect.top < bounds.top - 1 || rect.bottom > bounds.bottom + 1 ||
                      rect.left < -1 || rect.right > innerWidth + 1)
                    problems.push({ card: i, text: el.textContent.trim(), left: rect.left, right: rect.right });
                }
              }
              return problems;
            }));
          assert.deepEqual(clipped, [], "KPI text clipped at " + width);
        }
        // Visual review found clipped text/actions inside otherwise viewport-sized roots.
        if(width<=600){
          const targets={
            "/about":'.mah-mobile-hero-copy [class~="z-[37]"],.mah-mobile-hero-copy [class~="z-[38]"],.mah-mobile-hero-copy [class~="z-[39]"],.mah-mobile-hero-copy [class~="z-[45]"] > span',
            "/how-it-works":'.mah-how-it-works-page [class~="z-20"] :is([class~="z-[23]"],[class~="z-[31]"],[class~="z-[41]"]) > div > span',
            "/article-172-guide":'.article-172-page [class~="z-20"] :is([class~="z-[26]"],[class~="z-[37]"]) > div > span,.article-172-page [class~="z-20"] [class~="z-[43]"]',
            "/startups-directory":'.mah-directory-intro > div:first-child > div > a,.mah-directory-kpis > div > div.flex-col > span',
            "/startups/layout-fixture":'.mah-legacy-startup-profile [class~="z-[28]"] > div > span,.mah-legacy-startup-profile :is([class~="z-[41]"],[class~="z-[42]"],[class~="z-[43]"],[class~="z-[44]"])'
          }[path];
          if(targets){
            const nodes=page.locator(targets);
            assert.ok(await nodes.count()>0,path+" visual target present");
            const problems=await nodes.evaluateAll(els=>els.flatMap(el=>{
              const box=el.getBoundingClientRect();
              const range=document.createRange();range.selectNodeContents(el);
              const rects=[box,...range.getClientRects()];
              return rects.some(r=>r.width>0&&(r.left<-1||r.right>innerWidth+1))?[el.textContent.trim().slice(0,70)]:[];
            }));
            assert.deepEqual(problems,[],path+" clipped visual targets "+width);
          }
        }
        if(path==="/how-it-works"&&width<=1024){
          const notice=page.locator(".mah-how-payment-notice-text");
          assert.equal(await notice.textContent(),"تمام پرداخت‌ها به حساب رسمی کمیته امداد انجام می‌شوند و پرداخت منابع به استارتاپ‌ها مرحله‌ای و پس از تأیید KPI است.");
          assert.ok(await notice.evaluate(el=>{
            const b=el.getBoundingClientRect(),p=el.parentElement.getBoundingClientRect(),r=document.createRange();r.selectNodeContents(el);
            return b.width>0&&b.height>1&&getComputedStyle(el.parentElement).backgroundImage==="none"&&[...r.getClientRects()].every(x=>x.left>=p.left-1&&x.right<=p.right+1&&x.top>=p.top-1&&x.bottom<=p.bottom+1);
          }),"readable complete mobile payment notice "+width);
        }
        await captureResponsiveEvidence(page,"public","layout",path);
        console.log("Public layout smoke:", path, width);
      } finally { await page.close(); }
    }
  }
  // Explicit public aliases, unmatched fallback, and legacy print preview.
  // These are layout samples, not verified report or transaction evidence.
  for(const width of [320,360,390,430,768,1024,1440]){
    const page=await browser.newPage({viewport:{width,height:900}});
    try{
      let writes=0;
      await page.addInitScript(()=>{window.print=()=>{throw Error("Print is not authorized in this layout test");};});
      await page.route("**/*",route=>{
        const url=new URL(route.request().url());if(url.origin!==base)return route.abort();
        if(url.pathname.startsWith("/api/")){
          if(route.request().method()!=="GET")writes++;
          if(url.pathname==="/api/v1/public/impact-overview")return route.fulfill({json:{projectCount:0,reportCount:0,lastPublishedAtUtc:null,metrics:[]}});
          return route.fulfill({status:503,body:""});
        }
        return route.continue();
      });
      for(const [path,selector] of [["/impact-overview",".mah-live-impact-page"],["/contact-support",".mah-contact-page"],["/unmatched-public-qa-fixture",".main-container"],["/participation/track/legacy-fixture",".mah-contact-page"],["/projects/impact-report/print",".print-page"],["/projects/impact-report/print?source=company",".print-page"]]){
        await page.goto(base+path,{waitUntil:"domcontentloaded"});
        const root=page.locator(selector).first();
        await root.waitFor({state:"visible"});
        if(path.startsWith("/participation/track"))assert.equal(new URL(page.url()).pathname,"/contact");
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"public legacy route bounds "+path+" "+width);
        assert.ok(await root.evaluate(el=>{const r=el.getBoundingClientRect();return r.width>0&&r.left>=-1&&r.right<=innerWidth+1;}),"public root bounds "+path+" "+width);
        if(path.startsWith("/projects/impact-report/print")){
          assert.ok(await root.evaluate(el=>el.scrollWidth<=el.clientWidth+2),"report preview does not clip content "+width);
          await page.emulateMedia({media:"print"});
          assert.ok(Math.abs((await root.boundingBox()).width-210*96/25.4)<2,"preserve A4 print width");
          await page.emulateMedia({media:"screen"});
        }
      }
      assert.equal(writes,0);
    }finally{await page.close();}
  }

  // Explicit legacy list/report states: layout only, not verified business facts.
  const sampleStates=[
    ["/projects/states/loading","پروژه‌های دارای اثر اجتماعی"],
    ["/projects/states/empty","پروژه‌ای با این مشخصات پیدا نشد"],
    ["/projects/states/error","دریافت پروژه‌ها انجام نشد"],
    ["/impact-reports/states/loading","صفحه اصلی / گزارش‌های اثر اجتماعی"],
    ["/impact-reports/states/empty","هنوز گزارش عمومی منتشر نشده است"],
    ["/impact-reports/states/no-results","گزارشی با این مشخصات پیدا نشد"],
    ["/impact-reports/states/error","دریافت گزارش‌های اثر با مشکل مواجه شد"],
    ["/projects/impact-report/states/final","گزارش نهایی عملکرد پروژه اشتغال زنان روستایی"],
    ["/projects/impact-report/states/pending","این گزارش هنوز برای انتشار عمومی تأیید نشده است."]
  ];
  for(const width of [320,360,390,430,768,1024,1440]){
    const page=await browser.newPage({viewport:{width,height:900}});
    try{
      let writes=0;
      await page.route("**/*",route=>{
        const url=new URL(route.request().url());if(url.origin!==base)return route.abort();
        if(url.pathname.startsWith("/api/")){if(route.request().method()!=="GET")writes++;return route.fulfill({status:503,body:""});}
        return route.continue();
      });
      for(const [path,message] of sampleStates){
        await page.goto(base+path,{waitUntil:"domcontentloaded"});
        const root=page.locator(".main-container").first();
        const state=root.getByText(message,{exact:true}).first();
        await state.waitFor({state:"visible"});
        await page.locator("body.mah-public-rtl").waitFor({state:"attached"});
        assert.equal(await page.locator(".mah-mobile-public-header").count(),1,"one responsive header "+path);
        assert.equal(await page.locator(".mah-mobile-public-header").isVisible(),width<=1024,"header breakpoint "+path+" "+width);
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"sample document bounds "+path+" "+width);
        assert.ok(await root.evaluate(el=>{const r=el.getBoundingClientRect();return r.width>0&&r.left>=-1&&r.right<=innerWidth+1;}),"sample root bounds "+path+" "+width);
        assert.ok(await state.evaluate(el=>{const r=el.getBoundingClientRect();return r.width>0&&r.height>0&&r.left>=-1&&r.right<=innerWidth+1;}),"sample state message bounds "+path+" "+width);
        if(path.includes("/impact-report/states/")){
          assert.ok(await root.locator("main").evaluate(el=>{const r=el.getBoundingClientRect();return r.left>=-1&&r.right<=innerWidth+1&&el.scrollWidth<=el.clientWidth+2;}),"sample report content "+path+" "+width);
          if(width<=768)assert.ok(await root.locator("main button").evaluateAll(els=>els.every(el=>el.getBoundingClientRect().height>=44)),"sample report actions "+path+" "+width);
        }
        await captureResponsiveEvidence(page,"public","legacy-sample",path);
        console.log("Public sample state:",path,width);
      }
      assert.equal(writes,0);
    }finally{await page.close();}
  }

  // Standalone documents preview, outside Router. Static sample assets are not verified evidence.
  for(const width of [320,360,390,430,768,1024,1440]){
    const page=await browser.newPage({viewport:{width,height:900}});
    try{
      let writes=0;
      await page.route("**/*",route=>{
        const url=new URL(route.request().url());if(url.origin!==base)return route.abort();
        if(url.pathname.startsWith("/api/")){if(route.request().method()!=="GET")writes++;return route.fulfill({status:503,body:""});}
        return route.continue();
      });
      const query="?source=company";
      await page.goto(base+"/projects/impact-report/documents"+query,{waitUntil:"domcontentloaded"});
      const root=page.locator(".mah-impact-documents");
      await root.getByRole("heading",{name:"مستندات و شواهد نهایی پروژه"}).waitFor();
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"documents viewport "+width);
      assert.ok(await root.locator("header,main,section,article,img,a").evaluateAll(els=>els.every(el=>{const r=el.getBoundingClientRect();return r.width>0&&r.left>=-1&&r.right<=innerWidth+1;})),"documents content bounds "+width);
      assert.equal(await root.locator("article").count(),3);
      assert.deepEqual(await root.locator("article a").evaluateAll(els=>els.map(el=>({href:el.getAttribute("href"),target:el.target,rel:el.rel}))),[
        {href:"/assets/codia/qN8rNm5ete.webp",target:"_blank",rel:"noreferrer"},
        {href:"/assets/codia/xkhGZiM7zx.webp",target:"_blank",rel:"noreferrer"},
        {href:"/assets/codia/RR9PzHGgQe.webp",target:"_blank",rel:"noreferrer"}
      ]);
      const back=root.getByRole("link",{name:"بازگشت به گزارش نهایی"});
      assert.equal(await back.getAttribute("href"),"/projects/impact-report/states/final"+query);
      assert.ok((await back.boundingBox()).height>=44);
      await captureResponsiveEvidence(page,"public","legacy-documents-preview","/projects/impact-report/documents");
      await back.click();
      await page.waitForURL(url=>url.pathname==="/projects/impact-report/states/final"&&url.search===query);
      await page.getByRole("heading",{name:"گزارش نهایی عملکرد پروژه اشتغال زنان روستایی"}).waitFor();
      assert.equal(writes,0);
      console.log("Standalone report documents:",width);
    }finally{await page.close();}
  }

  // Public empty/error states on live components, never sample production records.
  for(const width of [320,360,390,430,768,1440]){
    const page=await browser.newPage({viewport:{width,height:900}});
    let failed=false;
    const code="0123456789abcdef0123456789abcdef";
    const projectId="12345678-1234-4234-8234-123456789012";
    try{
      await page.route("**/*",route=>{
        const url=new URL(route.request().url());if(url.origin!==base)return route.abort();
        if(url.pathname==="/api/v1/public/projects")return failed?route.fulfill({status:503,body:""}):route.fulfill({json:[]});
        if(url.pathname==="/api/v1/public/impact-reports")return route.fulfill({json:[]});
        if(url.pathname==="/api/v1/public/reports/"+code)return failed?route.fulfill({status:404,body:""}):route.fulfill({json:{projectId,projectTitle:"گزارش پیوندی آزمایشی",report:{reportId:"fixture",stage:1,text:"شرح آزمایشی",publishedAtUtc:"2026-01-01T00:00:00Z"}}});
        if(url.pathname.startsWith("/api/"))return route.fulfill({status:503,body:""});return route.continue();
      });
      const cases=[
        ["/projects/variants/rural-women","هنوز پروژه‌ای برای نمایش منتشر نشده است."],
        ["/impact-reports","هنوز گزارش عمومی منتشر نشده است"],
        ["/projects/"+projectId+"/impact-report","گزارش عمومی قابل نمایش نیست"],
        ["/r/"+code,"گزارش پیوندی آزمایشی"]
      ];
      for(const [path,message] of cases){
        await page.goto(base+path,{waitUntil:"domcontentloaded"});
        await page.getByText(message,{exact:true}).first().waitFor();
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),path+" document bounds "+width);
      }
      failed=true;
      for(const [path,message] of [["/projects","دریافت پروژه‌ها از سرور انجام نشد."],["/r/"+code,"گزارش موردنظر منتشر نشده یا در دسترس نیست."]]){
        await page.goto(base+path,{waitUntil:"domcontentloaded"});
        await page.getByText(message,{exact:true}).first().waitFor();
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),path+" error bounds "+width);
      }
      console.log("Public state QA:",width);
    }finally{await page.close();}
  }

  // Actual four-second synthetic VP8 WebM, no real production media or autoplay.
  const heroFixture=Buffer.from("GkXfo59ChoEBQveBAULygQRC84EIQoKEd2VibUKHgQJChYECGFOAZwEAAAAAAAPLEU2bdLpNu4tTq4QVSalmU6yBoU27i1OrhBZUrmtTrIHWTbuMU6uEElTDZ1OsggEjTbuMU6uEHFO7a1OsggO17AEAAAAAAABZAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAVSalmsCrXsYMPQkBNgIxMYXZmNjEuNy4xMDNXQYxMYXZmNjEuNy4xMDNEiYhAr0AAAAAAABZUrmvIrgEAAAAAAAA/14EBc8WIDxzyGU5buEucgQAitZyDdW5kiIEAhoVWX1ZQOIOBASPjg4QL68IA4JCwgUC6gSSagQJVsIRVuYEBElTDZ/tzc59jwIBnyJlFo4dFTkNPREVSRIeMTGF2ZjYxLjcuMTAzc3PWY8CLY8WIDxzyGU5buEtnyKFFo4dFTkNPREVSRIeUTGF2YzYxLjE5LjEwMSBsaWJ2cHhnyKFFo4hEVVJBVElPTkSHkzAwOjAwOjA0LjAwMDAwMDAwMAAfQ7Z1QgzngQCjwYEAAIBQAwCdASpAACQAAEcIhYWIhYSIAgICdaoD+AIHCNVnmY830gD+/00S//xYV/FhX8WFf/FhX/z8zu3F/OYAo5aBAMgA0QEAARAQABgAGFgv9AAIjAAAo5aBAZAA0QEAARAQABgAGFgv9AAIjAAAo5aBAlgA0QEAARAQABgAGFgv9AAIjAAAo5aBAyAA0QEAARAQABgAGFgv9AAIjAAAo5aBA+gA0QEAARAQABgAGFgv9AAIjAAAo5aBBLAA0QEAARAQABgAGFgv9AAIjAAAo5WBBXgAsQEAARAQFGAAYWC/0AAiMACjloEGQADRAQABEBAAGAAYWC/0AAiMAACjloEHCADRAQABEBAAGAAYWC/0AAiMAACjloEH0ADRAQABEBAAGAAYWC/0AAiMAACjloEImADRAQABEBAAGAAYWC/0AAiMAACjloEJYADRAQABEBAAGAAYWC/0AAiMAACjloEKKADRAQABEBAAGAAYWC/0AAiMAACjloEK8ADRAQABEBAAGAAYWC/0AAiMAACjloELuADRAQABEBAAGAAYWC/0AAiMAACjloEMgADRAQABEBAAGAAYWC/0AAiMAACjloENSADRAQABEBAAGAAYWC/0AAiMAACjlYEOEACxAQABEBAUYABhYL/QACIwAKOWgQ7YANEBAAEQEAAYABhYL/QACIwAABxTu2uRu4+zgQC3iveBAfGCAaPwgQM=","base64");
  for (const width of [320,360,390,430,768,1440]) {
    const page=await browser.newPage({viewport:{width,height:900},hasTouch:width<=768});
    try {
      let available=true, mediaRequests=0;
      await page.route("**/api/**",route=>route.fulfill({status:503,body:""}));
      await page.route("https://mahcsr.ir/**",route=>route.abort());
      await page.route("**/api/v1/public/content/hero/meta",route=>available
        ? route.fulfill({json:{fileName:"fixture.webm",contentType:"video/webm",size:heroFixture.length,updatedAtUtc:"2026-01-01T00:00:00Z"}})
        : route.fulfill({status:204}));
      await page.route("**/api/v1/public/content/hero",route=>{
        mediaRequests++;
        return available?route.fulfill({status:200,contentType:"video/webm",body:heroFixture}):route.fulfill({status:404,body:""});
      });
      await page.goto(base+"/",{waitUntil:"domcontentloaded"});
      const play=page.getByRole("button",{name:"پخش ویدئوی معرفی ماه",exact:true});
      const video=page.locator(".mah-hero-video");
      await play.waitFor();
      assert.equal(await play.locator("svg path").count(),1);
      assert.equal(await video.evaluate(v=>v.paused && v.currentTime===0 && !v.autoplay),true);
      assert.equal(await page.locator("video[data-mah-managed-hero]").count(),0);
      assert.equal(mediaRequests,0,"hero video must not load before click");
      await play.click();
      await page.waitForFunction(()=>{const v=document.querySelector(".mah-hero-video");return v && !v.paused && v.currentTime>0;});
      assert.equal(await page.getByRole("dialog").count(),0);
      assert.equal(await video.evaluate(v=>v.controls),true);
      const close=page.getByRole("button",{name:"بستن ویدئو",exact:true});
      const closeBox=await close.boundingBox();
      const mediaBox=await page.locator(".mah-mobile-hero-media").boundingBox();
      assert.ok(closeBox && mediaBox && closeBox.x>=mediaBox.x && closeBox.y>=mediaBox.y && closeBox.x+closeBox.width<=mediaBox.x+mediaBox.width+1 && closeBox.y+closeBox.height<=mediaBox.y+mediaBox.height+1,"hero close inside video frame "+width);
      if(width<=768){assert.ok(closeBox.width>=44 && closeBox.height>=44,"mobile close touch area "+width);await close.tap();}
      else await close.click();
      await play.waitFor();
      assert.equal(await video.evaluate(v=>v.paused),true);
      await page.getByRole("button",{name:"معرفی ماه در ۹۰ ثانیه",exact:true}).click();
      await page.waitForFunction(()=>{const v=document.querySelector(".mah-hero-video");return v && !v.paused && v.currentTime>0;});
      await page.getByRole("button",{name:"بستن ویدئو",exact:true}).click();
      available=false;
      await page.reload({waitUntil:"domcontentloaded"});
      await page.locator(".mah-mobile-hero-media").waitFor();
      await play.waitFor();
      assert.equal(await video.count(),1);
      await page.getByRole("button",{name:"معرفی ماه در ۹۰ ثانیه",exact:true}).waitFor();
      await play.click();
      await page.getByText("ویدئو در دسترس نیست؛ دوباره تلاش کنید.",{exact:true}).waitFor();
      await play.waitFor();
      assert.equal(await page.getByRole("dialog").count(),0);
      available=true;
      await play.click();
      await page.waitForFunction(()=>{const v=document.querySelector(".mah-hero-video");return v && !v.paused && v.currentTime>0;});
    } finally {await page.close();}
  }

  // Public social destinations are server-managed, not decorative icons.
  for(const width of [320,360,390,430,768,1440]){
    const context=await browser.newContext({viewport:{width,height:900}});
    const page=await context.newPage();
    try{
      const fixture={phone:null,email:width<=768?"very-long-mobile-layout-fixture-address@example.invalid":null,address:null,instagramUrl:"https://www.instagram.com/fixture",linkedInUrl:"https://www.linkedin.com/company/fixture",telegramUrl:"https://t.me/fixture",baleUrl:"https://ble.ir/fixture"};
      await context.route("**/api/**",route=>route.fulfill({status:503,body:""}));
      await context.route("https://mahcsr.ir/**",route=>route.abort());
      await context.route("**/api/v1/public/footer-contact",route=>route.fulfill({json:fixture}));
      for(const path of ["/","/projects","/news"]){
        await page.goto(base+path,{waitUntil:"domcontentloaded"});
        const footer=page.locator("footer.moon-shared-footer");
        await footer.waitFor();
        if(width<=768){
          const email=footer.getByRole("link",{name:fixture.email,exact:true});
          await email.waitFor();
          const fits=await email.evaluate(el=>{const box=el.closest(".moon-footer-contact").getBoundingClientRect();const range=document.createRange();range.selectNodeContents(el);return [...range.getClientRects()].every(r=>r.left>=box.left-1&&r.right<=box.right+1&&r.left>=-1&&r.right<=innerWidth+1);});
          assert.ok(fits,"footer email text clipped "+width);
        }
        for(const [label,url] of [["اینستاگرام",fixture.instagramUrl],["لینکدین",fixture.linkedInUrl],["تلگرام",fixture.telegramUrl],["بله",fixture.baleUrl]]){
          const link=footer.getByRole("link",{name:label,exact:true});
          await link.waitFor();
          assert.equal(await link.getAttribute("href"),url);
          assert.equal(await link.getAttribute("target"),"_blank");
          if(width<=768){
            const box=await link.boundingBox();
            assert.ok(box && box.width>=44 && box.height>=44 && box.x>=-1 && box.x+box.width<=width+1,"footer social touch area "+label+" "+width);
          }
          await context.route(url,route=>route.fulfill({status:200,contentType:"text/html",body:"<title>social fixture</title>"}));
          const [popup]=await Promise.all([page.waitForEvent("popup"),link.click()]);
          await popup.waitForURL(url);await popup.close();
        }
      }
      fixture.instagramUrl=null;fixture.linkedInUrl=null;fixture.telegramUrl=null;fixture.baleUrl=null;
      await page.reload({waitUntil:"domcontentloaded"});
      await page.locator("footer.moon-shared-footer").waitFor();
      assert.equal(await page.locator(".moon-footer-socials").count(),0);
    }finally{await context.close();}
  }

  // Home and directory card regression: real rendering with synthetic read-only project data.
  for (const width of [320, 360, 390, 430, 768, 1024, 1440]) {
    const page = await browser.newPage({ viewport: { width, height: 900 } });
    try {
      await page.route("**/api/**", route => route.fulfill({ status: 503, body: "" }));
      await page.route("https://mahcsr.ir/**", route => route.abort());
      let count = 3;
      const project = { title: "پروژه آزمایشی اشتغال", description: "مسئله: نمونه مسئله راهکار: نمونه راهکار", startup: "استارتاپ آزمایشی",
        receivingOrganization: "کمیته امداد", impactArea: "کسب‌وکار و اشتغال", region: "گلستان",
        targetGroup: "آزمایشی", publishedAtUtc: "2026-01-01T00:00:00Z", isClosed: false,
        fundingCurrency: "IRR", targetMinor: "4000000000", raisedMinor: "2320000000",
        fundingPercent: 58, hasCoverImage: false, metrics: [
          {label:"افراد بهره‌مند",value:"450 نفر"},{label:"فرصت شغلی",value:"120 فرصت"},
          {label:"توسعه درآمدی",value:"30 درصد"},{label:"پوشش جغرافیایی",value:"25 روستا"}] };
      await page.route("**/api/v1/public/projects", route => route.fulfill({json:
        Array.from({length:count},(_,i)=>({...project,projectId:"home-layout-"+i,title:project.title+" "+i}))}));
      await page.route("**/api/v1/public/content/trusted-companies", route => route.fulfill({json:[
        {id:101,name:"شرکت آزمایشی لوگودار",sortOrder:1,hasLogo:true},
        {id:102,name:"شرکت آزمایشی بدون لوگو",sortOrder:2,hasLogo:false},
        {id:103,name:"لوگوی عمودی",sortOrder:3,hasLogo:true},
        {id:104,name:"لوگوی افقی",sortOrder:4,hasLogo:true}
      ]}));
      await page.route("**/api/v1/public/content/trusted-companies/101/logo", route => route.fulfill({
        contentType:"image/png",
        body:Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/l2cAAAAASUVORK5CYII=","base64")
      }));
      for (const [id,w,h] of [[103,80,240],[104,340,80]]) {
        await page.route("**/api/v1/public/content/trusted-companies/"+id+"/logo",route=>route.fulfill({
          contentType:"image/svg+xml",body:`<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}"><rect width="100%" height="100%" fill="navy"/></svg>`
        }));
      }
      await page.route("**/api/v1/public/content/news",route=>route.fulfill({json:Array.from({length:count},(_,i)=>({
        id:"news-home-"+i,title:"خبر آزمایشی "+i,summary:"هدلاین کوتاه آزمایشی",body:"شرح کامل فقط در جزئیات",status:"published",updatedAtUtc:"2026-01-01T00:00:00Z"
      }))}));
      let newsFullWidth;
      let fullWidth;
      for (const size of [3,2,1]) {
        count = size;
        await page.goto(base + "/", {waitUntil:"domcontentloaded"});
        const grid = page.locator(".mah-public-project-highlights");
        const cards = grid.locator(".mah-project-list-card");
        await cards.first().waitFor();
        assert.equal(await cards.count(),size);
        const info = await cards.evaluateAll(nodes => nodes.map(n => {
          const r=n.getBoundingClientRect(), image=n.querySelector(".mah-project-card-image-link").getBoundingClientRect();
          return {x:r.x,right:r.right,y:r.y,w:r.width,h:r.height,iw:image.width,ih:image.height,
            recipient:n.querySelector(".mah-project-card-image-link .mah-project-image-recipient")?.textContent,
            badgeInside:(()=>{const b=n.querySelector(".mah-project-card-image-link .mah-project-image-recipient")?.getBoundingClientRect();return !!b&&b.left>=image.left&&b.right<=image.right&&b.top>=image.top&&b.bottom<=image.bottom;})(),
            problem:n.querySelector(".mah-project-card-problem")?.textContent,
            solution:n.querySelector(".mah-project-card-solution")?.textContent,
            separateRows:(()=>{const a=n.querySelector(".mah-project-card-problem")?.getBoundingClientRect(),b=n.querySelector(".mah-project-card-solution")?.getBoundingClientRect();return !!a&&!!b&&b.top>=a.bottom;})(),
            contentOrder:[".mah-project-card-image-link",".mah-project-card-heading",".mah-project-card-facts",".mah-public-project-funding",".mah-public-project-primary"].map(sel=>Array.from(n.children).indexOf(n.querySelector(sel))),
            facts:n.querySelectorAll(".mah-project-card-facts > div").length};
        }));
        for (const item of info) {
          assert.ok(item.x >= -1 && item.right <= width+1, "home card outside viewport "+width);
          assert.ok(Math.abs(item.iw/item.ih-16/9)<0.035, "home cover aspect ratio "+width);
          assert.equal(item.recipient,"کمیته امداد");
          assert.equal(item.badgeInside,true,"recipient badge stays inside cover");
          assert.equal(item.problem,"مسئله: نمونه مسئله");
          assert.equal(item.solution,"راهکار: نمونه راهکار");
          assert.equal(item.separateRows,true);
          assert.deepEqual(item.contentOrder,[0,1,2,3,4],"approved card hierarchy");
          assert.equal(item.facts,4);
        }
        if (size===3) {
          const tile=page.locator(".mah-trusted-carousel-tile").first();
          const logo=tile.getByRole("img",{name:"شرکت آزمایشی لوگودار"});
          await logo.scrollIntoViewIfNeeded();
          await logo.waitFor();
          await page.waitForFunction(()=>document.querySelector(".mah-trusted-carousel-tile img")?.naturalWidth>0);
          const logoLayout=await tile.evaluate(el=>{
            const t=el.getBoundingClientRect(), i=el.querySelector("img"), r=i.getBoundingClientRect();
            return {tw:t.width,th:t.height,iw:r.width,ih:r.height,fit:getComputedStyle(i).objectFit,padding:getComputedStyle(el).padding};
          });
          assert.equal(logoLayout.fit,"contain");
          assert.equal(logoLayout.padding,"0px");
          assert.ok(Math.abs(logoLayout.tw-170)<=1 && Math.abs(logoLayout.th-96)<=1,"partner tile size "+width);
          assert.ok(Math.abs(logoLayout.tw-logoLayout.iw-2)<=1 && Math.abs(logoLayout.th-logoLayout.ih-2)<=1,"partner logo fills tile interior "+width);
          await page.locator(".mah-trusted-carousel-tile").nth(1).getByText("شرکت آزمایشی بدون لوگو",{exact:true}).waitFor();
          for (const [label,w,h] of [["لوگوی عمودی",80,240],["لوگوی افقی",340,80]]) {
            const img=page.getByRole("img",{name:label,exact:true});
            await img.scrollIntoViewIfNeeded();
            await page.waitForFunction(name=>Array.from(document.querySelectorAll(".mah-trusted-carousel-tile img")).some(i=>i.alt===name&&i.naturalWidth>0),label);
            const dimensions=await img.evaluate(i=>{const t=i.parentElement.getBoundingClientRect(),r=i.getBoundingClientRect();return {w:t.width,h:t.height,fit:getComputedStyle(i).objectFit,nw:i.naturalWidth,nh:i.naturalHeight,inside:r.left>=t.left&&r.right<=t.right&&r.top>=t.top&&r.bottom<=t.bottom};});
            assert.equal(dimensions.fit,"contain");assert.equal(dimensions.nw,w);assert.equal(dimensions.nh,h);assert.equal(dimensions.inside,true);
            assert.ok(Math.abs(dimensions.w-170)<=1&&Math.abs(dimensions.h-96)<=1);
          }
          fullWidth=info[0].w;
          assert.equal(new Set(info.map(r=>Math.round(r.y))).size,width>900?1:width>560?2:3);
        } else {
          assert.ok(Math.abs(info[0].w-fullWidth)<2,"sparse card expanded "+width);
        }
        await cards.first().getByRole("link",{name:"مشاهده و مشارکت",exact:true}).waitFor();
        const newsCards=page.locator(".mah-home-news-card");
        await newsCards.first().waitFor();
        assert.equal(await newsCards.count(),size);
        const newsRect=await newsCards.first().evaluate(el=>{
          const box=el.getBoundingClientRect(), cover=el.querySelector(".mah-home-news-image").getBoundingClientRect();
          const badge=el.querySelector(".mah-home-news-category").getBoundingClientRect();
          const date=el.querySelector(".mah-home-news-meta > span:last-child").getBoundingClientRect();
          const divider=getComputedStyle(el.querySelector(".mah-home-news-image"),"::after");
          const textStyles=Array.from(el.querySelectorAll(".mah-home-news-content h3,.mah-home-news-content p,.mah-home-news-content a,.mah-home-news-meta span")).map(n=>getComputedStyle(n).fontFamily);
          return {width:box.width,coverRatio:cover.width/cover.height,badgeX:badge.x,dateX:date.x,dividerHeight:divider.height,dividerColor:divider.backgroundColor,fonts:textStyles};
        });
        assert.ok(Math.abs(newsRect.coverRatio-32/15)<0.04,"news cover reference ratio "+width);
        assert.ok(newsRect.badgeX>newsRect.dateX,"news category on right "+width);
        assert.equal(newsRect.dividerHeight,"1px","news image separator "+width);
        assert.notEqual(newsRect.dividerColor,"rgba(0, 0, 0, 0)");
        assert.equal(newsRect.fonts.length,5);
        assert.ok(newsRect.fonts.every(font=>font.includes("Vazirmatn")),"news typography "+width);
        if(size===3)newsFullWidth=newsRect.width;
        else assert.ok(Math.abs(newsFullWidth-newsRect.width)<2,"news sparse card width "+width);
        await newsCards.first().getByText("هدلاین کوتاه آزمایشی",{exact:true}).waitFor();
        assert.equal(await newsCards.getByText("شرح کامل فقط در جزئیات",{exact:true}).count(),0);
        await page.goto(base+"/projects",{waitUntil:"domcontentloaded"});
        const directory=page.locator(".mah-public-project-directory");
        const directoryCards=directory.locator(".mah-project-list-card");
        await directoryCards.first().waitFor();
        assert.equal(await directoryCards.count(),size);
        const directoryGeometry=await directory.evaluate(el=>({width:el.getBoundingClientRect().width,gap:parseFloat(getComputedStyle(el).columnGap),cards:Array.from(el.querySelectorAll(".mah-project-list-card")).map(n=>{const r=n.getBoundingClientRect(),im=n.querySelector(".mah-project-card-image-link").getBoundingClientRect();return {width:r.width,ratio:im.width/im.height,left:r.left,right:r.right};})}));
        const columns=width>900?3:width>560?2:1;
        const expected=(directoryGeometry.width-(columns-1)*directoryGeometry.gap)/columns;
        for(const card of directoryGeometry.cards){assert.ok(Math.abs(card.width-expected)<2,"directory card standard width "+width);assert.ok(Math.abs(card.ratio-16/9)<0.035,"directory image aspect "+width);assert.ok(card.left>=-1&&card.right<=width+1);}
        if(width<=768 && size===3){
          const filters=page.locator(".mah-public-project-filters");
          const controls=await filters.locator("input,select,button").evaluateAll(nodes=>nodes.map(el=>{const r=el.getBoundingClientRect();return {w:r.width,h:r.height,left:r.left,right:r.right,font:getComputedStyle(el).fontSize,tag:el.tagName};}));
          assert.ok(controls.every(r=>r.h>=44&&r.w>=44&&r.left>=-1&&r.right<=width+1),"mobile catalog control geometry "+width);
          assert.ok(controls.filter(r=>r.tag!=="BUTTON").every(r=>parseFloat(r.font)>=16),"mobile catalog input font "+width);
          const search=filters.getByRole("searchbox");
          await search.fill("layout-no-match-98765");
          await filters.getByRole("button",{name:"اعمال فیلتر",exact:true}).click();
          await page.getByText("پروژه‌ای مطابق فیلترها پیدا نشد.",{exact:true}).waitFor();
          await filters.getByRole("button",{name:"پاک کردن فیلترها",exact:true}).click();
          await directoryCards.first().waitFor();
          assert.equal(await directoryCards.count(),size);
          const pager=await page.locator(".mah-public-project-pagination button").evaluateAll(nodes=>nodes.map(el=>{const r=el.getBoundingClientRect();return {w:r.width,h:r.height,left:r.left,right:r.right};}));
          assert.ok(pager.length>0&&pager.every(r=>r.w>=44&&r.h>=44&&r.left>=-1&&r.right<=width+1),"mobile catalog pagination "+width);
        }
        if(size===1){const center=await directory.evaluate(el=>{const r=el.getBoundingClientRect();return (r.left+r.right)/2});assert.ok(Math.abs((directoryGeometry.cards[0].left+directoryGeometry.cards[0].right)/2-center)<2,"single catalog card centered");}
      }
    } finally { await page.close(); }
  }

  // Independent public company/startup responsive QA; no production API calls.
  for(const width of [320,360,390,430,768,1440]){
    const page=await browser.newPage({viewport:{width,height:900}});
    try{
      await page.route("**/api/**",route=>route.fulfill({status:503,body:""}));
      await page.route("https://mahcsr.ir/**",route=>route.abort());
      for(const path of ["/companies","/for-companies","/startups","/for-startups","/startups-directory","/startups/directory","/startups/profile/share"]){
        await page.goto(base+path,{waitUntil:"domcontentloaded"});
        const directory=path==="/startups-directory"||path==="/startups/directory";
        const share=path==="/startups/profile/share";
        const root=page.locator(directory?".mah-startups-directory-page":share?".mah-startup-share-sheet":".mah-mobile-hero-row");
        await root.waitFor({state:"visible"});
        if(width<=768){
          const box=await root.boundingBox();
          assert.ok(box&&box.x>=-1&&box.x+box.width<=width+1,path+" viewport "+width);
          if(directory){
            const form=root.getByRole("form",{name:"جست‌وجو و فیلتر استارتاپ‌ها"});
            const controls=await form.locator("input,select,button").evaluateAll(nodes=>nodes.map(el=>{const r=el.getBoundingClientRect();return {w:r.width,h:r.height,left:r.left,right:r.right,font:parseFloat(getComputedStyle(el).fontSize),tag:el.tagName};}));
            assert.ok(controls.length>=7&&controls.every(r=>r.w>=44&&r.h>=44&&r.left>=-1&&r.right<=width+1),path+" touch controls "+width);
            assert.ok(controls.filter(r=>r.tag!=="BUTTON").every(r=>r.font>=16),path+" field font "+width);
            await form.getByRole("searchbox").fill("no-match-qa-98765");
            await form.getByRole("button",{name:"اعمال فیلتر",exact:true}).click();
            await form.getByRole("status").filter({hasText:"موردی مطابق فیلترها پیدا نشد"}).waitFor();
            await form.getByRole("button",{name:"پاک کردن فیلترها",exact:true}).click();
            await form.getByRole("status").filter({hasText:"همه فیلترها پاک شدند"}).waitFor();
          }
          if(share){
            const inside=await root.evaluate(el=>{const b=el.getBoundingClientRect();return [...el.children].every(n=>{const r=n.getBoundingClientRect();return r.left>=b.left-1&&r.right<=b.right+1&&r.top>=b.top-1&&r.bottom<=b.bottom+1;});});
            assert.ok(inside,"share sheet content clipping "+width);
          }
        }
        await captureResponsiveEvidence(page,"public","company-startup",path);
        console.log("Company/startup responsive:",path,width);
      }
    }finally{await page.close();}
  }

  // Layout-only registration checks. No actual application or SMS requests.
  for (const width of [320, 360, 390, 430, 768, 1024, 1440]) {
    for (const [path, selector] of [
      ["/register/startup", ".mah-startup-step1"],
      ["/register/startup/states/step2", ".mah-startup-step2"],
      ["/register/startup/states/step3", ".mah-startup-step3"],
      ["/register/startup/states/step4", ".mah-startup-step4"],
      ["/register/company", ".mah-company-registration"],
      ["/register/company/states/step2", ".mah-company-registration"],
      ["/register/company/states/step3", ".mah-company-registration"],
      ["/register/company/states/step4", ".mah-company-registration"],
      ["/registration/track", ".mah-registration-tracking"],
      ["/registration/track/states/approved", ".mah-registration-tracking"],
      ["/registration/track/states/not-found", ".mah-registration-tracking"],
      ["/registration/track/states/error", ".mah-registration-tracking"],
      ["/registration/track/states/needs-edit", ".mah-registration-tracking"],
      ["/registration/track/states/rejected", ".mah-registration-tracking"],
      ["/register/company/status", ".mah-registration-tracking"],
      ["/auth", ".mah-auth-entry"],
    ]) {
      const page=await browser.newPage({viewport:{width,height:900}});
      try {
        await page.route("**/api/**", route=>route.fulfill({status:503,body:""}));
        await page.route("**/api/v1/public/company-applications/availability", route=>route.fulfill({json:{enabled:true}}));
        await page.route("https://mahcsr.ir/**", route=>route.abort());
        await page.goto(base+path,{waitUntil:"domcontentloaded"});
        const root=page.locator(selector);
        await root.waitFor({state:"visible"});
        if(path.startsWith("/register/company/states/step"))await page.waitForURL(url=>url.pathname==="/register/company");
        if(width<=1024){
          const bad=await root.evaluate(el=>[el,...el.querySelectorAll("input:not([type=file]),select,textarea,form,.mah-startup-progress,.mah-startup-review")].flatMap(n=>{
            const r=n.getBoundingClientRect();
            return r.width>0&&(r.left < -1||r.right>innerWidth+1)?[{tag:n.tagName,class:n.className,left:r.left,right:r.right}]:[];
          }));
          assert.deepEqual(bad,[],path+" registration bounds "+width);
          if(width<=768){const fields=await root.locator("input:not([type=file]):not([type=checkbox]):not([type=radio]):not([type=hidden]),select,textarea").evaluateAll(nodes=>nodes.filter(el=>el.getBoundingClientRect().width>0).map(el=>parseFloat(getComputedStyle(el).fontSize)));assert.ok(fields.every(n=>n>=16),path+" mobile input font "+width);}

        }
        await captureResponsiveEvidence(page,"public","registration-layout",path);
        console.log("Registration layout:",path,width);
      } finally { await page.close(); }
    }
  }
  // Standalone team member form, dispatched by AppShell outside the React route inventory.
  // Local draft only: no registration submission or SMS.
  for(const width of [320,360,390,430,768,1024,1440]){
    const page=await browser.newPage({viewport:{width,height:900}});
    try{
      let writes=0;
      await page.route("**/*",route=>{
        const url=new URL(route.request().url());if(url.origin!==base)return route.abort();
        if(url.pathname.startsWith("/api/")){if(route.request().method()!=="GET")writes++;return route.fulfill({status:503,body:""});}
        return route.continue();
      });
      const path="/register/startup/states/step2/team-member/new";
      await page.goto(base+path,{waitUntil:"domcontentloaded"});
      const root=page.locator(".mah-startup-team-member");
      await root.getByRole("heading",{name:"افزودن عضو جدید به تیم"}).waitFor();
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"team member document "+width);
      assert.ok(await root.locator("header,main,section,form,input,button,.mah-team-stepper>div").evaluateAll(els=>els.every(el=>{const r=el.getBoundingClientRect();return r.width>0&&r.left>=-1&&r.right<=innerWidth+1;})),"team member content bounds "+width);
      if(width<=768)assert.ok(await root.locator("form input:not([type=radio]),form button,header button").evaluateAll(els=>els.every(el=>el.getBoundingClientRect().height>=44&&(el.tagName!=="INPUT"||parseFloat(getComputedStyle(el).fontSize)>=16))),"team member touch/font "+width);
      await captureResponsiveEvidence(page,"public","team-member-form",path);
      await root.getByRole("button",{name:"افزودن عضو به تیم",exact:true}).click();
      assert.equal(new URL(page.url()).pathname,path,"required fields block navigation");
      await root.getByPlaceholder("مثلاً مریم احمدی").fill("عضو آزمایشی");
      await root.getByPlaceholder("مثلاً مدیر محصول").fill("نقش آزمایشی");
      await root.getByRole("radio",{name:"پاره‌وقت"}).check();
      await root.getByRole("button",{name:"افزودن عضو به تیم",exact:true}).click();
      await page.waitForURL(url=>url.pathname==="/register/startup/states/step2");
      const team=page.getByLabel("اعضای اصلی تیم و مسئولیت‌ها");
      await team.waitFor();
      assert.equal(await team.inputValue(),"عضو آزمایشی | نقش آزمایشی | پاره‌وقت");
      assert.equal(writes,0);
      console.log("Standalone team member:",width);
    }finally{await page.close();}
  }

  // Tracking is admitted only after the actual UI verifies mobile using synthetic responses.
  // Intercept every API request locally: no real SMS, identity, or application mutation.
  for(const width of [320,360,390,430,768,1024,1440]){
    const page=await browser.newPage({viewport:{width,height:900}});
    try{
      const mobile="09123456789",code="123456",token="fixture-verification-only";
      let sends=0,confirms=0,tracks=0,unexpected=0,failSend=true,failCode=true;
      await page.route("**/*",route=>{
        const url=new URL(route.request().url());if(url.origin!==base)return route.abort();
        const path=url.pathname.replace(/^\/api\/v1\/api\/v1\//,"/api/v1/");
        const method=route.request().method();
        if(path==="/api/v1/public/company-applications/availability"&&method==="GET")return route.fulfill({json:{enabled:true}});
        if(path==="/api/v1/public/startup-applications/mobile-verification/send"&&method==="POST"){
          sends++;assert.deepEqual(route.request().postDataJSON(),{mobile});
          return failSend?route.fulfill({status:503,body:""}):route.fulfill({status:200,body:""});
        }
        if(path==="/api/v1/public/startup-applications/mobile-verification/confirm"&&method==="POST"){
          confirms++;assert.deepEqual(route.request().postDataJSON(),{mobile,code});
          return failCode?route.fulfill({status:400,body:""}):route.fulfill({json:{token}});
        }
        if(["/api/v1/public/startup-applications/track","/api/v1/public/company-applications/track"].includes(path)&&method==="POST"){
          tracks++;assert.deepEqual(route.request().postDataJSON(),{trackingCode:"۱۲۳۴۵۶۷۸۹۰",mobile,mobileVerification:token});
          return path.includes("company-applications")?route.fulfill({status:404,body:""}):route.fulfill({json:{status:"approved",submittedAtUtc:"2026-12-01T04:30:00Z"}});
        }
        if(path.startsWith("/api/")){if(method!=="GET")unexpected++;return route.fulfill({status:503,body:""});}
        return route.continue();
      });
      const root=page.locator(".mah-registration-tracking");
      const bounds=async(label)=>{
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"tracking overflow "+label+" "+width);
        assert.ok(await root.locator("form input,form select,form button").evaluateAll(els=>els.every(el=>{const r=el.getBoundingClientRect();return r.width>0&&r.left>=-1&&r.right<=innerWidth+1;})),"tracking control bounds "+label+" "+width);
        if(width<=768)assert.ok(await root.locator("form input,form select").evaluateAll(els=>els.every(el=>el.getBoundingClientRect().height>=44&&parseFloat(getComputedStyle(el).fontSize)>=16)),"tracking mobile fields "+label+" "+width);
      };
      for(const kind of ["startup","company"]){
        await page.goto(base+(kind==="startup"?"/registration/track/states/approved":"/register/company/status"),{waitUntil:"domcontentloaded"});
        await root.waitFor();
        assert.equal(await root.getByLabel("نوع درخواست").inputValue(),kind);
        assert.equal(await root.getByText("تأیید و فعال شده",{exact:true}).count(),0,"URL never proves approval");
        assert.equal(await root.getByLabel("کد تأیید پیامکی").count(),0);
        await root.getByLabel("کد پیگیری").fill("1234567890");
        await root.getByLabel("شماره موبایل").fill(mobile);
        const priorTracks=tracks;
        failSend=true;
        await root.getByRole("button",{name:"دریافت کد تأیید",exact:true}).click();
        await root.getByRole("alert").filter({hasText:"ارسال پیامک انجام نشد. دوباره تلاش کنید."}).waitFor();
        assert.equal(await root.getByLabel("کد تأیید پیامکی").count(),0);
        assert.equal(tracks,priorTracks);
        await bounds("send error");
        failSend=false;
        await root.getByRole("button",{name:"دریافت کد تأیید",exact:true}).click();
        const otp=root.getByLabel("کد تأیید پیامکی");await otp.waitFor();
        assert.equal(await root.getByLabel("شماره موبایل").isDisabled(),true);
        assert.equal(await root.getByLabel("نوع درخواست").isDisabled(),true);
        await bounds("OTP");
        await captureResponsiveEvidence(page,"public","tracking-"+kind+"-otp",new URL(page.url()).pathname);
        await otp.fill(code);
        failCode=true;
        await root.getByRole("button",{name:"تأیید و مشاهده وضعیت",exact:true}).click();
        await root.getByRole("alert").filter({hasText:"کد پیامکی معتبر نیست یا منقضی شده است."}).waitFor();
        assert.equal(tracks,priorTracks);
        await bounds("invalid OTP");
        failCode=false;
        await root.getByRole("button",{name:"تأیید و مشاهده وضعیت",exact:true}).click();
        await root.getByRole("status").filter({hasText:kind==="startup"?"تأیید و فعال شده":"درخواستی با این کد و شماره موبایل پیدا نشد."}).waitFor();
        assert.equal(tracks,priorTracks+1);
        assert.equal(await otp.count(),0);
        await bounds("verified result");
        await captureResponsiveEvidence(page,"public","tracking-"+kind+"-fixture-result",new URL(page.url()).pathname);
      }
      assert.equal(sends,4);assert.equal(confirms,4);assert.equal(tracks,2);assert.equal(unexpected,0);
      console.log("Registration verified tracking layout:",width);
    }finally{await page.close();}
  }

  // Public checkout and result layouts only. No submit, OTP, payment, or print
  // actions; existing sample result values are NOT transaction evidence.
  const financialPaths = [
    ["/auth", ".mah-auth-entry"],
    ["/participation/checkout", ".mah-individual-checkout"],
    ["/projects/layout-fixture/participate", ".mah-individual-checkout"],
    ...["funded","loading","redirecting","payment-error","unavailable"].flatMap(state=>[
      ["/participation/checkout/"+state, ".main-container"],
      ["/projects/layout-fixture/participate/"+state, ".main-container"],
    ]),
    ["/participation/modal", ".main-container"],
    ["/projects/00000000-0000-4000-8000-000000000777/residual-choice", ".mah-live-project-detail"],
    ["/projects/00000000-0000-4000-8000-000000000777/payment-status/00000000-0000-4000-8000-000000000778", ".mah-live-project-detail"],
    ...["success","failed","pending","canceled","errors","receipt"].map(state=>["/payment/result/"+state,".main-container"]),
  ];
  for (const width of [320,360,390,430,768,1024,1440]) {
    for (const [path,selector] of financialPaths) {
      const page = await browser.newPage({viewport:{width,height:900}});
      try {
        await page.route("**/api/**", route=>route.fulfill({status:503,body:""}));
        await page.route("https://mahcsr.ir/**", route=>route.abort());
        await page.goto(base+path,{waitUntil:"domcontentloaded"});
        const root=page.locator(selector);
        await root.waitFor({state:"visible"});
        if(width<=1024) {
          const bad=await root.evaluate(el=>[el,...el.querySelectorAll("input:not([type=file]),select,textarea,button,form,main,aside,section,header")].flatMap(n=>{
            const r=n.getBoundingClientRect();
            return r.width>0&&(r.left < -1||r.right>innerWidth+1)?[{tag:n.tagName,class:n.className,left:r.left,right:r.right}]:[];
          }));
          assert.deepEqual(bad,[],path+" financial layout bounds "+width);
          assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),path+" document overflow "+width);
        }
        if(path==="/auth") {
          await page.getByRole("button",{name:/استارتاپ‌ها/}).click();
          await page.getByRole("link",{name:"ثبت‌نام استارتاپ",exact:true}).waitFor();
          assert.equal(await page.getByRole("button",{name:"ادامه و دریافت کد تأیید",exact:true}).isEnabled(),false);
        }
        await captureResponsiveEvidence(page,"public","financial-layout-fixture",path);
        console.log("Public financial layout:",path,width);
      } finally { await page.close(); }
    }
  }
  // Populated individual checkout: verify dynamic organization badge and fail-closed controls.
  for (const width of [320,360,390,430,768,1440]) {
    const page=await browser.newPage({viewport:{width,height:900}});
    try {
      await page.route("**/api/**",route=>route.fulfill({status:503,body:""}));
      await page.route("https://mahcsr.ir/**",route=>route.abort());
      let org="سازمان آزمایشی الف";
      await page.route("**/api/v1/public/projects/checkout-fixture",route=>route.fulfill({json:{
        projectId:"checkout-fixture",title:"پروژه آزمایشی مشارکت",description:"داده تست",startup:"استارتاپ آزمایشی",
        receivingOrganization:org,impactArea:"آموزش",region:"تهران",targetGroup:null,isClosed:false,publishedAtUtc:"2026-01-01T00:00:00Z",
        fundingCurrency:"IRR",targetMinor:"10000000",raisedMinor:null,fundingPercent:null,hasCoverImage:false
      }}));
      for(const name of ["سازمان آزمایشی الف","سازمان آزمایشی ب",null]) {
        org=name;
        await page.goto(base+"/projects/checkout-fixture/participate?type=individual&amount=500000",{waitUntil:"domcontentloaded"});
        await page.getByText("پروژه آزمایشی مشارکت",{exact:true}).first().waitFor();
        const badge=page.locator(".mah-checkout-cover .mah-project-image-recipient");
        assert.equal(await badge.count(),name?1:0);
        if(name) {
          assert.equal(await badge.textContent(),name);
          assert.equal(await page.locator(".mah-checkout-compact-sidebar > section").count(),1);
          await page.getByRole("button",{name:"دریافت کد تأیید",exact:true}).waitFor();
          assert.equal(await page.getByRole("button",{name:"دریافت کد تأیید",exact:true}).isEnabled(),false);
          assert.equal(await page.getByLabel("کد تأیید شش‌رقمی",{exact:true}).count(),0);
          if(width<=768){
            const inputs=await page.locator(".mah-checkout-contact-fields input").evaluateAll(nodes=>nodes.map(el=>{const r=el.getBoundingClientRect();return {w:r.width,h:r.height,left:r.left,right:r.right,font:parseFloat(getComputedStyle(el).fontSize)};}));
            // The individual contributor contract requires mobile only, not a name.
            assert.equal(await page.getByLabel("شماره موبایل",{exact:true}).count(),1);
            assert.equal(await page.locator("#participant-name").count(),0);
            assert.ok(inputs.length===1&&inputs.every(r=>r.w>=44&&r.h>=44&&r.font>=16&&r.left>=-1&&r.right<=width+1),"mobile checkout fields "+width);
            const toggles=await page.locator(".mah-checkout-confirm-card button[aria-pressed]").evaluateAll(nodes=>nodes.map(el=>{const r=el.getBoundingClientRect();return {w:r.width,h:r.height,left:r.left,right:r.right};}));
            assert.ok(toggles.length===2&&toggles.every(r=>r.w>=44&&r.h>=44&&r.left>=-1&&r.right<=width+1),"mobile consent touch targets "+width);
          }
          await page.getByRole("button",{name:"پذیرش شرایط و قوانین مشارکت"}).click();
          await page.getByRole("button",{name:"تأیید انتقال منابع از مسیر رسمی"}).click();
          assert.equal(await page.getByRole("button",{name:"درگاه پرداخت هنوز متصل نیست"}).isEnabled(),false);
        } else {
          await page.getByText("سازمان دریافت‌کنندهٔ این پروژه هنوز تعیین نشده است.").waitFor();
          assert.equal(await page.locator(".mah-checkout-participant-card").count(),0);
        }
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),"checkout viewport "+width);
      }
    } finally { await page.close(); }
  }
  // Guest mobile OTP: provider acceptance controls OTP visibility; never enable payment.
  for(const width of [320,360,390,430,768]) {
    const page=await browser.newPage({viewport:{width,height:900}});
    try{
      const id="00000000-0000-4000-8000-000000000777";
      const challengeId="00000000-0000-4000-8000-000000000778";
      const root="/api/v1/public/projects/"+id;
      await page.route("**/api/**",route=>route.fulfill({status:503,body:""}));
      await page.route("**"+root,route=>route.fulfill({json:{projectId:id,title:"Fixture guest OTP",description:"Fixture",startup:"Fixture",receivingOrganization:"سازمان آزمایشی",impactArea:null,region:null,targetGroup:null,isClosed:false,publishedAtUtc:"2026-12-07T08:00:00Z",fundingCurrency:"IRR",targetMinor:"10000000",raisedMinor:null,fundingPercent:null,hasCoverImage:false}}));
      await page.route("**"+root+"/guest-mobile",route=>route.fulfill({json:{available:true}}));
      let accept=false,sendCount=0,verifyCount=0;
      await page.route("**"+root+"/guest-mobile/send",route=>{
        assert.deepEqual(route.request().postDataJSON(),{mobile:"09123456789"});sendCount++;
        return accept?route.fulfill({json:{challengeId,expiresAtUtc:"2026-12-07T09:30:00Z"}}):route.fulfill({status:503,body:""});
      });
      await page.route("**"+root+"/guest-mobile/verify",route=>{
        const body=route.request().postDataJSON();assert.equal(body.challengeId,challengeId);assert.equal(body.mobile,"09123456789");verifyCount++;
        return route.fulfill({status:body.code==="123456"?204:400,body:""});
      });
      await page.goto(base+"/projects/"+id+"/participate?type=individual&amount=500000",{waitUntil:"domcontentloaded"});
      await page.getByLabel("شماره موبایل",{exact:true}).fill("۰۹۱۲۳۴۵۶۷۸۹");
      const send=page.getByRole("button",{name:"دریافت کد تأیید",exact:true});
      await send.click();
      await page.getByText("ارسال کد تأیید انجام نشد.",{exact:true}).waitFor();
      assert.equal(await page.getByLabel("کد تأیید شش‌رقمی").count(),0);
      accept=true;await send.click();
      const code=page.getByLabel("کد تأیید شش‌رقمی");await code.fill("۰۰۰۰۰۰");
      const codeBounds=await code.boundingBox();
      assert.ok(codeBounds && codeBounds.height>=44 && codeBounds.x>=-1 && codeBounds.x+codeBounds.width<=width+1,"OTP bounds "+width);
      assert.ok(await code.evaluate(el=>parseFloat(getComputedStyle(el).fontSize)>=16),"OTP font "+width);
      const verify=page.getByRole("button",{name:"تأیید شماره موبایل",exact:true});
      await verify.click();await page.getByText("کد تأیید معتبر نیست یا منقضی شده است.",{exact:true}).waitFor();
      await code.fill("۱۲۳۴۵۶");await verify.click();
      await page.getByText("شماره موبایل تأیید شد.",{exact:true}).waitFor();
      assert.equal(await code.count(),0);assert.equal(sendCount,2);assert.equal(verifyCount,2);
      assert.equal(await page.getByRole("button",{name:"درگاه پرداخت هنوز متصل نیست"}).isEnabled(),false);
      await page.getByLabel("شماره موبایل",{exact:true}).fill("۰۹۱۲۳۴۵۶۷۸۰");
      assert.equal(await page.getByText("شماره موبایل تأیید شد.",{exact:true}).count(),0);
    }finally{await page.close();}
  }
  // Provider contact is not local OTP or payment admission. SMS is disabled.
  for(const width of [320,390,768]) {
    const page=await browser.newPage({viewport:{width,height:900}});
    try{
      const id="00000000-0000-4000-8000-000000000779";
      const root="/api/v1/public/projects/"+id;
      await page.route("**/api/**",route=>route.fulfill({status:503,body:""}));
      await page.route("**"+root,route=>route.fulfill({json:{projectId:id,title:"Fixture Mehrad contact",description:"Fixture",startup:"Fixture",receivingOrganization:"سازمان آزمایشی",impactArea:null,region:null,targetGroup:null,isClosed:false,publishedAtUtc:"2026-12-07T08:00:00Z",fundingCurrency:"IRR",targetMinor:"10000000",raisedMinor:null,fundingPercent:null,hasCoverImage:false}}));
      await page.route("**"+root+"/guest-mobile",route=>route.fulfill({json:{available:false,mehradMobileAvailable:false,mehradProviderContactAvailable:true}}));
      let calls=0;
      await page.route("**"+root+"/guest-mobile/*",route=>{calls++;return route.fulfill({status:503,body:""});});
      await page.goto(base+"/projects/"+id+"/participate?type=individual&amount=500000",{waitUntil:"domcontentloaded"});
      await page.getByText("شماره موبایل از مهراد دریافت شد.",{exact:true}).waitFor();
      assert.equal(await page.getByLabel("شماره موبایل",{exact:true}).count(),0);
      assert.equal(await page.getByRole("button",{name:"دریافت کد تأیید",exact:true}).count(),0);
      assert.equal(await page.getByLabel("کد تأیید شش‌رقمی").count(),0);
      assert.equal(await page.getByText("شماره موبایل تأیید شد.",{exact:true}).count(),0);
      assert.equal(await page.getByRole("button",{name:"درگاه پرداخت هنوز متصل نیست"}).isEnabled(),false);
      await page.getByRole("button",{name:"استفاده از شماره دیگر",exact:true}).click();
      await page.getByLabel("شماره موبایل",{exact:true}).fill("۰۹۱۲۳۴۵۶۷۸۹");
      assert.equal(await page.getByRole("button",{name:"دریافت کد تأیید",exact:true}).isEnabled(),false);
      assert.equal(calls,0);
      assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),"Mehrad contact viewport "+width);
    }finally{await page.close();}
  }
  // Receipt UX: keep the actual tracking code and copy action, but do not
  // offer a tracking-navigation button on either registration success page.
  // Synthetic session receipts only; no registration or SMS requests.
  for (const width of [320,360,390,430,768,1024,1440]) {
    for (const kind of ["company", "startup"]) {
      const page = await browser.newPage({ viewport: { width, height: 900 } });
      try {
        await page.addInitScript(({kind}) => sessionStorage.setItem(
          "moon-" + kind + "-tracking-code", "1234567890"), {kind});
        await page.route("**/api/**", route => route.fulfill({ status: 503, body: "" }));
        await page.route("**/api/v1/public/company-applications/availability", route => route.fulfill({json:{enabled:true}}));
        await page.route("https://mahcsr.ir/**", route => route.abort());
        await page.goto(base + "/register/" + kind + "/states/success", {waitUntil:"domcontentloaded"});
        await page.getByRole("button", {name:"کپی کد پیگیری", exact:true}).waitFor();
        await page.getByText("۱۲۳۴۵۶۷۸۹۰", {exact:true}).waitFor();
        await page.getByRole("link", {name:"بازگشت به صفحه اصلی", exact:true}).waitFor();
        for (const role of ["button", "link"]) {
          assert.equal(await page.getByRole(role, {name:/^پیگیری (درخواست|ثبت[‌ ]نام)$/}).count(), 0);
        }
        assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+2),"registration receipt document bounds "+kind+" "+width);
        const copy=page.getByRole("button",{name:"کپی کد پیگیری",exact:true});
        const back=page.getByRole("link",{name:"بازگشت به صفحه اصلی",exact:true});
        for(const target of [copy,back])assert.ok(await target.evaluate(el=>{const r=el.getBoundingClientRect();return r.width>0&&r.left>=-1&&r.right<=innerWidth+1;}),"registration receipt action bounds "+kind+" "+width);
        await captureResponsiveEvidence(page,"public","registration-receipt-"+kind,new URL(page.url()).pathname);
        console.log("Registration receipt smoke:", kind, width);
      } finally { await page.close(); }
    }
  }
} finally { await browser.close(); }

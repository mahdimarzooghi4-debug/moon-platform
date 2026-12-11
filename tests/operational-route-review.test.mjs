import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import {test} from "node:test";
import ts from "typescript";
const read=path=>readFileSync(new URL("../"+path,import.meta.url),"utf8");
const source=read("src/features/operational-unavailable/model.ts");
const js=ts.transpileModule(source,{compilerOptions:{module:ts.ModuleKind.ESNext,target:ts.ScriptTarget.ES2022}}).outputText;
const {operationalArea}=await import("data:text/javascript;base64,"+Buffer.from(js).toString("base64"));
test("legacy financial and stage success routes cannot mount old demo pages",()=>{
 const router=read("src/app/router.tsx");
 const routes=router.split("\n").filter(l=>l.includes('<Route path='));
 const retired=routes.filter(l=>/path="\/panel\/(fund-manager(?:[/" ])|admin\/(?:funding|revenues|reports|fund)(?:[/" ])|creative-house\/(?:milestone-evaluations|reports|evaluation-history)(?:[/" ])|startup\/(?:stages|reports|financing-fee)(?:[/" ])|startup\/projects\/:projectId\/stages)/.test(l));
 assert.ok(retired.length>=30);
 for(const line of retired){
  if(line.includes('path="/panel/admin/revenues"')||line.includes('path="/panel/admin/fund"'))assert.match(line,/lazyElement\(MoonOwnFinancePage\)/,line);
  else {const live={"/panel/startup/financing-fee":"StartupFinancePage","/panel/startup/stages":"StartupExecutionWorkspacePage","/panel/startup/reports":"StartupExecutionWorkspacePage","/panel/startup/projects/:projectId/stages":"StartupExecutionWorkspacePage","/panel/admin/funding":"AdminProjectsPage","/panel/admin/funding/:projectId":"AdminProjectsPage","/panel/admin/reports":"AdminRecordsPage","/panel/admin/reports/:reportId":"AdminRecordsPage","/panel/admin/revenues/:entryId":"MoonOwnFinancePage","/panel/admin/fund/:entryId":"MoonOwnFinancePage","/panel/creative-house/milestone-evaluations":"AinehMilestoneWorkspacePage","/panel/creative-house/reports":"AinehReportsWorkspacePage","/panel/creative-house/evaluation-history":"AinehHistoryWorkspacePage"};const path=line.match(/path="([^"]+)"/)?.[1];if(live[path])assert.ok(line.includes("lazyElement("+live[path]+")"),line);else assert.match(line,/lazyElement\(OperationalUnavailablePage\)/,line);}
 }
 assert.doesNotMatch(read("src/App.tsx"),/FundManager|FUND_MANAGER/);
 assert.doesNotMatch(read("src/main.tsx"),/import "\.\/app\/(?:creative-house-release-flow|fund-release-request-flow|fund-project-payment-flow)"|import "\.\/panels\/fund-manager\//);
});
test("retired fund cannot gain admin scope; old success paths are nontransactional",()=>{
 assert.equal(operationalArea("/panel/fund-manager/investments/detail"),"retired-fund");
 assert.equal(operationalArea("/panel/admin/fund"),"admin-fund");
 assert.equal(operationalArea("/panel/startup/projects/x/stages/y/report/fund-released"),"startup-stages");
 assert.equal(operationalArea("/panel/creative-house/milestone-evaluations/detail"),"aineh-stages");
 assert.equal(operationalArea("/panel/admin/reports/individual-participations"),"admin-individual-participations");
 assert.equal(operationalArea("/"),"unknown");
});

test("public checkout does not simulate payment or participant verification",()=>{
 const router=read("src/app/router.tsx");
 for(const line of router.split("\n").filter(l=>/<Route path="\/(?:payment\/result\/|participation\/checkout\/|projects\/:projectId\/participate\/|participation\/modal")/.test(l))){
  assert.match(line,/lazyElement\(ParticipationUnavailablePage\)/,line);
 }
 const checkout=read("src/participation-checkout/IndividualCheckout.tsx");
 assert.doesNotMatch(checkout,/createIndividualParticipation|localStorage|sessionStorage|verified|redirecting|ContributionStatus/);
 assert.match(checkout,/ParticipantInfoCard/);
 assert.match(checkout,/parseAmount\(searchParams\.get\("amount"\)\)/);
 const participantInfo=read("src/participation-checkout/ParticipantInfoCard.tsx");
 assert.doesNotMatch(participantInfo,/localStorage|sessionStorage|sendBeacon|XMLHttpRequest/);
 assert.match(participantInfo,/\/guest-mobile/);
 assert.match(participantInfo,/response\.status===204/);
 assert.match(participantInfo,/fetch\(path,\{signal:controller\.signal,credentials:"same-origin",cache:"no-store"\}/);
 for(const action of ["send","verify"]){
  const line=participantInfo.split("\n").find(l=>l.includes('fetch(path+"/'+action+'"'));
  assert.ok(line,action);
  assert.ok(line.includes('credentials:useMehrad?"same-origin":"omit"'),line);
  assert.ok(line.includes('useMehrad?{"X-Moon-Mehrad-Confirm":"guest-mobile-otp"}:{}'),line);
  assert.doesNotMatch(line,/credentials:"include"/);
 }
 assert.match(participantInfo,/شماره موبایل از این فرم ارسال یا ذخیره نمی‌شود/);
 assert.doesNotMatch(participantInfo,/participant-name|setName\(/);
 assert.match(participantInfo,/mobile:null,fromMehrad:true/);
 assert.match(participantInfo,/mobile:useMehrad\?null:phone,fromMehrad:useMehrad/);
 assert.match(participantInfo,/disabled=\{!available\|\|busy\|\|confirmed/);
 assert.match(participantInfo,/challenge&&!confirmed/);
 assert.match(participantInfo,/v\.mehradProviderContactAvailable===true/);
 assert.match(participantInfo,/if\(useProviderContact\|\|!available/);
 assert.match(participantInfo,/if\(useProviderContact\|\|!challenge/);
 assert.match(participantInfo,/useProviderContact\?<div role="status">/);
 assert.doesNotMatch(participantInfo,/mehradProviderContactAvailable[^\n]*setConfirmed\(true\)/);
 assert.doesNotMatch(participantInfo,/<form\b|onSubmit=|XMLHttpRequest/);
 const paymentForm=read("src/participation-checkout/CheckoutFormCards.tsx");
 assert.match(paymentForm,/paymentGatewayAvailable = false/);
 assert.match(paymentForm,/disabled=\{!canPay \|\| !paymentGatewayAvailable\}/);
 const status=read("src/participation-checkout/ContributionStatus.tsx");
 assert.match(status,/data\.canInitiate && <ContributionOrderForm/);
 assert.match(status,/contribution-checkout/);
 assert.match(status,/response\.status === 200 && result\.code === "checkout_ready"/);
 assert.match(status,/response\.status === 202 && result\.code === "gateway_order_pending"/);
});
test("payment return reads only the authenticated reservation status", () => {
 const router = read("src/app/router.tsx");
 assert.ok(router.includes('path="/projects/:projectId/payment-status/:reservationId" element={lazyElement(ParticipationPaymentStatusPage)}'));
 const status = read("src/participation-checkout/PaymentStatus.tsx");
 assert.ok(status.includes("getValidSession()"));
 assert.ok(status.includes("/contribution-checkout/"));
 assert.ok(status.includes('code === "receipt_recorded"'));
 assert.doesNotMatch(status, /useSearchParams|location\.search|URLSearchParams/);
});

test("Aineh workspaces read real lifecycle and allowlisted history rather than legacy demos",()=>{
 const s=read("src/panels/creative-house/ProjectWorkspaces.tsx");
 assert.match(s,/view=\{mode\}/);
 assert.match(s,/\/api\/v1\/creative-house\/evaluation-history/);
 assert.match(s,/\/api\/v1\/creative-house\/project-followup/);
 assert.match(read("src/panels/creative-house/AinehShell.tsx"),/<PanelLogoutButton\s*\/>/);
 const button=read("src/components/PanelLogoutButton.tsx");
 assert.match(button,/import\s*\{\s*logout\s*\}\s*from "\.\.\/auth\/oidc"/);
 assert.match(button,/onLogout\s*=\s*logout/);
 assert.match(button,/onClick=\{onLogout\}/);
 assert.doesNotMatch(button,/<(?:img|svg)\b/);
});

test("startup approval is explicit and passwordless in the active frontend and API contract",()=>{
 const page=read("src/panels/creative-house/startup-evaluations/LiveStartupEvaluations.tsx");
 const api=read("src/features/startup-registration/api.ts");
 const backend=read("backend/src/Moon.Platform.Api/Modules/StartupRegistration/StartupRegistrationEndpoints.cs");
 assert.doesNotMatch(page,/temporaryPassword|type="password"/);
 assert.match(page,/name="confirmReview"/);
 assert.match(api,/JSON.stringify\(\{ confirmReview \}\)/);
 assert.match(backend,/CreateSmsOnlyDisabledAsync/);
 assert.doesNotMatch(backend,/TemporaryPassword|CreateDisabledAsync/);
});

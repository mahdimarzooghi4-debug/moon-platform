import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import {test} from "node:test";
import ts from "typescript";
const src=readFileSync(new URL("../src/features/company-panel/read-model.ts",import.meta.url),"utf8");
const js=ts.transpileModule(src,{compilerOptions:{module:ts.ModuleKind.ESNext,target:ts.ScriptTarget.ES2022}}).outputText;
const {requireCompanyContext,selectPublicProject,fundingTarget,workspaceMode,countAvailableCertificates}=await import("data:text/javascript;base64,"+Buffer.from(js).toString("base64"));
test("company context fails closed and canonical project card omits unrelated payment data",()=>{
 const member={organizationType:"company",roleCode:"company",organizationId:"a"};
 assert.equal(requireCompanyContext({isActive:true,memberships:[member]}).organizationId,"a");
 for(const identity of [{isActive:false,memberships:[member]},{isActive:true,memberships:[{...member,roleCode:"supervisor"}]},{isActive:true,memberships:[member,{...member,organizationId:"b"}]}])assert.throws(()=>requireCompanyContext(identity));
 const row=selectPublicProject({projectId:"x",targetMinor:"9007199254740993",fundingCurrency:"IRR",raisedMinor:"123",fundingPercent:99,legacyPayment:"fake",hasCoverImage:true,isClosed:false});
 assert.equal(row.raisedMinor,"123");
 assert.equal(row.fundingPercent,99);
 assert.equal(row.hasCoverImage,true);
 assert.equal("legacyPayment" in row,false);
 assert.equal(selectPublicProject({projectId:"unknown"}).isClosed,true);
 assert.match(fundingTarget(row),/ریال/);
 assert.equal(fundingTarget({...row,targetMinor:null}),"ناموجود");
});
test("direct legacy payment and receipt URLs never show success",()=>{
 for(const path of ["/panel/company/projects/x/participate","/panel/company/projects/x/participate/success","/panel/company/projects/x/participate/success/receipt","/panel/company/participations/a","/panel/company/reports/a","/panel/company/account/edit/tax-documents"])assert.equal(workspaceMode(path,"x"),"unavailable");
 assert.equal(workspaceMode("/panel/company/projects/x","x"),"project");
 assert.equal(workspaceMode("/panel/company/projects"),"catalog");
 assert.equal(workspaceMode("/panel/company/participations"),"participations");
 assert.equal(workspaceMode("/panel/company/reports"),"reports");
 assert.equal(workspaceMode("/panel/company/participations/00000000-0000-0000-0000-000000000001"),"receipt-detail");
});

test("dashboard certificates: empty is zero; only available issued certificates count",()=>{
 const issued={receiptId:"1",receiptUnderCorrection:false,letterNumber:"test-1",issuedAtUtc:"2026-12-01T00:00:00Z"};
 assert.equal(countAvailableCertificates([]),0);
 assert.equal(countAvailableCertificates([issued,{receiptId:"2",receiptUnderCorrection:false},{...issued,receiptId:"3",receiptUnderCorrection:true}]),1);
 for(const rows of [null,[issued,issued],[{...issued,letterNumber:null}],[{receiptId:"4"}]])assert.throws(()=>countAvailableCertificates(rows));
});

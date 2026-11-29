import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import {test} from "node:test";
import ts from "typescript";
const read=path=>readFileSync(new URL("../"+path,import.meta.url),"utf8");
const js=ts.transpileModule(read("src/panels/organization/route-model.ts"),{compilerOptions:{module:ts.ModuleKind.ESNext,target:ts.ScriptTarget.ES2022}}).outputText;
const {organizationSection,sectionTitle,sections}=await import("data:text/javascript;base64,"+Buffer.from(js).toString("base64"));
test("all legacy organization URLs redirect to nontransactional shared workspace",()=>{
 const router=read("src/app/router.tsx");
 const legacy=router.split("\n").filter(line=>line.includes('<Route path="/panel/emdad'));
 assert.equal(legacy.length,17);
 for(const line of legacy)assert.match(line,/<Navigate to="\/panel\/organization(?:\/[^"]+)?" replace/);
 assert.doesNotMatch(router,/lazy\(\(\) => import\("\.\.\/panels\/emdad/);
 assert.doesNotMatch(read("src/App.tsx"),/EmdadFundPaymentsPage|EmdadSharedSidebar|EmdadCertificateIssuerSettings/);
 assert.doesNotMatch(read("src/main.tsx"),/import "\.\/panels\/emdad\//);
});
test("unknown and retired routes fail closed",()=>{
 assert.equal(organizationSection(undefined),"");
 assert.equal(organizationSection("retired-fund"),"retired-fund");
 assert.equal(organizationSection("success"),"unavailable");
 for(const [key,label] of sections){assert.equal(organizationSection(key),key);assert.equal(sectionTitle(key),label);}
 assert.equal(sections.some(([key])=>key==="retired-fund"),false);
});

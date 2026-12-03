import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import {test} from "node:test";
import ts from "typescript";
const read=p=>readFileSync(new URL("../"+p,import.meta.url),"utf8");
const root="src/features/startup-panel/project-create/";
const js=ts.transpileModule(read(root+"plan-model.ts"),{compilerOptions:{module:ts.ModuleKind.ESNext,target:ts.ScriptTarget.ES2022}}).outputText;
const {phaseFields,cell,setCell,resizeRows,rowCount,readSteps,makeInput,publicPreview,tomanToRial,submissionError}=await import("data:text/javascript;base64,"+Buffer.from(js).toString("base64"));
test("server draft rows preserve positional alignment during editing and removal",()=>{
 let s={};s=setCell(s,2,phaseFields[0],0,"first");s=resizeRows(s,2,phaseFields);s=setCell(s,2,phaseFields[0],1,"second");s=setCell(s,2,phaseFields[7],1,"evidence");
 assert.equal(rowCount(s,2,phaseFields),2);assert.equal(cell(s,2,phaseFields[7]),"");
 s=resizeRows(s,2,phaseFields,0);assert.equal(cell(s,2,phaseFields[0]),"second");assert.equal(cell(s,2,phaseFields[7]),"evidence");
 assert.deepEqual(readSteps({proposalData:{planSchemaVersion:2,steps:s}}),s);
 assert.throws(()=>readSteps({proposalData:{planSchemaVersion:2,steps:{"2":{"x":[null]}}}}));
});
test("public preview matches exact saved data without private plan fields or assumed raised amount",()=>{
 const s={"1":{"عنوان پروژه":["Title"],"مسئله مشخص":["Problem"],"حوزه اثر اجتماعی":["Area"],"موقعیت / منطقه اجرا":["Region"],"جامعه هدف":["Group"]},"2":{"راهکار اجرایی":["Solution"]},"3":{"بودجه کل پروژه (تومان)":["۱۲۳٬۴۵۶"]},"4":{"ریسک‌های اصلی و راهکار کاهش":["Private"]}};
 const p=publicPreview(s),v=makeInput(s);
 assert.equal(p.description,v.description);assert.equal(p.targetMinor,1234560);assert.equal(p.impactArea,"Area");assert.equal(p.region,"Region");assert.equal(p.targetGroup,"Group");assert.ok(!JSON.stringify(p).includes("Private"));assert.ok(!("raisedMinor" in p));assert.equal(tomanToRial("۱۲abc"),null);assert.equal(tomanToRial("۹۰۰۷۱۹۹۲۵۴۷۴۱۰۰"),null);assert.equal(tomanToRial("٠"),0);assert.ok(submissionError(s));
});
test("active editor has server scoped draft and no mock file or success path",()=>{
 const source=read(root+"index.tsx");
 assert.match(source,/verifiedDraft/);assert.match(source,/submitStartupProject\(p.projectId,v.versionId/);
 assert.doesNotMatch(source,/sessionStorage|localStorage|cloneNode/);
  assert.ok(source.includes('accept="image/jpeg,image/png,image/webp"'));
 assert.match(source,/VerifiedProjectCover/);
  assert.ok(source.includes("saveStartupProjectVersion(scope.projectId,input,ctx.accessToken,scope.versionId)"));
 assert.match(read("src/features/startup-panel/projects/api.ts"),/coverImageDigest/);
 assert.match(read("src/features/projects/public-api.ts"),/hasCoverImage:boolean/);
 assert.match(read("src/panels/creative-house/project-evaluations/index.tsx"),/panel="aineh"/);
 assert.doesNotMatch(read("src/main.tsx"),/project-create\/interactions/);
 assert.doesNotMatch(read("src/features/startup-panel/audit-interactions.ts"),/startup-create-save/);
 assert.match(read("src/app/router.tsx"),/path="\/panel\/startup\/projects\/submitted" element=\{<Navigate/);
});

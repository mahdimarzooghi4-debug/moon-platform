import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import {test} from "node:test";
import ts from "typescript";
const src=readFileSync(new URL("../src/features/startup-panel/projects/read-model.ts",import.meta.url),"utf8");
const js=ts.transpileModule(src,{compilerOptions:{module:ts.ModuleKind.ESNext,target:ts.ScriptTarget.ES2022}}).outputText;
const {requireStartupContext,requireOwnedProjects,filterProjects,storedFundingTarget,proposalValues}=await import("data:text/javascript;base64,"+Buffer.from(js).toString("base64"));
test("startup context fails closed rather than using arbitrary membership",()=>{
 const member={organizationType:"startup",roleCode:"startup",organizationId:"a"};
 assert.equal(requireStartupContext({isActive:true,memberships:[member]}).organizationId,"a");
 for(const identity of [{isActive:false,memberships:[member]},{isActive:true,memberships:[{...member,roleCode:"supervisor"}]},{isActive:true,memberships:[member,{...member,organizationId:"b"}]}])assert.throws(()=>requireStartupContext(identity));
 assert.throws(()=>requireOwnedProjects([{organizationId:"b"}],"a"));
});
test("search uses exact current version, preserves unknown and validates stored form fields",()=>{
 const row={projectId:"one",organizationId:"a",status:"submitted",currentVersionNumber:2,versions:[{versionNumber:1,title:"Old"},{versionNumber:2,title:"Current"}]};
 assert.equal(filterProjects([row],"Old","").length,0);
 assert.equal(filterProjects([row],"Current","submitted").length,1);
 assert.equal(filterProjects([row],"Current","draft").length,0);
 assert.equal(storedFundingTarget(null,"IRR"),"ناموجود");
 assert.equal(storedFundingTarget(Number.MAX_SAFE_INTEGER+1,"IRR"),"ناموجود");
 assert.match(storedFundingTarget(100,"IRR"),/ریال/);
 assert.deepEqual(proposalValues({steps:{"2":{"عنوان فاز":["a",null,"c"]}}},2,"عنوان فاز"),["a","","c"]);
 assert.deepEqual(proposalValues({steps:{"2":{"عنوان فاز":"invalid"}}},2,"عنوان فاز"),[]);
});

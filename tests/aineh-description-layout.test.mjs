import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import {test} from "node:test";
import ts from "typescript";
const source=readFileSync(new URL("../src/panels/creative-house/startup-evaluations/description-layout.ts",import.meta.url),"utf8");
const {outputText}=ts.transpileModule(source,{compilerOptions:{module:ts.ModuleKind.ESNext,target:ts.ScriptTarget.ES2022}});
const {splitStartupDescription}=await import("data:text/javascript;base64,"+Buffer.from(outputText).toString("base64"));
test("groups actual registration labels, preserves duplicate fields and unknown lines",()=>{
 const data=splitStartupDescription("شرح راهکار\nوضعیت حقوقی: تیم\nشهر: تهران\nمدل درآمدی: فروش\nمتن دیگر\nشهر: شیراز\nمسئله اصلی: نمونه");
 assert.equal(data.narrative,"شرح راهکار");
 assert.deepEqual(data.groups[0].fields.map(f=>f.value),["تیم","تهران","شیراز"]);
 assert.equal(data.groups[1].fields[0].value,"فروش\nمتن دیگر");
 assert.equal(data.groups[2].fields[0].wide,true);
});
test("legacy unlabelled text and empty content",()=>{
 assert.deepEqual(splitStartupDescription("متن قدیمی\nبدون فیلد"),{narrative:"متن قدیمی\nبدون فیلد",groups:[]});
 assert.deepEqual(splitStartupDescription(null),{narrative:"",groups:[]});
});

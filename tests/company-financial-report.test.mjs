import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import {test} from "node:test";
import ts from "typescript";
const js=ts.transpileModule(readFileSync(new URL("../src/features/company-panel/report-model.ts",import.meta.url),"utf8"),{compilerOptions:{module:ts.ModuleKind.ESNext,target:ts.ScriptTarget.ES2022}}).outputText;
const {filterReport,reportTotals,validateRows,emptyFilters,reportCsv}=await import("data:text/javascript;base64,"+Buffer.from(js).toString("base64"));
const row={receiptId:"r1",projectId:"p",projectTitle:"=unsafe",organizationName:"o",amountRial:"9007199254740993",receivedAtUtc:"2026-12-01T22:00:00Z",correctionStatus:"none"};
test("report exact amounts, Tehran date boundary and full-snapshot filters",()=>{const rows=validateRows([row,{...row,receiptId:"r2",projectId:"q",amountRial:"7",correctionStatus:"pending"}]);assert.equal(reportTotals(rows).amount,9007199254741000n);assert.equal(filterReport(rows,{...emptyFilters,from:"2026-12-02",to:"2026-12-02"}).length,2);assert.equal(filterReport(rows,{...emptyFilters,from:"2026-12-03"}).length,0);assert.equal(reportTotals(filterReport(rows,{...emptyFilters,status:"none"})).amount,9007199254740993n);assert.throws(()=>validateRows([row,row]));assert.match(reportCsv([row]),/'=unsafe/);assert.match(reportCsv([row]),/9007199254740993/);});

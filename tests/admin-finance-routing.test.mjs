import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import {test} from "node:test";
const read=path=>readFileSync(new URL("../"+path,import.meta.url),"utf8");
test("active Moon project route includes financial oversight and independent correction and settlement components",()=>{
 const router=read("src/app/router.tsx");
 assert.match(router,/const AdminProjectDetailPage = AdminProjectsPage/);
 const page=read("src/features/admin-panel/projects/index.tsx");
 for(const component of ["AdminProjectFinance","FinancialCorrections","SettlementStatus"])
  assert.match(page,new RegExp("<"+component+" projectId=\\{row\\.projectId\\}"));
});

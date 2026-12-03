import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import {test} from "node:test";
const read=path=>readFileSync(new URL("../"+path,import.meta.url),"utf8");
test("admin finance registers and details use live data; legacy fund routes remain retired",()=>{
 const router=read("src/app/router.tsx");
 for(const path of ["/panel/admin/revenues","/panel/admin/revenues/:entryId","/panel/admin/fund","/panel/admin/fund/:entryId"]){
  const lines=router.split("\n").filter(l=>l.includes('path="'+path+'"'));
  assert.equal(lines.length,1,path);assert.match(lines[0],/lazyElement\(MoonOwnFinancePage\)/);
 }
 for(const path of ["/panel/fund-manager","/panel/fund-manager/*"]){
  const lines=router.split("\n").filter(l=>l.includes('path="'+path+'"'));
  assert.equal(lines.length,1,path);assert.match(lines[0],/lazyElement\(OperationalUnavailablePage\)/);
 }
 const page=read("src/features/admin-panel/own-finance/index.tsx");
 assert.match(page,/submitted_unverified/);
 assert.match(page,/getValidSession/);
 assert.match(page,/if\(entryId\)return <EntryDetail/);
 assert.doesNotMatch(page,/localStorage|sessionStorage|Math\.round/);
});

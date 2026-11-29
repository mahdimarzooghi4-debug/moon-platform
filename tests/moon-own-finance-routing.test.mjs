import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import {test} from "node:test";
const read = path => readFileSync(new URL("../"+path,import.meta.url),"utf8");

test("own finance routes remain unavailable until the recording contract is admitted",()=>{
  const router=read("src/app/router.tsx");
  for(const path of ["/panel/admin/revenues","/panel/admin/revenues/:revenueId","/panel/admin/fund","/panel/fund-manager","/panel/fund-manager/*"]){
    const lines=router.split("\n").filter(line=>line.includes('path="'+path+'"'));
    assert.equal(lines.length,1,path);
    assert.ok(lines[0].includes("element={lazyElement(OperationalUnavailablePage)}"),path);
  }
});

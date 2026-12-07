import {test} from "node:test";
import assert from "node:assert/strict";
import {readdirSync,readFileSync} from "node:fs";
import {join} from "node:path";

// Prevent reintroducing locale-dependent Gregorian native date pickers in panels.
const roots=["src/features/admin-panel","src/features/startup-panel","src/features/company-panel","src/panels","src/components","src/features/article-172"];
function* sources(dir){
  for(const entry of readdirSync(dir,{withFileTypes:true})){
    const path=join(dir,entry.name);
    if(entry.isDirectory()) yield* sources(path);
    else if(/\.(tsx|jsx)$/.test(path)) yield path;
  }
}
test("operational panel date controls do not use native Gregorian pickers",()=>{
  const violations=[];
  for(const root of roots) for(const path of sources(root)){
    const lines=readFileSync(path,"utf8").split("\n");
    for(const [index,line] of lines.entries()) {
      if(/\btype\s*=\s*(?:\{\s*)?["'](?:date|datetime-local)["']/.test(line))
        violations.push(path+":"+(index+1));
    }
  }
  assert.deepEqual(violations,[],"Use the shared PersianDatePicker in operational panels");
});

import assert from "node:assert/strict";
import {readFileSync} from "node:fs";
import {test} from "node:test";
const read=p=>readFileSync(new URL("../"+p,import.meta.url),"utf8");
test("startup shell reuses Aineh style and admission, with no profile navigation",()=>{
 const shell=read("src/features/startup-panel/StartupLayout.tsx");
 assert.match(shell,/creative-house-dashboard aineh-live-review aineh-workspace/);
 assert.match(shell,/AinehRouteAdmission/);
 assert.match(shell,/ctx.organizationName/);
 assert.doesNotMatch(shell,/حساب استارتاپی|\["\/profile"/);
 assert.match(read("src/auth/AuthGate.tsx"),/persistentPanel\(pathname\)/);
 assert.match(read("src/app/router.tsx"),/<Route element=\{<StartupLayout \/>\}>/);
});
test("dashboard and projects remove guide blocks; reports use scoped live lifecycle",()=>{
 assert.doesNotMatch(read("src/features/startup-panel/index.tsx"),/شرایط آغاز اجرا/);
 assert.doesNotMatch(read("src/features/startup-panel/projects/index.tsx"),/مسیر هر پروژه/);
 assert.match(read("src/features/startup-panel/index.tsx"),/empty\?0:null/);
 const reports=read("src/features/startup-panel/execution-workspace/index.tsx");
 assert.match(reports,/requireOwnedProjects/);
 assert.match(reports,/view=\{reports\?"reports":"stages"\}/);
 assert.doesNotMatch(read("src/features/startup-panel/settings/index.tsx"),/localStorage|otpSent|09121234567/);
});

import { mkdir, appendFile } from "node:fs/promises";
import { join } from "node:path";

// Opt-in, local fixture evidence only. Never persist URLs with query strings,
// browser storage, tokens, or real production data. A screenshot is not approval.
let sequence=0;
export async function captureResponsiveEvidence(page,suite,state,requestedPath){
  const dir=process.env.MOON_VISUAL_EVIDENCE_DIR;
  if(!dir)return;
  const sha=process.env.GITHUB_SHA;
  if(!/^[a-f0-9]{40}$/.test(sha??""))throw Error("visual evidence requires exact GitHub source SHA");
  const url=new URL(page.url());
  if(url.hostname!=="127.0.0.1"||!["4173","4174"].includes(url.port)||url.protocol!=="http:")throw Error("visual evidence is local-preview only");
  if(!["public","panels"].includes(suite))throw Error("unknown evidence suite");
  const target=join(dir,suite);
  await mkdir(target,{recursive:true});
  const viewport=page.viewportSize();
  const safe=(s)=>s.replace(/[^a-zA-Z0-9-]+/g,"-").slice(0,120);
  const route=new URL(requestedPath,"http://127.0.0.1").pathname;
  const file=String(++sequence).padStart(4,"0")+"-"+safe(state)+"-"+safe(route)+"-"+viewport.width+".jpg";
  await page.evaluate(()=>document.fonts.ready);
  await page.screenshot({path:join(target,file),type:"jpeg",quality:80,animations:"disabled",fullPage:false,timeout:15000,mask:[page.locator('input[type="password"],input[autocomplete="one-time-code"]')]});
  await appendFile(join(target,"manifest.jsonl"),JSON.stringify({sha,suite,state,requestedPath:route,actualPath:url.pathname,viewport,engine:"chromium",capture:"viewport-only",fixtureOnly:true,visualAcceptance:false,file,scroll:await page.evaluate(()=>({x:scrollX,y:scrollY}))})+"\n");
}

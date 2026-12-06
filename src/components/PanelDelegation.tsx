import {useEffect,useRef,useState} from "react";
import {getValidSession} from "../auth/oidc";
type Member={userId:string;displayName:string|null;active:boolean};
type Page={items:Member[];hasNextPage:boolean;operations:string[]};
type Permission={userId:string;operation:string;revision:number;recordedGrant:boolean};
const labels:Record<string,string>={"startup.approve":"تأیید استارتاپ","project.approve_assign":"تأیید پروژه و انتساب","project.reject":"رد پروژه","project.revise":"بررسی اصلاح طرح","project.reassign":"تغییر سازمان قبل از مشارکت","project.start.authorize":"مجوز شروع","project.advance.authorize":"مجوز پیش‌پرداخت","stage.performance.approve":"تأیید عملکرد مرحله","stage.report.review":"بررسی گزارش مرحله","project.final_report.approve":"تأیید گزارش نهایی","project.stop":"توقف پروژه","organization.account.register":"ثبت حساب رسمی","finance.receipt.verify":"بررسی دریافت","finance.payout.record":"ثبت پرداخت","finance.correction.request":"درخواست اصلاح مالی","finance.settlement.record":"ثبت تسویه"};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
async function request(path:string,signal?:AbortSignal,body?:object){
 const session=await getValidSession();if(!session)throw Error("access");
 const response=await fetch(base+path,{signal,cache:"no-store",method:body?"POST":"GET",headers:{Authorization:"Bearer "+session.accessToken,Accept:"application/json",...(body?{"Content-Type":"application/json"}:{})},...(body?{body:JSON.stringify(body)}:{})});
 if(!response.ok)throw Error(response.status===403?"access":response.status===409?"conflict":"unavailable");
 return response.json();
}
export function PanelDelegation({panel,organizationId}:{panel:"aineh"|"organization";organizationId?:string}){
 const prefix="/api/v1/panel-access/"+panel+"/delegation",scope=organizationId?"organizationId="+encodeURIComponent(organizationId)+"&":"";
 const [page,setPage]=useState(1),[data,setData]=useState<Page>(),[member,setMember]=useState(""),[operation,setOperation]=useState(""),[permission,setPermission]=useState<Permission>(),[error,setError]=useState(""),[status,setStatus]=useState(""),[busy,setBusy]=useState(false),[refresh,setRefresh]=useState(0);
 const pending=useRef(false);
 useEffect(()=>{const controller=new AbortController();setData(undefined);setMember("");setOperation("");setPermission(undefined);setError("");
  void request(prefix+"/members?"+scope+"page="+page,controller.signal).then((value:Page)=>{if(!controller.signal.aborted)setData(value);}).catch(e=>{if(!controller.signal.aborted)setError(e.message==="access"?"فقط مدیر اصلی تأییدشده این پنل می‌تواند اختیارات را مدیریت کند.":"دریافت کاربران انجام نشد.");});return()=>controller.abort();
 },[prefix,scope,page,refresh]);
 useEffect(()=>{const controller=new AbortController();setPermission(undefined);setStatus("");
 if(member&&operation)void request(prefix+"/permission?"+scope+"targetUserId="+encodeURIComponent(member)+"&operation="+encodeURIComponent(operation),controller.signal).then((value:Permission)=>{if(!controller.signal.aborted){if(value.userId!==member||value.operation!==operation)throw Error("scope");setPermission(value);}}).catch(()=>{if(!controller.signal.aborted)setStatus("دریافت وضعیت اختیار انجام نشد.");});
 return()=>controller.abort();},[prefix,scope,member,operation,refresh]);
 const current=permission?.userId===member&&permission.operation===operation?permission:undefined;
 async function change(){
  if(!current||pending.current)return;
  pending.current=true;setBusy(true);setStatus("");
  try{await request(prefix+"/permission?"+scope.replace(/&$/,""),undefined,{targetUserId:member,operation,grant:!current.recordedGrant,expectedRevision:current.revision,commandId:crypto.randomUUID()});setRefresh(x=>x+1);}
  catch(e){setPermission(undefined);setStatus(e instanceof Error&&e.message==="conflict"?"نسخه اختیار تغییر کرده؛ اطلاعات را دوباره دریافت کنید.":"ثبت تغییر انجام نشد.");}
  finally{pending.current=false;setBusy(false);}
 }
 return <section dir="rtl"><h2>{panel==="organization"?"اختیارات عملیاتی":"مدیریت اختیارات عملیاتی کاربران موجود"}</h2>
 {panel==="aineh"&&<p>فقط در محدوده پنل جاری و توسط مدیر اصلی پذیرفته‌شده. ثبت اختیار، مجوز قانونی یا تضمین دسترسی مؤثر نیست؛ اعتبار حساب و شروط هر عملیات جداگانه بررسی می‌شود.</p>}
 {error?<p role="alert">{error}</p>:!data?<p role="status">در حال دریافت…</p>:<>
 <div className={panel==="aineh"?"aineh-permission-fields":"moon-organization-permission-fields"}><label>کاربر<select disabled={busy} value={member} onChange={e=>{setPermission(undefined);setMember(e.target.value);}}><option value="">انتخاب کاربر</option>{data.items.map(x=><option key={x.userId} value={x.userId}>{x.displayName??(panel==="organization"?"کاربر بدون نام":x.userId)}{x.active?"":" (غیرفعال)"}</option>)}</select></label>
 <label>اختیار<select disabled={busy} value={operation} onChange={e=>{setPermission(undefined);setOperation(e.target.value);}}><option value="">انتخاب اختیار</option>{data.operations.map(x=><option key={x} value={x}>{labels[x]??x}</option>)}</select></label></div>
 {current&&<div className={panel==="aineh"?"aineh-permission-result":undefined}><p>وضعیت ثبت‌شده: {current.recordedGrant?"تفویض شده":"تفویض نشده"}؛ نسخه {panel==="aineh"?new Intl.NumberFormat("fa-IR").format(current.revision):current.revision}</p><button type="button" disabled={busy||(!current.recordedGrant&&!data.items.find(x=>x.userId===member)?.active)} onClick={()=>void change()}>{busy?"در حال ثبت…":current.recordedGrant?"لغو اختیار":"تفویض اختیار"}</button></div>}
 {!data.items.length&&<p>کاربر دیگری در این صفحه ثبت نشده است.</p>}
 <nav><button disabled={busy||page<=1} onClick={()=>setPage(x=>x-1)}>قبلی</button> صفحه {panel==="aineh"?new Intl.NumberFormat("fa-IR").format(page):page} <button disabled={busy||!data.hasNextPage} onClick={()=>setPage(x=>x+1)}>بعدی</button></nav></>}
 {status&&<p role="alert">{status}</p>}<button disabled={busy} onClick={()=>setRefresh(x=>x+1)}>به‌روزرسانی</button>
 {panel==="aineh"&&<p>ثبت درخواست کاربر داخلی در بخش بالا انجام می‌شود؛ انتصاب مدیر اصلی و تغییر شماره موبایل در این بخش انجام نمی‌شود.</p>}</section>;
}

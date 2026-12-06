import {useEffect,useRef,useState} from "react";
import {getValidSession,logout} from "../auth/oidc";
type Appointment={organizationId:string|null;revision:number;state:string;displayName?:string|null;managementStartedAtUtc?:string|null};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"")+"/api/v1/panel-access/principal-acceptance/";
async function request(path:string,signal?:AbortSignal,body?:object){
 const session=await getValidSession();if(!session)throw Error("access");
 const response=await fetch(base+path,{signal,cache:"no-store",method:body?"POST":"GET",headers:{Authorization:"Bearer "+session.accessToken,Accept:"application/json",...(body?{"Content-Type":"application/json"}:{})},...(body?{body:JSON.stringify(body)}:{})});
 if(!response.ok)throw Error(response.status===404?"none":response.status===403?"access":response.status===409?"conflict":"unavailable");
 return response.json();
}
export function PrincipalAcceptance({panel,organizationId}:{panel:"moon"|"aineh"|"organization";organizationId?:string}){
 const path=panel+(organizationId?"?organizationId="+encodeURIComponent(organizationId):"");
 const [data,setData]=useState<Appointment>(),[message,setMessage]=useState(""),[loading,setLoading]=useState(true),[busy,setBusy]=useState(false),[refresh,setRefresh]=useState(0);
 const pending=useRef(false);
 useEffect(()=>{const c=new AbortController();setData(undefined);setLoading(true);setMessage("");
  void request(path,c.signal).then((value:Appointment)=>{if(!c.signal.aborted){if((panel==="moon"&&value.organizationId!==null)||(organizationId&&value.organizationId!==organizationId)||!Number.isSafeInteger(value.revision)||value.revision<1||!["PENDING_ACCEPTANCE","ACCEPTED_RECORD"].includes(value.state))throw Error("scope");setData(value);}}).catch(e=>{if(!c.signal.aborted)setMessage(e.message==="none"?"حکمی برای حساب شما ثبت نشده است.":e.message==="access"?"دسترسی به حکم برای این حساب تأیید نشد.":"دریافت حکم ممکن نیست.");}).finally(()=>{if(!c.signal.aborted)setLoading(false);});
 return()=>c.abort();},[path,organizationId,refresh]);
 async function accept(){
  if(pending.current||data?.state!=="PENDING_ACCEPTANCE")return;
  pending.current=true;setBusy(true);setMessage("");
  try{const value:Appointment=await request(path,undefined,{expectedRevision:data.revision,commandId:crypto.randomUUID()});if(value.organizationId!==data.organizationId||value.revision!==data.revision+1||value.state!=="ACCEPTED_RECORD")throw Error("scope");setData(value);if(panel==="aineh"||panel==="organization"){setRefresh(x=>x+1);}else setMessage("پذیرش حکم ثبت شد. برای دریافت وضعیت جدید اختیارات، صفحه را به‌روزرسانی کنید.");}
  catch(e){setData(undefined);setMessage(e instanceof Error&&e.message==="access"?"پذیرش تأیید نشد؛ با شماره موبایل خود دوباره وارد شوید و وضعیت حکم را بررسی کنید.":"پذیرش ثبت نشد؛ وضعیت حکم را دوباره دریافت کنید.");}
  finally{pending.current=false;setBusy(false);}
 }
 if(panel==="aineh"&&data?.state==="ACCEPTED_RECORD"&&!loading){
  const started=data.managementStartedAtUtc?new Date(data.managementStartedAtUtc):null;
  const validDate=started&&!Number.isNaN(started.getTime());
  return <section dir="rtl" className="aineh-manager-summary" aria-label="مدیریت خانه خلاق آینه">
    <h2>مدیریت خانه خلاق آینه</h2>
    <div className="aineh-manager-identity"><strong>{data.displayName?.trim()||"نام مدیر ثبت نشده است"}</strong><span>مدیر خانه خلاق و نوآوری آینه</span></div>
    <dl><div><dt>تاریخ شروع مدیریت</dt><dd>{validDate?started.toLocaleDateString("fa-IR",{timeZone:"Asia/Tehran"}):"ثبت نشده"}</dd></div><div><dt>وضعیت حکم</dt><dd><span className="aineh-manager-accepted">پذیرفته‌شده</span></dd></div></dl>
  </section>;
 }
 return <section dir="rtl"><h2>{panel==="aineh"?"مدیریت خانه خلاق آینه":"حکم مدیر اصلی"}</h2>{loading?<p role="status">در حال دریافت…</p>:data?.state==="PENDING_ACCEPTANCE"?<><p>حکم در انتظار پذیرش است. ورود پیامکی معتبر پس از صدور حکم الزامی است.</p><button type="button" disabled={busy} onClick={()=>void accept()}>پذیرش صریح حکم</button><button type="button" disabled={busy} onClick={logout}>خروج و ورود مجدد</button></>:data?.state==="ACCEPTED_RECORD"?<>{panel==="organization"&&<dl className="moon-organization-manager-fields"><div><dt>نام مدیر</dt><dd>{data.displayName?.trim()||"—"}</dd></div><div><dt>تاریخ شروع مدیریت</dt><dd>{data.managementStartedAtUtc&&!Number.isNaN(Date.parse(data.managementStartedAtUtc))?new Date(data.managementStartedAtUtc).toLocaleDateString("fa-IR",{timeZone:"Asia/Tehran"}):"—"}</dd></div><div><dt>وضعیت حکم</dt><dd>پذیرش ثبت شده</dd></div></dl>}<p>سابقه پذیرش حکم ثبت شده است؛ اختیار مؤثر در هر عملیات جداگانه بررسی می‌شود.</p></>:null}
 {message&&<p role="status">{message}</p>}{panel==="organization"&&!loading&&!data&&<p>برای بررسی یا صدور حکم، با مدیر سامانه ماه هماهنگ کنید. عضویت سازمانی به‌تنهایی مجوز مدیریت نیست.</p>}<button type="button" disabled={busy||loading} onClick={()=>setRefresh(x=>x+1)}>به‌روزرسانی حکم</button></section>;
}

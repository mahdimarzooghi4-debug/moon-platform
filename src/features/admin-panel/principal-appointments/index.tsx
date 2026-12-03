import {useEffect,useRef,useState} from "react";
import {Link} from "react-router-dom";
import {AdminSidebar} from "../components/AdminSidebar";
import {getValidSession} from "../../../auth/oidc";
import "../index.css";
import "../../../panels/creative-house/AinehShell";
import "../../startup-panel/startup-workspace.css";
import "../dashboard-live.css";

const fa = new Intl.NumberFormat("fa-IR");
type Context={organizationId:string;name:string;panel:"aineh"|"organization"};
type ContextPage={items:Context[];hasNextPage:boolean};
type Candidate={userId:string;displayName:string|null};
type Position={organizationId:string;panel:string;revision:number;state:string;recordedUserId:string|null;candidates:Candidate[];hasNextPage:boolean;pendingOnlineSessionCleanup:string|null};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"")+"/api/v1/panel-access/moon/principal-appointments";
async function request(path:string,signal?:AbortSignal,body?:object){
 const session=await getValidSession();if(!session)throw Error("access");
 const response=await fetch(base+path,{signal,cache:"no-store",method:body?"POST":"GET",headers:{Authorization:"Bearer "+session.accessToken,Accept:"application/json",...(body?{"Content-Type":"application/json"}:{})},...(body?{body:JSON.stringify(body)}:{})});
 if(!response.ok)throw Error(response.status===403?"access":response.status===409?"conflict":"unavailable");
 return response.json();
}
const states:Record<string,string>={VACANT:"بدون مدیر اصلی",PENDING_ACCEPTANCE:"در انتظار پذیرش",ACCEPTED_RECORD:"سابقه پذیرش ثبت شده"};
export default function PrincipalAppointments({embedded=false}:{embedded?:boolean}={}){
 const [contexts,setContexts]=useState<ContextPage>(),[contextPage,setContextPage]=useState(1),[organization,setOrganization]=useState(""),[candidatePage,setCandidatePage]=useState(1),[position,setPosition]=useState<Position>(),[candidate,setCandidate]=useState(""),[refresh,setRefresh]=useState(0),[error,setError]=useState(""),[detailError,setDetailError]=useState(""),[message,setMessage]=useState(""),[busy,setBusy]=useState(false);
 const pending=useRef(false);
 useEffect(()=>{const c=new AbortController();setContexts(undefined);setOrganization("");setError("");
  void request("/contexts?page="+contextPage,c.signal).then((data:ContextPage)=>{if(!c.signal.aborted)setContexts(data);}).catch(e=>{if(!c.signal.aborted)setError(e.message==="access"?"دسترسی حساب به مدیریت انتصاب‌ها تأیید نشد.":"دریافت سازمان‌ها انجام نشد.");});
  return()=>c.abort();},[contextPage]);
 useEffect(()=>{const c=new AbortController();setPosition(undefined);setCandidate("");setDetailError("");
  if(organization)void request("/"+encodeURIComponent(organization)+"?page="+candidatePage,c.signal).then((data:Position)=>{if(!c.signal.aborted){if(data.organizationId!==organization||!Object.hasOwn(states,data.state))throw Error("scope");setPosition(data);}}).catch(()=>{if(!c.signal.aborted)setDetailError("دریافت وضعیت مدیر اصلی انجام نشد.");});
  return()=>c.abort();},[organization,candidatePage,refresh]);
 const current=position?.organizationId===organization?position:undefined;
 async function appoint(operation:"appoint"|"replace"|"revoke"|"cleanup"="appoint"){
  if(pending.current||!current)return;
  if(operation==="appoint"&&(current.state!=="VACANT"||!current.candidates.some(c=>c.userId===candidate)))return;
  if(operation==="replace"&&(current.state==="VACANT"||candidate===current.recordedUserId||!current.candidates.some(c=>c.userId===candidate)))return;
  if(operation==="revoke"&&!current.recordedUserId)return;
  if(operation==="cleanup"&&!current.pendingOnlineSessionCleanup)return;
  if((operation==="replace"||operation==="revoke")&&!window.confirm("اختیار مدیر قبلی لغو می‌شود. ادامه می‌دهید؟"))return;
  pending.current=true;setBusy(true);setMessage("");
  try{
   const suffix=operation==="appoint"?"":operation==="cleanup"?"/session-cleanup/"+encodeURIComponent(current.pendingOnlineSessionCleanup!):"/"+operation;
   const result=await request("/"+encodeURIComponent(organization)+suffix,undefined,operation==="cleanup"?{}:{targetUserId:operation==="revoke"?current.recordedUserId:candidate,expectedRevision:current.revision,commandId:crypto.randomUUID()});
   const verified=["verified_online_sessions","already_verified"].includes(result.onlineSessionCleanup);
   setMessage(operation==="appoint"?"حکم در انتظار پذیرش ثبت شد.":operation==="cleanup"?(verified?"خاتمه نشست‌های آنلاین بررسی شد.":"خاتمه نشست‌ها هنوز تأیید نشده است."):(operation==="replace"?"مدیر قبلی عزل و حکم جدید در انتظار پذیرش ثبت شد.":"عزل ثبت شد.")+(verified?" خاتمه نشست‌های آنلاین بررسی شد.":" خاتمه نشست‌های آنلاین هنوز تأیید نشده است."));
   setRefresh(x=>x+1);
  }
  catch(e){setMessage(e instanceof Error&&e.message==="conflict"?"وضعیت جایگاه تغییر کرده است؛ دوباره بررسی کنید.":"ثبت حکم انجام نشد؛ صلاحیت حساب و اختیار مدیر ماه باید تأیید شوند.");setRefresh(x=>x+1);}
  finally{pending.current=false;setBusy(false);}
 }
 const panel = <section className="aineh-review-card"><h2>انتخاب آینه یا سازمان</h2>
 {error?<p role="alert">{error}</p>:!contexts?<p role="status">در حال دریافت سازمان‌ها…</p>:<><label>سازمان یا آینه<select disabled={busy} value={organization} onChange={e=>{setPosition(undefined);setCandidate("");setCandidatePage(1);setMessage("");setOrganization(e.target.value);}}><option value="">انتخاب کنید</option>{contexts.items.map(c=><option key={c.organizationId} value={c.organizationId}>{c.name}</option>)}</select></label><nav className="aineh-pager"><button disabled={busy||contextPage===1} onClick={()=>setContextPage(x=>x-1)}>قبلی</button> صفحه {fa.format(contextPage)} <button disabled={busy||!contexts.hasNextPage} onClick={()=>setContextPage(x=>x+1)}>بعدی</button></nav></>}
 {detailError&&<p role="alert">{detailError}</p>}
 {current&&<><h2>وضعیت جایگاه: {states[current.state]}</h2>{current.recordedUserId&&<p>شناسه کاربر ثبت‌شده: <bdi>{current.recordedUserId}</bdi></p>}
 {current.pendingOnlineSessionCleanup&&<p><button type="button" disabled={busy} onClick={()=>void appoint("cleanup")}>تلاش مجدد برای خاتمه نشست‌های آنلاین</button></p>}
 {current.recordedUserId&&<button type="button" disabled={busy} onClick={()=>void appoint("revoke")}>عزل مدیر ثبت‌شده</button>}
 <><label>نامزد از کاربران عضو<select disabled={busy} value={candidate} onChange={e=>setCandidate(e.target.value)}><option value="">انتخاب کاربر</option>{current.candidates.filter(c=>c.userId!==current.recordedUserId).map(c=><option key={c.userId} value={c.userId}>{c.displayName??c.userId}</option>)}</select></label><nav className="aineh-pager"><button disabled={busy||candidatePage===1} onClick={()=>setCandidatePage(x=>x-1)}>قبلی</button> صفحه {fa.format(candidatePage)} <button disabled={busy||!current.hasNextPage} onClick={()=>setCandidatePage(x=>x+1)}>بعدی</button></nav><button type="button" className="aineh-action" disabled={busy||!candidate} onClick={()=>void appoint(current.state==="VACANT"?"appoint":"replace")}>{current.state==="VACANT"?"ثبت حکم در انتظار پذیرش":"جایگزینی و ثبت حکم جدید"}</button></></>}
 {organization&&!current&&!detailError&&<p role="status">در حال دریافت جایگاه…</p>}{message&&<p role="status">{message}</p>}
 <button type="button" disabled={busy||!organization} onClick={()=>setRefresh(x=>x+1)}>به‌روزرسانی وضعیت</button></section>;
 if(embedded)return panel;
 return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
 <main data-name="Main Content" className="aineh-review-main">
 <header className="aineh-page-header"><div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>مدیران آینه و سازمان‌ها</h1></div>
 <Link className="aineh-action" to="/panel/admin/users">بازگشت به کاربران و دسترسی‌ها</Link></header>
 {panel}</main><AdminSidebar active="users" shared/></div>;
}

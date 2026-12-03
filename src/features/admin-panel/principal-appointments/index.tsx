import {useEffect,useRef,useState} from "react";
import {Link} from "react-router-dom";
import {AdminSidebar} from "../components/AdminSidebar";
import {getValidSession} from "../../../auth/oidc";
import "../index.css";
import "../../../panels/creative-house/AinehShell";
import "../../startup-panel/startup-workspace.css";
import "../dashboard-live.css";
import "./layout.css";

const fa = new Intl.NumberFormat("fa-IR");
type Context={organizationId:string;name:string;panel:"aineh"|"organization"};
type ContextPage={items:Context[];hasNextPage:boolean};
type Candidate={userId:string;displayName:string|null};
type Position={organizationId:string;panel:string;revision:number;state:string;recordedUserId:string|null;recordedUserName:string|null;candidates:Candidate[];hasNextPage:boolean;pendingOnlineSessionCleanup:string|null};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"")+"/api/v1/panel-access/moon/principal-appointments";
async function request(path:string,signal?:AbortSignal,body?:object){
 const session=await getValidSession();if(!session)throw Error("access");
 const response=await fetch(base+path,{signal,cache:"no-store",method:body?"POST":"GET",headers:{Authorization:"Bearer "+session.accessToken,Accept:"application/json",...(body?{"Content-Type":"application/json"}:{})},...(body?{body:JSON.stringify(body)}:{})});
 if(!response.ok)throw Error(response.status===403?"access":response.status===409?"conflict":"unavailable");
 return response.json();
}
const states:Record<string,string>={VACANT:"بدون مدیر اصلی",PENDING_ACCEPTANCE:"در انتظار پذیرش",ACCEPTED_RECORD:"حکم پذیرفته شده"};
export default function PrincipalAppointments(){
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
 const candidates = current?.candidates.filter(c => c.userId !== current?.recordedUserId && c.displayName?.trim()) ?? [];
 const panel = <section className="aineh-review-card moon-appointments">
   <label className="moon-appointments-field">مجموعه
     <select disabled={busy || !contexts} value={organization} onChange={event => {
       setPosition(undefined);
       setCandidate("");
       setCandidatePage(1);
       setMessage("");
       setOrganization(event.target.value);
     }}>
       <option value="">آینه یا سازمان را انتخاب کنید</option>
       {contexts?.items.map(item => <option key={item.organizationId} value={item.organizationId}>{item.name}</option>)}
     </select>
   </label>
   {error ? <p role="alert">{error}</p> : !contexts && <p role="status">در حال دریافت مجموعه‌ها…</p>}
   {contexts && (contextPage > 1 || contexts.hasNextPage) && <nav className="aineh-pager" aria-label="صفحات مجموعه‌ها">
     <button type="button" disabled={busy || contextPage === 1} onClick={() => setContextPage(x => x - 1)}>قبلی</button>
     <span>صفحهٔ {fa.format(contextPage)}</span>
     <button type="button" disabled={busy || !contexts.hasNextPage} onClick={() => setContextPage(x => x + 1)}>بعدی</button>
   </nav>}
   {detailError && <div role="alert" className="moon-appointments-actions">
     <span>{detailError}</span>
     <button type="button" onClick={() => setRefresh(x => x + 1)}>تلاش مجدد</button>
   </div>}
   {organization && !current && !detailError && <p role="status">در حال دریافت وضعیت مدیر…</p>}
   {current && <>
     <div className="moon-appointments-summary">
       <div><h2>{current.recordedUserId ? current.recordedUserName?.trim() || "نام مدیر در دسترس نیست" : "مدیر تعیین نشده است"}</h2>
       {current.recordedUserId && <p>{states[current.state]}</p>}</div>
       {current.recordedUserId && <button type="button" disabled={busy} onClick={() => void appoint("revoke")}>عزل مدیر</button>}
     </div>
     {candidates.length > 0 ? <div className="moon-appointments-actions">
       <label className="moon-appointments-field">{current.recordedUserId ? "مدیر جایگزین" : "مدیر جدید"}
         <select disabled={busy} value={candidate} onChange={event => setCandidate(event.target.value)}>
           <option value="">انتخاب کاربر</option>
           {candidates.map(item => <option key={item.userId} value={item.userId}>{item.displayName}</option>)}
         </select>
       </label>
       <button type="button" disabled={busy || !candidate} onClick={() => void appoint(current.state === "VACANT" ? "appoint" : "replace")}>
         {current.state === "VACANT" ? "ثبت حکم" : "جایگزینی مدیر"}
       </button>
     </div> : <p>در این صفحه کاربر واجد شرایطِ دارای نام ثبت‌شده وجود ندارد.</p>}
     {(candidatePage > 1 || current.hasNextPage) && <nav className="aineh-pager" aria-label="صفحات کاربران">
       <button type="button" disabled={busy || candidatePage === 1} onClick={() => setCandidatePage(x => x - 1)}>قبلی</button>
       <span>صفحهٔ {fa.format(candidatePage)}</span>
       <button type="button" disabled={busy || !current.hasNextPage} onClick={() => setCandidatePage(x => x + 1)}>بعدی</button>
     </nav>}
     {current.pendingOnlineSessionCleanup && <div className="moon-appointments-actions">
       <span>خروج مدیر قبلی از نشست‌های باز هنوز تأیید نشده است.</span>
       <button type="button" disabled={busy} onClick={() => void appoint("cleanup")}>بررسی دوبارهٔ خروج</button>
     </div>}
   </>}
   {message && <p role="status">{message}</p>}
 </section>;
 return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
 <main data-name="Main Content" className="aineh-review-main">
 <header className="aineh-page-header"><div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>مدیران آینه و سازمان‌ها</h1></div>
 <Link className="aineh-action" to="/panel/admin/users">بازگشت به کاربران و دسترسی‌ها</Link></header>
 {panel}</main><AdminSidebar active="users" shared/></div>;
}

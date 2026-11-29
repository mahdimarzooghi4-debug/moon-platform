import {useEffect,useRef,useState} from "react";
import {Link} from "react-router-dom";
import {AdminSidebar} from "../components/AdminSidebar";
import {getValidSession} from "../../../auth/oidc";
import "../index.css";
import "../users-flow.css";
type Context={organizationId:string;name:string;panel:"aineh"|"organization"};
type ContextPage={items:Context[];hasNextPage:boolean};
type Candidate={userId:string;displayName:string|null};
type Position={organizationId:string;panel:string;revision:number;state:string;recordedUserId:string|null;candidates:Candidate[];hasNextPage:boolean};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"")+"/api/v1/panel-access/moon/principal-appointments";
async function request(path:string,signal?:AbortSignal,body?:object){
 const session=await getValidSession();if(!session)throw Error("access");
 const response=await fetch(base+path,{signal,cache:"no-store",method:body?"POST":"GET",headers:{Authorization:"Bearer "+session.accessToken,Accept:"application/json",...(body?{"Content-Type":"application/json"}:{})},...(body?{body:JSON.stringify(body)}:{})});
 if(!response.ok)throw Error(response.status===403?"access":response.status===409?"conflict":"unavailable");
 return response.json();
}
const states:Record<string,string>={VACANT:"بدون مدیر اصلی",PENDING_ACCEPTANCE:"در انتظار پذیرش",ACCEPTED_RECORD:"سابقه پذیرش ثبت شده"};
export default function PrincipalAppointments(){
 const [contexts,setContexts]=useState<ContextPage>(),[contextPage,setContextPage]=useState(1),[organization,setOrganization]=useState(""),[candidatePage,setCandidatePage]=useState(1),[position,setPosition]=useState<Position>(),[candidate,setCandidate]=useState(""),[refresh,setRefresh]=useState(0),[error,setError]=useState(""),[detailError,setDetailError]=useState(""),[message,setMessage]=useState(""),[busy,setBusy]=useState(false);
 const pending=useRef(false);
 useEffect(()=>{const c=new AbortController();setContexts(undefined);setOrganization("");setError("");
  void request("/contexts?page="+contextPage,c.signal).then((data:ContextPage)=>{if(!c.signal.aborted)setContexts(data);}).catch(e=>{if(!c.signal.aborted)setError(e.message==="access"?"فقط مدیر اصلی پذیرفته‌شده ماه مجاز است.":"دریافت سازمان‌ها انجام نشد.");});
  return()=>c.abort();},[contextPage]);
 useEffect(()=>{const c=new AbortController();setPosition(undefined);setCandidate("");setDetailError("");
  if(organization)void request("/"+encodeURIComponent(organization)+"?page="+candidatePage,c.signal).then((data:Position)=>{if(!c.signal.aborted){if(data.organizationId!==organization||!Object.hasOwn(states,data.state))throw Error("scope");setPosition(data);}}).catch(()=>{if(!c.signal.aborted)setDetailError("دریافت وضعیت مدیر اصلی انجام نشد.");});
  return()=>c.abort();},[organization,candidatePage,refresh]);
 const current=position?.organizationId===organization?position:undefined;
 async function appoint(){
  if(pending.current||!current||current.state!=="VACANT"||!current.candidates.some(c=>c.userId===candidate))return;
  pending.current=true;setBusy(true);setMessage("");
  try{await request("/"+encodeURIComponent(organization),undefined,{targetUserId:candidate,expectedRevision:current.revision,commandId:crypto.randomUUID()});setMessage("حکم در انتظار پذیرش ثبت شد. اختیار مدیر اصلی هنوز فعال نیست.");setRefresh(x=>x+1);}
  catch(e){setMessage(e instanceof Error&&e.message==="conflict"?"وضعیت جایگاه تغییر کرده است؛ دوباره بررسی کنید.":"ثبت حکم انجام نشد؛ صلاحیت حساب و اختیار مدیر ماه باید تأیید شوند.");setRefresh(x=>x+1);}
  finally{pending.current=false;setBusy(false);}
 }
 return <div className="admin-panel-shell"><main className="admin-users-main" dir="rtl"><header className="admin-users-header"><h1>انتصاب مدیر اصلی آینه و سازمان‌ها</h1><Link className="admin-users-button" to="/panel/admin/settings/access-policy">بازگشت به سیاست دسترسی</Link></header><section className="admin-form-card"><p>فقط جایگاه خالی قابل انتصاب است. انتخاب کاربر از عضویت‌های فعال انجام می‌شود و صلاحیت حساب در Keycloak هنگام ثبت حکم بررسی می‌شود. انتصاب به معنی پذیرش یا فعال‌سازی اختیار نیست.</p>
 {error?<p role="alert">{error}</p>:!contexts?<p role="status">در حال دریافت سازمان‌ها…</p>:<><label>سازمان یا آینه<select disabled={busy} value={organization} onChange={e=>{setPosition(undefined);setCandidate("");setCandidatePage(1);setMessage("");setOrganization(e.target.value);}}><option value="">انتخاب کنید</option>{contexts.items.map(c=><option key={c.organizationId} value={c.organizationId}>{c.name}</option>)}</select></label><nav><button disabled={busy||contextPage===1} onClick={()=>setContextPage(x=>x-1)}>قبلی</button> صفحه {contextPage} <button disabled={busy||!contexts.hasNextPage} onClick={()=>setContextPage(x=>x+1)}>بعدی</button></nav></>}
 {detailError&&<p role="alert">{detailError}</p>}
 {current&&<><h2>وضعیت جایگاه: {states[current.state]}</h2><p>نسخه سابقه: {current.revision}</p>{current.recordedUserId&&<p>شناسه کاربر ثبت‌شده: <bdi>{current.recordedUserId}</bdi></p>}
 {current.state==="VACANT"&&<><label>نامزد از کاربران عضو<select disabled={busy} value={candidate} onChange={e=>setCandidate(e.target.value)}><option value="">انتخاب کاربر</option>{current.candidates.map(c=><option key={c.userId} value={c.userId}>{c.displayName??c.userId}</option>)}</select></label><nav><button disabled={busy||candidatePage===1} onClick={()=>setCandidatePage(x=>x-1)}>قبلی</button> صفحه {candidatePage} <button disabled={busy||!current.hasNextPage} onClick={()=>setCandidatePage(x=>x+1)}>بعدی</button></nav><button type="button" className="admin-users-button" disabled={busy||!candidate} onClick={()=>void appoint()}>ثبت حکم در انتظار پذیرش</button></>}</>}
 {organization&&!current&&!detailError&&<p role="status">در حال دریافت جایگاه…</p>}{message&&<p role="status">{message}</p>}
 <button type="button" disabled={busy||!organization} onClick={()=>setRefresh(x=>x+1)}>به‌روزرسانی وضعیت</button><p>انتصاب مدیر اصلی ماه توسط مالک، پذیرش با موبایل، عزل و جایگزینی همراه با کنترل نشست‌ها هنوز در این صفحه فعال نشده‌اند.</p></section></main><AdminSidebar active="settings"/></div>;
}

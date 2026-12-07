import { PersianDatePicker } from "../../../components/PersianDatePicker";
import { downloadCsv } from "../export-csv";
import {useEffect,useRef,useState,type FormEvent} from "react";
import {Link,useLocation,useParams} from "react-router-dom";
import {getValidSession} from "../../../auth/oidc";
import {AdminSidebar} from "../components/AdminSidebar";
import "../index.css";
import "../users-flow.css";
import "../../../panels/creative-house/AinehShell";
import "../../startup-panel/startup-workspace.css";
import "../dashboard-live.css";
import "./finance-workspace.css";
import "../organizations/directory-workspace.css";

const categories={
 revenues:[["MOON_REVENUE_EMDAD","دریافتی از کمیته امداد"],["MOON_REVENUE_STARTUP","دریافتی از استارتاپ"],["MOON_REVENUE_FROM_FUND","درآمد دریافتی ماه از صندوق"]],
 fund:[["FUND_CAPITAL_FROM_MOON","تأمین سرمایه توسط ماه"],["FUND_INVESTMENT","سرمایه‌گذاری"],["FUND_PRINCIPAL_RETURN","بازگشت اصل سرمایه"],["FUND_INCOME","درآمد صندوق"]]
} as const;
type Domain=keyof typeof categories;
type Submission={commandId:string;category:string;amount:string;currency:string;occurredOn:string;sourceRef:string;transactionRef:string;evidenceRef:string;description:string|null;projectId:string|null};
type Entry={id:string;submission:Submission;recordedAtUtc:string;status:string};
type Data={items:Entry[];hasNextPage:boolean;canRecord:boolean};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
async function request(path:string,body?:Submission,signal?:AbortSignal){
 const session=await getValidSession();if(!session)throw Error("access");
 const response=await fetch(base+path,{method:body?"POST":"GET",cache:"no-store",signal,
  headers:{Authorization:"Bearer "+session.accessToken,Accept:"application/json",...(body?{"Content-Type":"application/json"}:{})},
  ...(body?{body:JSON.stringify(body)}:{})});
 if(!response.ok){const data=await response.json().catch(()=>({}));throw Error(response.status===403?"access":data.code??"failed");}
 return response.json();
}
const errorText=(e:unknown)=>({
 access:"مجوز عملیات تأیید نشد.",invalid_own_finance_submission:"اطلاعات ثبت معتبر نیست.",
 document_transaction_already_submitted:"این مرجع تراکنش قبلاً ثبت شده است.",command_conflict:"درخواست با سابقه قبلی مغایرت دارد.",
 project_reference_unknown:"شناسه پروژه یافت نشد.",own_finance_history_invalid:"دریافت سوابق معتبر انجام نشد."
} as Record<string,string>)[e instanceof Error?e.message:""]??"عملیات انجام نشد. دوباره تلاش کنید.";
export default function MoonOwnFinancePage(){
 const {entryId}=useParams();
 const domain:Domain=/^\/panel\/admin\/fund(?:\/|$)/.test(useLocation().pathname)?"fund":"revenues";
 if(entryId)return <EntryDetail key={domain+":"+entryId} domain={domain} id={entryId}/>;
 return <Register key={domain} domain={domain}/>;
}
const fa=new Intl.NumberFormat("fa-IR");
const eventDate=new Intl.DateTimeFormat("fa-IR",{dateStyle:"medium",timeZone:"UTC"});
function displayAmount(amount:string,currency:string){
 const localized=amount.replace(/[0-9]/g,digit=>"۰۱۲۳۴۵۶۷۸۹"[Number(digit)]).replace(".","٫");
 return localized+" "+(currency==="IRR"?"ریال":currency);
}
function displayDate(value:string){
 const parsed=new Date(value);
 return Number.isNaN(parsed.getTime())?"ثبت نشده":eventDate.format(parsed);
}
function Register({domain}:{domain:Domain}){
 const [page,setPage]=useState(1),[attempt,setAttempt]=useState(0),[data,setData]=useState<Data>(),[error,setError]=useState("");
 const path="/api/v1/admin-panel/own-finance/"+domain;
 useEffect(()=>{
  const c=new AbortController();setData(undefined);setError("");
  void request(path+"?page="+page,undefined,c.signal).then(d=>{if(!c.signal.aborted)setData(d as Data);})
   .catch(e=>{if(!c.signal.aborted)setError(errorText(e));});return ()=>c.abort();
 },[path,page,attempt]);
 const labels=new Map<string,string>(categories[domain]);
 return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
 <main data-name="Main Content" className="aineh-review-main admin-own-finance">
 <header className="aineh-page-header"><div><p className="aineh-eyebrow">پنل مدیر ماه</p>
 <h1>{domain==="fund"?"صندوق ماه":"درآمدهای ماه"}</h1>
 <p>ثبت و پیگیری سوابق مالی مستند</p></div>
 <div className="aineh-header-actions"><button type="button" onClick={()=>setAttempt(x=>x+1)}>به‌روزرسانی</button></div></header>
 {error?<p role="alert">{error}</p>:!data?<p role="status">در حال دریافت سوابق…</p>:<>
 {data.canRecord&&<EntryForm domain={domain} path={path} onSaved={()=>{setPage(1);setAttempt(x=>x+1);}}/>}
 <section className="aineh-review-card"><div className="aineh-section-title"><h2>سوابق ثبت‌شده</h2>
 <div className="aineh-header-actions"><button type="button" disabled={!data.items.length} onClick={()=>downloadCsv("moon-"+domain+"-"+page,[
   {label:"نوع",value:item=>labels.get(item.submission.category)}, {label:"مبلغ",value:item=>item.submission.amount},
   {label:"واحد",value:item=>item.submission.currency==="IRR"?"ریال":item.submission.currency}, {label:"تاریخ رویداد",value:item=>displayDate(item.submission.occurredOn)},
   {label:"طرف یا مرجع",value:item=>item.submission.sourceRef}, {label:"شناسه تراکنش",value:item=>item.submission.transactionRef},
   {label:"وضعیت",value:item=>item.status==="submitted_unverified"?"ثبت‌شده":"وضعیت نامشخص"},
 ],data.items)}>خروجی CSV این صفحه</button></div></div>
 <div className="aineh-table-wrap moon-directory-table"><table aria-label="سوابق مالی">
 <thead><tr><th scope="col">نوع سابقه</th><th scope="col">مبلغ</th><th scope="col">تاریخ رویداد</th><th scope="col">طرف یا مرجع</th><th scope="col">وضعیت</th><th scope="col">جزئیات</th></tr></thead>
 <tbody>{data.items.length?data.items.map(({id,submission:item,status})=><tr key={id}>
   <th scope="row">{labels.get(item.category)??"نوع نامشخص"}</th>
   <td>{displayAmount(item.amount,item.currency)}</td>
   <td><time dateTime={item.occurredOn}>{displayDate(item.occurredOn)}</time></td>
   <td>{item.sourceRef}</td>
   <td><span className="aineh-status">{status==="submitted_unverified"?"ثبت‌شده":"وضعیت نامشخص"}</span></td>
   <td><Link className="aineh-action" to={"/panel/admin/"+domain+"/"+encodeURIComponent(id)}>مشاهدهٔ سابقه</Link></td>
 </tr>):<tr><td className="moon-directory-empty" colSpan={6}>هنوز سابقه‌ای ثبت نشده است.</td></tr>}</tbody>
 </table></div>
 {(page>1||data.hasNextPage)&&<nav className="aineh-pager" aria-label="صفحه‌بندی"><button disabled={page===1} onClick={()=>setPage(x=>x-1)}>قبلی</button><span> صفحه {fa.format(page)} </span><button disabled={!data.hasNextPage} onClick={()=>setPage(x=>x+1)}>بعدی</button></nav>}
 </section></>}
 </main><AdminSidebar active={domain} shared/></div>;
}
function EntryForm({domain,path,onSaved}:{domain:Domain;path:string;onSaved:()=>void}){
 const [category,setCategory]=useState<string>(categories[domain][0][0]),[busy,setBusy]=useState(false),[error,setError]=useState("");
 const [occurredOn,setOccurredOn]=useState("");
 const pending=useRef<Submission|null>(null),inFlight=useRef(false);
 const ascii=(s:string)=>s.replace(/[۰-۹]/g,c=>String(c.charCodeAt(0)-1776)).replace(/[٠-٩]/g,c=>String(c.charCodeAt(0)-1632));
 async function submit(e:FormEvent<HTMLFormElement>){
  e.preventDefault();if(inFlight.current)return;
  const form=e.currentTarget,f=new FormData(form),val=(key:string)=>String(f.get(key)??"").trim();
  const values={category,amount:ascii(val("amount")),currency:val("currency").toUpperCase(),occurredOn,
   sourceRef:val("sourceRef"),transactionRef:val("transactionRef"),evidenceRef:val("evidenceRef"),
   description:val("description")||null,projectId:val("projectId")||null};
  if(!occurredOn){setError("تاریخ واقعی رویداد را از تقویم شمسی انتخاب کنید.");return;}
  const previous=pending.current;
  const same=previous&&Object.entries(values).every(([k,v])=>previous[k as keyof Submission]===v);
  const body:Submission={...values,commandId:same&&previous?previous.commandId:crypto.randomUUID()};
  pending.current=body;inFlight.current=true;setBusy(true);setError("");
  try{const result=await request(path,body) as Entry;if(result.status!=="submitted_unverified")throw Error("failed");
   pending.current=null;form.reset();setOccurredOn("");setCategory(categories[domain][0][0]);onSaved();
  }catch(e){setError(errorText(e));}finally{inFlight.current=false;setBusy(false);}
 }
 return <form className="aineh-review-card" onSubmit={submit}><fieldset disabled={busy}><legend>ثبت سابقهٔ مالی</legend>
 <label>نوع ثبت <select value={category} onChange={e=>setCategory(e.target.value)}>{categories[domain].map(([v,l])=><option key={v} value={v}>{l}</option>)}</select></label>
 <label>مبلغ دقیق <input required name="amount" inputMode="decimal" dir="ltr" maxLength={64}/></label>
 <label>کد ارز <input required name="currency" dir="ltr" defaultValue="IRR" pattern="[A-Za-z]{3}" maxLength={3}/></label>
 <div className="moon-persian-field"><span>تاریخ واقعی رویداد (شمسی)</span><PersianDatePicker label="تاریخ واقعی رویداد" value={occurredOn} onChange={setOccurredOn} disabled={busy}/></div>
 <label>مرجع طرف / منبع <input required name="sourceRef" maxLength={200}/></label>
 <label>شناسه تراکنش یا سند <input required name="transactionRef" maxLength={200}/></label>
 <label>شناسه مستند مالی <input required name="evidenceRef" maxLength={200}/></label>
 <label>شناسه پروژه {category==="MOON_REVENUE_STARTUP"?"(الزامی)":"(اختیاری)"} <input name="projectId" dir="ltr" required={category==="MOON_REVENUE_STARTUP"} pattern="[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}"/></label>
 <label>توضیحات <textarea name="description" maxLength={2000}/></label>
 <p>شماره حساب کامل، رمز یا اطلاعات محرمانه بانکی را وارد نکنید. ثبت مستند به معنی احراز اصالت آن نیست.</p>
 <button type="submit" className="aineh-action primary">{busy?"در حال ثبت…":"ثبت سابقه"}</button></fieldset>{error&&<p role="alert">{error}</p>}</form>;
}

function EntryDetail({domain,id}:{domain:Domain;id:string}){
 const [entry,setEntry]=useState<Entry>(),[error,setError]=useState("");
 useEffect(()=>{
  const controller=new AbortController();
  void request("/api/v1/admin-panel/own-finance/"+domain+"/"+encodeURIComponent(id),undefined,controller.signal)
   .then(value=>{if(!controller.signal.aborted)setEntry(value as Entry);})
   .catch(reason=>{if(!controller.signal.aborted)setError(errorText(reason));});
  return()=>controller.abort();
 },[domain,id]);
 const submission=entry?.submission;
 const category=submission?new Map<string,string>(categories[domain]).get(submission.category):undefined;
 return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
  <main data-name="Main Content" className="aineh-review-main admin-own-finance">
   <header className="aineh-page-header"><div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>{domain==="fund"?"جزئیات سابقهٔ صندوق":"جزئیات سابقهٔ درآمد"}</h1></div><Link className="aineh-action" to={"/panel/admin/"+domain}>بازگشت به سوابق</Link></header>
   {error?<p role="alert">{error}</p>:submission?<section className="aineh-review-card">
    <h2>{category??"سابقهٔ مالی"}</h2><dl className="aineh-review-facts">
     <div><dt>مبلغ ثبت‌شده</dt><dd>{displayAmount(submission.amount,submission.currency)}</dd></div>
     <div><dt>تاریخ رویداد</dt><dd>{displayDate(submission.occurredOn)}</dd></div>
     <div><dt>طرف یا مرجع</dt><dd>{submission.sourceRef}</dd></div>
     <div><dt>شناسهٔ تراکنش</dt><dd>{submission.transactionRef}</dd></div>
     <div><dt>مرجع مستند مالی</dt><dd>{submission.evidenceRef}</dd></div>
     <div><dt>وضعیت</dt><dd>ثبت‌شده</dd></div>
    </dl>
    {submission.description&&<p>{submission.description}</p>}
    {submission.projectId&&<Link className="aineh-action" to={"/panel/admin/projects/"+encodeURIComponent(submission.projectId)}>مشاهدهٔ پروندهٔ پروژه</Link>}
   </section>:<p role="status">در حال دریافت سابقه…</p>}
  </main><AdminSidebar active={domain} shared/>
 </div>;
}

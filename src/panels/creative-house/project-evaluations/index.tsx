import {useEffect,useState} from "react";
import {Link,useParams} from "react-router-dom";
import {getValidSession,logout} from "../../../auth/oidc";
import "../index.css";
import "./live-review.css";

const root="/panel/creative-house";
const listPath=root+"/project-evaluations";
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const fa=new Intl.NumberFormat("fa-IR");
type Row={projectId:string;versionId:string;versionNumber:number;title:string;description:string;startupId:string;startupName:string;submittedAtUtc:string|null;fundingTargetMinor:number|null;fundingTargetCurrency:string|null;status:string};
type Page={items:Row[];total:number;page:number;pageSize:number};
type Review={projectId:string;startupOrganizationId:string;projectStatus:string;candidates:{organizationId:string;name:string}[];legacyEvidence:{hasCommitments:boolean;hasPaymentRecords:boolean;hasVerifiedStateOrTimestamp:boolean;hasReconciledStateOrTimestamp:boolean};assignmentEnabled:boolean;recordedAssociation:{associationId:string;registeredOrganizationId:string;reviewedVersionNumber:number}|null;currentVersion:{versionId:string;versionNumber:number;isLocked:boolean}|null;assignmentBlockers:string[]};
async function read<T>(path:string,signal:AbortSignal):Promise<T>{
  const session=await getValidSession();
  if(!session)throw new Error("missing_session");
  const response=await fetch(base+path,{signal,cache:"no-store",headers:{Authorization:"Bearer "+session.accessToken}});
  if(!response.ok)throw new Error("review_unavailable");
  return response.json() as Promise<T>;
}
function amount(row:Row){
  if(row.fundingTargetMinor===null||!row.fundingTargetCurrency||!Number.isSafeInteger(row.fundingTargetMinor))return "ناموجود";
  return fa.format(row.fundingTargetMinor)+" "+row.fundingTargetCurrency+" (واحد ثبت‌شده)";
}
const navigation=[["","داشبورد"],["/startup-evaluations","ارزیابی استارتاپ‌ها"],["/project-evaluations","ارزیابی پروژه‌ها"],["/milestone-evaluations","ارزیابی مراحل پروژه"],["/reports","گزارش‌ها"],["/evaluation-history","سوابق ارزیابی"],["/settings","تنظیمات"]] as const;
export default function AyenehProjectEvaluations(){
  const {projectId}=useParams();
  return <div className="creative-house-dashboard aineh-live-review" dir="rtl">
    <main data-name="Main Content" className="aineh-review-main">
      <header><h1>ارزیابی پروژه‌ها</h1><p>پرونده‌های واقعی ارسال‌شده و نسخه قفل‌شده پروژه</p></header>
      {projectId?<Detail key={projectId} id={projectId}/>:<Queue/>}
    </main>
    <aside data-name="colored-sidebar" className="aineh-review-sidebar">
      <Link to={root} data-name="brand-logo" className="aineh-review-brand"><img src="/assets/creative-house/project-evaluations/logo.png" alt="سامانه ماه"/></Link>
      <div data-name="panel-identity"><p>خانه خلاق و نوآوری آینه</p></div>
      <nav>{navigation.map(([path,label])=><Link key={path} to={root+path} aria-current={path==="/project-evaluations"?"page":undefined}>{label}</Link>)}</nav>
      <button type="button" onClick={logout}>خروج از سیستم</button>
    </aside>
  </div>;
}
function Queue(){
  const [input,setInput]=useState("");
  const [q,setQ]=useState("");
  const [page,setPage]=useState(1);
  const [result,setResult]=useState<Page|null>(null);
  const [error,setError]=useState(false);
  useEffect(()=>{
    const controller=new AbortController();
    setResult(null);setError(false);
    read<Page>("/api/v1/creative-house/project-review-queue?"+new URLSearchParams({page:String(page),q}),controller.signal)
      .then(x=>{if(!controller.signal.aborted)setResult(x);}).catch(()=>{if(!controller.signal.aborted)setError(true);});
    return ()=>controller.abort();
  },[page,q]);
  return <section className="aineh-review-card">
    <form onSubmit={e=>{e.preventDefault();setPage(1);setQ(input.trim());}}><label>جست‌وجوی پروژه یا استارتاپ<input maxLength={200} value={input} onChange={e=>setInput(e.target.value)}/></label><button type="submit">جست‌وجو</button><button type="button" onClick={()=>{setInput("");setQ("");setPage(1);}}>پاک کردن</button></form>
    <h2>پرونده‌های منتظر بررسی: {result?fa.format(result.total):"ناموجود"}</h2>
    {error?<p role="alert">دریافت اطلاعات انجام نشد. هیچ پرونده نمونه‌ای نمایش داده نمی‌شود.</p>:!result?<p role="status">در حال دریافت…</p>:result.items.length===0?<p>پرونده‌ای در این فهرست یافت نشد.</p>:<div className="overflow-x-auto"><table><thead><tr><th>پروژه</th><th>استارتاپ</th><th>هدف مالی ثبت‌شده</th><th>تاریخ ارسال</th><th>پرونده</th></tr></thead><tbody>{result.items.map(row=><tr key={row.projectId}><td>{row.title}</td><td>{row.startupName}</td><td>{amount(row)}</td><td>{row.submittedAtUtc?new Date(row.submittedAtUtc).toLocaleString("fa-IR"):"ناموجود"}</td><td><Link to={listPath+"/"+row.projectId}>مشاهده</Link></td></tr>)}</tbody></table></div>}
    {result&&<nav aria-label="صفحه‌بندی">{page>1&&<button onClick={()=>setPage(x=>x-1)}>قبلی</button>}{page*result.pageSize<result.total&&<button onClick={()=>setPage(x=>x+1)}>بعدی</button>}</nav>}
  </section>;
}
const assignmentBlockerLabels=new Map([
  ["principal_authority_contract_pending","قرارداد احراز اختیار مدیر اصلی آینه تکمیل نشده است."],
  ["assignment_transition_contract_pending","زمان و شرایط مجاز ثبت انتساب تعیین نشده است."],
  ["historical_participation_assessment_pending","ارزیابی معتبر سوابق مشارکت مالی تکمیل نشده است."],
  ["current_submitted_version_not_available","نسخه جاری ارسال‌شده و قفل‌شده در دسترس نیست."],
  ["existing_immutable_association","رکورد انتساب غیرقابل‌تغییر موجود است."],
  ["legacy_financial_evidence_present","شواهد مالی قدیمی نیازمند بررسی مستقل است."]
]);
function Detail({id}:{id:string}){
  const [row,setRow]=useState<Row|null>(null);
  const [review,setReview]=useState<Review|null>(null);
  const [error,setError]=useState(false);
  useEffect(()=>{
    const controller=new AbortController();
    (async()=>{
      const page=await read<Page>("/api/v1/creative-house/project-review-queue?projectId="+encodeURIComponent(id),controller.signal);
      if(page.items.length!==1)throw new Error("not_in_queue");
      const detail=await read<Review>("/api/v1/creative-house/project-organization-review/"+encodeURIComponent(id),controller.signal);
      const queued=page.items[0];
      if(queued.projectId!==id||detail.projectId!==id||detail.startupOrganizationId!==queued.startupId||detail.projectStatus!=="submitted"
        ||detail.currentVersion?.versionId!==queued.versionId||detail.currentVersion.versionNumber!==queued.versionNumber
        ||detail.currentVersion.isLocked!==true||detail.assignmentEnabled!==false||!Array.isArray(detail.assignmentBlockers))throw new Error("stale");
      if(!controller.signal.aborted){setRow(page.items[0]);setReview(detail);}
    })().catch(()=>{if(!controller.signal.aborted)setError(true);});
    return ()=>controller.abort();
  },[id]);
  return <section className="aineh-review-card"><Link to={listPath}>بازگشت به فهرست</Link>
    {error?<p role="alert">پرونده در صف بررسی یافت نشد یا دریافت اطلاعات ناموفق بود.</p>:!row||!review?<p role="status">در حال دریافت پرونده…</p>:<>
      <h2>{row.title}</h2><p>استارتاپ: {row.startupName}</p><p>نسخه ثبت‌شده: {fa.format(row.versionNumber)} / <bdi>{row.versionId}</bdi></p><p>هدف مالی: {amount(row)}</p><p className="whitespace-pre-wrap break-words">{row.description}</p>
      <h2>سازمان‌های ثبت‌شده قابل بررسی</h2>{review.candidates.length===0?<p>موردی ثبت نشده است.</p>:<ul>{review.candidates.map(x=><li key={x.organizationId}>{x.name}</li>)}</ul>}
      <h2>انتساب ثبت‌شده سازمان</h2>{review.recordedAssociation?<dl><dt>سازمان</dt><dd>{review.candidates.find(x=>x.organizationId===review.recordedAssociation!.registeredOrganizationId)?.name??review.recordedAssociation.registeredOrganizationId}</dd><dt>نسخه مبنای انتساب</dt><dd>{fa.format(review.recordedAssociation.reviewedVersionNumber)}</dd><dt>شناسه انتساب</dt><dd><bdi>{review.recordedAssociation.associationId}</bdi></dd></dl>:<p>رکورد انتساب یافت نشد؛ وضعیت تاریخی نامعلوم است.</p>}
      <h2>سوابق ثبت‌شده مالی (صرفاً شواهد)</h2><dl>{[["تعهد مشارکت",review.legacyEvidence.hasCommitments],["رکورد پرداخت",review.legacyEvidence.hasPaymentRecords],["نشانه تأیید",review.legacyEvidence.hasVerifiedStateOrTimestamp],["نشانه تسویه",review.legacyEvidence.hasReconciledStateOrTimestamp]].map(([label,value])=><div key={String(label)}><dt>{label}</dt><dd>{value?"وجود دارد":"در داده فعلی یافت نشد"}</dd></div>)}</dl>
      <h2>موانع فعال‌سازی انتساب</h2><ul>{review.assignmentBlockers.map(code=><li key={code}>{assignmentBlockerLabels.get(code)??"شرط فنی نامشخص؛ عملیات غیرفعال است"}</li>)}</ul>
      <p>انتساب سازمان، تأیید و انتشار در این صفحه هنوز فعال نیست. نبود رکورد مالی به معنی مجاز بودن انتساب نیست.</p>
    </>}
  </section>;
}

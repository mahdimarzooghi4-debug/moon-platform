import {useEffect,useState} from "react";
import {Link,useNavigate,useParams,useSearchParams} from "react-router-dom";
import { ProjectLifecycle } from "../../../components/ProjectLifecycle";
import {VerifiedProjectCover} from "../../../components/VerifiedProjectCover";
import {ProjectPrivateDocumentDownload} from "../../../components/ProjectPrivateDocumentDownload";
import {getValidSession} from "../../../auth/oidc";
import {AinehShell,AinehNotice,AinehIcon,Metric,errorMessage} from "../AinehShell";
import {AccessIssue} from "../ProjectWorkspaces";
import "./project-review.css";
import "../index.css";
import "./live-review.css";

const root="/panel/creative-house";
const listPath=root+"/project-evaluations";
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const fa=new Intl.NumberFormat("fa-IR");
const persianDigits = "۰۱۲۳۴۵۶۷۸۹";
type Row={projectId:string;versionId:string;versionNumber:number;title:string;description:string;startupId:string;startupName:string;submittedAtUtc:string|null;fundingTargetMinor:number|null;fundingTargetCurrency:string|null;status:string};
type Page={items:Row[];total:number;page:number;pageSize:number};
type PlanField={label:string;value:string|null};
type PlanRow={number:number;fields:PlanField[]};
type SubmittedPlan={versionId:string;versionNumber:number;structurallyComplete:boolean;validationMessage:string|null;planDigest:string|null;sections:{title:string;fields:PlanField[];rows:PlanRow[]}[]};
type Review={actions?:{canApprove:boolean;canReject:boolean}|null;projectId:string;startupOrganizationId:string;projectStatus:string;candidates:{organizationId:string;name:string}[];legacyEvidence:{hasCommitments:boolean;hasPaymentRecords:boolean;hasVerifiedStateOrTimestamp:boolean;hasReconciledStateOrTimestamp:boolean};assignmentEnabled:boolean;recordedAssociation:{associationId:string;registeredOrganizationId:string;reviewedVersionNumber:number}|null;currentVersion:{versionId:string;versionNumber:number;isLocked:boolean;coverImageDigest?:string|null;privateDocumentDigest?:string|null}|null;assignmentBlockers:string[];submittedPlan:SubmittedPlan|null;decisionAdmission:{approvalEnabled:boolean;publicationEnabled:boolean;associationMatchesVersion:boolean;blockers:string[]}};
class ReadError extends Error {constructor(readonly status:number){super(errorMessage(status));}}
async function read<T>(path:string,signal:AbortSignal):Promise<T>{
  const session=await getValidSession();
  if(!session)throw new ReadError(401);
  const response=await fetch(base+path,{signal,cache:"no-store",headers:{Authorization:"Bearer "+session.accessToken}});
  if(!response.ok)throw new ReadError(response.status);
  return response.json() as Promise<T>;
}
function amount(row:Row){
  if(row.fundingTargetMinor===null||!row.fundingTargetCurrency||!Number.isSafeInteger(row.fundingTargetMinor))return "ناموجود";
  if(row.fundingTargetCurrency==="IRR") return fa.format(row.fundingTargetMinor/10)+" تومان";
  return fa.format(row.fundingTargetMinor)+" "+row.fundingTargetCurrency;
}
export default function AyenehProjectEvaluations(){
 const {projectId}=useParams();
 const [search]=useSearchParams();
 const followup=search.get("view")==="followup";
 const list=listPath+(followup?"?view=followup":"");
 return <AinehShell title={projectId?"بررسی پرونده پروژه":"ارزیابی پروژه‌ها"} subtitle={followup?"پیگیری وضعیت واقعی و گزارش‌های هر پروژه":"پرونده‌های ارسال‌شده، طرح اجرایی و مالی و تصمیم نهایی"} actions={projectId?<Link className="aineh-action" to={list}>بازگشت به فهرست</Link>:undefined}>
 {projectId?followup?<section className="aineh-review-card aineh-lifecycle-workspace"><ProjectLifecycle key={projectId} projectId={projectId} panel="aineh"/></section>:<Detail key={projectId} id={projectId}/>:<>
 <nav className="aineh-review-tabs" aria-label="نمای پروژه‌ها"><Link to={listPath} aria-current={!followup?"page":undefined}><AinehIcon name="nav-projects"/>صف بررسی اولیه</Link><Link to={listPath+"?view=followup"} aria-current={followup?"page":undefined}><AinehIcon name="nav-history"/>پیگیری پروژه‌های بررسی‌شده</Link></nav>
 {followup?<FollowupQueue/>:<Queue/>}</>}
 </AinehShell>;
}
type FollowupPage = { items: { projectId: string; title: string; startupName: string }[]; hasNextPage: boolean };
function FollowupQueue(){
 const [page,setPage]=useState(1);
 const [revision,setRevision]=useState(0);
 const [result,setResult]=useState<FollowupPage>();
 const [failure,setFailure]=useState<Error>();
 const retry=()=>setRevision(x=>x+1);
 useEffect(()=>{const controller=new AbortController();setResult(undefined);setFailure(undefined);
 void read<FollowupPage>("/api/v1/creative-house/project-followup?page="+page,controller.signal).then(value=>{if(!controller.signal.aborted)setResult(value);}).catch(e=>{if(!controller.signal.aborted)setFailure(e instanceof Error?e:Error("دریافت اطلاعات انجام نشد."));});
 return()=>controller.abort();},[page,revision]);
 return <section className="aineh-review-card"><div className="aineh-review-heading"><h2>پیگیری پروژه‌های بررسی‌شده</h2><button type="button" onClick={retry}>به‌روزرسانی</button></div>
 {failure instanceof ReadError&&failure.status===403?<AccessIssue retry={retry}/>:failure?<AinehNotice message={failure.message} retry={retry}/>:!result?<p role="status">در حال دریافت پروژه‌ها…</p>:!result.items.length?<div className="aineh-project-empty"><AinehIcon name="nav-projects"/>پروژه‌ای در این فهرست وجود ندارد.</div>:<div className="aineh-project-table"><table><thead><tr><th>پروژه</th><th>استارتاپ</th><th>پرونده</th></tr></thead><tbody>{result.items.map(row=><tr key={row.projectId}><td><strong>{row.title}</strong></td><td>{row.startupName}</td><td><Link className="aineh-review-open" to={listPath+"/"+row.projectId+"?view=followup"}>مشاهده پرونده</Link></td></tr>)}</tbody></table></div>}
 <nav className="aineh-pager" aria-label="صفحه‌بندی پیگیری"><button type="button" disabled={!result||page===1} onClick={()=>setPage(x=>x-1)}>قبلی</button><span>صفحه {fa.format(page)}</span><button type="button" disabled={!result?.hasNextPage} onClick={()=>setPage(x=>x+1)}>بعدی</button></nav>
 </section>;
}
function Queue(){
 const [input,setInput]=useState("");
 const [q,setQ]=useState("");
 const [page,setPage]=useState(1);
 const [revision,setRevision]=useState(0);
 const [result,setResult]=useState<Page|null>(null);
 const [failure,setFailure]=useState<Error>();
 const retry=()=>setRevision(x=>x+1);
 useEffect(()=>{const controller=new AbortController();setResult(null);setFailure(undefined);
 read<Page>("/api/v1/creative-house/project-review-queue?"+new URLSearchParams({page:String(page),q}),controller.signal).then(x=>{if(!controller.signal.aborted)setResult(x);}).catch(e=>{if(!controller.signal.aborted)setFailure(e instanceof Error?e:Error("دریافت اطلاعات انجام نشد."));});return()=>controller.abort();},[page,q,revision]);
 return <>
 <section className="aineh-metrics aineh-project-metrics"><Metric label={q?"نتایج جست‌وجو":"پرونده‌های منتظر بررسی"} value={result?.total??null} icon="kpi-projects" tone="gold" restricted={failure instanceof ReadError&&failure.status===403} loading={!result&&!failure}/><Metric label="پرونده‌های این صفحه" value={result?.items.length??null} icon="kpi-projects" restricted={failure instanceof ReadError&&failure.status===403} loading={!result&&!failure}/></section>
 <section className="aineh-review-card"><div className="aineh-review-heading"><div><h2>پرونده‌های پروژه</h2><p className="aineh-muted">نسخه ارسال‌شده و قفل‌شده هر طرح را بررسی کنید.</p></div><button type="button" onClick={retry}>به‌روزرسانی</button></div>
 <form className="aineh-review-search" onSubmit={e=>{e.preventDefault();setPage(1);setQ(input.trim());}}><label>جست‌وجوی پروژه یا استارتاپ<input maxLength={200} value={input} onChange={e=>setInput(e.target.value)} placeholder="نام پروژه یا استارتاپ"/></label><button type="submit">جست‌وجو</button><button type="button" onClick={()=>{setInput("");setQ("");setPage(1);}}>پاک کردن</button></form>
 {failure instanceof ReadError&&failure.status===403?<AccessIssue retry={retry}/>:failure?<AinehNotice message={failure.message} retry={retry}/>:!result?<p role="status">در حال دریافت…</p>:!result.items.length?<div className="aineh-project-empty"><AinehIcon name="nav-projects"/><strong>پرونده‌ای در این فهرست یافت نشد.</strong><p className="aineh-muted">طرح‌های ارسال‌شده مطابق شرایط جست‌وجو اینجا نمایش داده می‌شوند.</p></div>:<div className="aineh-project-table"><table><thead><tr><th>پروژه</th><th>استارتاپ</th><th>هدف مالی ثبت‌شده</th><th>تاریخ ارسال</th><th>نسخه</th><th>پرونده</th></tr></thead><tbody>{result.items.map(row=><tr key={row.projectId}><td><strong>{row.title}</strong></td><td>{row.startupName}</td><td>{amount(row)}</td><td>{row.submittedAtUtc?new Date(row.submittedAtUtc).toLocaleString("fa-IR"):"ناموجود"}</td><td>{fa.format(row.versionNumber)}</td><td><Link className="aineh-review-open" to={listPath+"/"+row.projectId}>مشاهده پرونده</Link></td></tr>)}</tbody></table></div>}
 <nav className="aineh-pager" aria-label="صفحه‌بندی"><button type="button" disabled={!result||page===1} onClick={()=>setPage(x=>x-1)}>قبلی</button><span>صفحه {fa.format(page)}</span><button type="button" disabled={!result||page*result.pageSize>=result.total} onClick={()=>setPage(x=>x+1)}>بعدی</button></nav>
 </section></>;
}
function PlanFields({fields}:{fields:PlanField[]}){
  return <dl className="aineh-plan-fields">{fields.map(field=><div key={field.label}><dt>{field.label}</dt><dd>{field.value?.replace(/[0-9٠-٩]/g, digit => persianDigits[digit.charCodeAt(0)-(digit <= "9" ? 48 : 1632)])??"ثبت نشده"}</dd></div>)}</dl>;
}
function PlanReview({plan}:{plan:SubmittedPlan}){
  return <section className="aineh-plan" aria-label="طرح اجرایی و مالی نسخه ارسالی">
    <h2>طرح اجرایی و مالی نسخه ارسالی</h2>
    {!plan.structurallyComplete?<p role="alert">ساختار طرح برای بررسی کامل قابل استفاده نیست. {plan.validationMessage??"اطلاعات کافی موجود نیست."}</p>:<>
      <p>ساختار طرح ثبت شده است؛ این وضعیت به معنی تأیید محتوا، بودجه یا شرایط پرداخت نیست.</p>
      {plan.sections.map(section=><section className="aineh-plan-section" key={section.title}>
        <h3>{section.title}</h3>
        {section.fields.length>0&&<PlanFields fields={section.fields}/>}
        {section.rows.map(row=><section className="aineh-plan-row" key={row.number}>
          <h4>ردیف {fa.format(row.number)}</h4><PlanFields fields={row.fields}/>
        </section>)}
        {section.fields.length===0&&section.rows.length===0&&<p>اطلاعاتی ثبت نشده است.</p>}
      </section>)}
      <p>تمام زمان‌ها و مبالغ، اطلاعات پیشنهادی همان نسخه هستند؛ تاریخ رسمی شروع و شواهد دریافت یا پرداخت واقعی مستقل‌اند.</p>
    </>}
  </section>;
}
function DecisionForm({ id, review }: { id: string; review: Review }) {
  const navigate = useNavigate();
  const [decision, setDecision] = useState("");
  const [uncertain,setUncertain]=useState(false);
  const [organization, setOrganization] = useState("");
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const plan = review.submittedPlan;
  if (!review.actions || !plan?.planDigest) return null;

  return <form className="aineh-review-decision" onSubmit={async event => {
    event.preventDefault();
    if (busy||uncertain||!(decision==="APPROVE"&&review.actions?.canApprove&&review.candidates.some(x=>x.organizationId===organization)||decision==="REJECT"&&review.actions?.canReject&&reason.trim())) return;
    setBusy(true);
    setMessage("");
    try {
      const session = await getValidSession();
      if (!session) throw new Error("access");
      const approve = decision === "APPROVE";
      const response = await fetch(base+"/api/v1/creative-house/project-organization-review/"+encodeURIComponent(id)+"/decision", {
        method: "POST", cache: "no-store",
        headers: { "Content-Type": "application/json", Authorization: "Bearer "+session.accessToken },
        body: JSON.stringify({
          versionId: plan.versionId, planDigest: plan.planDigest, decision, commandId: crypto.randomUUID(),
          receivingOrganizationId: approve ? organization : null,
          rejectionReason: approve ? null : reason.trim(),
        }),
      });
      if (response.status === 403) throw new Error("access");
      if (response.status === 503) throw new Error("decision_evidence_unavailable");
      if(response.status>=500){setUncertain(true);throw new Error("uncertain");}
      if (!response.ok) {
        const error = await response.json() as { code?: string };
        throw new Error(error.code ?? "failed");
      }
      const recorded=await response.json() as {code?:string;status?:string};
      if(recorded.code!=="applied"||recorded.status!==(approve?"approved":"rejected")){setUncertain(true);throw new Error("uncertain");}
      navigate(listPath+"/"+id+"?view=followup", { replace: true });
    } catch (error) {
      const messages: Record<string, string> = {
        uncertain:"نتیجه قطعی ثبت تصمیم دریافت نشد؛ قبل از هر اقدام مجدد پرونده را دوباره بررسی کنید.",
        access: "اختیار ثبت تصمیم تأیید نشد.",
        decision_evidence_unavailable: "منبع شواهد مالی پروژه در دسترس نیست.",
        historical_participation_not_verified: "وضعیت مشارکت‌های مالی پیشین پروژه تأیید نشده است.",
        project_version_changed: "نسخهٔ ارسالی پروژه تغییر کرده است.",
        receiving_organization_invalid: "سازمان دریافت‌کننده دیگر واجد شرایط نیست.",
        project_not_submitted: "پروژه دیگر در صف بررسی اولیه نیست.",
      };
      if(error instanceof TypeError||error instanceof SyntaxError)setUncertain(true);
      setMessage(messages[error instanceof Error ? error.message : ""] ?? "نتیجه ثبت تصمیم تأیید نشد؛ وضعیت پرونده را بررسی کنید.");
    } finally {
      setBusy(false);
    }
  }}>
    <h2>تصمیم آینه</h2>
    {!review.actions.canApprove && <p id="project-approval-unavailable" className="aineh-review-decision-note">
      {review.candidates.length ? "این حساب اختیار تأیید پروژه را ندارد." : "تأیید پس از فعال‌سازی سازمان دریافت‌کننده توسط مدیر ماه ممکن است."}
    </p>}
    {decision === "" ? <div className="aineh-review-decision-actions">
      <button className="aineh-action primary" type="button" disabled={busy||uncertain||!review.actions.canApprove}
        aria-describedby={review.actions.canApprove ? undefined : "project-approval-unavailable"} onClick={()=>setDecision("APPROVE")}>تأیید پروژه</button>
      {review.actions.canReject && <button className="aineh-action" type="button" disabled={busy||uncertain} onClick={()=>setDecision("REJECT")}>رد پروژه</button>}
    </div> : <div className="aineh-review-decision-fields" key={decision}>
      {decision === "APPROVE" ? <>
        <label>سازمان دریافت‌کننده
          <select required value={organization} disabled={busy||uncertain} onChange={event => setOrganization(event.target.value)}>
            <option value="">انتخاب سازمان</option>
            {review.candidates.map(candidate => <option key={candidate.organizationId} value={candidate.organizationId}>{candidate.name}</option>)}
          </select>
        </label>
        <p className="aineh-review-decision-note">با ثبت تأیید، پروژه برای انتشار در سایت ماه در صف قرار می‌گیرد.</p>
      </> : <label>دلیل رد پروژه
        <textarea required rows={3} maxLength={4000} disabled={busy||uncertain} value={reason} onChange={event => setReason(event.target.value)} />
      </label>}
      <div className="aineh-review-decision-actions">
        <button className="aineh-action primary" type="submit" disabled={busy||uncertain||(decision==="APPROVE"?!organization:!reason.trim())}>
          {busy ? "در حال ثبت…" : decision === "APPROVE" ? "ثبت تأیید و ارسال برای انتشار" : "ثبت رد پروژه"}
        </button>
        <button className="aineh-action" type="button" disabled={busy||uncertain} onClick={()=>{setDecision("");setMessage("");}}>بازگشت</button>
      </div>
    </div>}
    {uncertain&&<Link to={listPath+"?view=followup"}>بررسی وضعیت ثبت‌شده در فهرست پیگیری</Link>}
    {message && <p role="alert">{message}</p>}
  </form>;
}

function Detail({id}:{id:string}){
  const [row,setRow]=useState<Row|null>(null);
  const [review,setReview]=useState<Review|null>(null);
  const [error,setError]=useState<Error>();
  const [revision,setRevision]=useState(0);
  const retry=()=>setRevision(x=>x+1);
  useEffect(()=>{
    const controller=new AbortController();setRow(null);setReview(null);setError(undefined);
    (async()=>{
      const page=await read<Page>("/api/v1/creative-house/project-review-queue?projectId="+encodeURIComponent(id),controller.signal);
      if(page.items.length!==1)throw new Error("not_in_queue");
      const detail=await read<Review>("/api/v1/creative-house/project-organization-review/"+encodeURIComponent(id),controller.signal);
      const queued=page.items[0];
      if(queued.projectId!==id||detail.projectId!==id||detail.startupOrganizationId!==queued.startupId||detail.projectStatus!=="submitted"
        ||detail.currentVersion?.versionId!==queued.versionId||detail.currentVersion.versionNumber!==queued.versionNumber
        ||detail.currentVersion.isLocked!==true||detail.assignmentEnabled!==false||!Array.isArray(detail.assignmentBlockers)
        ||!detail.submittedPlan||detail.submittedPlan.versionId!==queued.versionId||detail.submittedPlan.versionNumber!==queued.versionNumber
        ||!Array.isArray(detail.submittedPlan.sections)
        ||(detail.submittedPlan.structurallyComplete&&!/^[0-9a-f]{64}$/.test(detail.submittedPlan.planDigest??""))
        ||!detail.decisionAdmission||detail.decisionAdmission.approvalEnabled!==false
        ||detail.decisionAdmission.publicationEnabled!==false||!Array.isArray(detail.decisionAdmission.blockers))throw new Error("stale");
      if(!controller.signal.aborted){setRow(page.items[0]);setReview(detail);}
    })().catch((e:unknown)=>{if(!controller.signal.aborted)setError(e instanceof Error?e:Error("دریافت پرونده ناموفق بود."));});
    return ()=>controller.abort();
  },[id,revision]);
  return <section className="aineh-review-card aineh-review-dossier">
    {error instanceof ReadError&&error.status===403?<AccessIssue retry={retry}/>:error?<AinehNotice message="پرونده در صف بررسی یافت نشد یا دریافت اطلاعات ناموفق بود." retry={retry}/>:!row||!review?<p role="status">در حال دریافت پرونده…</p>:<>
      <div className="aineh-review-hero"><span><AinehIcon name="kpi-projects"/></span><div><p className="aineh-muted">{row.startupName}</p><h2>{row.title}</h2></div><span className="aineh-status">در انتظار بررسی</span></div><div className="aineh-review-facts"><div><small>هدف مالی ثبت‌شده</small><strong>{amount(row)}</strong></div></div><section className="aineh-plan-section"><h3>شرح طرح</h3><p className="whitespace-pre-wrap break-words">{row.description}</p></section>
      {review.currentVersion?.coverImageDigest&&<section className="aineh-plan-section"><h3>تصویر اصلی نسخه ارسالی</h3><VerifiedProjectCover projectId={id} versionId={review.currentVersion.versionId} digest={review.currentVersion.coverImageDigest} panel="aineh"/></section>}
      {review.currentVersion?.privateDocumentDigest && <section className="aineh-plan-section">
        <h3>مستندات خصوصی نسخه ارسالی</h3>
        <ProjectPrivateDocumentDownload key={review.currentVersion.versionId} projectId={id} versionId={review.currentVersion.versionId} digest={review.currentVersion.privateDocumentDigest} panel="aineh" />
      </section>}
      {review.submittedPlan&&<PlanReview plan={review.submittedPlan}/>}
      <section className="aineh-plan-section">
        {review.actions ? <DecisionForm id={id} review={review} /> : <>
          <h2>تصمیم آینه</h2>
          <p>ثبت تصمیم برای این پرونده در دسترس نیست. سطح دسترسی کاربر و وضعیت نسخه ارسالی باید بررسی شود.</p>
          {!review.candidates.length && <p>برای تأیید پروژه، مدیر ماه باید ابتدا یک سازمان دریافت‌کنندهٔ فعال تعریف کند.</p>}
        </>}
      </section>
    </>}
  </section>;
}

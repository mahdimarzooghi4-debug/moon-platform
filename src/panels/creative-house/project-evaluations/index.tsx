import {useEffect,useState} from "react";
import {Link,useLocation,useNavigate,useParams,useSearchParams} from "react-router-dom";
import { ProjectLifecycle } from "../../../components/ProjectLifecycle";
import {getValidSession,logout} from "../../../auth/oidc";
import "../index.css";
import "./live-review.css";

const root="/panel/creative-house";
const listPath=root+"/project-evaluations";
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const fa=new Intl.NumberFormat("fa-IR");
type Row={projectId:string;versionId:string;versionNumber:number;title:string;description:string;startupId:string;startupName:string;submittedAtUtc:string|null;fundingTargetMinor:number|null;fundingTargetCurrency:string|null;status:string};
type Page={items:Row[];total:number;page:number;pageSize:number};
type PlanField={label:string;value:string|null};
type PlanRow={number:number;fields:PlanField[]};
type SubmittedPlan={versionId:string;versionNumber:number;structurallyComplete:boolean;validationMessage:string|null;planDigest:string|null;sections:{title:string;fields:PlanField[];rows:PlanRow[]}[]};
type Review={actions?:{canApprove:boolean;canReject:boolean}|null;projectId:string;startupOrganizationId:string;projectStatus:string;candidates:{organizationId:string;name:string}[];legacyEvidence:{hasCommitments:boolean;hasPaymentRecords:boolean;hasVerifiedStateOrTimestamp:boolean;hasReconciledStateOrTimestamp:boolean};assignmentEnabled:boolean;recordedAssociation:{associationId:string;registeredOrganizationId:string;reviewedVersionNumber:number}|null;currentVersion:{versionId:string;versionNumber:number;isLocked:boolean}|null;assignmentBlockers:string[];submittedPlan:SubmittedPlan|null;decisionAdmission:{approvalEnabled:boolean;publicationEnabled:boolean;associationMatchesVersion:boolean;blockers:string[]}};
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
  const [search] = useSearchParams();
  const pathname=useLocation().pathname;
  const section=pathname===root+"/milestone-evaluations"?"milestone-evaluations":pathname===root+"/reports"?"reports":pathname===root+"/evaluation-history"?"evaluation-history":"project-evaluations";
  const followup = section!=="project-evaluations"||search.get("view") === "followup";
  return <div className="creative-house-dashboard aineh-live-review" dir="rtl">
    <main data-name="Main Content" className="aineh-review-main">
      <header><h1>{navigation.find(([path])=>path==="/"+section)?.[1]??"ارزیابی پروژه‌ها"}</h1><p>{followup?"پیگیری وضعیت واقعی و گزارش‌های هر پروژه":"پرونده‌های واقعی ارسال‌شده و نسخه قفل‌شده پروژه"}</p></header>
      {projectId
        ? followup
          ? <section className="aineh-review-card"><Link to={listPath+"?view=followup"}>بازگشت به پیگیری پروژه‌ها</Link>
              <ProjectLifecycle key={projectId} projectId={projectId} panel="aineh" /></section>
          : <Detail key={projectId} id={projectId}/>
        : <><nav aria-label="نمای پروژه‌ها">
            <Link to={listPath} aria-current={!followup ? "page" : undefined}>صف بررسی اولیه</Link>{" · "}
            <Link to={listPath+"?view=followup"} aria-current={followup ? "page" : undefined}>پیگیری پروژه‌های بررسی‌شده</Link>
          </nav>{followup ? <FollowupQueue /> : <Queue />}</>}
    </main>
    <aside data-name="colored-sidebar" className="aineh-review-sidebar">
      <Link to={root} data-name="brand-logo" className="aineh-review-brand"><img src="/assets/creative-house/project-evaluations/logo.png" alt="سامانه ماه"/></Link>
      <div data-name="panel-identity"><p>خانه خلاق و نوآوری آینه</p></div>
      <nav>{navigation.map(([path,label])=><Link key={path} to={root+path} aria-current={path==="/"+section?"page":undefined}>{label}</Link>)}</nav>
      <button type="button" onClick={logout}>خروج از سیستم</button>
    </aside>
  </div>;
}
type FollowupPage = { items: { projectId: string; title: string; startupName: string }[]; hasNextPage: boolean };
function FollowupQueue() {
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<FollowupPage>();
  const [error, setError] = useState(false);
  useEffect(() => {
    const controller = new AbortController();
    setResult(undefined);
    setError(false);
    void read<FollowupPage>("/api/v1/creative-house/project-followup?page="+page, controller.signal)
      .then(value => { if (!controller.signal.aborted) setResult(value); })
      .catch(() => { if (!controller.signal.aborted) setError(true); });
    return () => controller.abort();
  }, [page]);
  return <section className="aineh-review-card">
    <h2>پیگیری پروژه‌های بررسی‌شده</h2>
    {error ? <p role="alert">دریافت فهرست پروژه‌ها انجام نشد.</p>
      : !result ? <p role="status">در حال دریافت پروژه‌ها…</p>
      : !result.items.length ? <p>پروژه‌ای در این فهرست وجود ندارد.</p>
      : <ul>{result.items.map(row => <li key={row.projectId}>
          <Link to={listPath+"/"+row.projectId+"?view=followup"}>{row.title}</Link> · {row.startupName}
        </li>)}</ul>}
    {(page > 1 || result?.hasNextPage) && <nav aria-label="صفحه‌بندی پیگیری">
      <button type="button" disabled={page === 1} onClick={() => setPage(value => value - 1)}>صفحهٔ قبل</button>
      <button type="button" disabled={!result?.hasNextPage} onClick={() => setPage(value => value + 1)}>صفحهٔ بعد</button>
    </nav>}
  </section>;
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
  ["complete_submitted_plan_not_available","ساختار کامل طرح ارسال‌شده در دسترس نیست."],
  ["submission_audit_missing","مدرک ثبت اثر انگشت هنگام ارسال نسخه در دسترس نیست."],
  ["submission_audit_ambiguous","چند رکورد ارسال وجود دارد؛ بررسی مستقل لازم است."],
  ["submission_audit_mismatch","محتوای نسخه با مدرک ثبت ارسال مطابقت ندارد."],
  ["project_decision_contract_pending","قرارداد ثبت تصمیم نهایی پروژه تکمیل نشده است."],
  ["current_version_association_not_established","انتساب سازمان به نسخه جاری احراز نشده است."],
  ["recorded_recipient_not_active_candidate","سازمان ثبت‌شده در فهرست سازمان‌های فعال نیست."],
  ["historical_decision_requires_review","تصمیم تاریخی پروژه نیازمند بررسی مستقل است."],
  ["legacy_financial_evidence_present","شواهد مالی قدیمی نیازمند بررسی مستقل است."]
]);
function PlanFields({fields}:{fields:PlanField[]}){
  return <dl className="aineh-plan-fields">{fields.map(field=><div key={field.label}><dt>{field.label}</dt><dd>{field.value??"ثبت نشده"}</dd></div>)}</dl>;
}
function PlanReview({plan}:{plan:SubmittedPlan}){
  return <section className="aineh-plan" aria-label="طرح اجرایی و مالی نسخه ارسالی">
    <h2>طرح اجرایی و مالی نسخه ارسالی</h2>
    {!plan.structurallyComplete?<p role="alert">ساختار طرح برای بررسی کامل قابل استفاده نیست. {plan.validationMessage??"اطلاعات کافی موجود نیست."}</p>:<>
      <p>ساختار طرح ثبت شده است؛ این وضعیت به معنی تأیید محتوا، بودجه یا شرایط پرداخت نیست.</p>
      <p>اثر انگشت نسخه طرح: <bdi>{plan.planDigest??"ناموجود"}</bdi></p>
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
  const [decision, setDecision] = useState(review.actions?.canApprove ? "APPROVE" : "REJECT");
  const [organization, setOrganization] = useState("");
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const plan = review.submittedPlan;
  if (!review.actions || !plan?.planDigest) return null;

  return <form onSubmit={async event => {
    event.preventDefault();
    if (busy) return;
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
      if (!response.ok) {
        const error = await response.json() as { code?: string };
        throw new Error(error.code ?? "failed");
      }
      navigate(listPath+"/"+id+"?view=followup", { replace: true });
    } catch (error) {
      const messages: Record<string, string> = {
        access: "اختیار ثبت تصمیم تأیید نشد.",
        decision_evidence_unavailable: "منبع شواهد مالی پروژه در دسترس نیست.",
        historical_participation_not_verified: "وضعیت مشارکت‌های مالی پیشین پروژه تأیید نشده است.",
        project_version_changed: "نسخهٔ ارسالی پروژه تغییر کرده است.",
        receiving_organization_invalid: "سازمان دریافت‌کننده دیگر واجد شرایط نیست.",
        project_not_submitted: "پروژه دیگر در صف بررسی اولیه نیست.",
      };
      setMessage(messages[error instanceof Error ? error.message : ""] ?? "ثبت تصمیم انجام نشد.");
    } finally {
      setBusy(false);
    }
  }}>
    <h2>ثبت تصمیم آینه</h2>
    <label>تصمیم<select value={decision} onChange={event => setDecision(event.target.value)}>
      {review.actions.canApprove && <option value="APPROVE">تأیید طرح</option>}
      {review.actions.canReject && <option value="REJECT">رد طرح</option>}
    </select></label>
    {decision === "APPROVE" ? <label>سازمان دریافت‌کننده
      <select required value={organization} onChange={event => setOrganization(event.target.value)}>
        <option value="">انتخاب سازمان</option>
        {review.candidates.map(candidate => <option key={candidate.organizationId} value={candidate.organizationId}>{candidate.name}</option>)}
      </select>
    </label> : <label>دلیل رد<textarea required maxLength={4000} value={reason} onChange={event => setReason(event.target.value)} /></label>}
    <button type="submit" disabled={busy}>{busy ? "در حال بررسی…" : "ثبت تصمیم"}</button>
    {message && <p role="alert">{message}</p>}
  </form>;
}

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
        ||detail.currentVersion.isLocked!==true||detail.assignmentEnabled!==false||!Array.isArray(detail.assignmentBlockers)
        ||!detail.submittedPlan||detail.submittedPlan.versionId!==queued.versionId||detail.submittedPlan.versionNumber!==queued.versionNumber
        ||!Array.isArray(detail.submittedPlan.sections)
        ||(detail.submittedPlan.structurallyComplete&&!/^[0-9a-f]{64}$/.test(detail.submittedPlan.planDigest??""))
        ||!detail.decisionAdmission||detail.decisionAdmission.approvalEnabled!==false
        ||detail.decisionAdmission.publicationEnabled!==false||!Array.isArray(detail.decisionAdmission.blockers))throw new Error("stale");
      if(!controller.signal.aborted){setRow(page.items[0]);setReview(detail);}
    })().catch(()=>{if(!controller.signal.aborted)setError(true);});
    return ()=>controller.abort();
  },[id]);
  return <section className="aineh-review-card"><Link to={listPath}>بازگشت به فهرست</Link>
    {error?<p role="alert">پرونده در صف بررسی یافت نشد یا دریافت اطلاعات ناموفق بود.</p>:!row||!review?<p role="status">در حال دریافت پرونده…</p>:<>
      <h2>{row.title}</h2><p>استارتاپ: {row.startupName}</p><p>نسخه ثبت‌شده: {fa.format(row.versionNumber)} / <bdi>{row.versionId}</bdi></p><p>هدف مالی: {amount(row)}</p><p className="whitespace-pre-wrap break-words">{row.description}</p>
      {review.submittedPlan&&<PlanReview plan={review.submittedPlan}/>}
      <h2>سازمان‌های ثبت‌شده قابل بررسی</h2>{review.candidates.length===0?<p>موردی ثبت نشده است.</p>:<ul>{review.candidates.map(x=><li key={x.organizationId}>{x.name}</li>)}</ul>}
      <h2>انتساب ثبت‌شده سازمان</h2>{review.recordedAssociation?<dl><dt>سازمان</dt><dd>{review.candidates.find(x=>x.organizationId===review.recordedAssociation!.registeredOrganizationId)?.name??review.recordedAssociation.registeredOrganizationId}</dd><dt>نسخه مبنای انتساب</dt><dd>{fa.format(review.recordedAssociation.reviewedVersionNumber)}</dd><dt>شناسه انتساب</dt><dd><bdi>{review.recordedAssociation.associationId}</bdi></dd></dl>:<p>رکورد انتساب یافت نشد؛ وضعیت تاریخی نامعلوم است.</p>}
      <h2>سوابق ثبت‌شده مالی (صرفاً شواهد)</h2><dl>{[["تعهد مشارکت",review.legacyEvidence.hasCommitments],["رکورد پرداخت",review.legacyEvidence.hasPaymentRecords],["نشانه تأیید",review.legacyEvidence.hasVerifiedStateOrTimestamp],["نشانه تسویه",review.legacyEvidence.hasReconciledStateOrTimestamp]].map(([label,value])=><div key={String(label)}><dt>{label}</dt><dd>{value?"وجود دارد":"در داده فعلی یافت نشد"}</dd></div>)}</dl>
      {review.actions ? <DecisionForm id={id} review={review} /> : <>
      <h2>موانع فعال‌سازی انتساب</h2><ul>{review.assignmentBlockers.map(code=><li key={code}>{assignmentBlockerLabels.get(code)??"شرط فنی نامشخص؛ عملیات غیرفعال است"}</li>)}</ul>
      <h2>آمادگی تصمیم نهایی و انتشار</h2><ul>{review.decisionAdmission.blockers.map(code=><li key={code}>{assignmentBlockerLabels.get(code)??"شرط فنی نامشخص؛ عملیات غیرفعال است"}</li>)}</ul>
      <p>برای ثبت تصمیم، اختیار آینه و شواهد مالی پروژه باید تأیید شوند.</p></>}
    </>}
  </section>;
}

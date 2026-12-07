import { PersianDatePicker } from "./PersianDatePicker";
import { useEffect, useState, type FormEvent } from "react";
import { getValidSession } from "../auth/oidc";
import { ShortfallPlan } from "./ShortfallPlan";
import { StartupReportArtifactForm } from "./StartupReportArtifactForm";

type StageTerms = { deliverable:string; indicator:string; targetAndUnit:string; measurementMethod:string; requiredEvidence?:string | null };
type EvidenceManifest = { identity:{projectId:string;approvedVersionId:string;planDigest:string;stageSequence:number|null}; reportId:string; reportDigest:string; revision:number; observedResult?:string; outcomesSummary?:string; kpiSummary?:string; socialEffectsSummary?:string; planComparisonSummary?:string; operationalSummary?:string; financialSummary?:string; evidenceSummary?:string; attachmentDigests:string[]; reportContainsEvidence:boolean };
type ReportHistoryEntry = { revision: number; status: string; rejectionReason?: string | null };

type LifecycleReport = {
  history?: ReportHistoryEntry[] | null;
  canRequestRelease?: boolean;
  releaseRequestedAtUtc?: string | null;
  stage: number | null; status: string; revision: number;
  reportId?: string; reportDigest?: string;
  canSubmit: boolean; canApprove: boolean; canReject: boolean; canUploadArtifact?: boolean; canDownloadArtifact?: boolean; rejectionReason?: string; canPreparePublicDraft?: boolean; stageTerms?:StageTerms; evidenceManifestDigest?:string; canRecordStageFindings?:boolean; canRecordFinalFindings?:boolean;
};

type ExecutionActions = { versionId: string; planDigest: string; associationId: string; canStart: boolean; canStop: boolean };

type Lifecycle = {
  projectId: string;
  title: string;
  status: string;
  fundingStatus: string;
  receivingOrganization: string | null;
  startedAtUtc: string | null;
  stoppedAtUtc: string | null;
  completedAtUtc: string | null;
  reports: LifecycleReport[];
  reportVersionId?: string;
  reportPlanDigest?: string;
  executionActions?: ExecutionActions;
  publicationStatus: string;
  publishedAtUtc?: string;
};

const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const number = new Intl.NumberFormat("fa-IR");
const date = new Intl.DateTimeFormat("fa-IR", { dateStyle: "medium", timeZone: "Asia/Tehran" });
const stages: Record<string, string> = {
  draft: "پیش‌نویس",
  submitted: "در انتظار بررسی آینه",
  approved: "تأییدشده",
  rejected: "ردشده",
  published: "منتشرشده",
  started: "در حال اجرا",
  stopped: "متوقف‌شده",
  operationally_closed: "پایان اجرا",
};
const publication: Record<string, string> = {
  not_queued: "درخواست انتشار ثبت نشده",
  queued: "در صف انتشار",
  awaiting_activation: "درخواست ثبت شده؛ انتشار خودکار غیرفعال است",
  published: "منتشرشده",
};
const funding: Record<string, string> = {
  not_closed: "پایان تأمین مالی ثبت نشده",
  FULL: "تأمین مالی کامل ثبت شده",
  SHORTFALL_REDESIGN_REQUIRED: "کسری منابع در پایان تأمین مالی ثبت شده",
  ZERO_NO_VIABLE_START: "پایان تأمین مالی بدون دریافت ثبت شده",
};
const reports: Record<string, string> = {
  EMPTY: "ثبت نشده",
  SUBMITTED: "در انتظار بررسی",
  APPROVED: "تأییدشده",
  REJECTED: "ردشده",
  PUBLISHED: "منتشرشده",
};

export function ProjectLifecycle({ projectId, panel, view = "all" }: { projectId: string; panel: "startup" | "aineh"; view?: "all" | "stages" | "reports" }) {
  const path = panel === "startup" ? `/api/v1/startup-panel/projects/${encodeURIComponent(projectId)}/lifecycle`
    : `/api/v1/creative-house/project-followup/${encodeURIComponent(projectId)}`;
  const [attempt, setAttempt] = useState(0);
  const [state, setState] = useState<{ path: string; data?: Lifecycle; error?: string }>();
  useEffect(() => {
    const controller = new AbortController();
    setState(undefined);
    async function load() {
      const session = await getValidSession();
      if (!session) throw new Error("access");
      const response = await fetch(base + path, {
        cache: "no-store", signal: controller.signal,
        headers: { Accept: "application/json", Authorization: `Bearer ${session.accessToken}` },
      });
      if (!response.ok) throw new Error(response.status === 403 ? "access" : "unavailable");
      const data = await response.json() as Lifecycle;
      if (data.projectId !== projectId) throw new Error("unavailable");
      if (!controller.signal.aborted) setState({ path, data });
    }
    void load().catch((error: unknown) => {
      if (!controller.signal.aborted) setState({ path, error: error instanceof Error && error.message === "access"
        ? "دسترسی به وضعیت اجرایی این پروژه تأیید نشد." : "دریافت وضعیت اجرایی انجام نشد." });
    });
    return () => controller.abort();
  }, [path, projectId, attempt]);

  const current = state?.path === path ? state : undefined;
  if (!current) return <p role="status">در حال دریافت وضعیت اجرایی…</p>;
  if (current.error) return <div role="alert"><p>{current.error}</p>
    <button type="button" onClick={() => setAttempt(value => value + 1)}>تلاش مجدد</button></div>;
  const data = current.data;
  if (!data) return null;
  const visibleReports = view === "stages" ? data.reports.filter(report => report.stage !== null) : view === "reports" ? data.reports.filter(report => report.reportId != null || Boolean(report.history?.length) || (panel === "startup" && (report.canUploadArtifact || report.canSubmit))) : data.reports;
  const canRegisterReport = (report: LifecycleReport) => Boolean(data.reportVersionId && data.reportPlanDigest && report.canUploadArtifact);
  return <>
    {panel === "aineh" && <h2>{data.title}</h2>}
    {view !== "reports" && panel === "aineh" && data.status === "stopped" && <ResidualDestinationForm key={projectId} projectId={projectId} />}
    <dl>
      <dt>وضعیت پروژه</dt><dd>{stages[data.status] ?? "نیازمند بررسی"}</dd>
      <dt>انتشار</dt><dd>{publication[data.publicationStatus] ?? "نیازمند بررسی"}
        {data.publishedAtUtc && ` · ${date.format(new Date(data.publishedAtUtc))}`}</dd>
      <dt>سازمان دریافت‌کننده</dt><dd>{data.receivingOrganization ?? "ثبت نشده"}</dd>
      <dt>تأمین مالی</dt><dd>{funding[data.fundingStatus] ?? "نیازمند بررسی"}</dd>
      <dt>مجوز شروع</dt><dd>{data.startedAtUtc ? date.format(new Date(data.startedAtUtc)) : "ثبت نشده"}</dd>
      {data.stoppedAtUtc && <><dt>تاریخ توقف</dt><dd>{date.format(new Date(data.stoppedAtUtc))}</dd></>}
      {data.completedAtUtc && <><dt>تاریخ پایان اجرا</dt><dd>{date.format(new Date(data.completedAtUtc))}</dd></>}
    </dl>
    {panel === "aineh" && view !== "reports" && data.executionActions?.canStop === true &&
      (data.status === "published" || data.status === "started") &&
      <ProjectStopAction key={JSON.stringify([projectId,data.executionActions.versionId,data.executionActions.planDigest,data.executionActions.associationId])}
        projectId={projectId} actions={data.executionActions} onComplete={() => setAttempt(value => value + 1)} />}
    {view !== "reports" && data.fundingStatus === "SHORTFALL_REDESIGN_REQUIRED" && <ShortfallPlan key={path} projectId={projectId} panel={panel}
      onComplete={() => setAttempt(value => value + 1)} />}
    {panel === "aineh" && view !== "reports" && data.executionActions?.canStart === true && data.status === "published" &&
      <ProjectExecutionForm key={JSON.stringify([projectId,data.executionActions.versionId,data.executionActions.planDigest,data.executionActions.associationId])}
        projectId={projectId} actions={data.executionActions} operation="start" onComplete={() => setAttempt(value => value + 1)} />}
    {panel === "startup" && view !== "all" && !visibleReports.some(canRegisterReport) && (
      <p role="status">{data.status === "started"
        ? "در حال حاضر گزارشی برای ثبت باز نیست. وضعیت گزارش‌های قبلی را در همین صفحه بررسی کنید."
        : data.startedAtUtc
          ? "ثبت گزارش در وضعیت فعلی پروژه امکان‌پذیر نیست."
          : "ثبت گزارش پس از صدور مجوز شروع پروژه توسط آینه فعال می‌شود."}</p>
    )}
    {panel === "aineh" && view !== "all" && visibleReports.length === 0 && <p>در این بخش رکوردی ثبت نشده است.</p>}
    {visibleReports.length > 0 && <><h3>{view === "stages" ? "مراحل مصوب و ارزیابی عملکرد" : view === "reports" ? "ثبت و پیگیری گزارش‌ها" : "گزارش‌های مراحل و گزارش نهایی"}</h3><ul>
      {visibleReports.map(report => <li key={report.stage ?? "final"}>
        {report.stage === null ? "گزارش نهایی" : `مرحلهٔ ${number.format(report.stage)}`} · {reports[report.status] ?? "نیازمند بررسی"}
        {report.stageTerms && <dl><dt>تعهد</dt><dd>{report.stageTerms.deliverable}</dd>
          <dt>شاخص و هدف مصوب</dt><dd>{report.stageTerms.indicator} · {report.stageTerms.targetAndUnit}</dd>
          <dt>روش سنجش</dt><dd>{report.stageTerms.measurementMethod}</dd>
          <dt>شواهد مصوب</dt><dd>{report.stageTerms.requiredEvidence??"در نسخه طرح ثبت نشده است"}</dd></dl>}
        {report.history?.length ? <details>
          <summary>تاریخچه گزارش</summary>
          <ol>
            {report.history.map(entry => <li key={entry.revision}>
              {reports[entry.status] ?? "نیازمند بررسی"}
              {entry.rejectionReason && <p>دلیل رد: {entry.rejectionReason}</p>}
            </li>)}
          </ol>
        </details> : null}
        {panel === "startup" && !report.history?.length && report.rejectionReason && <p>دلیل رد: {report.rejectionReason}</p>}
        {panel === "startup" && data.reportVersionId && data.reportPlanDigest && report.canUploadArtifact &&
          <details className="aineh-plan-section">
            <summary>{report.stage === null ? "ثبت گزارش نهایی" : `ثبت گزارش مرحلهٔ ${number.format(report.stage)}`}</summary>
            <StartupReportArtifactForm key={JSON.stringify([projectId, data.reportVersionId, data.reportPlanDigest, report.stage, report.revision])}
              projectId={projectId} versionId={data.reportVersionId} planDigest={data.reportPlanDigest}
              stage={report.stage} revision={report.revision} canSubmit={report.canSubmit} requiredEvidence={report.stageTerms?.requiredEvidence}
              onComplete={() => setAttempt(value => value + 1)} />
          </details>}
        {panel === "startup" && report.canSubmit && !report.canUploadArtifact &&
          <p>مسیر دریافت فایل گزارش در دسترس نیست.</p>}
        {panel === "aineh" && view === "stages" && <StageEvaluationActions
          projectId={projectId} data={data} report={report} onComplete={() => setAttempt(value => value + 1)} />}
        {panel === "aineh" && view !== "stages" && data.reportVersionId && data.reportPlanDigest && (report.canApprove || report.canReject || report.canDownloadArtifact) &&
          <ProjectReportForm key={JSON.stringify([projectId,data.reportVersionId,report.stage,report.revision,report.reportId])} projectId={projectId} report={report} versionId={data.reportVersionId}
            planDigest={data.reportPlanDigest} onComplete={() => setAttempt(value => value + 1)} />}
        {panel === "aineh" && report.releaseRequestedAtUtc &&
          <p>درخواست آزادسازی در {date.format(new Date(report.releaseRequestedAtUtc))} ثبت شد.</p>}
        {panel === "aineh" && report.canRequestRelease && report.reportId &&
          <StageReleaseRequestButton key={report.reportId} projectId={projectId} reportId={report.reportId}
            onComplete={() => setAttempt(value => value + 1)} />}
      </li>)}
    </ul></>}
  </>;
}

function StageEvaluationActions({ projectId, data, report, onComplete }: {
  projectId: string; data: Lifecycle; report: LifecycleReport; onComplete: () => void;
}) {
  const lineageAvailable = Boolean(data.reportVersionId && data.reportPlanDigest && report.reportId);
  const canEvaluate = lineageAvailable && (report.canApprove === true || report.canReject === true || (report.canRecordStageFindings === true && report.canDownloadArtifact === true))
    && Boolean(report.reportDigest);
  // Preserve the existing authorized review/download surface, including read-only access.
  const canOpenReport = Boolean(data.reportVersionId && data.reportPlanDigest &&
    (report.canApprove || report.canReject || report.canDownloadArtifact));
  const finished = report.status === "APPROVED" || report.status === "PUBLISHED";
  const reason = finished
    ? "نتیجه ارزیابی این مرحله قبلاً ثبت شده است."
    : data.status === "stopped" || data.status === "operationally_closed"
      ? "پروژه در وضعیت پذیرش ارزیابی جدید نیست."
      : !data.startedAtUtc
        ? "ابتدا باید مجوز شروع پروژه ثبت شود؛ ارزیابی پس از دریافت گزارش مرحله امکان‌پذیر است."
        : report.status === "EMPTY"
          ? "در انتظار دریافت گزارش این مرحله از استارتاپ."
          : report.status === "REJECTED"
            ? "در انتظار ارسال نسخه اصلاح‌شده گزارش."
            : !lineageAvailable
              ? "شناسه گزارش یا نسخه مصوب برای بررسی در دسترس نیست."
              : "مجوز ارزیابی یا شواهد لازم برای اقدام در وضعیت فعلی تأیید نشده است.";
  const title = "بررسی و ارزیابی مرحله";
  return <section className="aineh-stage-actions" aria-label="عملیات ارزیابی مرحله">
    <h4>عملیات مرحله</h4>
    <dl><dt>گزارش استارتاپ</dt><dd>{reports[report.status] ?? "نیازمند بررسی"}</dd>
      <dt>وضعیت ارزیابی</dt><dd>{finished ? "نتیجه ثبت شده" : canEvaluate ? "اقدام مجاز" : "در انتظار پیش‌شرط‌ها"}</dd></dl>
    {!canEvaluate && <><button type="button" disabled>{title}</button><p role="status">{reason}</p></>}
    {canOpenReport && data.reportVersionId && data.reportPlanDigest && <details className="aineh-plan-section">
      <summary>{canEvaluate ? title : "مشاهده مستندات و اطلاعات گزارش"}</summary>
      <ProjectReportForm key={JSON.stringify([projectId,data.reportVersionId,report.stage,report.revision,report.reportId])}
        projectId={projectId} report={report} versionId={data.reportVersionId}
        planDigest={data.reportPlanDigest} onComplete={onComplete} />
    </details>}
  </section>;
}

function StageReleaseRequestButton({ projectId, reportId, onComplete }: {
  projectId: string; reportId: string; onComplete: () => void;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  async function register() {
    setBusy(true);
    setError("");
    try {
      const session = await getValidSession();
      if (!session) throw new Error();
      const path = `/api/v1/creative-house/project-followup/${encodeURIComponent(projectId)}/reports/${encodeURIComponent(reportId)}/release-request`;
      const response = await fetch(base + path, {
        method: "POST",
        headers: { Authorization: `Bearer ${session.accessToken}` },
      });
      if (!response.ok) {
        setError(response.status === 403 ? "اختیار ثبت درخواست تأیید نشد."
          : response.status === 409 ? "وضعیت مرحله تغییر کرده است. گزارش را دوباره بررسی کنید."
          : "ثبت درخواست آزادسازی انجام نشد.");
        return;
      }
      onComplete();
    } catch {
      setError("ثبت درخواست آزادسازی انجام نشد.");
    } finally {
      setBusy(false);
    }
  }

  return <div>
    <button type="button" disabled={busy} onClick={() => void register()}>
      {busy ? "در حال ثبت…" : "ثبت درخواست آزادسازی"}
    </button>
    {error && <p role="alert">{error}</p>}
  </div>;
}

function ProjectReportForm({ projectId, report, versionId, planDigest, onComplete }: {
  projectId: string; report: LifecycleReport; versionId: string; planDigest: string; onComplete: () => void;
}) {
  const [decision, setDecision] = useState(report.canReject ? "reject" : "approve");
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");

  const [publicText,setPublicText]=useState("");
  const [publicDigest,setPublicDigest]=useState("");
  const [publicDraftCommandId,setPublicDraftCommandId]=useState("");
  const [privacyReviewed,setPrivacyReviewed]=useState(false);
  const [humanApproval,setHumanApproval]=useState(false);
  async function preparePublicDraft() {
    if(busy||!report.canPreparePublicDraft||!report.reportId||!report.reportDigest||!publicText.trim())return;
    setBusy(true);setMessage("");setPublicDigest("");setPublicDraftCommandId("");setPrivacyReviewed(false);setHumanApproval(false);
    try{
      const session=await getValidSession();if(!session)throw Error("access");
      const commandId=crypto.randomUUID();
      const response=await fetch(base+`/api/v1/creative-house/project-followup/${encodeURIComponent(projectId)}/reports/${encodeURIComponent(report.reportId)}/public-draft`,{
        method:"POST",cache:"no-store",headers:{"Content-Type":"application/json",Authorization:`Bearer ${session.accessToken}`},
        body:JSON.stringify({versionId,planDigest,stage:report.stage,reportDigest:report.reportDigest,expectedRevision:report.revision,commandId,text:publicText})
      });
      if(!response.ok)throw Error("draft");
      const result=await response.json();
      if(result.identity?.projectId!==projectId||result.identity?.approvedVersionId!==versionId||result.identity?.planDigest!==planDigest
        ||result.identity?.stageSequence!==report.stage||result.reportId!==report.reportId||result.reportDigest!==report.reportDigest
        ||result.revision!==report.revision||typeof result.publicDigest!=="string"||!/^[0-9a-f]{64}$/.test(result.publicDigest))throw Error("receipt");
      setPublicDigest(result.publicDigest);setPublicDraftCommandId(commandId);
    }catch{setMessage("ثبت پیش‌نویس عمومی تأیید نشد.");}
    finally{setBusy(false);}
  }

  const [evidence,setEvidence]=useState<EvidenceManifest>();
  const [findings,setFindings]=useState({evidenceComplete:"",obligationsFulfilled:"",kpisAchieved:"",evidenceFinding:"",obligationFinding:"",kpiFinding:""});
  const [findingReceipt,setFindingReceipt]=useState("");
  const finalAxes=[["outcomes","نتایج و دستاوردها"],["kpis","شاخص‌های عملکرد"],["socialEffects","اثرات اجتماعی"],
    ["planComparison","مقایسه با طرح مصوب"],["operationalSummary","جمع‌بندی اجرایی"],["financialSummary","جمع‌بندی مالی"],
    ["evidence","شواهد و مستندات"]] as const;
  const [finalFindings,setFinalFindings]=useState<Record<string,{reviewed:string;rationale:string}>>({});
  const finalReady=!!evidence&&finalAxes.every(([key])=>!!finalFindings[key]?.reviewed&&!!finalFindings[key]?.rationale.trim());
  async function recordFinalFindings(){
    if(busy||!finalReady||!report.canRecordFinalFindings||!report.reportId||!report.reportDigest||!report.evidenceManifestDigest||report.stage!==null)return;
    setBusy(true);setMessage("");setFindingReceipt("");setHumanApproval(false);
    try{
      const session=await getValidSession();if(!session)throw Error("access");
      const commandId=crypto.randomUUID();
      const response=await fetch(base+`/api/v1/creative-house/project-followup/${encodeURIComponent(projectId)}/reports/${encodeURIComponent(report.reportId)}/final-findings`,{
        method:"POST",cache:"no-store",headers:{"Content-Type":"application/json",Authorization:`Bearer ${session.accessToken}`},
        body:JSON.stringify({versionId,planDigest,reportDigest:report.reportDigest,expectedRevision:report.revision,
          manifestDigest:report.evidenceManifestDigest,commandId,findings:Object.fromEntries(finalAxes.map(([key])=>[key,
            {reviewed:finalFindings[key].reviewed==="yes",rationale:finalFindings[key].rationale.trim()}]))})
      });
      if(!response.ok)throw Error("findings");
      const result=await response.json();
      if(result.identity?.projectId!==projectId||result.identity.approvedVersionId!==versionId||result.identity.planDigest!==planDigest
        ||result.identity.stageSequence!==null||result.reportId!==report.reportId||result.reportDigest!==report.reportDigest
        ||result.revision!==report.revision||result.manifestDigest!==report.evidenceManifestDigest||result.findingId!==commandId)throw Error("receipt");
      setFindingReceipt(commandId);
    }catch{setMessage("ثبت ارزیابی گزارش نهایی تأیید نشد.");}
    finally{setBusy(false);}
  }
  const approvalReady=!!findingReceipt&&!!publicDigest&&!!publicDraftCommandId&&privacyReviewed&&humanApproval
    &&(report.stage===null?finalAxes.every(([key])=>finalFindings[key]?.reviewed==="yes")
      :findings.evidenceComplete==="yes"&&findings.obligationsFulfilled==="yes"&&findings.kpisAchieved==="yes");
  const findingReady=!!evidence&&!!report.evidenceManifestDigest&&!!findings.evidenceComplete&&!!findings.obligationsFulfilled&&!!findings.kpisAchieved
    &&!!findings.evidenceFinding.trim()&&!!findings.obligationFinding.trim()&&!!findings.kpiFinding.trim();
  async function recordFindings(){
    if(busy||!findingReady||!report.canRecordStageFindings||!report.reportId||!report.reportDigest||!report.evidenceManifestDigest||report.stage===null)return;
    setBusy(true);setMessage("");setFindingReceipt("");setHumanApproval(false);
    try{
      const session=await getValidSession();if(!session)throw Error("access");
      const commandId=crypto.randomUUID();
      const response=await fetch(base+`/api/v1/creative-house/project-followup/${encodeURIComponent(projectId)}/reports/${encodeURIComponent(report.reportId)}/stage-findings`,{
        method:"POST",cache:"no-store",headers:{"Content-Type":"application/json",Authorization:`Bearer ${session.accessToken}`},
        body:JSON.stringify({versionId,planDigest,stage:report.stage,reportDigest:report.reportDigest,expectedRevision:report.revision,
          manifestDigest:report.evidenceManifestDigest,commandId,
          evidenceComplete:findings.evidenceComplete==="yes",obligationsFulfilled:findings.obligationsFulfilled==="yes",kpisAchieved:findings.kpisAchieved==="yes",
          evidenceFinding:findings.evidenceFinding,obligationFinding:findings.obligationFinding,kpiFinding:findings.kpiFinding})
      });
      if(!response.ok)throw Error("findings");
      const result=await response.json();
      if(result.identity?.projectId!==projectId||result.identity?.approvedVersionId!==versionId||result.identity?.planDigest!==planDigest
        ||result.identity?.stageSequence!==report.stage||result.reportId!==report.reportId||result.reportDigest!==report.reportDigest
        ||result.revision!==report.revision||result.manifestDigest!==report.evidenceManifestDigest||result.findingId!==commandId)throw Error("receipt");
      setFindingReceipt(commandId);
    }catch{setMessage("ثبت یافته‌های کارشناسی تأیید نشد.");}
    finally{setBusy(false);}
  }
  async function download(evidenceDigest?:string, manifest=false) {
    if (busy || !report.canDownloadArtifact || !report.reportId || !report.reportDigest) return;
    setBusy(true); setMessage("");
    try {
      const session=await getValidSession(); if(!session)throw Error("access");
      const query=new URLSearchParams({approvedVersionId:versionId,planDigest,reportDigest:report.reportDigest,revision:String(report.revision)});
      if(report.stage!==null)query.set("stageSequence",String(report.stage));
      if(manifest)query.set("manifest","true");
      if(evidenceDigest)query.set("evidenceDigest",evidenceDigest);
      const response=await fetch(base+`/api/v1/creative-house/project-followup/${encodeURIComponent(projectId)}/reports/${encodeURIComponent(report.reportId)}/artifact?${query}`,{
        cache:"no-store",headers:{Authorization:`Bearer ${session.accessToken}`}
      });
      if(!response.ok)throw Error("download");
      if(manifest){
        const data=await response.json() as EvidenceManifest;
        if(data.identity?.projectId!==projectId||data.identity.approvedVersionId!==versionId||data.identity.planDigest!==planDigest
          ||data.identity.stageSequence!==report.stage||data.reportId!==report.reportId||data.reportDigest!==report.reportDigest
          ||data.revision!==report.revision||!Array.isArray(data.attachmentDigests))throw Error("manifest");
        setEvidence(data);return;
      }
      const url=URL.createObjectURL(await response.blob());
      const link=document.createElement("a");link.href=url;link.download=evidenceDigest?"evidence-"+evidenceDigest+".bin":"report-"+report.reportId+".bin";
      document.body.appendChild(link);link.click();link.remove();
      window.setTimeout(()=>URL.revokeObjectURL(url),1000);
    }catch{setMessage("دریافت نسخه دقیق مستندات تأیید نشد.");}
    finally{setBusy(false);}
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy || (decision==="approve" && !approvalReady)) return;
    setBusy(true);
    setMessage("");
    const path = `/api/v1/creative-house/project-followup/${encodeURIComponent(projectId)}/reports/review`;
    try {
      const session = await getValidSession();
      if (!session) throw new Error("access");
      const payload = {
        versionId, planDigest, stage: report.stage, expectedRevision: report.revision, commandId: crypto.randomUUID(),
        reportId: report.reportId, reportDigest: report.reportDigest, approve: decision === "approve",
        rejectionReason: decision === "reject" ? reason.trim() : null,
        stageApproval: decision==="approve"&&report.stage!==null?{findingId:findingReceipt,publicDraftCommandId,publicDigest,privacyReviewed,humanApproval}:null,
        finalApproval: decision==="approve"&&report.stage===null?{findingId:findingReceipt,publicDraftCommandId,publicDigest,privacyReviewed,humanApproval}:null,
      };
      const response = await fetch(base + path, {
        method: "POST", cache: "no-store",
        headers: { "Content-Type": "application/json", Authorization: `Bearer ${session.accessToken}` },
        body: JSON.stringify(payload),
      });
      if (response.status === 403) throw new Error("access");
      if (response.status === 503) throw new Error("report_evidence_unavailable");
      if (!response.ok) {
        const error = await response.json() as { code?: string };
        throw new Error(error.code ?? "failed");
      }
      onComplete();
    } catch (error) {
      const messages: Record<string, string> = {
        access: "اختیار ثبت این اقدام تأیید نشد.",
        report_evidence_unavailable: "منبع مستندات گزارش در دسترس نیست.",
        report_evidence_not_verified: "مستندات گزارش تأیید نشد.",
        approved_plan_changed: "نسخهٔ تأییدشدهٔ طرح تغییر کرده است.",
        report_lifecycle_closed: "این پروژه در وضعیت پذیرش گزارش نیست.",
      };
      setMessage(messages[error instanceof Error ? error.message : ""] ?? "ثبت انجام نشد. وضعیت گزارش را دوباره بررسی کنید.");
    } finally {
      setBusy(false);
    }
  }

  return <form onSubmit={submit}>
      <p>شناسهٔ گزارش <bdi>{report.reportId}</bdi></p>
      {report.canDownloadArtifact && <><button type="button" disabled={busy} onClick={()=>void download()}>دریافت فایل خصوصی گزارش</button>
      <p>فایل بررسی امنیتی نشده است؛ فقط در محیط آزمایشی ایمن باز شود.</p></>}
      {report.canDownloadArtifact && report.evidenceManifestDigest && <section>
        <button type="button" disabled={busy} onClick={()=>void download(undefined,true)}>دریافت فهرست شواهد ثبت‌شده</button>
        {evidence && <>{report.stage===null?<dl>
          <dt>نتایج و دستاوردها</dt><dd>{evidence.outcomesSummary}</dd>
          <dt>شاخص‌های عملکرد</dt><dd>{evidence.kpiSummary}</dd>
          <dt>اثرات اجتماعی</dt><dd>{evidence.socialEffectsSummary}</dd>
          <dt>مقایسه با طرح مصوب</dt><dd>{evidence.planComparisonSummary}</dd>
          <dt>عملیات اجرایی</dt><dd>{evidence.operationalSummary}</dd>
          <dt>گزارش مالی</dt><dd>{evidence.financialSummary}</dd>
          <dt>شرح شواهد</dt><dd>{evidence.evidenceSummary}</dd>
        </dl>:<p>نتیجه اعلام‌شده استارتاپ: {evidence.observedResult}</p>}
          {evidence.reportContainsEvidence&&<p>استارتاپ اعلام کرده است فایل گزارش نیز حاوی شواهد است.</p>}
          {evidence.attachmentDigests.map(d=><button key={d} type="button" disabled={busy} onClick={()=>void download(d)}>دریافت شاهد <bdi>{d.slice(0,12)}</bdi></button>)}
          <p>این فهرست، شواهد ارسالی استارتاپ است؛ تأیید عملکرد محسوب نمی‌شود.</p></>}
      </section>}
      {report.canRecordStageFindings && evidence && <fieldset><legend>یافته‌های کارشناسی آینه</legend>
        <p>پس از بررسی فایل‌ها، وضعیت هر مورد و دلیل مستند آن را ثبت کنید. ثبت یافته، تأیید نهایی عملکرد نیست.</p>
        {([
          ["evidenceComplete","evidenceFinding","کفایت شواهد"],
          ["obligationsFulfilled","obligationFinding","تحقق کامل تعهدات"],
          ["kpisAchieved","kpiFinding","تحقق شاخص‌های مصوب"]
        ] as const).map(([statusKey,noteKey,label])=><div key={statusKey}>
          <label>{label}<select disabled={busy} value={findings[statusKey]} onChange={e=>{setFindingReceipt("");setHumanApproval(false);setFindings(old=>({...old,[statusKey]:e.target.value}));}}>
            <option value="">انتخاب نتیجه</option><option value="yes">احراز شد</option><option value="no">احراز نشد</option>
          </select></label>
          <label>شرح بررسی {label}<textarea disabled={busy} maxLength={8000} value={findings[noteKey]} onChange={e=>{setFindingReceipt("");setHumanApproval(false);setFindings(old=>({...old,[noteKey]:e.target.value}));}}/></label>
        </div>)}
        <button type="button" disabled={busy||!findingReady||!!findingReceipt} onClick={()=>void recordFindings()}>ثبت یافته‌های کارشناسی</button>
        {findingReceipt&&<p role="status">یافته‌ها ثبت شدند؛ گزارش هنوز تأیید نشده است. <bdi>{findingReceipt}</bdi></p>}
      </fieldset>}
      {report.canRecordFinalFindings && evidence && <fieldset><legend>ارزیابی کارشناسی گزارش جامع نهایی</legend>
        <p>برای هر محور، نتیجه بررسی و دلیل مستند را ثبت کنید. این اقدام تسویه مالی یا خاتمه خودکار پروژه نیست.</p>
        {finalAxes.map(([key,label])=><div key={key}>
          <label>{label}<select disabled={busy} value={finalFindings[key]?.reviewed??""} onChange={e=>{
            setFindingReceipt("");setHumanApproval(false);setFinalFindings(old=>({...old,[key]:{reviewed:e.target.value,rationale:old[key]?.rationale??""}}));}}>
            <option value="">انتخاب نتیجه</option><option value="yes">بررسی و تأیید شد</option><option value="no">تأیید نشد</option>
          </select></label>
          <label>شرح بررسی {label}<textarea disabled={busy} maxLength={8000} value={finalFindings[key]?.rationale??""} onChange={e=>{
            setFindingReceipt("");setHumanApproval(false);setFinalFindings(old=>({...old,[key]:{reviewed:old[key]?.reviewed??"",rationale:e.target.value}}));}}/></label>
        </div>)}
        <button type="button" disabled={busy||!finalReady||!!findingReceipt} onClick={()=>void recordFinalFindings()}>ثبت ارزیابی نهایی</button>
        {findingReceipt&&<p role="status">ارزیابی ثبت شد؛ خاتمه عملیات هنوز تأیید نشده است. <bdi>{findingReceipt}</bdi></p>}
      </fieldset>}
      {report.canPreparePublicDraft && <fieldset><legend>پیش‌نویس نسخه عمومی</legend>
        <p>متن پیشنهادی را بدون اطلاعات خصوصی تهیه کنید. ذخیره آن به معنی تأیید حریم خصوصی یا انتشار نیست.</p>
        <label>متن پیشنهادی<textarea value={publicText} disabled={busy} onChange={e=>{setPublicText(e.target.value);setPublicDigest("");setPublicDraftCommandId("");setPrivacyReviewed(false);setHumanApproval(false);}}/></label>
        <button type="button" disabled={busy||!publicText.trim()} onClick={()=>void preparePublicDraft()}>ثبت پیش‌نویس عمومی</button>
        {publicDigest && <p role="status">پیش‌نویس ثبت شد؛ منتشر نشده است. <bdi>{publicDigest}</bdi></p>}
      </fieldset>}
      {(report.canApprove || report.canReject) && <><label>نتیجهٔ بررسی
        <select value={decision} onChange={event => setDecision(event.target.value)}>
          {report.canApprove && <option value="approve">تأیید</option>}
          {report.canReject && <option value="reject">رد</option>}
        </select>
      </label>
      {decision === "reject" && <label>دلیل رد<textarea required maxLength={4000} value={reason}
        onChange={event => setReason(event.target.value)} /></label>}
    {decision==="approve" && report.canApprove && <fieldset><legend>تأیید نهایی انسانی</legend>
      <p>فقط یافته‌های کامل و متن عمومی ثبت‌شده همین نسخه قابل تأیید هستند.</p>
      <label><input type="checkbox" disabled={busy||!publicDigest} checked={privacyReviewed} onChange={e=>setPrivacyReviewed(e.target.checked)}/> متن عمومی ثبت‌شده را بررسی کردم؛ اطلاعات خصوصی و غیرمجاز برای انتشار ندارد.</label>
      <label><input type="checkbox" disabled={busy||!findingReceipt} checked={humanApproval} onChange={e=>setHumanApproval(e.target.checked)}/> {report.stage===null?"گزارش جامع و خاتمه عملیات اجرایی را تأیید می‌کنم؛ این تأیید به معنی تسویه مالی نیست.":"تحقق کامل تعهدات و شاخص‌ها و کفایت شواهد را تأیید می‌کنم."}</label>
    </fieldset>}
    <button type="submit" disabled={busy || !report.reportId || !report.reportDigest || (decision==="approve"&&!approvalReady)}>
      {busy ? "در حال بررسی…" : "ثبت نتیجهٔ بررسی"}
    </button></>}
    {!report.canApprove && <p>تأیید عملکرد تا تکمیل شواهد معتبر غیرفعال است.</p>}
    {message && <p role="alert">{message}</p>}
  </form>;
}

function ProjectStopAction({projectId,actions,onComplete}:{projectId:string;actions:ExecutionActions;onComplete:()=>void}) {
  const [expanded,setExpanded]=useState(false);
  return <section className="aineh-project-stop-action" aria-label="توقف قطعی پروژه">
    <div><h3>توقف قطعی پروژه</h3><p>برای پروژه‌ای که امکان ادامه ندارد. این تصمیم برگشت‌پذیر نیست و به معنی تسویه مالی نیست.</p></div>
    {!expanded ? <button className="aineh-stop-open" type="button" onClick={()=>setExpanded(true)}>توقف قطعی پروژه</button>
      : <ProjectExecutionForm projectId={projectId} actions={actions} operation="stop" onComplete={onComplete} onCancel={()=>setExpanded(false)}/>}
  </section>;
}

function ProjectExecutionForm({ projectId, actions, operation, onComplete, onCancel }: {
  projectId: string; actions: ExecutionActions; operation: "start" | "stop"; onComplete: () => void; onCancel?: () => void;
}) {
  const [officialStartDate, setOfficialStartDate] = useState("");
  const [reason, setReason] = useState("");
  const [publicNotice, setPublicNotice] = useState("");
  const [privacyReviewed, setPrivacyReviewed] = useState(false);
  const [confirmed, setConfirmed] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");

  const [reviewRequired,setReviewRequired]=useState(false);
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy || reviewRequired || (operation === "start" && (!actions.canStart || !officialStartDate)) ||
      (operation === "stop" && (!actions.canStop || !confirmed || !privacyReviewed || !reason.trim() || !publicNotice.trim()))) return;
    setBusy(true);
    setMessage("");
    try {
      const session = await getValidSession();
      if (!session) throw new Error("access");
      const path = `/api/v1/creative-house/project-followup/${encodeURIComponent(projectId)}/${operation}`;
      const response = await fetch(base + path, {
        method: "POST", cache: "no-store",
        headers: { "Content-Type": "application/json", Authorization: `Bearer ${session.accessToken}` },
        body: JSON.stringify({
          versionId: actions.versionId, planDigest: actions.planDigest, associationId: actions.associationId,
          commandId: crypto.randomUUID(), ...(operation === "start" ? { officialStartDate } : { reason: reason.trim(), publicNotice: publicNotice.trim(), privacyReviewed }),
        }),
      });
      if (response.status === 403) throw new Error("access");
      if (response.status === 503) throw new Error("evidence");
      if (!response.ok) {
        const error = await response.json() as { code?: string };
        throw new Error(error.code ?? "failed");
      }
      onComplete();
    } catch (error) {
      const messages: Record<string, string> = {
        access: "اختیار ثبت این اقدام تأیید نشد.",
        evidence: "منبع مستندات این اقدام در دسترس نیست.",
        start_evidence_not_verified: "مستندات مجوز شروع تأیید نشد.",
        stoppage_evidence_not_verified: "مستندات توقف تأیید نشد.",
        project_already_closed: "پروندهٔ اجرایی پروژه بسته شده است.",
        start_or_stop_already_recorded: "مجوز شروع یا تصمیم توقف قبلاً ثبت شده است.",
      };
      setMessage(messages[error instanceof Error ? error.message : ""] ?? "نتیجه قطعی ثبت دریافت نشد؛ قبل از اقدام مجدد پرونده را به‌روزرسانی کنید.");
      if(operation==="stop")setReviewRequired(true);
    } finally {
      setBusy(false);
    }
  }

  return <form onSubmit={submit}>
    <h3>{operation==="start"?"صدور مجوز شروع":"ثبت تصمیم توقف"}</h3>
    {operation==="stop" && <p>پس از ثبت موفق، پروژه قابل شروع مجدد نیست. اطلاعات خصوصی را در متن عمومی وارد نکنید.</p>}
    {operation === "start" ? <div className="moon-persian-field"><span>تاریخ رسمی شروع (شمسی)</span>
      <PersianDatePicker label="تاریخ رسمی شروع" value={officialStartDate} onChange={setOfficialStartDate} disabled={busy || reviewRequired}/>
    </div> : <>
      <label>دلیل توقف<textarea required maxLength={4000} value={reason} onChange={event => setReason(event.target.value)} /></label>
      <label>متن عمومی اعلام توقف
        <textarea required maxLength={4000} value={publicNotice} onChange={event => setPublicNotice(event.target.value)} />
      </label>
      <label><input type="checkbox" required checked={privacyReviewed}
        onChange={event => setPrivacyReviewed(event.target.checked)} /> متن عمومی را از نظر حریم خصوصی بازبینی کرده‌ام.</label>
      <label><input type="checkbox" required checked={confirmed}
        onChange={event => setConfirmed(event.target.checked)} /> تأیید می‌کنم توقف پروژه قطعی است.</label>
    </>}
    <button type="submit" className={operation==="stop"?"aineh-stop-submit":undefined} disabled={busy || reviewRequired || (operation==="start" && (!actions.canStart || !officialStartDate)) || (operation==="stop" && (!confirmed || !privacyReviewed || !reason.trim() || !publicNotice.trim()))}>
      {busy ? "در حال بررسی…" : operation === "start" ? "ثبت مجوز شروع" : "ثبت توقف قطعی"}
    </button>
    {message && <p role="alert">{message}</p>}
    {reviewRequired && <button type="button" onClick={onComplete}>بررسی مجدد وضعیت پروژه</button>}
    {onCancel && !reviewRequired && <button type="button" disabled={busy} onClick={onCancel}>انصراف</button>}
  </form>;
}

function ResidualDestinationForm({ projectId }: { projectId: string }) {
  const path = `${base}/api/v1/creative-house/project-followup/${encodeURIComponent(projectId)}/residual-delegations`;
  const [items, setItems] = useState<{ delegationAuditId: string; amountRial: string }[]>([]);
  const [attempt, setAttempt] = useState(0);
  const [delegation, setDelegation] = useState("");
  const [destination, setDestination] = useState("");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");

  useEffect(() => {
    const controller = new AbortController();
    async function read() {
      const session = await getValidSession();
      if (!session || controller.signal.aborted) return;
      const response = await fetch(path, { cache: "no-store", signal: controller.signal,
        headers: { Accept: "application/json", Authorization: `Bearer ${session.accessToken}` } });
      if (response.status === 403) return;
      if (!response.ok) throw new Error("list");
      const data = await response.json();
      if (!controller.signal.aborted) setItems(data);
    }
    void read().catch(() => {
      if (!controller.signal.aborted) setMessage("دریافت واگذاری‌ها انجام نشد.");
    });
    return () => controller.abort();
  }, [path, attempt]);

  async function select(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy || !delegation) return;
    setBusy(true);
    setMessage("");
    try {
      const session = await getValidSession();
      if (!session) {
        setMessage("برای ثبت انتخاب دوباره وارد ماه شوید.");
        return;
      }
      const response = await fetch(path, {
        method: "POST", cache: "no-store",
        headers: { "Content-Type": "application/json", Authorization: `Bearer ${session.accessToken}` },
        body: JSON.stringify({ commandId: crypto.randomUUID(), delegationAuditId: delegation,
          destinationProjectId: destination.trim() }),
      });
      if (response.ok) {
        setItems(current => current.filter(item => item.delegationAuditId !== delegation));
        setDelegation("");
        setDestination("");
        setMessage("مقصد ثبت شد و ظرفیت آن برای این سهم رزرو شد.");
        return;
      }
      const result = await response.json().catch(() => ({})) as { code?: string };
      const errors: Record<string, string> = {
        destination_capacity_not_verified: "صلاحیت یا ظرفیت کافی برای مقصد تأیید نشد.",
        same_organization_destination_required: "مقصد باید به همان سازمان دریافت‌کننده تعلق داشته باشد.",
        delegated_destination_already_selected: "مقصد این سهم قبلاً ثبت شده است.",
      };
      setMessage(errors[result.code ?? ""] ?? "ثبت مقصد انجام نشد.");
    } catch {
      setMessage("نتیجه ثبت مشخص نیست. فهرست واگذاری‌ها را دوباره بخوانید.");
    } finally {
      setBusy(false);
    }
  }

  if (!items.length && !message) return null;
  return <section aria-label="انتخاب مقصد واگذارشده">
    <h3>انتخاب مقصد سهم واگذارشده</h3>
    {!!items.length && <form onSubmit={select}>
      <label>سهم واگذارشده
        <select required value={delegation} onChange={event => setDelegation(event.target.value)}>
          <option value="">انتخاب کنید</option>
          {items.map(item => <option key={item.delegationAuditId} value={item.delegationAuditId}>
            {BigInt(item.amountRial).toLocaleString("fa-IR")} ریال · {item.delegationAuditId}
          </option>)}
        </select>
      </label>
      <label>شناسه پروژه مقصد
        <input dir="ltr" required value={destination} onChange={event => setDestination(event.target.value)}
          pattern="[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}" />
      </label>
      <button type="submit" disabled={busy}>{busy ? "در حال بررسی…" : "ثبت پروژه مقصد"}</button>
    </form>}
    {message && <p role="status">{message}</p>}
    <button type="button" disabled={busy} onClick={() => setAttempt(value => value + 1)}>تازه‌سازی واگذاری‌ها</button>
  </section>;
}

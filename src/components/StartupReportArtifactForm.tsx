import { useRef, useState, type FormEvent } from "react";
import { getValidSession } from "../auth/oidc";

type Props = { projectId: string; versionId: string; planDigest: string; stage: number | null;
  revision: number; canSubmit: boolean; requiredEvidence?:string|null; onComplete: () => void };
type Receipt = { code?: string; artifact?: { identity?: { projectId?: string; approvedVersionId?: string;
  planDigest?: string; stageSequence?: number | null }; reportId?: string; kind?: number; digest?: string } };
const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");

export function StartupReportArtifactForm({projectId,versionId,planDigest,stage,revision,canSubmit,requiredEvidence,onComplete}:Props) {
  const [file,setFile]=useState<File>();
  const [receipt,setReceipt]=useState<{reportId:string;digest:string}>();
  const [observedResult,setObservedResult]=useState("");
  const [containsEvidence,setContainsEvidence]=useState(false);
  const [attachment,setAttachment]=useState<File>();
  const [attachmentDigests,setAttachmentDigests]=useState<string[]>([]);
  const [finalSummaries,setFinalSummaries]=useState({outcomesSummary:"",kpiSummary:"",socialEffectsSummary:"",planComparisonSummary:"",operationalSummary:"",financialSummary:"",evidenceSummary:""});
  const [busy,setBusy]=useState(false);
  const [message,setMessage]=useState("");
  const ids=useRef<{reportId:string;commandId:string}|null>(null);
  const inFlight=useRef(false);
  async function upload(event:FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if(!file||inFlight.current||receipt)return;
    inFlight.current=true;setBusy(true);setMessage("");
    try {
      const session=await getValidSession();if(!session)throw Error("access");
      ids.current??={reportId:crypto.randomUUID(),commandId:crypto.randomUUID()};
      const reportId=ids.current.reportId;
      const params=new URLSearchParams({approvedVersionId:versionId,planDigest});
      if(stage!==null)params.set("stageSequence",String(stage));
      const response=await fetch(base+`/api/v1/startup-panel/projects/${encodeURIComponent(projectId)}/report-artifacts/${reportId}?${params}`,{
        method:"POST",cache:"no-store",headers:{Authorization:`Bearer ${session.accessToken}`,"Content-Type":"application/octet-stream"},body:file
      });
      if(response.status===403)throw Error("access");
      if(response.status===413)throw Error("size");
      if(response.status===503)throw Error("storage");
      if(!response.ok)throw Error("upload");
      const data=await response.json() as Receipt;
      const a=data.artifact;
      if(data.code!=="stored_draft"||a?.reportId!==reportId||a.kind!==0
        ||a.identity?.projectId!==projectId||a.identity.approvedVersionId!==versionId
        ||a.identity.planDigest!==planDigest||a.identity.stageSequence!==stage
        ||typeof a.digest!=="string"||!/^[0-9a-f]{64}$/.test(a.digest))throw Error("receipt");
      setReceipt({reportId,digest:a.digest});
    }catch(e){
      const messages:Record<string,string>={access:"اختیار دسترسی تأیید نشد.",size:"حجم فایل بیش از حد مجاز است.",
        storage:"ذخیره‌سازی مستندات در دسترس نیست.",receipt:"رسید ثبت فایل تأیید نشد."};
      setMessage(messages[e instanceof Error?e.message:""]??"ثبت فایل تأیید نشد؛ برای تلاش مجدد همان فایل را نگه دارید.");
    }finally{inFlight.current=false;setBusy(false);}
  }
  async function uploadEvidence(){
    if(!receipt||!attachment||(stage!==null&&!requiredEvidence)||inFlight.current||attachmentDigests.length>=32)return;
    inFlight.current=true;setBusy(true);setMessage("");
    try{
      const session=await getValidSession();if(!session)throw Error("access");
      const params=new URLSearchParams({approvedVersionId:versionId,planDigest,...(stage===null?{finalEvidence:"true"}:{evidence:"true"})});
      if(stage!==null)params.set("stageSequence",String(stage));
      const response=await fetch(base+`/api/v1/startup-panel/projects/${encodeURIComponent(projectId)}/report-artifacts/${receipt.reportId}?${params}`,{
        method:"POST",cache:"no-store",headers:{Authorization:`Bearer ${session.accessToken}`,"Content-Type":"application/octet-stream"},body:attachment});
      if(!response.ok)throw Error("upload");
      const data=await response.json() as Receipt;const a=data.artifact;
      if(data.code!=="stored_draft"||a?.reportId!==receipt.reportId||a.kind!==(stage===null?4:2)||a.identity?.projectId!==projectId
        ||a.identity.approvedVersionId!==versionId||a.identity.planDigest!==planDigest||a.identity.stageSequence!==stage
        ||typeof a.digest!=="string"||!/^[0-9a-f]{64}$/.test(a.digest))throw Error("receipt");
      const digest=a.digest;setAttachmentDigests(old=>old.includes(digest)?old:[...old,digest]);setAttachment(undefined);
    }catch{setMessage("ثبت شاهد تأیید نشد.");}
    finally{inFlight.current=false;setBusy(false);}
  }
  const finalSummaryReady=Object.values(finalSummaries).every(value=>!!value.trim());
  const evidenceReady=stage===null
    ? finalSummaryReady&&(containsEvidence||attachmentDigests.length>0)
    : !requiredEvidence||!!observedResult.trim()&&(containsEvidence||attachmentDigests.length>0);
  async function submit(){
    if(!receipt||!canSubmit||!ids.current||inFlight.current||!evidenceReady)return;
    inFlight.current=true;setBusy(true);setMessage("");
    try{
      const session=await getValidSession();if(!session)throw Error("access");
      const response=await fetch(base+`/api/v1/startup-panel/projects/${encodeURIComponent(projectId)}/reports`,{
        method:"POST",cache:"no-store",headers:{Authorization:`Bearer ${session.accessToken}`,"Content-Type":"application/json"},
        body:JSON.stringify({versionId,planDigest,stage,expectedRevision:revision,commandId:ids.current.commandId,reportId:receipt.reportId,reportDigest:receipt.digest,
          ...(stage===null?{finalReportEvidence:{...finalSummaries,reportContainsEvidence:containsEvidence,attachmentDigests}}
            :requiredEvidence?{stageEvidence:{observedResult:observedResult.trim(),reportContainsEvidence:containsEvidence,attachmentDigests}}:{})})
      });
      if(!response.ok)throw Error("submit");
      const result=await response.json() as {code?:string};
      if(result.code!=="applied")throw Error("submit");
      onComplete();
    }catch{setMessage("ارسال رسمی تأیید نشد. وضعیت واقعی گزارش را دوباره بررسی کنید.");}
    finally{inFlight.current=false;setBusy(false);}
  }
  return <section dir="rtl">
    <form onSubmit={upload}>
      <label>فایل گزارش و مستندات
        <input type="file" required disabled={busy||!!receipt} onChange={e=>{
          setFile(e.target.files?.[0]);ids.current=null;setReceipt(undefined);setMessage("");setAttachmentDigests([]);setAttachment(undefined);setContainsEvidence(false);
        }}/>
      </label>
      <button type="submit" disabled={!file||busy||!!receipt}>ثبت خصوصی فایل گزارش</button>
    </form>
    {receipt&&<><p role="status">فایل به صورت خصوصی ذخیره شد؛ هنوز گزارش رسمی ارسال نشده است.</p>
      <p>شناسهٔ گزارش: <bdi>{receipt.reportId}</bdi></p>
      <p>اثر انگشت فایل: <bdi>{receipt.digest}</bdi></p>
      {stage===null?<fieldset><legend>گزارش جامع نهایی</legend>
        <p>این بخش‌ها اظهارات و جمع‌بندی استارتاپ هستند؛ تأیید عملکرد فقط پس از بررسی آینه انجام می‌شود.</p>
        {([
          ["outcomesSummary","نتایج و دستاوردهای پروژه"],
          ["kpiSummary","جمع‌بندی شاخص‌های عملکرد"],
          ["socialEffectsSummary","اثرات اجتماعی"],
          ["planComparisonSummary","مقایسه عملکرد با طرح مصوب"],
          ["operationalSummary","گزارش عملیات اجرایی"],
          ["financialSummary","گزارش مالی و منابع"],
          ["evidenceSummary","شرح شواهد و مستندات"]
        ] as const).map(([key,label])=><label key={key}>{label}<textarea required maxLength={8000} disabled={busy}
          value={finalSummaries[key]} onChange={e=>setFinalSummaries(old=>({...old,[key]:e.target.value}))}/></label>)}
        <label><input type="checkbox" checked={containsEvidence} disabled={busy} onChange={e=>setContainsEvidence(e.target.checked)}/> فایل گزارش نهایی شامل شواهد است.</label>
        <label>فایل شاهد تکمیلی<input type="file" disabled={busy} onChange={e=>setAttachment(e.target.files?.[0])}/></label>
        <button type="button" disabled={busy||!attachment||attachmentDigests.length>=32} onClick={()=>void uploadEvidence()}>ثبت فایل شاهد نهایی</button>
        {attachmentDigests.map(d=><p key={d}><bdi>{d}</bdi> <button type="button" disabled={busy} onClick={()=>setAttachmentDigests(old=>old.filter(x=>x!==d))}>حذف از فهرست ارسال</button></p>)}
      </fieldset>:requiredEvidence&&<fieldset><legend>شواهد مرحله</legend>
        <p>{requiredEvidence}</p><label>نتیجه واقعی اعلام‌شده<textarea disabled={busy} maxLength={8000} value={observedResult} onChange={e=>setObservedResult(e.target.value)}/></label>
        <label><input type="checkbox" checked={containsEvidence} disabled={busy} onChange={e=>setContainsEvidence(e.target.checked)}/> فایل گزارش شامل شواهد است.</label>
        <label>فایل شاهد تکمیلی<input type="file" disabled={busy} onChange={e=>setAttachment(e.target.files?.[0])}/></label>
        <button type="button" disabled={busy||!attachment||attachmentDigests.length>=32} onClick={()=>void uploadEvidence()}>ثبت فایل شاهد</button>
        {attachmentDigests.map(d=><p key={d}><bdi>{d}</bdi> <button type="button" disabled={busy} onClick={()=>setAttachmentDigests(old=>old.filter(x=>x!==d))}>حذف از فهرست ارسال</button></p>)}
      </fieldset>}
      {canSubmit?<button type="button" disabled={busy||!evidenceReady} onClick={()=>void submit()}>ارسال رسمی گزارش برای آینه</button>:
        <p>ارسال رسمی تا اتصال منبع معتبر مستندات غیرفعال است.</p>}
    </>}
    {message&&<p role="alert">{message}</p>}
  </section>;
}

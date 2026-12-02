import {useEffect,useRef,useState} from "react";
import {Link,useLocation,useNavigate,useSearchParams} from "react-router-dom";
import {StartupHeader,startupRoot} from "../StartupLayout";
import {AinehNotice} from "../../../panels/creative-house/AinehShell";
import {createStartupProject,currentProjectVersion,getStartupOrganizationId,getStartupProject,saveStartupProjectVersion,submitStartupProject,type StartupProject} from "../projects/api";
import {ApiError} from "../../../lib/api/client";
import {VerifiedProjectCover} from "../../../components/VerifiedProjectCover";
import {ProjectPrivateDocumentDownload} from "../../../components/ProjectPrivateDocumentDownload";
import {basicFields,phaseFields,phaseLabels,kpiFields,costFields,cell,setCell,rowCount,resizeRows,readSteps,makeInput,formIssues,publicPreview,type Steps} from "./plan-model";
import {formatMoney} from "../../projects/public-api";
import { PersianDatePicker } from "./PersianDatePicker";
import "./editor.css";

const examples: Record<string, string> = {
  "عنوان پروژه": "آموزش مهارت دیجیتال به نوجوانان",
  "حوزه اثر اجتماعی": "آموزش و توانمندسازی",
  "موقعیت / منطقه اجرا": "استان تهران، شهرستان ری",
  "جامعه هدف": "۵۰ نوجوان ۱۵ تا ۱۸ ساله از خانوارهای کم‌درآمد",
  "مسئله مشخص": "در شهرستان ری، ۵۰ نوجوان به دوره عملی مهارت دیجیتال دسترسی ندارند.",
  "راهکار اجرایی": "برگزاری ۸ کارگاه حضوری و تمرین عملی برای ۵۰ نوجوان",
  "عنوان فاز": "ثبت‌نام و ارزیابی اولیه",
  "خروجی قابل تحویل فاز": "فهرست ثبت‌نام و نتایج ارزیابی اولیه",
  "شاخص فاز": "تعداد نوجوانان ثبت‌نام‌شده",
  "هدف و واحد شاخص فاز": "۵۰ نفر",
  "روش سنجش فاز": "شمارش ثبت‌نام‌های تأییدشده",
  "شواهد و مستندات موردنیاز فاز": "فهرست حضور و گزارش ارزیابی",
  "بودجه فاز (تومان)": "۲۰٬۰۰۰٬۰۰۰",
  "پرداخت فاز (تومان)": "۱۰٬۰۰۰٬۰۰۰",
  "زمان و شرایط پرداخت فاز": "پس از تأیید گزارش ثبت‌نام",
  "عنوان شاخص": "تعداد شرکت‌کنندگان تکمیل‌کننده دوره",
  "مقدار هدف": "۴۰",
  "واحد سنجش": "نفر",
  "روش سنجش": "بررسی حضور در حداقل ۶ جلسه",
  "بودجه کل پروژه (تومان)": "۸۰٬۰۰۰٬۰۰۰",
  "توضیح بودجه": "هزینه مربی، فضای آموزشی و تجهیزات",
  "شرایط پیش‌پرداخت پروژه": "بدون پیش‌پرداخت",
  "شرح هزینه": "حق‌التدریس مربی",
  "مرحله مرتبط": "مرحله ۲",
  "مبلغ (تومان)": "۳۰٬۰۰۰٬۰۰۰",
  "ریسک‌های اصلی و راهکار کاهش": "ریسک غیبت شرکت‌کنندگان؛ جبران با جلسه تکمیلی",
  "زمان ارسال گزارش": "تا ۵ روز پس از پایان هر مرحله",
  "نوع مستندات": "فهرست حضور، گزارش پیشرفت و نتایج ارزیابی"
};
const fieldId = (step: number, field: string, row: number) => `startup-field-${step}-${row}-${encodeURIComponent(field)}`;

const titles=["اطلاعات پایه","راهکار و زمان‌بندی","KPI و بودجه","ریسک و بازبینی"];
const routeStep=(path:string)=>path.endsWith("/step-4")?4:path.endsWith("/step-3")?3:path.endsWith("/step-2")?2:1;
type Scope={organizationId:string;organizationName:string;projectId:string;versionId:string;coverImageDigest?:string|null;privateDocumentDigest?:string|null};
async function fileBase64(file:File){const bytes=new Uint8Array(await file.arrayBuffer());let binary="";for(let i=0;i<bytes.length;i+=0x8000)binary+=String.fromCharCode(...bytes.subarray(i,i+0x8000));return btoa(binary)}
function verifiedDraft(p:StartupProject,org:string,id?:string){
 const v=currentProjectVersion(p);
 if(p.organizationId!==org||(id&&p.projectId!==id)||p.status!=="draft"||!v||v.isLocked)throw Error("not_editable");
 return v;
}
const dayMilliseconds = 86_400_000;
const toPersianDigits = (value: string) => value.replace(/[0-9٠-٩]/g, digit => "۰۱۲۳۴۵۶۷۸۹"[digit.charCodeAt(0) & 15]);
const toAsciiDigits = (value: string) => value.replace(/[۰-۹٠-٩]/g, digit => String(digit.charCodeAt(0) & 15));

function localToday() {
  const now = new Date();
  const year = now.getFullYear();
  const month = String(now.getMonth() + 1).padStart(2, "0");
  const day = String(now.getDate()).padStart(2, "0");
  return `${year}-${month}-${day}`;
}

function calendarDate(reference: string, offset: string) {
  const normalized = toAsciiDigits(offset.trim());
  if (!reference || !/^\d+$/.test(normalized)) return "";
  const time = Date.parse(reference) + Number(normalized) * dayMilliseconds;
  const date = new Date(time);
  return Number.isFinite(date.getTime()) && date.getUTCFullYear() <= 9999 ? date.toISOString().slice(0, 10) : "";
}

export default function StartupProjectCreate(){
 const {pathname}=useLocation();const navigate=useNavigate();
 const [params,setParams]=useSearchParams();const requested=params.get("projectId")??"";
 const [step,setStep]=useState(()=>routeStep(pathname)),[steps,setSteps]=useState<Steps>({});
 const [scope,setScope]=useState<Scope>(),[error,setError]=useState(""),[notice,setNotice]=useState(""),[busy,setBusy]=useState(false),[uncertain,setUncertain]=useState(false);
 const [scheduleReference, setScheduleReference] = useState(localToday);
 const [validationMode, setValidationMode] = useState<"draft" | "submit">();
 const issues = validationMode ? formIssues(steps, validationMode === "submit") : [];
 const validationSummary = useRef<HTMLDivElement>(null);
 const saveFeedback = useRef<HTMLDivElement>(null);
 const fieldToFocus = useRef<string | null>(null);
 useEffect(() => {
  if (!fieldToFocus.current) return;
  document.getElementById(fieldToFocus.current)?.focus();
  fieldToFocus.current = null;
 }, [step]);
 useEffect(() => {
  if (error) (saveFeedback.current ?? editorTop.current)?.scrollIntoView({ block: "nearest" });
 }, [error]);
 const [documentFile, setDocumentFile] = useState<File | null>();
 const coverInput = useRef<HTMLInputElement>(null);
 const [cover,setCover]=useState<File|null|undefined>(undefined),[coverPreview,setCoverPreview]=useState<string>();
 useEffect(()=>{if(!cover){setCoverPreview(undefined);return;}const url=URL.createObjectURL(cover);setCoverPreview(url);return()=>URL.revokeObjectURL(url);},[cover]);
 const [retry,setRetry]=useState(0);const inFlight=useRef(false),editorTop=useRef<HTMLDivElement>(null);
 // Only a specifically selected server draft can be resumed. A new project never
 // picks up another project from browser storage. Updating the URL after a save
 // does not change the route or reset unsaved fields.
 const loaded=useRef<string|null>(null);
 useEffect(()=>{if(loaded.current===requested)return;let active=true;
  setScope(undefined);setError("");setNotice("");setValidationMode(undefined);setSteps({});setCover(undefined);setDocumentFile(undefined);setUncertain(false);
  void(async()=>{
   const ctx=await getStartupOrganizationId();
   if(requested){
    const p=await getStartupProject(requested,ctx.accessToken);const v=verifiedDraft(p,ctx.organizationId,requested);
    const data=readSteps(v);
    if(active){
     const savedReference = v.proposalData?.scheduleReferenceDate;
     const fallback = p.createdAtUtc.slice(0, 10);
     const validDay = (value: unknown): value is string => typeof value === "string" && /^\d{4}-\d{2}-\d{2}$/.test(value) && Number.isFinite(Date.parse(value));
     setScheduleReference(validDay(savedReference) ? savedReference : validDay(fallback) ? fallback : localToday());
     setSteps(data);setScope({...ctx,projectId:p.projectId,versionId:v.versionId,coverImageDigest:v.coverImageDigest,privateDocumentDigest:v.privateDocumentDigest});loaded.current=requested;}
   }else if(active){setScheduleReference(localToday());setScope({...ctx,projectId:"",versionId:""});loaded.current=requested;}
  })().catch(()=>{if(active)setError("دریافت پیش‌نویس یا دسترسی حساب تأیید نشد. فقط نسخه جاری و قابل ویرایش پروژه‌های همین استارتاپ مجاز است.");});
  return()=>{active=false;};
 },[requested,retry]);
 const update=(s:number,f:string,i:number,v:string)=>{setSteps(old=>setCell(old,s,f,i,v));setNotice("");};
 const field = (section: number, name: string, row = 0, multiline = false, label = name) => {
  const numeric = name.includes("تومان") || name === "مقدار هدف";
  const value = cell(steps, section, name, row);
  const id = fieldId(section, name, row);
  const fieldError = issues.find(issue => issue.step === section && issue.field === name && issue.row === row)?.message;
  const placeholder = examples[name] ? `مثلاً ${examples[name]}` : undefined;
  if (section === 2 && (name === "تاریخ شروع" || name === "تاریخ پایان")) {
    const start = name === "تاریخ شروع";
    const selected = calendarDate(scheduleReference, value);
    const other = calendarDate(scheduleReference, cell(steps, section, start ? "تاریخ پایان" : "تاریخ شروع", row));
    const label = start ? "تاریخ شروع" : "تاریخ پایان";
    return <div key={name} className="startup-editor-field">
      <span>{label}</span>
      <PersianDatePicker id={id} label={label} value={selected} invalid={Boolean(fieldError)} disabled={busy || uncertain}
        min={start ? scheduleReference : other || scheduleReference}
        max={start ? other || undefined : undefined}
        onChange={picked => {
          const days = (Date.parse(picked) - Date.parse(scheduleReference)) / dayMilliseconds;
          update(section, name, row, picked ? String(days) : "");
        }} />
      {!selected && value.trim() && <small>مقدار قبلی: {toPersianDigits(value)}</small>}
      {fieldError && <small role="alert">{fieldError}</small>}
    </div>;
  }
  return <label key={name} className="startup-editor-field">
    <span>{label}</span>
    {multiline
      ? <textarea id={id} aria-invalid={Boolean(fieldError)} placeholder={placeholder} value={toPersianDigits(value)} onChange={event => update(section, name, row, toPersianDigits(event.target.value))} />
      : <input id={id} aria-invalid={Boolean(fieldError)} placeholder={placeholder}
          value={toPersianDigits(value)}
          onChange={event => update(section, name, row, numeric
            ? toAsciiDigits(event.target.value)
            : toPersianDigits(event.target.value))}
          maxLength={name === "عنوان پروژه" ? 200 : undefined}
          inputMode={numeric ? "numeric" : undefined}
        />}
    {fieldError && <small role="alert">{fieldError}</small>}
  </label>;
 };
 const rows=(s:number,fields:readonly string[],label:string)=> <div className="startup-editor-rows">
 {Array.from({length:rowCount(steps,s,fields)},(_,i)=><section className="startup-editor-row" key={i}><div className="aineh-section-title"><h3>{label} {(i+1).toLocaleString("fa-IR-u-nu-arabext")}</h3>{rowCount(steps,s,fields)>1&&<button type="button" className="aineh-action" onClick={()=>{setSteps(old=>resizeRows(old,s,fields,i));setNotice("");}}>حذف {label}</button>}</div><div className="startup-editor-grid">{fields.map(f=>field(s,f,i,false,s===2?phaseLabels[f]??f:f))}</div></section>)}
 <button type="button" className="aineh-action" onClick={()=>{setSteps(old=>resizeRows(old,s,fields));setNotice("");}}>افزودن {label}</button></div>;
 function move(n:number){setStep(n);setError("");editorTop.current?.scrollIntoView({block:"start"});}
 async function save(submit:boolean){
  if(!scope||uncertain||inFlight.current)return;
  const invalid = formIssues(steps, submit);
  if (invalid.length) {
   setValidationMode(submit ? "submit" : "draft");
   setError("");
   setNotice("");
   if (validationSummary.current) validationSummary.current.focus();
   else editorTop.current?.scrollIntoView({ block: "start" });
   return;
  }
  setValidationMode(undefined);
  inFlight.current=true;setBusy(true);setError("");setNotice("");
  let writeStarted = false;
  let draftSaved = false;
  try{
   const ctx=await getStartupOrganizationId();if(ctx.organizationId!==scope.organizationId)throw Error("scope_changed");
   if(scope.projectId){
    const latest=await getStartupProject(scope.projectId,ctx.accessToken);
    if(verifiedDraft(latest,ctx.organizationId,scope.projectId).versionId!==scope.versionId)throw Error("version_changed");
   }
   const input=makeInput(steps);
   input.proposalData.scheduleReferenceDate = scheduleReference;
   if(cover===null)input.cover={remove:true};
   else if(cover)input.cover={contentType:cover.type,dataBase64:await fileBase64(cover)};
   if (documentFile === null) input.privateDocument = { remove: true };
   else if (documentFile) input.privateDocument = { dataBase64: await fileBase64(documentFile) };
   writeStarted = true;
   const p=scope.projectId?await saveStartupProjectVersion(scope.projectId,input,ctx.accessToken,scope.versionId):await createStartupProject(ctx.organizationId,input,ctx.accessToken);
   const v=verifiedDraft(p,ctx.organizationId,scope.projectId||undefined);
   draftSaved = true;
   loaded.current=p.projectId;
   setScope({...scope,projectId:p.projectId,versionId:v.versionId,coverImageDigest:v.coverImageDigest,privateDocumentDigest:v.privateDocumentDigest});
   setCover(undefined);
   setDocumentFile(undefined);
   setParams({projectId:p.projectId},{replace:true});
   setNotice("پیش‌نویس ذخیره شد. از «پروژه‌های من» می‌توانید ادامه دهید.");
   if(submit){
    const result=await submitStartupProject(p.projectId,v.versionId,ctx.accessToken);
    if(result.projectId!==p.projectId||result.organizationId!==ctx.organizationId||result.status!=="submitted"||currentProjectVersion(result)?.versionId!==v.versionId)throw Error("submission_receipt");
    navigate(startupRoot+"/projects/"+encodeURIComponent(p.projectId),{replace:true});
   }
  }catch(e){
   if (e instanceof ApiError && e.code === "project_plan_incomplete") {
    setError("پیش‌نویس ذخیره شد. برای ارسال، این مورد را اصلاح کنید: " + e.message);
   } else if (e instanceof ApiError && e.code === "invalid_project_cover") {
    setStep(1);
    setError("تصویر قابل ذخیره نیست. فرمت، حجم، ابعاد و ثابت بودن فایل را بررسی کنید.");
   } else if (e instanceof ApiError && e.code === "invalid_project_private_document") {
    setStep(4);
    setError("فایل مستندات باید PDF معتبر و حداکثر ۲ مگابایت باشد.");
   } else if (e instanceof ApiError && e.status === 413) {
    setError("حجم فایل‌های پروژه برای ارسال زیاد است. تصویر یا PDF کم‌حجم‌تر انتخاب کنید.");
   } else if ((e instanceof Error && e.message === "version_changed")
       || (e instanceof ApiError && e.status === 409)) {
    setUncertain(true);
    setError("وضعیت یا نسخه پروژه تغییر کرده است. آخرین وضعیت را از «پروژه‌های من» بررسی کنید.");
   } else if (e instanceof ApiError && (e.status === 401 || e.status === 403)) {
    setError("دسترسی این حساب برای ثبت پروژه تأیید نشد. حساب استارتاپ را بررسی کنید.");
   } else {
    if (writeStarted) setUncertain(true);
    setError(draftSaved
      ? "پیش‌نویس ذخیره شد، اما نتیجه ارسال برای ارزیابی تأیید نشد. وضعیت آن را در «پروژه‌های من» بررسی کنید."
      : writeStarted ? "ذخیره پروژه تأیید نشد. پیش از تلاش دوباره، فهرست «پروژه‌های من» را بررسی کنید."
        : "آماده‌سازی فایل‌ها یا دریافت پیش‌نویس انجام نشد.");
   }
  }finally{inFlight.current=false;setBusy(false);}
 }
 const preview=publicPreview(steps);
 return <div ref={editorTop} className="startup-view startup-editor"><StartupHeader title={scope?.projectId?"ویرایش پیش‌نویس":"ثبت پروژه جدید"} subtitle="ثبت طرح هماهنگ‌شده با آینه و بازبینی اطلاعات قابل انتشار" actions={<Link className="aineh-action" to={startupRoot+"/projects"}>بازگشت به پروژه‌ها</Link>}/>
 {issues.length > 0 && <div ref={validationSummary} tabIndex={-1} className="aineh-review-card">
   <h2>{validationMode === "submit" ? "برای ارسال پروژه این موارد را تکمیل کنید" : "برای ذخیره پیش‌نویس این موارد را تکمیل کنید"}</h2>
   <ul>
     {issues.map((issue, index) => {
       const id = fieldId(issue.step, issue.field, issue.row);
       return <li key={id + index}>
         <button type="button" className="aineh-action" onClick={() => {
           if (step === issue.step) document.getElementById(id)?.focus();
           else { fieldToFocus.current = id; setStep(issue.step); }
         }}>{titles[issue.step - 1]} · {issue.message}</button>
       </li>;
     })}
   </ul>
 </div>}
 {error&&!scope&&<AinehNotice message={error} retry={()=>{loaded.current=null;setRetry(x=>x+1)}}/>}

 {!scope?!error&&<p role="status">در حال دریافت اطلاعات…</p>:<>
 <nav className="startup-editor-stepper" aria-label="مراحل ثبت پروژه">{titles.map((title,i)=><button type="button" key={title} aria-current={step===i+1?"step":undefined} disabled={busy} onClick={()=>move(i+1)}><b>{(i+1).toLocaleString("fa-IR-u-nu-arabext")}</b>{title}</button>)}</nav>
 <section className="aineh-review-card"><fieldset disabled={busy||uncertain} className="startup-editor-fields"><legend>{titles[step-1]}</legend>
 {step===1&&<><p className="aineh-muted">عنوان، حوزه اثر، منطقه و جامعه هدف در صفحه عمومی پروژه نمایش داده می‌شوند. شرح مسئله و راهکار نیز متن معرفی پروژه را تشکیل می‌دهند.</p><div className="startup-editor-grid">{basicFields.slice(0,4).map(f=>field(1,f))}</div>{field(1,"مسئله مشخص",0,true)}<section className="startup-editor-row startup-cover-editor">
 <h3>تصویر اصلی پروژه</h3>
 <ul className="aineh-muted">
   <li>تصویر افقی با نسبت پیشنهادی ۱۶ به ۹، مثلاً ۱۲۸۰ × ۷۲۰ پیکسل.</li>
   <li>فرمت JPG، PNG یا WebP ثابت، حداکثر ۵ مگابایت.</li>
   <li>حداکثر ۸٬۱۹۲ پیکسل در هر ضلع و ۲۴ میلیون پیکسل در مجموع.</li>
   <li>عکس روشن و واضح از فعالیت، محصول یا محل اجرای پروژه انتخاب کنید. از اسکرین‌شات، پوستر متن‌دار و تصویر حاوی اطلاعات شخصی استفاده نکنید.</li>
 </ul>
 <p className="aineh-muted">تصویر پس از انتشار نسخه مصوب در سایت عمومی نمایش داده می‌شود.</p>
 <input ref={coverInput} type="file" accept="image/jpeg,image/png,image/webp" hidden
   disabled={busy || uncertain} onChange={event => {
     const file = event.currentTarget.files?.[0];
     event.currentTarget.value = "";
     if (!file) return;
     if (!["image/jpeg", "image/png", "image/webp"].includes(file.type) || file.size <= 0 || file.size > 5 * 1024 * 1024) {
       setError("نوع یا حجم تصویر معتبر نیست. JPG، PNG یا WebP تا ۵ مگابایت انتخاب کنید.");
       return;
     }
     setCover(file);
     setError("");
     setNotice("");
   }} />
 {cover ? <>
   {coverPreview && <img className="startup-cover-preview" src={coverPreview} alt="پیش‌نمایش تصویر انتخاب‌شده" />}
   <p className="aineh-muted">تصویر هنوز ذخیره نشده است.</p>
 </> : cover === null ? <p className="aineh-muted">تصویر پس از ذخیره پیش‌نویس از نسخه جدید حذف می‌شود.</p>
   : scope.coverImageDigest ? <VerifiedProjectCover projectId={scope.projectId} versionId={scope.versionId} digest={scope.coverImageDigest} panel="startup" />
   : <p className="aineh-muted">هنوز تصویری انتخاب نشده است.</p>}
 <div className="startup-editor-actions">
   <button type="button" className="aineh-action" disabled={busy || uncertain} onClick={() => coverInput.current?.click()}>
     {cover || (cover !== null && scope.coverImageDigest) ? "تغییر تصویر" : "انتخاب تصویر"}
   </button>
   {(cover || (cover !== null && scope.coverImageDigest)) && <button type="button" className="aineh-action" disabled={busy || uncertain}
     onClick={() => { setCover(scope.coverImageDigest ? null : undefined); setError(""); setNotice(""); }}>
     حذف تصویر
   </button>}
   {cover !== undefined && scope.coverImageDigest && <button type="button" className="aineh-action" disabled={busy || uncertain}
     onClick={() => { setCover(undefined); setError(""); setNotice(""); }}>
     {cover === null ? "لغو حذف تصویر" : "لغو تغییر تصویر"}
   </button>}
 </div>
 </section></>}
 {step===2&&<>{field(2,"راهکار اجرایی",0,true)}<h3>مراحل اجرا</h3>
  {rows(2,phaseFields,"مرحله")}</>}
 {step===3&&<><h3>شاخص‌های تکمیلی پروژه</h3>{rows(3,kpiFields,"شاخص")}<h3>بودجه کل و شرایط پرداخت</h3><div className="startup-editor-grid">{["بودجه کل پروژه (تومان)","توضیح بودجه","شرایط پیش‌پرداخت پروژه"].map(f=>field(3,f))}</div><h3>ردیف‌های هزینه</h3>{rows(3,costFields,"ردیف هزینه")}</>}
 {step===4&&<>{field(4,"ریسک‌های اصلی و راهکار کاهش",0,true)}<div className="startup-editor-grid">{field(4,"زمان ارسال گزارش")}{field(4,"نوع مستندات")}</div><section className="startup-editor-row">
   <h3>مستندات خصوصی طرح</h3>
   <label className="startup-editor-field">فایل PDF، حداکثر ۲ مگابایت
     <input type="file" accept=".pdf,application/pdf" disabled={busy || uncertain} onChange={event => {
       const file = event.currentTarget.files?.[0];
       event.currentTarget.value = "";
       if (!file) return;
       if (!file.name.toLowerCase().endsWith(".pdf") || file.size <= 5 || file.size > 2 * 1024 * 1024) {
         setError("فایل مستندات باید PDF و حداکثر ۲ مگابایت باشد.");
         return;
       }
       setDocumentFile(file);
       setError("");
       setNotice("");
     }} />
   </label>
   {documentFile ? <p>{documentFile.name} · آماده ذخیره</p> : documentFile === null
     ? <p>مدرک از نسخه جدید حذف می‌شود.</p> : scope.privateDocumentDigest
     ? <ProjectPrivateDocumentDownload key={scope.versionId} projectId={scope.projectId} versionId={scope.versionId} digest={scope.privateDocumentDigest} panel="startup" />
     : <p>مدرکی ثبت نشده است.</p>}
   {documentFile !== undefined && <button type="button" className="aineh-action" disabled={busy || uncertain} onClick={() => setDocumentFile(undefined)}>لغو تغییر مدرک</button>}
   {documentFile === undefined && scope.privateDocumentDigest && <button type="button" className="aineh-action" disabled={busy || uncertain} onClick={() => setDocumentFile(null)}>حذف مدرک</button>}
 </section></>}
 </fieldset></section>
 {step===4&&<section className="aineh-review-card startup-editor-preview"><div className="aineh-section-title"><h2>پیش‌نمایش اطلاعات عمومی</h2><span className="aineh-status">منتشر نشده</span></div><p className="aineh-muted">پیش‌نمایش داده‌های پیشنهادی، نه تأیید یا انتشار. فقط نسخه مصوب ممکن است در سایت نمایش داده شود.</p>{cover?<img className="startup-cover-preview" src={coverPreview} alt="پیش‌نمایش تصویر پروژه"/>:cover!==null&&scope.coverImageDigest?<VerifiedProjectCover projectId={scope.projectId} versionId={scope.versionId} digest={scope.coverImageDigest} panel="startup"/>:null}<h3>{preview.title||"عنوان ثبت نشده"}</h3><dl><dt>استارتاپ</dt><dd>{scope.organizationName}</dd><dt>حوزه اثر</dt><dd>{preview.impactArea||"ثبت نشده"}</dd><dt>منطقه اجرا</dt><dd>{preview.region||"ثبت نشده"}</dd><dt>جامعه هدف</dt><dd>{preview.targetGroup||"ثبت نشده"}</dd><dt>هدف مالی</dt><dd>{formatMoney(preview.targetMinor===null?null:String(preview.targetMinor),preview.currency)}</dd></dl><p className="startup-editor-description">{preview.description||"شرح ثبت نشده"}</p><p className="aineh-muted">وضعیت، مبلغ جذب‌شده، زمان انتشار و گزارش‌های منتشرشده توسط سامانه تعیین می‌شوند. جزئیات داخلی و شواهد خصوصی در این پیش‌نمایش نیستند.</p></section>}
 {issues.length > 0 && <button type="button" className="aineh-action" onClick={()=>validationSummary.current?.focus()}>
   مشاهده {issues.length.toLocaleString("fa-IR-u-nu-arabext")} مورد نیازمند اصلاح
 </button>}
 {error && <div ref={saveFeedback}><AinehNotice message={error} /></div>}
 {notice && !error && <p role="status" className="aineh-approval-success">{notice}</p>}
 <div className="startup-editor-actions"><button type="button" className="aineh-action" disabled={busy||uncertain} onClick={()=>void save(false)}>ذخیره پیش‌نویس</button>{step>1&&<button type="button" className="aineh-action" disabled={busy} onClick={()=>move(step-1)}>مرحله قبل</button>}{step<4?<button className="aineh-action primary" type="button" disabled={busy} onClick={()=>move(step+1)}>مرحله بعد</button>:<button className="aineh-action primary" type="button" disabled={busy||uncertain} onClick={()=>void save(true)}>{busy?"در حال ثبت…":"ارسال پروژه برای ارزیابی"}</button>}</div>
 </>}</div>;
}

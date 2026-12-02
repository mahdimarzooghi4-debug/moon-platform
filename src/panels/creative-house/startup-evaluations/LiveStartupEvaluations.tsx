import { useEffect, useState, type FormEvent } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { AinehShell, AinehIcon, AinehNotice, Metric, ainehRoot } from "../AinehShell";
import { getValidSession, toPersianLoginDigits } from "../../../auth/oidc";
import { splitStartupDescription } from "./description-layout";
import { approveStartupApplication, rejectStartupApplication, downloadStartupAttachment, listStartupApplications,
  startupApplicationStatus, type StartupApplication, type StartupAttachment } from "../../../features/startup-registration/api";
import "./startup-workspace.css";

const apiBase = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const listPath = ainehRoot + "/startup-evaluations";
const fa = new Intl.NumberFormat("fa-IR");
const attachments = [
  ["hasPitchDeck", "pitchDeck", "فایل معرفی استارتاپ"],
  ["hasLogo", "logo", "نشان تجاری"],
  ["hasLegalDocument", "legalDocument", "مدرک حقوقی"],
  ["hasIdentityDocument", "identityDocument", "مدرک هویتی نماینده"],
] as const satisfies readonly (readonly [keyof StartupApplication, StartupAttachment | "pitchDeck", string])[];
const rejectionOptions = [
  {
    "code": "OUTSIDE_MISSION",
    "label": "فعالیت خارج از حوزه مأموریت آینه"
  },
  {
    "code": "NO_PROTOTYPE",
    "label": "نداشتن محصول یا نمونه اولیه"
  },
  {
    "code": "NO_TEAM",
    "label": "نداشتن تیم اجرایی مناسب"
  },
  {
    "code": "UNCLEAR_BUSINESS_MODEL",
    "label": "مشخص نبودن مدل کسب‌وکار"
  },
  {
    "code": "NO_INNOVATION",
    "label": "نداشتن جنبه نوآورانه"
  },
  {
    "code": "INSUFFICIENT_DOCUMENTS",
    "label": "ناکافی بودن مستندات"
  },
  {
    "code": "DUPLICATE_APPLICATION",
    "label": "تکراری بودن درخواست"
  }
] as const;
const knownStatuses = ["pending_review","pending_activation","approved","rejected"] as const;
const statusLabel = (status:string) => knownStatuses.some(value=>value===status) ? startupApplicationStatus(status) : "وضعیت ثبت‌شده نامشخص";
function Status({status}:{status:string}) {
  const tone = status==="approved"?"green":status==="rejected"?"red":status==="pending_review"?"gold":status==="pending_activation"?"blue":"neutral";
  return <span className={"aineh-case-status "+tone}><i aria-hidden="true"/>{statusLabel(status)}</span>;
}
function date(value:string){const d=new Date(value);return Number.isNaN(d.getTime())?"ناموجود":d.toLocaleDateString("fa-IR");}
function Glyph({kind}:{kind:"search"|"back"|"document"|"shield"|"download"|"arrow"}){
  return <svg aria-hidden="true" width="21" height="21" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round">
    {kind==="search"?<><circle cx="10.5" cy="10.5" r="6.5"/><path d="m16 16 4 4"/></>:kind==="document"?<><path d="M7 3h7l5 5v13H5V3h2m7 0v6h5M8 13h8m-8 4h6"/></>:kind==="shield"?<><path d="M12 3 4 6v6c0 5 4 8 8 10 4-2 8-5 8-10V6z"/><path d="m8 12 3 3 5-6"/></>:kind==="download"?<><path d="M12 3v12m-5-5 5 5 5-5M4 16v5h16v-5"/></>:kind==="back"?<path d="M4 12h16m-6-6 6 6-6 6"/>:<path d="m14 6-6 6 6 6"/>}
  </svg>;
}
export default function LiveStartupEvaluations(){
  const [params,setParams]=useSearchParams();
  const id=params.get("application");
  const rawPage=Number(params.get("page")??"1");
  const page=Number.isSafeInteger(rawPage)&&rawPage>=1&&rawPage<=Math.floor(2147483647/50)?rawPage:1;
  const [revision,setRevision]=useState(0);
  const [result,setResult]=useState<{key:string;items:StartupApplication[]} | null>(null);
  const [loadError,setLoadError]=useState<{key:string;message:string}|null>(null);
  const [search,setSearch]=useState("");
  const [filter,setFilter]=useState("all");
  const key=String(page)+":"+String(id)+":"+revision;
  const items=result?.key===key?result.items:null;
  const error=loadError?.key===key?loadError.message:"";
  const refresh=()=>setRevision(x=>x+1);
  const listUrl=listPath+(page===1?"":"?"+new URLSearchParams({page:String(page)}));
  useEffect(()=>{
    const controller=new AbortController();
    if(id&&!/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(id)){
      setLoadError({key,message:"شناسه پرونده معتبر نیست."});
      return ()=>controller.abort();
    }
    listStartupApplications(id?1:page,controller.signal,id??undefined)
      .then(rows=>{if(!controller.signal.aborted)setResult({key,items:id?rows.filter(row=>row.id.toLowerCase()===id.toLowerCase()):rows});})
      .catch((cause:unknown)=>{if(!controller.signal.aborted)setLoadError({key,message:cause instanceof Error?cause.message:"دریافت پرونده انجام نشد."});});
    return ()=>controller.abort();
  },[key,id,page]);

  if(id){
    const item=items?.[0];
    return <AinehShell title="بررسی پرونده استارتاپ" subtitle="اطلاعات ثبت‌شده، مستندات و تصمیم نهایی" actions={<Link className="aineh-action" to={listUrl}><Glyph kind="back"/>بازگشت به فهرست</Link>}>
      <nav className="aineh-case-breadcrumb" aria-label="مسیر صفحه"><Link to={listUrl}>ارزیابی استارتاپ‌ها</Link><Glyph kind="arrow"/><span>جزئیات پرونده</span></nav>
      {error?<AinehNotice message={error} retry={refresh}/>:!items?<div className="aineh-review-card aineh-empty" role="status">در حال دریافت پرونده…</div>:!item?<div className="aineh-review-card aineh-empty">پرونده موردنظر در اطلاعات قابل دسترسی یافت نشد.</div>:<CaseDetail key={item.id} item={item} refresh={refresh}/>}
    </AinehShell>;
  }
  const normalized=(value:string)=>value.normalize("NFKC").replace(/ي/g,"ی").replace(/ك/g,"ک").toLocaleLowerCase("fa-IR");
  const term=normalized(search.trim());
  const filtered=items?.filter(item=>(filter==="all"||item.status===filter)&&(!term||[item.name,item.contactName].some(value=>normalized(value).includes(term))));
  const loading=!items&&!error;
  const count=(status:string)=>items?items.filter(item=>item.status===status).length:null;
  return <AinehShell title="ارزیابی استارتاپ‌ها" subtitle="مدیریت پرونده‌های ثبت‌نام، بررسی مستندات و فعال‌سازی حساب" actions={<button type="button" disabled={loading} onClick={refresh}>به‌روزرسانی</button>}>
    <section aria-labelledby="aineh-startup-counts"><div className="aineh-section-title"><h2 id="aineh-startup-counts"><AinehIcon name="kpi-startups"/>وضعیت پرونده‌های همین صفحه</h2></div><div className="aineh-metrics aineh-startup-metrics">
      <Metric label="در انتظار بررسی" value={count("pending_review")} icon="kpi-startups" tone="gold" loading={loading}/>
      <Metric label="در انتظار فعال‌سازی" value={count("pending_activation")} icon="kpi-startups" loading={loading}/>
      <Metric label="فعال شده" value={count("approved")} icon="kpi-startups" tone="green" loading={loading}/>
      <Metric label="کل پرونده‌های این صفحه" value={items?.length??null} icon="kpi-startups" tone="slate" loading={loading}/>
    </div></section>
    <section className="aineh-review-card aineh-case-list" aria-labelledby="startup-applications-title">
      <div className="aineh-case-list-heading"><div><h2 id="startup-applications-title">پرونده‌های ثبت‌نام</h2><p className="aineh-muted">برای مشاهده اطلاعات و مدارک، پرونده موردنظر را باز کنید.</p></div><span className="aineh-case-count">{items?fa.format(items.length)+" پرونده در این صفحه":"—"}</span></div>
      <div className="aineh-case-toolbar"><label className="aineh-case-search"><span>جست‌وجو در همین صفحه</span><span className="aineh-case-input"><Glyph kind="search"/><input type="search" maxLength={200} value={search} onChange={event=>setSearch(event.target.value)} placeholder="نام استارتاپ یا نماینده"/></span></label>
        <label className="aineh-case-filter"><span>وضعیت پرونده</span><select value={filter} onChange={event=>setFilter(event.target.value)}><option value="all">همه وضعیت‌ها</option>{knownStatuses.map(status=><option key={status} value={status}>{statusLabel(status)}</option>)}</select></label>
        <button type="button" className="aineh-clear-filter" onClick={()=>{setSearch("");setFilter("all");}}>پاک کردن فیلتر</button></div>
      {error?<AinehNotice message={error} retry={refresh}/>:loading?<div className="aineh-empty" role="status">در حال دریافت پرونده‌ها…</div>:items?.length===0?<div className="aineh-case-empty"><Glyph kind="document"/><strong>در این صفحه پرونده‌ای وجود ندارد.</strong></div>:filtered?.length===0?<div className="aineh-case-empty"><Glyph kind="search"/><strong>پرونده‌ای مطابق فیلترهای این صفحه یافت نشد.</strong><button type="button" onClick={()=>{setSearch("");setFilter("all");}}>نمایش همه پرونده‌های صفحه</button></div>:<div className="aineh-case-table-wrap"><table className="aineh-case-table"><thead><tr><th scope="col">استارتاپ</th><th scope="col">نماینده</th><th scope="col">تاریخ ثبت</th><th scope="col">وضعیت</th><th scope="col">مدارک ثبت‌شده</th><th scope="col">بررسی پرونده</th></tr></thead><tbody>
      {filtered?.map(item=><tr key={item.id}>
        <td><span className="aineh-case-company"><span className="aineh-case-avatar"><AinehIcon name="kpi-startups"/></span><strong>{item.name}</strong></span></td>
        <td>{item.contactName||"ثبت نشده"}</td><td>{date(item.submittedAtUtc)}</td><td><Status status={item.status}/></td>
        <td><span className="aineh-case-doc-count"><Glyph kind="document"/>{fa.format(attachments.filter(([flag])=>item[flag]).length)} فایل</span></td>
        <td><Link className="aineh-case-open" to={listPath+"?"+new URLSearchParams({page:String(page),application:item.id})}>مشاهده پرونده<Glyph kind="arrow"/></Link></td>
      </tr>)}</tbody></table></div>}
      <div className="aineh-case-footer"><span className="aineh-muted">{items?fa.format(filtered?.length??0)+" مورد از "+fa.format(items.length)+" پرونده دریافت‌شده":"پرونده‌های ثبت‌نام"}</span><nav aria-label="صفحه‌بندی پرونده‌ها"><button type="button" disabled={page===1||loading} onClick={()=>setParams({page:String(page-1)})}>قبلی</button><span>صفحه {fa.format(page)}</span><button type="button" disabled={items?.length!==50} onClick={()=>setParams({page:String(page+1)})}>بعدی</button></nav></div>
    </section>
  </AinehShell>;
}

function CaseDetail({item,refresh}:{item:StartupApplication;refresh:()=>void}){
  const [permission,setPermission]=useState<"loading"|"allowed"|"denied"|"unavailable">("loading");
  const [pending,setPending]=useState(false);
  const [confirmed,setConfirmed]=useState(false);
  const [rejectionReason,setRejectionReason]=useState("");
  const [rejectConfirmed,setRejectConfirmed]=useState(false);
  const [rejectCommandId,setRejectCommandId]=useState("");
  const [error,setError]=useState("");
  const [notice,setNotice]=useState("");
  const [downloading,setDownloading]=useState("");
  useEffect(()=>{
    let active=true;
    void (async()=>{
      const session=await getValidSession();if(!session)throw Error("session");
      const response = await fetch(apiBase + "/api/v1/creative-house/project-access", {
        cache: "no-store",
        headers: { Authorization: "Bearer " + session.accessToken },
      });
      if (!response.ok) throw Error("approval_authority_unavailable");
      const access: { canApproveStartupRepresentative?: boolean } = await response.json();
      if (active) setPermission(access.canApproveStartupRepresentative === true ? "allowed" : "denied");
    })().catch(()=>{if(active)setPermission("unavailable");});
    return()=>{active=false};
  },[item.id]);
  async function reject(event:FormEvent<HTMLFormElement>){
    event.preventDefault();
    const reason=rejectionReason.trim();
    if(pending||permission!=="allowed"||item.status!=="pending_review"||!rejectConfirmed||!rejectionOptions.some(option=>option.code===reason))return;
    if(new FormData(event.currentTarget).get("confirmReject")!=="yes")return;
    setError("");setNotice("");setPending(true);
    const commandId=rejectCommandId||crypto.randomUUID();
    setRejectCommandId(commandId);
    try{
      await rejectStartupApplication(item.id,reason,commandId);
      setRejectCommandId("");setRejectConfirmed(false);setRejectionReason("");
      setNotice("رد درخواست ثبت و اطلاع‌رسانی پیامکی در صف ارسال قرار گرفت.");refresh();
    }catch(cause){setError(cause instanceof Error?cause.message:"رد درخواست انجام نشد.");}
    finally{setPending(false);}
  }
  async function approve(event:FormEvent<HTMLFormElement>){
    event.preventDefault();
    if(pending||rejectCommandId||permission!=="allowed"||!confirmed||!["pending_review","pending_activation"].includes(item.status))return;
    if(new FormData(event.currentTarget).get("confirmReview")!=="yes")return;
    setError("");setNotice("");setPending(true);
    try{
      await approveStartupApplication(item.id,true);
      // The next render reads the authoritative persisted status, not an optimistic status.
      setConfirmed(false);setNotice("درخواست تأیید ثبت شد؛ وضعیت پرونده دوباره دریافت می‌شود.");refresh();
    }catch(cause){setError(cause instanceof Error?cause.message:"تأیید انجام نشد.");}
    finally{setPending(false);}
  }
  return <>
    <section className="aineh-review-card aineh-case-hero"><span className="aineh-case-hero-icon"><AinehIcon name="kpi-startups"/></span><div><p className="aineh-muted">پرونده ثبت‌نام استارتاپ</p><h2>{item.name}</h2><p className="aineh-muted">تاریخ ارسال: {date(item.submittedAtUtc)}</p></div><Status status={item.status}/></section>
    <div className="aineh-case-detail-grid">
      <section className="aineh-review-card aineh-case-detail-card"><h2><AinehIcon name="kpi-startups"/>اطلاعات نماینده</h2><dl className="aineh-case-field-grid">
        <ReviewField label="نام نماینده" value={item.contactName}/><ReviewField label="شماره موبایل" value={item.mobile ? toPersianLoginDigits(item.mobile) : item.mobile} ltr/><ReviewField label="ایمیل" value={item.email}/><ReviewField label="کد ملی نماینده" value={item.nationalId ? toPersianLoginDigits(item.nationalId) : item.nationalId} ltr/>
      </dl></section>
      <section className="aineh-review-card aineh-case-detail-card"><h2><Glyph kind="document"/>محصول و تیم</h2><dl className="aineh-case-field-grid"><ReviewField label="محصول" value={item.product}/><ReviewField label="جامعه هدف" value={item.audience}/><ReviewField label="تیم" value={item.team}/></dl></section>
      <section className="aineh-review-card aineh-case-detail-card aineh-case-description"><h2><Glyph kind="document"/>راهکار و اطلاعات تکمیلی</h2><DescriptionDetail description={item.description}/></section>
      <section className="aineh-review-card aineh-case-detail-card aineh-case-attachments"><h2><Glyph kind="document"/>مستندات پرونده</h2><p className="aineh-muted">فقط فایل‌های ثبت‌شده و قابل دریافت نمایش داده می‌شوند.</p><div className="aineh-case-doc-grid">
      {attachments.map(([flag,kind,label])=><article key={kind} className="aineh-case-document"><span className="aineh-case-document-icon"><Glyph kind="document"/></span><div><strong>{label}</strong><small>{item[flag]?"فایل ثبت شده":"ثبت نشده"}</small></div>{item[flag]&&<button type="button" disabled={Boolean(downloading)} onClick={async()=>{setError("");setDownloading(kind);try{await downloadStartupAttachment(item.id,kind);}catch(cause){setError(cause instanceof Error?cause.message:"دریافت فایل انجام نشد.");}finally{setDownloading("");}}}><Glyph kind="download"/>{downloading===kind?"در حال دریافت…":"دریافت"}</button>}</article>)}
      </div></section>
    </div>
    {error&&<AinehNotice message={error}/>}
    {notice&&<p role="status" className="aineh-approval-success">{notice}</p>}
    <section className="aineh-review-card aineh-case-decision" aria-label="تصمیم نهایی پرونده">
      <div className="aineh-case-decision-head"><span className="aineh-case-document-icon"><Glyph kind="shield"/></span><div><h2>تصمیم نهایی و فعال‌سازی حساب</h2><p className="aineh-muted">ورود استارتاپ با شماره موبایل ثبت‌شده و کد یک‌بارمصرف انجام می‌شود.</p></div><span className="aineh-case-status blue"><i/>ورود پیامکی</span></div>
      {item.status==="approved"?<p className="aineh-case-approved" role="status">حساب استارتاپ تأیید و فعال شده است.</p>:item.status==="rejected"?<div className="aineh-case-rejected" role="status"><strong>درخواست رد شده است.</strong><p>دلیل رد: {item.rejectionReason||"دلیل ثبت‌شده‌ای موجود نیست."}</p></div>:!["pending_review","pending_activation"].includes(item.status)?<p className="aineh-muted">عملیات تصمیم‌گیری برای وضعیت فعلی پرونده در دسترس نیست.</p>:permission==="loading"?<p role="status">در حال بررسی مجوز تصمیم‌گیری…</p>:permission!=="allowed"?<p className="aineh-scope-note"> {permission==="denied"?"حساب شما مجوز مشاهده پرونده دارد؛ ثبت تصمیم نهایی به اختیار مدیر خانه خلاق نیاز دارد.":"مجوز ثبت تصمیم نهایی قابل بررسی نیست؛ صفحه را دوباره بارگذاری کنید."}</p>:<>
      {item.status==="pending_activation"&&<p className="aineh-scope-note">درخواست تأیید قبلاً ثبت شده و حساب در مرحله فعال‌سازی است. رد مستقیم در این مرحله مجاز نیست؛ حساب مرکزی و سوابق آن نباید بدون فرآیند مستقل تغییر کنند.</p>}
      <form className="aineh-case-decision-form" onSubmit={approve}>
        <label className="aineh-approval-confirm"><input name="confirmReview" type="checkbox" value="yes" required checked={confirmed} disabled={pending} onChange={event=>setConfirmed(event.target.checked)}/><span>{item.status==="pending_activation"?"ادامه فعال‌سازی همین پرونده را تأیید می‌کنم.":"اطلاعات و مدارک پرونده را بررسی کرده‌ام و تأیید نهایی را ثبت می‌کنم."}</span></label>
        <button type="submit" className="aineh-case-primary" disabled={pending||!!rejectCommandId||!confirmed}><Glyph kind="shield"/>{pending?"در حال ثبت و فعال‌سازی…":item.status==="pending_activation"?"ادامه فعال‌سازی":"تأیید و فعال‌سازی ورود پیامکی"}</button>
      </form>
      {item.status==="pending_review"&&<form className="aineh-case-rejection-form" onSubmit={reject}>
        <label className="aineh-rejection-reason"><span>دلیل رد درخواست <b>(الزامی)</b></span><select name="rejectionReason" required value={rejectionReason} disabled={pending||!!rejectCommandId} onChange={event=>{setRejectionReason(event.target.value);setRejectConfirmed(false);}}><option value="">انتخاب دلیل رد</option>{rejectionOptions.map(option=><option key={option.code} value={option.code}>{option.label}</option>)}</select></label>
        <label className="aineh-approval-confirm"><input name="confirmReject" type="checkbox" value="yes" required checked={rejectConfirmed} disabled={pending} onChange={event=>setRejectConfirmed(event.target.checked)}/><span>پرونده را بررسی کرده‌ام و ثبت رد درخواست و ارسال دلیل به متقاضی را تأیید می‌کنم.</span></label>
        <button type="submit" className="aineh-case-danger" disabled={pending||!rejectConfirmed||!rejectionReason.trim()}>{pending?"در حال ثبت رد درخواست…":"رد درخواست استارتاپ"}</button>
      </form>}
      </>}
    </section>
  </>;
}
function DescriptionDetail({description}:{description:string}) {
  const {narrative,groups}=splitStartupDescription(description);
  return <div className="aineh-description-layout">
    {narrative&&<div className="aineh-case-description-text"><h3>شرح راهکار و توضیحات</h3><div>{narrative}</div></div>}
    {groups.map(group=><section key={group.title} className="aineh-description-group"><h3>{group.title}</h3><dl className="aineh-case-field-grid">{group.fields.map((field,index)=><ReviewField key={field.label+index} label={field.label} value={field.value} wide={field.wide}/>)}</dl></section>)}
    {!narrative&&!groups.length&&<p className="aineh-muted">اطلاعاتی ثبت نشده است.</p>}
  </div>;
}
function ReviewField({label,value,ltr=false,wide=false}:{label:string;value?:string;ltr?:boolean;wide?:boolean}){return <div className={"aineh-case-field"+(wide?" aineh-field-wide":"")}><dt>{label}</dt><dd><bdi dir={ltr?"ltr":undefined}>{value||"ثبت نشده"}</bdi></dd></div>;}

import {useEffect,useRef,useState,type FormEvent} from "react";
import {getValidSession} from "../../auth/oidc";
import {companyAccessMessage} from "./company-access";

type Profile={name:string;nationalIdentifier:string;registrationNumber:string;legalForm:string;registrationDate:string;activityField:string;province:string;city:string;address:string;email:string;telephone?:string;representativeFirstName:string;representativeLastName:string;representativeNationalId:string;representativePosition:string;mobile:string;taxFileStatus:string;economicCode:string;taxIdentifier:string;submittedAtUtc:string;hasRepresentativeLetter:boolean;hasEstablishmentNotice:boolean;hasArticles:boolean;hasLatestChanges:boolean};
type Settings={profile:Profile;requests:{firstName:string;lastName:string;requestedAtUtc:string;status:string;reviewReason?:string}[]};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const path="/api/v1/company-panel/settings";
const dates=new Intl.DateTimeFormat("fa-IR",{dateStyle:"medium",timeZone:"Asia/Tehran"});
const date=(v:string)=>dates.format(new Date(v));
const messages:Record<string,string>={company_profile_unavailable:"پرونده تأییدشده شرکت قابل دریافت نیست.",invalid_representative_request:"اطلاعات و مدارک نماینده را بررسی کنید.",invalid_representative_document:"فرمت مدرک باید PDF، PNG یا JPEG باشد.",representative_request_pending:"برای این شرکت قبلاً درخواست ثبت شده است.",representative_request_conflict:"محتوای درخواست تغییر کرده است."};
async function call(signal?:AbortSignal,body?:FormData){
 const session=await getValidSession();if(!session)throw Error("نشست کاربری در دسترس نیست.");
 const response=await fetch(base+path+(body?"/representative-change":""),{method:body?"POST":"GET",body,signal,cache:"no-store",headers:{Authorization:"Bearer "+session.accessToken}});
 if(!response.ok){const e=await response.json().catch(()=>null);throw Error(response.status===403?await companyAccessMessage("دسترسی به پرونده شرکت تأیید نشد.",signal):messages[e?.code]??"دریافت یا ثبت اطلاعات انجام نشد.");}
 return response.json();
}
function Fields({items}:{items:[string,string|undefined][]}){return <dl className="company-settings-fields">{items.map(([label,value])=><div key={label}><dt>{label}</dt><dd>{value||"ثبت نشده"}</dd></div>)}</dl>}
export function CompanySettings({companyName}:{companyName:string}){
 const [data,setData]=useState<Settings>(),[error,setError]=useState(""),[notice,setNotice]=useState(""),[open,setOpen]=useState(false),[busy,setBusy]=useState(false),[revision,setRevision]=useState(0);
 const requestId=useRef<string|null>(null),submitted=useRef(false);
 useEffect(()=>{const c=new AbortController();setData(undefined);setError("");void call(c.signal).then(v=>{if(!c.signal.aborted)setData(v)}).catch(e=>{if(!c.signal.aborted)setError(e.message)});return()=>c.abort()},[revision]);
 async function submit(event:FormEvent<HTMLFormElement>){event.preventDefault();if(submitted.current)return;const form=new FormData(event.currentTarget);
 const file=form.get("letter");if(!(file instanceof File)||file.size===0||file.size>10485760){setNotice("مدرک معرفی نماینده تا ۱۰ مگابایت الزامی است.");return;}
 for(const field of ["nationalId","mobile"]){form.set(field,String(form.get(field)??"").replace(/[۰-۹٠-٩]/g,d=>String(d.charCodeAt(0)-(d>="۰"?1776:1632))));}
 requestId.current??=crypto.randomUUID();form.set("requestId",requestId.current);submitted.current=true;setBusy(true);setNotice("");
 try{await call(undefined,form);requestId.current=null;setOpen(false);setNotice("درخواست تغییر نماینده ثبت شد. دسترسی نماینده فعلی تغییر نکرده است.");setRevision(x=>x+1)}catch(e){setNotice((e as Error).message)}finally{setBusy(false);submitted.current=false;}
 }
 const p=data?.profile;
 return <div className="company-settings"><section className="company-live-card company-settings-banner"><span className="company-settings-avatar" aria-hidden="true">ش</span><div><h2>{companyName}</h2><p>اطلاعات حساب و پرونده شرکت</p></div><span className="company-payment-status is-recorded">عضویت فعال</span></section>
 {notice&&<p role="status">{notice}</p>}
 {error?<section className="company-live-card"><p role="alert">{error}</p><button onClick={()=>setRevision(x=>x+1)}>تلاش مجدد</button></section>:!p?<p role="status">در حال دریافت پرونده شرکت…</p>:<>
 <section className="company-live-card"><h2>اطلاعات حقوقی شرکت</h2><Fields items={[["نام شرکت",p.name],["شناسه ملی",p.nationalIdentifier],["شماره ثبت",p.registrationNumber],["نوع حقوقی",p.legalForm],["تاریخ ثبت",p.registrationDate],["حوزه فعالیت",p.activityField],["استان و شهر",p.province+"، "+p.city],["نشانی",p.address],["ایمیل",p.email],["تلفن",p.telephone],["تاریخ ارسال پرونده",date(p.submittedAtUtc)]]}/></section>
 <section className="company-live-card"><div className="company-settings-heading"><h2>نماینده ثبت‌شده شرکت</h2><button type="button" disabled={!!data?.requests.some(r=>r.status!=="rejected")||busy} onClick={()=>setOpen(x=>!x)}>{open?"بستن فرم":"درخواست تغییر نماینده شرکت"}</button></div><Fields items={[["نام و نام خانوادگی",p.representativeFirstName+" "+p.representativeLastName],["کد ملی",p.representativeNationalId],["شماره موبایل",p.mobile],["سمت",p.representativePosition]]}/>
 {open&&<form className="company-settings-form" onSubmit={submit}><p>ثبت درخواست به معنی تأیید یا تغییر حساب ورود نیست.</p><fieldset disabled={busy}><label>نام نماینده جدید<input name="firstName" required maxLength={100}/></label><label>نام خانوادگی<input name="lastName" required maxLength={100}/></label><label>کد ملی<input name="nationalId" required inputMode="numeric" maxLength={10}/></label><label>شماره موبایل<input name="mobile" required inputMode="tel" maxLength={11}/></label><label>سمت<input name="position" required maxLength={120}/></label><label>مدرک معرفی نماینده<input type="file" name="letter" required accept=".pdf,.png,.jpg,.jpeg"/></label><label className="company-settings-wide">دلیل تغییر<textarea name="reason" required maxLength={2000}/></label><button type="submit">{busy?"در حال ثبت…":"ثبت درخواست"}</button></fieldset></form>}
 {data?.requests.map((r,i)=><div key={i} className="company-settings-request"><strong>{r.firstName} {r.lastName}</strong><span>{date(r.requestedAtUtc)}</span><span className="company-payment-status is-review">{r.status==="rejected"?"ردشده":r.status==="documents_approved"?"مدارک تأیید شد؛ انتقال حساب انجام نشده":"ثبت‌شده؛ در انتظار بررسی"}</span>{r.reviewReason&&<p>{r.reviewReason}</p>}</div>)}</section>
 <section className="company-live-card"><h2>اسناد و اطلاعات مالیاتی</h2><Fields items={[["کد اقتصادی",p.economicCode],["شناسه مالیاتی",p.taxIdentifier],["وضعیت پرونده (ثبت‌شده)",p.taxFileStatus],["معرفی‌نامه نماینده",p.hasRepresentativeLetter?"ثبت شده":"ثبت نشده"],["آگهی تأسیس",p.hasEstablishmentNotice?"ثبت شده":"ثبت نشده"],["اساسنامه",p.hasArticles?"ثبت شده":"ثبت نشده"],["آخرین تغییرات",p.hasLatestChanges?"ثبت شده":"ثبت نشده"]]}/></section>
 </>}</div>
}

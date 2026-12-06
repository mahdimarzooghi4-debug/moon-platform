import {useEffect,useState} from "react";
import {getValidSession} from "../../auth/oidc";
import {companyAccessMessage} from "./company-access";

type Profile={name:string;nationalIdentifier:string;registrationNumber:string;legalForm:string;registrationDate:string;activityField:string;province:string;city:string;address:string;email:string;telephone?:string;representativeFirstName:string;representativeLastName:string;representativeNationalId:string;representativePosition:string;mobile:string;taxFileStatus:string;economicCode:string;taxIdentifier:string;submittedAtUtc:string;hasRepresentativeLetter:boolean;hasEstablishmentNotice:boolean;hasArticles:boolean;hasLatestChanges:boolean};
type Settings={profile:Profile};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const path="/api/v1/company-panel/settings";
const dates=new Intl.DateTimeFormat("fa-IR",{dateStyle:"medium",timeZone:"Asia/Tehran"});
const date=(v:string)=>dates.format(new Date(v));
async function call(signal?:AbortSignal){
 const session=await getValidSession();if(!session)throw Error("نشست کاربری در دسترس نیست.");
 const response=await fetch(base+path,{signal,cache:"no-store",headers:{Authorization:"Bearer "+session.accessToken}});
 if(!response.ok){const e=await response.json().catch(()=>null);throw Error(response.status===403?await companyAccessMessage("دسترسی به پرونده شرکت تأیید نشد.",signal):e?.code==="company_profile_unavailable"?"پرونده تأییدشده شرکت قابل دریافت نیست.":"دریافت اطلاعات انجام نشد.");}
 return response.json();
}
function Fields({items}:{items:[string,string|undefined][]}){return <dl className="company-settings-fields">{items.map(([label,value])=><div key={label}><dt>{label}</dt><dd>{value||"ثبت نشده"}</dd></div>)}</dl>}
export function CompanySettings({companyName}:{companyName:string}){
 const [data,setData]=useState<Settings>(),[error,setError]=useState(""),[revision,setRevision]=useState(0);
 useEffect(()=>{const c=new AbortController();setData(undefined);setError("");void call(c.signal).then(v=>{if(!c.signal.aborted)setData(v)}).catch(e=>{if(!c.signal.aborted)setError(e.message)});return()=>c.abort()},[revision]);
 const p=data?.profile;
 return <div className="company-settings"><section className="company-live-card company-settings-banner"><span className="company-settings-avatar" aria-hidden="true">ش</span><div><h2>{companyName}</h2><p>اطلاعات حساب و پرونده شرکت</p></div><span className="company-payment-status is-recorded">عضویت فعال</span></section>
 {error?<section className="company-live-card"><p role="alert">{error}</p><button onClick={()=>setRevision(x=>x+1)}>تلاش مجدد</button></section>:!p?<p role="status">در حال دریافت پرونده شرکت…</p>:<>
 <section className="company-live-card"><h2>اطلاعات حقوقی شرکت</h2><Fields items={[["نام شرکت",p.name],["شناسه ملی",p.nationalIdentifier],["شماره ثبت",p.registrationNumber],["نوع حقوقی",p.legalForm],["تاریخ ثبت",p.registrationDate],["حوزه فعالیت",p.activityField],["استان و شهر",p.province+"، "+p.city],["نشانی",p.address],["ایمیل",p.email],["تلفن",p.telephone],["تاریخ ارسال پرونده",date(p.submittedAtUtc)]]}/></section>
 <section className="company-live-card"><h2>نماینده ثبت‌شده شرکت</h2><p>برای تغییر نماینده شرکت، با مدیر سامانه ماه تماس بگیرید.</p><Fields items={[["نام و نام خانوادگی",p.representativeFirstName+" "+p.representativeLastName],["کد ملی",p.representativeNationalId],["شماره موبایل",p.mobile],["سمت",p.representativePosition]]}/>
</section>
 <section className="company-live-card"><h2>اسناد و اطلاعات مالیاتی</h2><Fields items={[["کد اقتصادی",p.economicCode],["شناسه مالیاتی",p.taxIdentifier],["وضعیت پرونده (ثبت‌شده)",p.taxFileStatus],["معرفی‌نامه نماینده",p.hasRepresentativeLetter?"ثبت شده":"ثبت نشده"],["آگهی تأسیس",p.hasEstablishmentNotice?"ثبت شده":"ثبت نشده"],["اساسنامه",p.hasArticles?"ثبت شده":"ثبت نشده"],["آخرین تغییرات",p.hasLatestChanges?"ثبت شده":"ثبت نشده"]]}/></section>
 </>}</div>
}

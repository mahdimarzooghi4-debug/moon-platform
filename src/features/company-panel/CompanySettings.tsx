import {useEffect,useState} from "react";
import {getValidSession} from "../../auth/oidc";
import {companyAccessMessage} from "./company-access";
import {persianDisplayDigits} from "./display-digits";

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
function Fields({items,available}:{items:[string,string|undefined][];available:boolean}){return <dl className="company-settings-fields">{items.map(([label,value])=><div key={label}><dt>{label}</dt><dd>{available?(value?(label==="ایمیل"?value:persianDisplayDigits(value)):"ثبت نشده"):"—"}</dd></div>)}</dl>}
const documentStatus=(value:boolean|undefined)=>value===undefined?undefined:value?"ثبت شده":"ثبت نشده";
export function CompanySettings({companyName}:{companyName:string}){
 const [data,setData]=useState<Settings>(),[error,setError]=useState(""),[revision,setRevision]=useState(0);
 useEffect(()=>{const c=new AbortController();setData(undefined);setError("");void call(c.signal).then(v=>{if(!c.signal.aborted)setData(v)}).catch(e=>{if(!c.signal.aborted)setError(e.message)});return()=>c.abort()},[revision]);
 const p=data?.profile;
 const available=!!p&&!error;
 return <div className="company-settings"><section className="company-live-card company-settings-banner"><span className="company-settings-avatar" aria-hidden="true">ش</span><div><h2>{companyName}</h2><p>اطلاعات حساب و پرونده شرکت</p></div><span className={"company-payment-status "+(available?"is-recorded":"is-review")}>{available?"دسترسی پرونده تأیید شد":error?"دسترسی پرونده تأیید نشده":"در حال بررسی دسترسی پرونده"}</span></section>
 {error?<section className="company-live-card"><p role="alert">{error}</p><p>خطای دریافت اطلاعات به معنی ثبت نشدن پرونده یا مدارک نیست.</p><div><button type="button" onClick={()=>setRevision(x=>x+1)}>تلاش مجدد</button></div></section>:!p?<p role="status">در حال دریافت پرونده شرکت…</p>:null}
 <section className="company-live-card"><h2>اطلاعات حقوقی شرکت</h2><Fields available={available} items={[["نام شرکت",p?.name],["شناسه ملی",p?.nationalIdentifier],["شماره ثبت",p?.registrationNumber],["نوع حقوقی",p?.legalForm],["تاریخ ثبت",p?.registrationDate],["حوزه فعالیت",p?.activityField],["استان و شهر",p?[p.province,p.city].filter(Boolean).join("، "):undefined],["نشانی",p?.address],["ایمیل",p?.email],["تلفن",p?.telephone],["تاریخ ارسال پرونده",p?.submittedAtUtc?date(p.submittedAtUtc):undefined]]}/></section>
 <section className="company-live-card"><h2>نماینده ثبت‌شده شرکت</h2><p>برای تغییر نماینده شرکت، با مدیر سامانه ماه تماس بگیرید.</p><Fields available={available} items={[["نام و نام خانوادگی",p?[p.representativeFirstName,p.representativeLastName].filter(Boolean).join(" "):undefined],["کد ملی",p?.representativeNationalId],["شماره موبایل",p?.mobile],["سمت",p?.representativePosition]]}/>
</section>
 <section className="company-live-card"><h2>اسناد و اطلاعات مالیاتی</h2><Fields available={available} items={[["کد اقتصادی",p?.economicCode],["شناسه مالیاتی",p?.taxIdentifier],["وضعیت پرونده (ثبت‌شده)",p?.taxFileStatus],["معرفی‌نامه نماینده",documentStatus(p?.hasRepresentativeLetter)],["آگهی تأسیس",documentStatus(p?.hasEstablishmentNotice)],["اساسنامه",documentStatus(p?.hasArticles)],["آخرین تغییرات",documentStatus(p?.hasLatestChanges)]]}/></section>
 </div>
}

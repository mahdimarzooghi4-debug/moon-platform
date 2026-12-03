import {useEffect,useState} from "react";
import {Link,useParams} from "react-router-dom";
import {getValidSession,logout} from "../../auth/oidc";
import {sections,organizationSection,sectionTitle} from "./route-model";
import "./index.css";
import { OrganizationProjectActivity } from "../../components/OrganizationProjectActivity";
import { OrganizationReceipts } from "../../components/OrganizationReceipts";
import { SettlementStatus } from "../../components/SettlementStatus";
import { FinancialCorrections } from "../../components/FinancialCorrections";
import {OfficialAccountStatus} from "../../components/OfficialAccountStatus";
import {PrincipalAcceptance} from "../../components/PrincipalAcceptance";
import {InternalUserRequests} from "../../components/InternalUserRequests";
import {PanelDelegation} from "../../components/PanelDelegation";

type Context={organizationId:string;name:string};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const root="/panel/organization";
const notes:Record<string,string>={
 transactions:"سوابق قدیمی مرورگر، شماره‌های نمایشی و داده‌های نمونه سند پرداخت نیستند. هیچ رسید یا تراکنش تأییدشده‌ای از این منابع تولید نمی‌شود.",
 certificates:"صدور رسمی فقط توسط سازمان دارای اختیار قانونی، با شماره و سند رسمی معتبر ممکن است. این صفحه شماره، امضا یا گواهی صادر نمی‌کند.",
 "retired-fund":"مسیر ویژه قدیمی صندوق، سهم‌های درصدی و پرداخت از محل صندوق بازنشسته شده‌اند. مشارکت صندوق در پروژه باید از مسیر عادی شرکت انجام شود.",
 unavailable:"این مسیر دیگر عملیات اجرایی ندارد. از منوی مشترک سازمان استفاده کنید."
};
export default function OrganizationPanel(){
 const {section}=useParams();
 const mode=organizationSection(section);
 const [contexts,setContexts]=useState<Context[]|null>(null);
 const [selected,setSelected]=useState("");
 const [error,setError]=useState("");
 const [revision,setRevision]=useState(0);
 useEffect(()=>{
  const controller=new AbortController();
  setContexts(null);setSelected("");setError("");
  (async()=>{
   const session=await getValidSession();if(!session)throw new Error("missing_session");
   const response=await fetch(base+"/api/v1/organization-panel/contexts",{headers:{Authorization:"Bearer "+session.accessToken},cache:"no-store",signal:controller.signal});
   if(!response.ok)throw new Error(response.status===403?"forbidden":"unavailable");
   const rows=await response.json() as Context[];
   if(!controller.signal.aborted){setContexts(rows);if(rows.length===1)setSelected(rows[0].organizationId);}
  })().catch(e=>{if(!controller.signal.aborted)setError(e.message==="forbidden"?"عضویت فعال و مجاز سازمانی تأیید نشد.":"دریافت اطلاعات سازمان انجام نشد.");});
  return ()=>controller.abort();
 },[revision,mode]);
 const current=contexts?.find(x=>x.organizationId===selected);
 return <div className="moon-organization-shell" dir="rtl">
  <aside className="moon-organization-sidebar"><Link to={root} className="moon-organization-brand"><img src="/assets/emdad/dashboard/logo.png" alt="سامانه ماه"/></Link><strong>پنل سازمان</strong>{current&&<span className="break-words">{current.name}</span>}<nav aria-label="منوی سازمان">{sections.map(([id,label])=><Link key={id} to={id?root+"/"+id:root} aria-current={mode===id?"page":undefined}>{label}</Link>)}</nav><button type="button" data-name="logout-nav" onClick={logout}>خروج از سیستم</button></aside>
  <main className="moon-organization-main">
   <header><h1>{sectionTitle(mode)}</h1><p>پنل مشترک سازمان‌ها — اطلاعات ثبت‌شده و دسترسی کنترل‌شده</p></header>
   {error?<div role="alert">{error}<button type="button" onClick={()=>setRevision(x=>x+1)}>تلاش مجدد</button></div>:contexts===null?<p role="status">در حال بررسی دسترسی سازمانی…</p>:contexts.length===0?<p>سازمان مجاز یافت نشد.</p>:<>
    <label>سازمان فعال<select value={selected} onChange={e=>setSelected(e.target.value)}><option value="">انتخاب سازمان</option>{contexts.map(x=><option key={x.organizationId} value={x.organizationId}>{x.name}</option>)}</select></label>
    {current?<><section className="moon-organization-card"><h2>{current.name}</h2><p>شناسه سازمان: <bdi>{current.organizationId}</bdi></p><p>عضویت فعال تأیید شده است؛ این تأیید مجوز مالی یا صدور گواهی نیست.</p></section>
    {mode===""?<section className="moon-organization-grid" aria-label="حوزه‌های عملیاتی">{sections.filter(([id])=>id&&id!=="profile").map(([id,label])=><article key={id} className="moon-organization-card"><h2>{label}</h2>{id!=="transactions"&&id!=="reports"&&id!=="receipts"&&id!=="projects"&&id!=="payouts"&&id!=="stopped"&&id!=="access"&&<p>ناموجود</p>}<Link to={root+"/"+id}>مشاهده وضعیت</Link></article>)}</section>:mode==="projects"||mode==="payouts"||mode==="stopped"?<section className="moon-organization-card"><h2>{sectionTitle(mode)}</h2><OrganizationProjectActivity key={mode+current.organizationId} organizationId={current.organizationId} section={mode}/></section>:mode==="receipts"?<section className="moon-organization-card"><h2>رسیدهای مستقیم سازمان</h2><OrganizationReceipts key={current.organizationId} organizationId={current.organizationId}/></section>:mode==="transactions"?<section className="moon-organization-card"><h2>سوابق اصلاح دریافت و پرداخت</h2><FinancialCorrections key={current.organizationId} organizationId={current.organizationId}/></section>:mode==="reports"?<section className="moon-organization-card"><h2>وضعیت تسویهٔ پروژه‌ها</h2><SettlementStatus organizationId={current.organizationId}/></section>:mode==="access"?<section className="moon-organization-card"><InternalUserRequests key={"users:"+current.organizationId} panel="organization" organizationId={current.organizationId}/><PanelDelegation key={current.organizationId} panel="organization" organizationId={current.organizationId}/></section>:mode==="profile"?<section className="moon-organization-card"><PrincipalAcceptance key={"accept:"+current.organizationId} panel="organization" organizationId={current.organizationId}/><OfficialAccountStatus key={current.organizationId} organizationId={current.organizationId}/><p>امکان تغییر حساب یا ثبت امضا در این نما فعال نیست.</p></section>:<section className="moon-organization-card"><h2>{sectionTitle(mode)}</h2><p role="status">{notes[mode]}</p><p>اطلاعات معتبر: ناموجود</p><Link to={root}>بازگشت به داشبورد</Link></section>}
    <p>ناموجود به معنای صفر، مجوز عملیاتی یا تأیید نیست.</p></>:<p>برای مشاهده وضعیت، سازمان موردنظر را انتخاب کنید.</p>}
   </>}
  </main>
 </div>;
}

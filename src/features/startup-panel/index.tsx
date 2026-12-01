import {useEffect,useState} from "react";
import {Link} from "react-router-dom";
import {StartupSidebar} from "./components/StartupSidebar";
import {currentProjectVersion,formatProjectStatus,getStartupOrganizationId,listStartupProjects,type StartupProject} from "./projects/api";
import {requireOwnedProjects,storedFundingTarget} from "./projects/read-model";
import "./index.css";
import "./dashboard-live.css";
const fa=new Intl.NumberFormat("fa-IR");
type View={name:string;projects:StartupProject[]};
export default function StartupPanelDashboard(){
 const [data,setData]=useState<View|null>(null);
 const [error,setError]=useState(false);
 const [revision,setRevision]=useState(0);
 useEffect(()=>{
   let active=true;setData(null);setError(false);
   getStartupOrganizationId().then(async ctx=>({name:ctx.organizationName,projects:requireOwnedProjects(await listStartupProjects(ctx.organizationId,ctx.accessToken),ctx.organizationId)}))
     .then(view=>{if(active)setData(view);}).catch(()=>{if(active)setError(true);});
   return ()=>{active=false;};
 },[revision]);
 const count=(status?:string)=>data?fa.format(status?data.projects.filter(p=>p.status===status).length:data.projects.length):"ناموجود";
 return <div className="startup-panel-page startup-live-dashboard"><StartupSidebar active="dashboard"/><main className="startup-dashboard-content" dir="rtl">
 <header className="startup-live-header"><div><h1>داشبورد استارتاپ</h1><p>{data?.name??"اطلاعات حساب ناموجود"}</p></div><button type="button" onClick={()=>setRevision(x=>x+1)}>به‌روزرسانی</button></header>
 {error?<p role="alert">دسترسی یا اطلاعات پروژه تأیید نشد؛ حساب مبهم یا داده نامعتبر قابل استفاده نیست.</p>:!data?<p role="status">در حال دریافت اطلاعات…</p>:<p>عضویت فعال استارتاپ تأیید شد؛ این وضعیت مجوز شروع اجرا نیست.</p>}
 <section className="startup-live-grid" aria-label="شاخص‌ها">{[["پروژه‌های ثبت‌شده",count()],["پیش‌نویس",count("draft")],["ارسال‌شده",count("submitted")],["تأییدشده",count("approved")],["منتشرشده",count("published")],["رد شده",count("rejected")],["تأمین مالی تأییدشده","ناموجود"],["دریافت وجه از سازمان","ناموجود"],["گزارش‌های منتظر بررسی","ناموجود"]].map(([label,value])=><article key={label}><span>{label}</span><strong>{value}</strong></article>)}</section>
 <section className="startup-live-card"><h2>پروژه‌های من</h2>{data&&<Link to="/panel/startup/projects/new">ثبت پروژه جدید</Link>}<Link to="/panel/startup/projects">همه پروژه‌ها</Link>
 {data?.projects.length===0?<p>پروژه‌ای ثبت نشده است.</p>:data?.projects.slice(0,5).map(p=>{const v=currentProjectVersion(p);return <article key={p.projectId} className="startup-live-project"><h3>{v?.title??"نسخه جاری ناموجود"}</h3><span>{formatProjectStatus(p.status)}</span><span>هدف مالی: {storedFundingTarget(v?.fundingTargetMinor,v?.fundingTargetCurrency)}</span><Link to={"/panel/startup/projects/"+p.projectId}>مشاهده پرونده</Link></article>;})}
 </section><section className="startup-live-card"><h2>شرایط آغاز اجرا</h2><p>تأمین کامل منابع تأییدشده و مجوز صریح خانه خلاق آینه با تاریخ رسمی شروع ضروری است. وضعیت این شرایط هنوز در داشبورد در دسترس نیست. ناموجود به معنی صفر یا تأیید نیست.</p></section>
 </main></div>;
}

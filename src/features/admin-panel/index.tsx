import { useEffect, useState } from "react";
import { getValidSession } from "../../auth/oidc";
import { Link } from "react-router-dom";
import { PrincipalAcceptance } from "../../components/PrincipalAcceptance";
import { AdminSidebar } from "./components/AdminSidebar";
import "./index.css";
import "./dashboard-live.css";

type Snapshot = {
  activeRegisteredOrganizations: number; activeRegisteredCompanies: number; activeRegisteredStartups: number;
  publishedProjects: number; pendingCompanyApplications: number | null; pendingCompanyActivations: number | null;
  recentActivity: {id:string; action:string; occurredAtUtc:string}[]; asOfUtc:string;
};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const fa=new Intl.NumberFormat("fa-IR");
const labels:Record<string,string>={
  "identity.organization.created":"ثبت مجموعه",
  "identity.organization.activated":"فعال‌سازی مجموعه",
  "identity.organization.deactivated":"غیرفعال‌سازی مجموعه",
  "identity.membership.created":"ثبت عضویت",
  "identity.membership.activated":"فعال‌سازی عضویت",
  "identity.membership.deactivated":"غیرفعال‌سازی عضویت",
};
function Metric({label,value,tone="projects",icon="kpi-projects.svg"}:{label:string;value:number|null; tone?:string;icon?:string}){
  return <article className={"admin-metric admin-metric-"+tone}><span className="admin-metric-label">{label}</span><strong>{value===null?"ناموجود":fa.format(value)}</strong><div className="admin-metric-accent"/><div className="admin-metric-icon"><img src={"/assets/admin-panel/"+icon} alt=""/></div></article>;
}
export default function AdminMainDashboard(){
  const [data,setData]=useState<Snapshot|null>(null);
  const [error,setError]=useState(false);
  const [loading,setLoading]=useState(true);
  const [revision,setRevision]=useState(0);
  useEffect(()=>{
    const controller=new AbortController();
    setData(null);setError(false);setLoading(true);
    (async()=>{
      const session=await getValidSession();
      if(!session)throw new Error("missing_session");
      const response=await fetch(base+"/api/v1/admin/dashboard",{headers:{Authorization:"Bearer "+session.accessToken},cache:"no-store",signal:controller.signal});
      if(!response.ok)throw new Error("dashboard_unavailable");
      const snapshot=await response.json() as Snapshot;
      if(!controller.signal.aborted)setData(snapshot);
    })().catch(()=>{if(!controller.signal.aborted)setError(true);}).finally(()=>{if(!controller.signal.aborted)setLoading(false);});
    return ()=>controller.abort();
  },[revision]);
  return <div className="admin-panel-shell"><main className="admin-dashboard admin-dashboard-live" dir="rtl">
    <header className="admin-topbar"><div className="admin-page-title"><h1>داشبورد مدیریت سامانه ماه</h1><p>نظارت بر اطلاعات ثبت‌شده سامانه</p></div><div className="admin-top-actions"><Link className="admin-action admin-action-primary" to="/panel/admin/users">مدیریت کاربران</Link><button className="admin-action admin-action-secondary" disabled={loading} onClick={()=>setRevision(x=>x+1)}>به‌روزرسانی</button></div></header>
    <section className="admin-card live-section"><PrincipalAcceptance panel="moon"/></section>
    {loading&&<p role="status">در حال دریافت اطلاعات…</p>}
    {error&&<p role="alert">دریافت اطلاعات از سرور انجام نشد؛ آمار نمونه نمایش داده نمی‌شود.</p>}
    {data&&<p className="text-xs">زمان دریافت: {new Date(data.asOfUtc).toLocaleString("fa-IR")}</p>}
    <section className="admin-metrics" aria-label="نمای کلی سامانه">
      <Metric label="سازمان‌های ثبت‌شده فعال" value={data?.activeRegisteredOrganizations??null}/>
      <Metric label="شرکت‌های ثبت‌شده فعال" value={data?.activeRegisteredCompanies??null}/>
      <Metric label="استارتاپ‌های ثبت‌شده فعال" value={data?.activeRegisteredStartups??null} tone="startups" icon="kpi-startups.svg"/>
      <Metric label="پروژه‌های فعال اجرایی" value={null}/>
      <Metric label="مشارکت‌کنندگان حقیقی" value={null} tone="beneficiaries" icon="kpi-beneficiaries.svg"/>
      <Metric label="افراد بهره‌مند" value={null} tone="beneficiaries" icon="kpi-beneficiaries.svg"/>
      <Metric label="منابع جذب‌شده پروژه‌ها" value={null} tone="funds" icon="kpi-funds.svg"/>
      <Metric label="پرداخت به استارتاپ‌ها" value={null} tone="funds" icon="kpi-funds.svg"/>
    </section>
    <section className="admin-card live-section"><h2>نمای مالی مستقل</h2><div className="live-grid">{["درآمد ماه","سرمایه صندوق","درآمد صندوق"].map(label=><div key={label}><span>{label}</span><strong>ناموجود</strong></div>)}</div></section>
    <section className="admin-card live-section"><h2>وضعیت پروژه‌ها</h2><p>تعداد پروژه‌های منتشرشده: {data?fa.format(data.publishedProjects):"ناموجود"}؛ انتشار به معنی شروع اجرا یا تکمیل تأمین مالی نیست.</p><div className="live-grid">{["در حال تأمین مالی","در حال اجرا","تکمیل‌شده","متوقف‌شده","تأمین کامل؛ منتظر مجوز شروع"].map(label=><div key={label}><span>{label}</span><strong>ناموجود</strong></div>)}</div></section>
    <section className="admin-card live-section"><h2>موارد نیازمند پیگیری</h2><div className="live-grid"><div><span>درخواست شرکت در انتظار بررسی</span><strong>{data?.pendingCompanyApplications==null?"ناموجود":fa.format(data.pendingCompanyApplications)}</strong><Link className="text-[#1476b9]" to="/panel/admin/company-applications">مشاهده درخواست‌ها</Link></div><div><span>در انتظار فعال‌سازی شرکت</span><strong>{data?.pendingCompanyActivations==null?"ناموجود":fa.format(data.pendingCompanyActivations)}</strong></div>{["پرداخت سازمان","صدور گواهی مالیاتی","دستور مشارکت‌کننده در پروژه متوقف"].map(label=><div key={label}><span>{label}</span><strong>ناموجود</strong></div>)}</div></section>
    <section className="admin-card live-section"><h2>آخرین فعالیت‌های ثبت‌شده هویتی</h2>{data&&data.recentActivity.length===0?<p>رویدادی در این دسته ثبت نشده است.</p>:data?<ul>{data.recentActivity.map(event=><li key={event.id} className="flex justify-between border-b py-2"><span>{labels[event.action]??event.action}</span><time dateTime={event.occurredAtUtc}>{new Date(event.occurredAtUtc).toLocaleString("fa-IR")}</time></li>)}</ul>:<p>اطلاعات ناموجود است.</p>}</section>
    <section className="admin-card live-section"><h2>پروژه‌های در حال تأمین مالی</h2><p>اطلاعات معتبر بر اساس سازمان و پرداخت تأییدشده هنوز در این نما در دسترس نیست.</p></section>
    <p className="text-xs">ناموجود به معنی صفر نیست. شاخص‌های فعلی وضعیت ثبت‌شده مجموعه را نشان می‌دهند، نه مجوز عملیاتی یا مالی. فیلتر سازمان و زمان پس از تکمیل قرارداد داده پروژه و رویداد اضافه می‌شود.</p>
  </main><AdminSidebar active="dashboard"/></div>;
}

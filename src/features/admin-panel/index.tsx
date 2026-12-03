import { useEffect, useState } from "react";
import { getValidSession } from "../../auth/oidc";
import { Link } from "react-router-dom";
import { AdminSidebar } from "./components/AdminSidebar";
import { AinehNotice } from "../../panels/creative-house/AinehShell";
import "../startup-panel/startup-workspace.css";
import "./index.css";
import "./dashboard-live.css";

type Snapshot = {
  activeRegisteredOrganizations: number; activeRegisteredCompanies: number; activeRegisteredStartups: number;
  publishedProjects: number; pendingCompanyApplications: number | null; pendingCompanyActivations: number | null;
  projectsAwaitingFee?: number;
  recentActivity: {id:string; action:string; occurredAtUtc:string}[]; asOfUtc:string;
};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const fa=new Intl.NumberFormat("fa-IR");
const labels:Record<string,string>={
  "organization.registered":"تعریف سازمان دریافت‌کننده",
  "identity.organization.created":"ثبت مجموعه",
  "identity.organization.activated":"فعال‌سازی مجموعه",
  "identity.organization.deactivated":"غیرفعال‌سازی مجموعه",
  "identity.membership.created":"ثبت عضویت",
  "identity.membership.activated":"فعال‌سازی عضویت",
  "identity.membership.deactivated":"غیرفعال‌سازی عضویت",
};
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
  const stats = [
    {label:"پروژه‌های منتشرشده",value:data?.publishedProjects,path:"projects",icon:"nav-projects.svg"},
    {label:"سازمان‌های فعال",value:data?.activeRegisteredOrganizations,path:"organizations",icon:"nav-organizations.svg"},
    {label:"شرکت‌های فعال",value:data?.activeRegisteredCompanies,path:"companies",icon:"nav-organizations.svg"},
    {label:"استارتاپ‌های فعال",value:data?.activeRegisteredStartups,path:"startups",icon:"kpi-startups.svg"},
  ];
  const tasks = [
    {label:"درخواست‌های ثبت‌نام شرکت",value:data?.pendingCompanyApplications,path:"company-applications"},
    {label:"شرکت‌های منتظر فعال‌سازی",value:data?.pendingCompanyActivations,path:"companies"},
    {label:"پروژه‌های پیش از انتشار بدون کارمزد",value:data?.projectsAwaitingFee,path:"funding"},
  ];
  const count = (value?:number|null) => loading?"…":value==null?"—":fa.format(value);
  return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
    <main data-name="Main Content" className="aineh-review-main moon-admin-dashboard" aria-busy={loading}>
      <header className="aineh-page-header">
        <div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>داشبورد سامانه ماه</h1></div>
        <div className="aineh-header-actions">
          <Link className="aineh-action primary" to="/panel/admin/organizations">مدیریت سازمان‌ها</Link>
          <button type="button" disabled={loading} onClick={()=>setRevision(value=>value+1)}>به‌روزرسانی</button>
        </div>
      </header>
      {error&&<AinehNotice message="دریافت اطلاعات داشبورد انجام نشد." retry={()=>setRevision(value=>value+1)}/>}
      <section className="moon-admin-stats" aria-label="آمار سامانه">
        {stats.map(item=><Link className="moon-admin-stat" key={item.path} to={"/panel/admin/"+item.path}>
          <div><span>{item.label}</span><strong>{count(item.value)}</strong></div>
          <span className="moon-admin-stat-icon"><img src={"/assets/admin-panel/"+item.icon} alt="" /></span>
        </Link>)}
      </section>
      <div className="moon-admin-inbox">
        <section className="aineh-review-card"><h2>در انتظار اقدام</h2>
          <ul className="moon-admin-task-list">{tasks.map(item=><li key={item.path}>
            <Link to={"/panel/admin/"+item.path}>
              <span>{item.label}</span><strong className={item.value ? "has-items" : undefined}>{count(item.value)}</strong>
              <span aria-hidden="true" className="moon-admin-arrow">‹</span>
            </Link>
          </li>)}</ul>
        </section>
        <section className="aineh-review-card"><h2>فعالیت‌های اخیر</h2>
          {!data?<p className="aineh-muted">{loading?"در حال دریافت فعالیت‌ها…":"اطلاعات در دسترس نیست."}</p>:
            data.recentActivity.length===0?<p className="aineh-muted">فعالیتی ثبت نشده است.</p>:
            <ul className="moon-admin-activity">{data.recentActivity.map(event=><li key={event.id}>
              <span>{labels[event.action]??"رویداد مدیریتی"}</span>
              <time dateTime={event.occurredAtUtc}>{new Date(event.occurredAtUtc).toLocaleString("fa-IR",{timeZone:"Asia/Tehran",dateStyle:"medium",timeStyle:"short"})}</time>
            </li>)}</ul>}
        </section>
      </div>
      <section className="aineh-review-card"><h2>دسترسی سریع</h2>
        <div className="moon-admin-shortcuts">
          {[
            ["مدیران آینه و سازمان‌ها","settings/principal-appointments","nav-users.svg"],
            ["کاربران و دسترسی‌ها","users","nav-users.svg"],
            ["تأمین مالی","funding","nav-funding.svg"],
            ["درآمدهای ماه","revenues","nav-revenues.svg"],
            ["صندوق","fund","nav-funding.svg"],
            ["گزارش‌ها و سوابق","reports","nav-reports.svg"],
          ].map(([label,path,icon])=><Link key={path} to={"/panel/admin/"+path}>
            <img src={"/assets/admin-panel/"+icon} alt="" /><span>{label}</span>
            <span aria-hidden="true" className="moon-admin-arrow">‹</span>
          </Link>)}
        </div>
      </section>
    </main>
    <AdminSidebar active="dashboard" shared/>
  </div>;
}

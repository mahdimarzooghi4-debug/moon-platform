import { useEffect, useState } from "react";
import { getValidSession } from "../../auth/oidc";
import { Link } from "react-router-dom";
import { AdminSidebar } from "./components/AdminSidebar";
import { AinehNotice, Metric } from "../../panels/creative-house/AinehShell";
import "../startup-panel/startup-workspace.css";
import "./index.css";
import "./dashboard-live.css";

type Snapshot = {
  activeRegisteredOrganizations: number; activeRegisteredCompanies: number; activeRegisteredStartups: number;
  publishedProjects: number; pendingCompanyApplications: number | null; pendingCompanyActivations: number | null;
  organizationsForAccountReview?: {id:string; name:string}[];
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
  return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
    <main data-name="Main Content" className="aineh-review-main" aria-busy={loading}>
      <header className="aineh-page-header">
        <div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>داشبورد سامانه ماه</h1></div>
        <div className="aineh-header-actions">
          <Link className="aineh-action primary" to="/panel/admin/organizations">مدیریت سازمان‌ها</Link>
          <button type="button" disabled={loading} onClick={()=>setRevision(value=>value+1)}>به‌روزرسانی</button>
        </div>
      </header>
      {error&&<AinehNotice message="دریافت اطلاعات داشبورد انجام نشد." retry={()=>setRevision(value=>value+1)}/>}
      <section className="aineh-review-card">
        <h2>در انتظار اقدام</h2>
        <div className="admin-overview-grid">
          <Link to="/panel/admin/company-applications"><span>درخواست‌های ثبت‌نام شرکت</span><strong>{loading?"…":data?.pendingCompanyApplications==null?"—":fa.format(data.pendingCompanyApplications)}</strong><small>بررسی درخواست‌ها</small></Link>
          <Link to="/panel/admin/companies"><span>شرکت‌های منتظر فعال‌سازی</span><strong>{loading?"…":data?.pendingCompanyActivations==null?"—":fa.format(data.pendingCompanyActivations)}</strong><small>مشاهدهٔ شرکت‌ها</small></Link>
          <Link to="/panel/admin/organizations"><span>سازمان‌های دریافت‌کننده</span><strong>{loading?"…":data?fa.format(data.activeRegisteredOrganizations):"—"}</strong><small>تعریف و فعال‌سازی سازمان</small></Link>
          <Link to="/panel/admin/funding"><span>پروژه‌های پیش از انتشار بدون کارمزد</span><strong>{loading?"…":data?.projectsAwaitingFee==null?"—":fa.format(data.projectsAwaitingFee)}</strong><small>مشاهدهٔ پرونده‌های مالی</small></Link>
        </div>
      </section>
      {data?.organizationsForAccountReview&&<section className="aineh-review-card">
        <h2>حساب‌های سازمانی در انتظار بررسی</h2>
        {data.organizationsForAccountReview.length===0
          ? <p className="aineh-muted">حساب ثبت‌شده‌ای در انتظار بررسی نیست.</p>
          : <ul className="admin-overview-activity">{data.organizationsForAccountReview.map(organization=><li key={organization.id}>
              <span>{organization.name}</span><Link className="aineh-action" to={"/panel/admin/organizations/"+encodeURIComponent(organization.id)}>بررسی حساب</Link>
            </li>)}</ul>}
      </section>}
      <section className="aineh-metrics" aria-label="نمای کلی سامانه">
        <Metric label="پروژه‌های منتشرشده" value={data?.publishedProjects??null} loading={loading} icon="kpi-projects" to="/panel/admin/projects"/>
        <Metric label="استارتاپ‌های فعال" value={data?.activeRegisteredStartups??null} loading={loading} icon="kpi-projects" tone="green" to="/panel/admin/startups"/>
        <Metric label="شرکت‌های فعال" value={data?.activeRegisteredCompanies??null} loading={loading} icon="kpi-projects" to="/panel/admin/companies"/>
      </section>
      <section className="aineh-review-card">
        <h2>مدیریت و نظارت</h2>
        <div className="admin-overview-grid">
          {[
            ["مدیران و دسترسی‌ها","تعیین مدیر و مدیریت دسترسی","/panel/admin/users"],
            ["تأمین مالی","پرونده‌های مالی پروژه‌ها","/panel/admin/funding"],
            ["درآمدهای ماه","سوابق درآمد ثبت‌شده","/panel/admin/revenues"],
            ["صندوق","سرمایه، بازگشت اصل سرمایه و درآمد","/panel/admin/fund"],
            ["گزارش‌ها","مشاهده گزارش‌های سامانه","/panel/admin/reports"],
          ].map(([label,description,path])=><Link key={path} to={path}><strong>{label}</strong><small>{description}</small></Link>)}
        </div>
      </section>
      {data&&<section className="aineh-review-card">
        <h2>فعالیت‌های اخیر</h2>
        {data.recentActivity.length===0?<p className="aineh-muted">فعالیتی ثبت نشده است.</p>:<ul className="admin-overview-activity">{data.recentActivity.map(event=><li key={event.id}><span>{labels[event.action]??"رویداد مدیریتی"}</span><time dateTime={event.occurredAtUtc}>{new Date(event.occurredAtUtc).toLocaleString("fa-IR",{timeZone:"Asia/Tehran"})}</time></li>)}</ul>}
      </section>}
    </main>
    <AdminSidebar active="dashboard" shared/>
  </div>;
}

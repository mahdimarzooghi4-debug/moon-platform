import {useEffect,useMemo,useState} from "react";
import {Link,useLocation} from "react-router-dom";
import {AdminSidebar} from "../components/AdminSidebar";
import {listAdminDirectory,type AdminOrganization} from "../api";
import {directoryLabels,filterDirectory,statusLabel,type DirectoryKind} from "./directory-model";
import "../index.css";
import "../users-flow.css";
import "../list-flow.css";

const fa = new Intl.NumberFormat("fa-IR");
export default function AdminOrganizations() {
  const {pathname}=useLocation();
  const kind:DirectoryKind=pathname==="/panel/admin/companies"?"companies":pathname==="/panel/admin/startups"?"startups":"organizations";
  return <Directory key={kind} kind={kind}/>;
}
function Directory({kind}:{kind:DirectoryKind}) {
  const [items,setItems]=useState<AdminOrganization[]|null>(null);
  const [error,setError]=useState(false);
  const [query,setQuery]=useState("");
  const [status,setStatus]=useState("");
  useEffect(()=>{
    const controller=new AbortController();
    listAdminDirectory(controller.signal).then(rows=>{if(!controller.signal.aborted)setItems(rows);})
      .catch(()=>{if(!controller.signal.aborted)setError(true);});
    return ()=>controller.abort();
  },[]);
  const all=useMemo(()=>filterDirectory(items??[],kind,"",""),[items,kind]);
  const filtered=useMemo(()=>filterDirectory(items??[],kind,query,status),[items,kind,query,status]);
  const statuses=Array.from(new Set(all.map(item=>item.status))).sort();
  return <div className="admin-panel-shell">
    <main className="admin-users-main" dir="rtl">
      <header className="admin-users-header">
        <div className="admin-users-heading"><h1>{directoryLabels[kind]}</h1><p>فهرست ثبت‌شده در سامانه؛ نمایش وضعیت واقعی حساب‌ها</p></div>
        {kind==="companies"&&<Link className="admin-users-button" to="/panel/admin/company-applications">درخواست‌های ثبت‌نام شرکت‌ها</Link>}
      </header>
      <section className="admin-users-toolbar" aria-label="ابزارهای فهرست">
        <input aria-label="نام یا شناسه" className="admin-users-control" placeholder="جست‌وجوی نام یا شناسه" value={query} onChange={e=>setQuery(e.target.value)}/>
        <select aria-label="وضعیت" className="admin-users-control" value={status} onChange={e=>setStatus(e.target.value)}><option value="">همه وضعیت‌ها</option>{statuses.map(s=><option value={s} key={s}>{statusLabel(s)}</option>)}</select>
        <div className="admin-users-count">{items?fa.format(filtered.length):"—"} مورد</div>
      </section>
      <section className="admin-users-table-card">
        <h2>فهرست {directoryLabels[kind]}</h2>
        {error?<p role="alert">دریافت اطلاعات از سرور انجام نشد؛ هیچ داده نمونه‌ای نمایش داده نمی‌شود.</p>:items===null?<p role="status">در حال دریافت…</p>:filtered.length===0?<p>موردی یافت نشد.</p>:
          <div className="overflow-x-auto"><table className="w-full text-right text-sm"><thead><tr className="border-b"><th className="p-3">نام</th><th className="p-3">وضعیت ثبت‌شده</th><th className="p-3">عضویت‌های فعال</th><th className="p-3">شناسه</th><th className="p-3">اقدام</th></tr></thead><tbody>{filtered.map(item=><tr key={item.organizationId} className="border-b"><td className="p-3">{item.name}</td><td className="p-3">{statusLabel(item.status)}</td><td className="p-3">{fa.format(item.activeMemberCount)}</td><td className="p-3"><bdi>{item.organizationId}</bdi></td><td className="p-3"><Link className="admin-user-action" to={"/panel/admin/organizations/"+encodeURIComponent(item.organizationId)}>مشاهده</Link></td></tr>)}</tbody></table></div>}
      </section>
      <aside className="admin-info-note">این فهرست صرفاً برای مشاهده مدیریتی است. وضعیت ثبت‌شده به‌تنهایی به معنی مجوز پرداخت، صدور گواهی یا تأیید پروژه نیست.</aside>
    </main>
    <AdminSidebar active={kind}/>
  </div>;
}

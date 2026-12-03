import {useEffect,useMemo,useState} from "react";
import {Link,useLocation} from "react-router-dom";
import {AdminSidebar} from "../components/AdminSidebar";
import {listAdminDirectory,type AdminOrganization} from "../api";
import {registerReceivingOrganization} from "../management-api";
import {directoryLabels,filterDirectory,statusLabel,type DirectoryKind} from "./directory-model";
import "../index.css";
import "../users-flow.css";
import "../list-flow.css";
import "../../../panels/creative-house/AinehShell";
import "../../startup-panel/startup-workspace.css";
import "../dashboard-live.css";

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
  const [revision,setRevision]=useState(0);
  useEffect(()=>{
    setError(false);
    const controller=new AbortController();
    listAdminDirectory(controller.signal).then(rows=>{if(!controller.signal.aborted)setItems(rows);})
      .catch(()=>{if(!controller.signal.aborted)setError(true);});
    return ()=>controller.abort();
  },[revision]);
  const all=useMemo(()=>filterDirectory(items??[],kind,"",""),[items,kind]);
  const filtered=useMemo(()=>filterDirectory(items??[],kind,query,status),[items,kind,query,status]);
  const statuses=Array.from(new Set(all.map(item=>item.status))).sort();
  return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
    <main data-name="Main Content" className="aineh-review-main">
      <header className="aineh-page-header">
        <div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>{directoryLabels[kind]}</h1></div>
        {kind==="companies"&&<Link className="admin-users-button" to="/panel/admin/company-applications">درخواست‌های ثبت‌نام شرکت‌ها</Link>}
      </header>
      {kind==="organizations"&&<ReceivingOrganizationForm onRegistered={()=>{setStatus("");setQuery("");setRevision(value=>value+1);}}/>}
      <section className="admin-users-toolbar" aria-label="ابزارهای فهرست">
        <input aria-label="نام یا شناسه" className="admin-users-control" placeholder="جست‌وجوی نام یا شناسه" value={query} onChange={e=>setQuery(e.target.value)}/>
        <select aria-label="وضعیت" className="admin-users-control" value={status} onChange={e=>setStatus(e.target.value)}><option value="">همه وضعیت‌ها</option>{statuses.map(s=><option value={s} key={s}>{statusLabel(s)}</option>)}</select>
        <div className="admin-users-count">{items?fa.format(filtered.length):"—"} مورد</div>
      </section>
      <section className="aineh-review-card">
        <h2>فهرست {directoryLabels[kind]}</h2>
        {error?<p role="alert">دریافت اطلاعات از سرور انجام نشد؛ هیچ داده نمونه‌ای نمایش داده نمی‌شود.</p>:items===null?<p role="status">در حال دریافت…</p>:filtered.length===0?<p>موردی یافت نشد.</p>:
          <div className="overflow-x-auto"><table className="w-full text-right text-sm"><thead><tr className="border-b"><th className="p-3">نام</th><th className="p-3">وضعیت ثبت‌شده</th><th className="p-3">عضویت‌های فعال</th><th className="p-3">شناسه</th><th className="p-3">اقدام</th></tr></thead><tbody>{filtered.map(item=><tr key={item.organizationId} className="border-b"><td className="p-3">{item.name}</td><td className="p-3">{statusLabel(item.status)}</td><td className="p-3">{fa.format(item.activeMemberCount)}</td><td className="p-3"><bdi>{item.organizationId}</bdi></td><td className="p-3"><Link className="admin-user-action" to={"/panel/admin/organizations/"+encodeURIComponent(item.organizationId)}>مشاهده</Link></td></tr>)}</tbody></table></div>}
      </section>
    </main>
    <AdminSidebar active={kind} shared/>
  </div>;
}

function ReceivingOrganizationForm({onRegistered}:{onRegistered:()=>void}) {
  const [name,setName]=useState("");
  const [type,setType]=useState<"emdad"|"supervisor">("supervisor");
  const [busy,setBusy]=useState(false);
  const [message,setMessage]=useState("");
  return <section className="aineh-review-card">
    <h2>تعریف سازمان دریافت‌کننده</h2>
    <form className="admin-users-toolbar" onSubmit={async event=>{
      event.preventDefault();
      if(busy||!name.trim())return;
      setBusy(true);
      setMessage("");
      try {
        await registerReceivingOrganization(name.trim(),type);
        setName("");
        setMessage("سازمان فعال است و آینه می‌تواند آن را هنگام تأیید پروژه انتخاب کند.");
        onRegistered();
      } catch {
        setMessage("ثبت سازمان انجام نشد. دسترسی حساب و وجود سازمان هم‌نام را بررسی کنید.");
      } finally {
        setBusy(false);
      }
    }}>
      <label>نام سازمان<input className="admin-users-control" required maxLength={200} disabled={busy} value={name} onChange={event=>setName(event.target.value)} /></label>
      <label>نوع سازمان<select className="admin-users-control" disabled={busy} value={type} onChange={event=>setType(event.target.value==="emdad"?"emdad":"supervisor")}>
        <option value="supervisor">سازمان ناظر</option><option value="emdad">کمیته امداد</option>
      </select></label>
      <button className="admin-users-button" disabled={busy||!name.trim()}>{busy?"در حال ثبت…":"ثبت و فعال‌سازی"}</button>
    </form>
    {message&&<p role="status">{message}</p>}
  </section>;
}

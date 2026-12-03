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
import "./directory-workspace.css";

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
      <section className="moon-directory-filters" aria-label="ابزارهای فهرست">
        <input aria-label="نام مجموعه" className="admin-users-control" placeholder="جست‌وجوی نام مجموعه" value={query} onChange={e=>setQuery(e.target.value)}/>
        <select aria-label="وضعیت" className="admin-users-control" value={status} onChange={e=>setStatus(e.target.value)}><option value="">همه وضعیت‌ها</option>{statuses.map(s=><option value={s} key={s}>{statusLabel(s)}</option>)}</select>
        <span className="moon-directory-count">{items?fa.format(filtered.length):"—"} مورد</span>
      </section>
      <section className="aineh-review-card">
        <h2>فهرست {directoryLabels[kind]}</h2>
        <div className="aineh-table-wrap moon-directory-table">
          <table>
            <thead><tr><th scope="col">نام</th><th scope="col">وضعیت</th><th scope="col">عضویت‌های فعال</th><th scope="col">پرونده</th></tr></thead>
            <tbody>{error||items===null||filtered.length===0
              ? <tr><td colSpan={4} className="moon-directory-empty" role={error?"alert":"status"}>
                  {error?"دریافت فهرست انجام نشد.":items===null?"در حال دریافت فهرست…":all.length===0?"هنوز موردی ثبت نشده است.":"نتیجه‌ای مطابق فیلترها یافت نشد."}
                </td></tr>
              : filtered.map(item=><tr key={item.organizationId}>
                <th scope="row">{item.name}</th>
                <td><span className="aineh-status moon-directory-status" data-status={item.status}>{statusLabel(item.status)}</span></td>
                <td>{fa.format(item.activeMemberCount)}</td>
                <td><Link className="aineh-action" to={"/panel/admin/organizations/"+encodeURIComponent(item.organizationId)}>مشاهدهٔ پرونده</Link></td>
              </tr>)}</tbody>
          </table>
        </div>
      </section>
    </main>
    <AdminSidebar active={kind} shared/>
  </div>;
}

function ReceivingOrganizationForm({onRegistered}:{onRegistered:()=>void}) {
  const [name,setName]=useState("");
  const [busy,setBusy]=useState(false);
  const [message,setMessage]=useState("");
  return <section className="aineh-review-card">
    <h2>تعریف سازمان دریافت‌کننده</h2>
    <form className="moon-directory-register" onSubmit={async event=>{
      event.preventDefault();
      if(busy||!name.trim())return;
      setBusy(true);
      setMessage("");
      try {
        await registerReceivingOrganization(name.trim());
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
      <button className="aineh-action primary" type="submit" disabled={busy||!name.trim()}>{busy?"در حال ثبت…":"ثبت و فعال‌سازی"}</button>
    </form>
    {message&&<p role="status">{message}</p>}
  </section>;
}

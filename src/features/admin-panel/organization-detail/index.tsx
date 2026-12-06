import {useEffect,useState} from "react";
import {Link,useParams} from "react-router-dom";
import {AdminSidebar} from "../components/AdminSidebar";
import {TaxCertificateIssuerSetting} from "../../../components/OrganizationSettings";
import {OfficialAccountStatus} from "../../../components/OfficialAccountStatus";
import {listAdminDirectory,type AdminOrganization} from "../api";
import {directoryKind,directoryLabels,statusLabel} from "../organizations/directory-model";
import "../index.css";
import "../users-flow.css";
import "../list-flow.css";
import "../../../panels/creative-house/AinehShell";
import "../../startup-panel/startup-workspace.css";
import "../dashboard-live.css";

export default function AdminOrganizationDetail() {
  const {organizationId}=useParams();
  return <Detail key={organizationId} id={organizationId}/>;
}
function Detail({id}:{id?:string}) {
  const [item,setItem]=useState<AdminOrganization|null>(null);
  const [loading,setLoading]=useState(true);
  const [error,setError]=useState("");
  useEffect(()=>{
    const controller=new AbortController();
    listAdminDirectory(controller.signal).then(rows=>{
      if(controller.signal.aborted)return;
      const found=rows.find(row=>row.organizationId===id);
      if(found&&directoryKind(found.type))setItem(found);
      else setError("رکورد در فهرست مجاز یافت نشد.");
    }).catch(()=>{if(!controller.signal.aborted)setError("دریافت اطلاعات از سرور ناموفق بود.");})
      .finally(()=>{if(!controller.signal.aborted)setLoading(false);});
    return ()=>controller.abort();
  },[id]);
  const kind=item?directoryKind(item.type)??"organizations":"organizations";
  return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace"><main data-name="Main Content" className="aineh-review-main">
    <header className="aineh-page-header"><div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>جزئیات {directoryLabels[kind]}</h1></div><Link className="aineh-action" to={"/panel/admin/"+kind}>بازگشت به فهرست</Link></header>
    {loading?<p role="status">در حال دریافت…</p>:error?<p role="alert">{error}</p>:item&&<section className="aineh-review-card"><h2>{item.name}</h2><dl className="admin-form-grid">{[
      ["نام",item.name],["وضعیت",statusLabel(item.status)],["عضویت‌های فعال",new Intl.NumberFormat("fa-IR").format(item.activeMemberCount)],["تاریخ ایجاد",new Date(item.createdAtUtc).toLocaleDateString("fa-IR")],
    ].map(([label,value])=><div className="admin-form-field" key={label}><dt>{label}</dt><dd className="admin-detail-value">{value}</dd></div>)}</dl>{(item.type==="emdad"||item.type==="supervisor")&&item.status==="active"&&<><OfficialAccountStatus organizationId={item.organizationId} moon/><TaxCertificateIssuerSetting organizationId={item.organizationId} moon/></>}</section>}
    </main><AdminSidebar active={kind} shared/></div>;
}

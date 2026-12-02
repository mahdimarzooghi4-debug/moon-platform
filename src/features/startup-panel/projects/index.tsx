import {useEffect,useState} from "react";
import {Link,useSearchParams} from "react-router-dom";
import {StartupHeader,StartupEmpty,startupRoot} from "../StartupLayout";
import {AinehNotice} from "../../../panels/creative-house/AinehShell";
import {currentProjectVersion,formatProjectStatus,getStartupOrganizationId,listStartupProjects,type StartupProject} from "./api";
import {filterProjects,requireOwnedProjects,storedFundingTarget} from "./read-model";
export default function StartupMyProjects(){
 const [rows,setRows]=useState<StartupProject[]>(),[error,setError]=useState(false),[retry,setRetry]=useState(0);
 const [query,setQuery]=useState("");
 const [search,setSearch]=useSearchParams();
 const status=search.get("status")??"";
 useEffect(()=>{let active=true;setRows(undefined);setError(false);
 void getStartupOrganizationId().then(({organizationId,accessToken})=>listStartupProjects(organizationId,accessToken).then(items=>requireOwnedProjects(items,organizationId))).then(items=>{if(active)setRows(items)}).catch(()=>{if(active)setError(true)});
 return()=>{active=false};},[retry]);
 const filtered=filterProjects(rows??[],query,status);
 return <div className="startup-view"><StartupHeader title="پروژه‌های من" subtitle="ثبت و مدیریت پرونده‌های پروژه" actions={<Link className="aineh-action primary" to={startupRoot+"/projects/new"}>ثبت پروژه جدید</Link>}/>
 {error?<AinehNotice message="دریافت پروژه‌ها انجام نشد." retry={()=>setRetry(x=>x+1)}/>:!rows?<p role="status">در حال دریافت پروژه‌ها…</p>:<section className="aineh-review-card"><div className="aineh-section-title"><h2>فهرست پروژه‌ها</h2><span className="aineh-status">{rows.length.toLocaleString("fa-IR")} پروژه</span></div>
 <div className="startup-filters"><label>جست‌وجو<input value={query} onChange={e=>setQuery(e.target.value)} placeholder="عنوان یا شناسه پروژه"/></label><label>وضعیت پروژه<select value={status} onChange={e=>setSearch(e.target.value?{status:e.target.value}:{})}><option value="">همه وضعیت‌ها</option>{Array.from(new Set([...rows.map(p=>p.status), ...(status ? [status] : [])])).sort().map(s=><option key={s} value={s}>{formatProjectStatus(s)}</option>)}</select></label><span className="aineh-muted">{filtered.length.toLocaleString("fa-IR")} نتیجه</span></div>
 {!rows.length?<StartupEmpty title="هنوز پروژه‌ای ثبت نکرده‌اید" description="پروژه خود را ثبت کنید تا وضعیت آن در این فهرست نمایش داده شود." action={<Link className="aineh-action primary" to={startupRoot+"/projects/new"}>ثبت اولین پروژه</Link>}/>:!filtered.length?<p className="aineh-empty">پروژه‌ای مطابق جست‌وجو یافت نشد.</p>:<div className="aineh-table-wrap"><table className="startup-table"><thead><tr><th>عنوان پروژه</th><th>وضعیت پروژه</th><th>هدف مالی</th><th>تاریخ ثبت</th><th>عملیات</th></tr></thead><tbody>{filtered.map(p=>{const v=currentProjectVersion(p);return <tr key={p.projectId}><td>{v?.title??"نسخه جاری در دسترس نیست"}</td><td><span className="aineh-status startup-status" data-status={p.status}>{formatProjectStatus(p.status)}</span></td><td>{storedFundingTarget(v?.fundingTargetMinor,v?.fundingTargetCurrency)}</td><td>{new Date(p.createdAtUtc).toLocaleDateString("fa-IR")}</td><td><div className="startup-table-actions"><Link to={startupRoot+"/projects/"+p.projectId}>مشاهده پرونده</Link>{p.status==="draft"&&v&&<Link to={startupRoot+"/projects/new?projectId="+encodeURIComponent(p.projectId)}>ویرایش</Link>}<Link to={startupRoot+"/projects/"+p.projectId+"/stages"}>مراحل</Link><Link to={startupRoot+"/reports?projectId="+encodeURIComponent(p.projectId)}>گزارش‌ها</Link></div></td></tr>})}</tbody></table></div>}
 </section>}</div>;
}

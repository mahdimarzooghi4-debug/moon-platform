import {useEffect,useState} from "react";
import {Link,useLocation,useParams} from "react-router-dom";
import {StartupSidebar} from "../components/StartupSidebar";
import {ProjectLifecycle} from "../../../components/ProjectLifecycle";
import {getStartupOrganizationId,listStartupProjects,currentProjectVersion} from "../projects/api";
import type {StartupProject} from "../projects/api";
import {requireOwnedProjects} from "../projects/read-model";
import "../index.css";
import "../projects/index.css";
export default function StartupExecutionWorkspace(){
 const {projectId}=useParams();const reports=useLocation().pathname==="/panel/startup/reports";
 const [rows,setRows]=useState<StartupProject[]>(),[error,setError]=useState(false),[retry,setRetry]=useState(0);
 useEffect(()=>{let active=true;setRows(undefined);setError(false);
  void getStartupOrganizationId().then(({organizationId,accessToken})=>listStartupProjects(organizationId,accessToken).then(items=>requireOwnedProjects(items,organizationId))).then(items=>{if(active)setRows(items);}).catch(()=>{if(active)setError(true);});
  return()=>{active=false;};
 },[retry]);
 const selected=projectId?rows?.find(x=>x.projectId===projectId):undefined;
 return <div className="startup-panel-page"><StartupSidebar active={reports?"reports":"stages"}/><main className="startup-dashboard-content startup-my-projects-content" dir="rtl"><header className="startup-topbar"><h1>{reports?"گزارش‌ها و مستندات":"مراحل پروژه"}</h1></header>
 <p>وضعیت مراحل و گزارش‌ها از پرونده واقعی پروژه دریافت می‌شود. عملیات بدون شواهد معتبر فعال نیست.</p>
 {error?<div role="alert">دریافت پروژه‌ها انجام نشد.<button type="button" onClick={()=>setRetry(x=>x+1)}>تلاش مجدد</button></div>:!rows?<p role="status">در حال دریافت پروژه‌ها…</p>:projectId?(selected?<section className="startup-project-list-card"><Link to="/panel/startup/stages">بازگشت به فهرست</Link><h2>{currentProjectVersion(selected)?.title??"نسخه جاری ناموجود"}</h2><ProjectLifecycle key={selected.projectId} projectId={selected.projectId} panel="startup"/></section>:<p role="alert">پروژه در محدوده حساب شما یافت نشد.</p>):rows.length===0?<p>پروژه‌ای ثبت نشده است.</p>:rows.map(row=><section className="startup-project-list-card" key={row.projectId}><h2>{currentProjectVersion(row)?.title??"نسخه جاری ناموجود"}</h2><Link to={"/panel/startup/projects/"+row.projectId+"/stages"}>مشاهده مراحل و گزارش‌ها</Link></section>)}
 </main></div>;
}

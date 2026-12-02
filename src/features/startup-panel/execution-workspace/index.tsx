import {useEffect,useState} from "react";
import {Link,useLocation,useParams,useSearchParams} from "react-router-dom";
import {StartupHeader,StartupEmpty,startupRoot} from "../StartupLayout";
import {AinehNotice} from "../../../panels/creative-house/AinehShell";
import {ProjectLifecycle} from "../../../components/ProjectLifecycle";
import {getStartupOrganizationId,listStartupProjects,currentProjectVersion,formatProjectStatus,type StartupProject} from "../projects/api";
import {requireOwnedProjects} from "../projects/read-model";
export default function StartupExecutionWorkspace(){
 const {projectId}=useParams();const reports=useLocation().pathname===startupRoot+"/reports";
 const [search,setSearch]=useSearchParams();const requested=projectId??search.get("projectId")??"";
 const [rows,setRows]=useState<StartupProject[]>(),[error,setError]=useState(false),[retry,setRetry]=useState(0);
 useEffect(()=>{let active=true;setRows(undefined);setError(false);
 void getStartupOrganizationId().then(({organizationId,accessToken})=>listStartupProjects(organizationId,accessToken).then(items=>requireOwnedProjects(items,organizationId))).then(items=>{if(active)setRows(items)}).catch(()=>{if(active)setError(true)});
 return()=>{active=false};},[retry]);
 const selected=requested ? rows?.find(x=>x.projectId===requested) : rows?.length===1 ? rows[0] : undefined;
 const title=reports?"گزارش‌ها و مستندات":"مراحل پروژه";
 return <div className="startup-view"><StartupHeader title={title} subtitle={reports?"ثبت و پیگیری گزارش‌های مرحله‌ای و نهایی":"پیگیری تعهدات و وضعیت مراحل مصوب"} actions={<Link className="aineh-action" to={startupRoot+"/projects"}>پروژه‌های من</Link>}/>
 {error?<AinehNotice message="دریافت پروژه‌ها انجام نشد." retry={()=>setRetry(x=>x+1)}/>:!rows?<p role="status">در حال دریافت پروژه‌ها…</p>:!rows.length?<section className="aineh-review-card"><StartupEmpty title="هنوز پروژه‌ای ثبت نشده است" description="پس از ثبت و تصویب پروژه، اطلاعات مراحل و گزارش‌های آن در این بخش نمایش داده می‌شود." action={<Link className="aineh-action primary" to={startupRoot+"/projects/new"}>ثبت پروژه جدید</Link>}/></section>:<>
 <section className="aineh-review-card"><div className="startup-filters"><label>انتخاب پروژه<select value={selected?.projectId??""} onChange={e=>{if(projectId){return;}setSearch(e.target.value?{projectId:e.target.value}:{});}} disabled={!!projectId}><option value="">یک پروژه انتخاب کنید</option>{rows.map(p=><option key={p.projectId} value={p.projectId}>{currentProjectVersion(p)?.title??p.projectId} — {formatProjectStatus(p.status)}</option>)}</select></label>{projectId&&<Link className="aineh-action" to={startupRoot+"/stages"}>انتخاب پروژه دیگر</Link>}</div></section>
 {requested&&!selected?<AinehNotice message="پروژه در محدوده حساب شما یافت نشد."/>:selected?<section className="aineh-review-card startup-lifecycle-view"><div className="aineh-section-title"><h2>{currentProjectVersion(selected)?.title??"پرونده پروژه"}</h2><div className="startup-table-actions">{!reports&&<Link className="aineh-action" to={startupRoot+"/reports?projectId="+encodeURIComponent(selected.projectId)}>گزارش‌های این پروژه</Link>}<Link className="aineh-action" to={startupRoot+"/projects/"+selected.projectId}>مشاهده پرونده</Link></div></div><ProjectLifecycle key={selected.projectId+":"+title} projectId={selected.projectId} panel="startup" view={reports?"reports":"stages"}/></section>:<section className="aineh-review-card"><StartupEmpty title="پروژه را انتخاب کنید" description="اطلاعات ثبت‌شده پروژه پس از انتخاب نمایش داده می‌شود."/></section>}
 </>}</div>;
}

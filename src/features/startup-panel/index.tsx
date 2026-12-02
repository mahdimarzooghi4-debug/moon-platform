import {useEffect,useState} from "react";
import {Link} from "react-router-dom";
import {AinehNotice} from "../../panels/creative-house/AinehShell";
import {StartupHeader,StartupEmpty,startupRoot} from "./StartupLayout";
import {currentProjectVersion,formatProjectStatus,getStartupOrganizationId,listStartupProjects,type StartupProject} from "./projects/api";
import {requireOwnedProjects,storedFundingTarget} from "./projects/read-model";
export default function StartupPanelDashboard(){
 const [data,setData]=useState<{name:string;projects:StartupProject[]}>();
 const [error,setError]=useState(false),[revision,setRevision]=useState(0);
 useEffect(()=>{let active=true;setData(undefined);setError(false);
 getStartupOrganizationId().then(async ctx=>({name:ctx.organizationName,projects:requireOwnedProjects(await listStartupProjects(ctx.organizationId,ctx.accessToken),ctx.organizationId)})).then(v=>{if(active)setData(v)}).catch(()=>{if(active)setError(true)});
 return()=>{active=false};},[revision]);
 const count=(status?:string)=>data?data.projects.filter(p=>!status||p.status===status).length:null;
 const empty=data?.projects.length===0;
 return <div className="startup-view"><StartupHeader title="داشبورد استارتاپ" subtitle={data?.name??"مدیریت پروژه‌ها و گزارش‌ها"} actions={<><Link className="aineh-action primary" to={startupRoot+"/projects/new"}>ثبت پروژه جدید</Link><button type="button" onClick={()=>setRevision(x=>x+1)}>به‌روزرسانی</button></>}/>
 {error&&<AinehNotice message="دریافت پروژه‌ها انجام نشد." retry={()=>setRevision(x=>x+1)}/>}
 <section className="aineh-metrics" aria-label="شاخص‌ها">
 {([["پروژه‌های ثبت‌شده",count(),"blue"],["پیش‌نویس",count("draft"),"slate"],["در انتظار ارزیابی",count("submitted"),"gold"],["تأییدشده",count("approved"),"green"],["منتشرشده",count("published"),"teal"],["رد شده",count("rejected"),"slate"],["تأمین مالی تأییدشده",empty?0:null,"green"],["دریافت وجه از سازمان",empty?0:null,"violet"],["گزارش‌های منتظر بررسی",empty?0:null,"gold"]] as const).map(([label,value,tone])=><article key={label} className={"aineh-metric tone-"+tone}><div className="aineh-metric-top"><span>{label}</span><span className="aineh-metric-icon"><img src="/assets/creative-house/dashboard/kpi-startups.svg" alt=""/></span></div><strong>{!data&&!error?"…":value===null?"—":value.toLocaleString("fa-IR")}</strong><div className="aineh-metric-accent"/></article>)}
 </section>
 <section className="aineh-review-card"><div className="aineh-section-title"><h2>پروژه‌های من</h2><Link className="aineh-action" to={startupRoot+"/projects"}>همه پروژه‌ها</Link></div>
 {empty?<StartupEmpty title="هنوز پروژه‌ای ثبت نکرده‌اید" description="برای شروع، پروژه جدید خود را ثبت کنید." action={<Link className="aineh-action primary" to={startupRoot+"/projects/new"}>ثبت اولین پروژه</Link>}/>:data?.projects.slice(0,5).map(p=>{const v=currentProjectVersion(p);return <div key={p.projectId} className="aineh-section-title"><strong>{v?.title??"نسخه جاری در دسترس نیست"}</strong><span className="aineh-status">{formatProjectStatus(p.status)}</span><span>{storedFundingTarget(v?.fundingTargetMinor,v?.fundingTargetCurrency)}</span><Link className="aineh-action" to={startupRoot+"/projects/"+p.projectId}>مشاهده پرونده</Link></div>})}
 </section><section className="aineh-review-card"><h2>گزارش‌ها و مستندات</h2><Link className="aineh-action" to={startupRoot+"/reports"}>مدیریت گزارش‌های پروژه</Link></section></div>;
}

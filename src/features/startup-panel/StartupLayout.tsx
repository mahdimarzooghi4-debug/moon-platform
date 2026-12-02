import {useContext,useEffect,useLayoutEffect,useRef,useState,type ReactNode} from "react";
import {Link,Outlet,useLocation} from "react-router-dom";
import {AinehRouteAdmission} from "../../auth/AuthGate";
import {logout} from "../../auth/oidc";
import {getStartupOrganizationId} from "./projects/api";
import {StartupFrameContext} from "./components/StartupFrameContext";
import "../../panels/creative-house/index.css";
import "../../panels/creative-house/project-evaluations/live-review.css";
import "../../panels/creative-house/workspace.css";
import "./startup-workspace.css";

export const startupRoot="/panel/startup";
const assets="/assets/creative-house/dashboard";
const nav=[
 ["","داشبورد","dashboard"],["/projects","پروژه‌های من","projects"],
 ["/stages","مراحل پروژه","milestones"],["/reports","گزارش‌ها و مستندات","reports"],
 ["/financing-fee","امور مالی","finance"],["/settings","تنظیمات","settings"]
] as const;
export function StartupLayout(){
 const admitted=useContext(AinehRouteAdmission);
 const {pathname}=useLocation();const main=useRef<HTMLDivElement>(null);
 const [name,setName]=useState<string>();
 useEffect(()=>{if(!admitted)return;let active=true;
  void getStartupOrganizationId().then(ctx=>{if(active)setName(ctx.organizationName);}).catch(()=>{if(active)setName(undefined);});
  return()=>{active=false;};
 },[admitted]);
 useLayoutEffect(()=>{if(main.current)main.current.scrollTop=0;},[pathname]);
 const activePath=pathname.includes("/stages")?"/stages":pathname.startsWith(startupRoot+"/profile")?"/settings":undefined;
 return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace">
  <div ref={main} data-name="Main Content" className="aineh-review-main" aria-busy={!admitted}>
   <StartupFrameContext.Provider value={true}>{admitted?<Outlet/>:<p role="status" className="aineh-route-loading">در حال بررسی دسترسی…</p>}</StartupFrameContext.Provider>
  </div>
  <aside data-name="colored-sidebar" className="aineh-review-sidebar aineh-sidebar startup-sidebar">
   <Link to={startupRoot} data-name="brand-logo" className="aineh-review-brand startup-brand"><img src={assets+"/logo.png"} alt="سامانه ماه"/></Link>
   <div data-name="panel-identity"><p>{name??"استارتاپ"}</p></div>
   <nav aria-label="پنل استارتاپ">{nav.map(([path,label,icon])=>{
    const active=activePath!==undefined?activePath===path:path===""?pathname===startupRoot:pathname===startupRoot+path||pathname.startsWith(startupRoot+path+"/");
    return <Link key={path} to={startupRoot+path} aria-current={active?"page":undefined}>{icon==="finance"?<span aria-hidden="true" className="startup-finance-icon">٪</span>:<img src={assets+"/nav-"+icon+".svg"} alt=""/>}<span>{label}</span></Link>;
   })}</nav><button type="button" onClick={()=>logout()} data-name="logout-nav"><svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8"><path d="M10 17l5-5-5-5m5 5H3m12-8h4a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-4"/></svg>خروج از سیستم</button>
  </aside>
 </div>;
}
export function StartupHeader({title,subtitle,actions}:{title:string;subtitle:string;actions?:ReactNode}){
 return <header className="aineh-page-header"><div><p className="aineh-eyebrow">پنل استارتاپ</p><h1>{title}</h1><p>{subtitle}</p></div>{actions&&<div className="aineh-header-actions">{actions}</div>}</header>;
}
export function StartupEmpty({title,description,action}:{title:string;description:string;action?:ReactNode}){
 return <div className="startup-workspace-empty"><img src={assets+"/nav-projects.svg"} alt=""/><h2>{title}</h2><p>{description}</p>{action}</div>;
}

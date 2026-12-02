import {useContext,useEffect,useLayoutEffect,useRef,useState,type ReactNode} from "react";
import {Link,Outlet,useLocation} from "react-router-dom";
import {AinehRouteAdmission} from "../../auth/AuthGate";
import {logout,currentPanelRoles,getValidSession} from "../../auth/oidc";
import "./index.css";
import "./project-evaluations/live-review.css";
import "./workspace.css";
export const ainehRoot="/panel/creative-house";
const assets="/assets/creative-house/dashboard";
export function AinehIcon({name}:{name:string}){return <img className="aineh-inline-icon" src={assets+"/"+name+".svg"} alt="" aria-hidden="true"/>;}
const nav=[
 ["","داشبورد","dashboard","dashboard-nav"],["/startup-evaluations","ارزیابی استارتاپ‌ها","startups","startup-evaluations-nav"],
 ["/project-evaluations","ارزیابی پروژه‌ها","projects","project-evaluations-nav"],["/milestone-evaluations","ارزیابی مراحل پروژه","milestones","milestone-evaluations-nav"],
 ["/reports","گزارش‌ها","reports","reports-nav"],["/evaluation-history","سوابق ارزیابی","history","evaluation-history-nav"],["/settings","تنظیمات","settings","settings-nav"]
] as const;
export function AinehSidebar(){
 const {pathname}=useLocation();
 const admitted=useContext(AinehRouteAdmission);
 const worker=currentPanelRoles().includes("creative_house_user");
 const [access,setAccess]=useState<{canReadProjectReview?:boolean;canReadProjectFollowup?:boolean}>();
 useEffect(()=>{
   if(!worker||!admitted){setAccess(undefined);return;}
   const controller=new AbortController();setAccess(undefined);
   void (async()=>{
     const session=await getValidSession();if(!session)return;
     const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
     const response=await fetch(base+"/api/v1/creative-house/project-access",{cache:"no-store",signal:controller.signal,headers:{Authorization:"Bearer "+session.accessToken}});
     if(response.ok){const value=await response.json();if(!controller.signal.aborted)setAccess(value);}
   })().catch(()=>{});
   return ()=>controller.abort();
 },[worker,pathname,admitted]);
 const visible=worker?nav.filter(([path])=>path==="/settings"||
   path==="/project-evaluations"&&(access?.canReadProjectReview===true||access?.canReadProjectFollowup===true)||
   (path==="/milestone-evaluations"||path==="/reports")&&access?.canReadProjectFollowup===true):nav;
 return <aside data-name="colored-sidebar" className="aineh-review-sidebar aineh-sidebar">
 <Link to={ainehRoot+(worker?"/settings":"")} data-name="brand-logo" className="aineh-review-brand"><img src={assets+"/logo.png"} alt="سامانه ماه"/></Link>
 <div data-name="panel-identity"><p>خانه خلاق و نوآوری آینه</p></div>
 <nav aria-label="پنل خانه خلاق">{visible.map(([path,label,icon,marker])=>{
 const active=path===""?pathname===ainehRoot:pathname===ainehRoot+path||pathname.startsWith(ainehRoot+path+"/")||(path==="/settings"&&pathname===ainehRoot+"/delegation");
 return <Link key={path} to={ainehRoot+path+(worker&&path==="/project-evaluations"&&access?.canReadProjectReview!==true?"?view=followup":"")} data-name={marker} aria-current={active?"page":undefined}><img src={assets+"/nav-"+icon+".svg"} alt=""/><span>{label}</span></Link>;
 })}</nav><button type="button" onClick={()=>void logout()} data-name="logout-nav"><svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><path d="M10 17l5-5-5-5m5 5H3m12-8h4a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-4"/></svg>خروج از سیستم</button></aside>;
}
// One persistent frame per Aineh panel; lazy page changes and identity checks only replace the outlet.
export function AinehLayout(){
 const admitted=useContext(AinehRouteAdmission);
 const {pathname}=useLocation();
 const main=useRef<HTMLElement>(null);
 useLayoutEffect(()=>{if(main.current)main.current.scrollTop=0;},[pathname]);
 return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace">
  <main ref={main} data-name="Main Content" className="aineh-review-main" aria-busy={!admitted}>
   {admitted?<Outlet/>:<p role="status" className="aineh-route-loading">در حال بررسی دسترسی امن این بخش…</p>}
  </main>
  <AinehSidebar/>
 </div>;
}
export function AinehShell({title,subtitle,actions,children}:{title:string;subtitle:string;actions?:ReactNode;children:ReactNode}){
 return <><header className="aineh-page-header"><div><p className="aineh-eyebrow">خانه خلاق و نوآوری آینه</p><h1>{title}</h1><p>{subtitle}</p></div>{actions&&<div className="aineh-header-actions">{actions}</div>}</header>{children}</>;
}
export function Metric({label,value,icon,tone="blue",to,linkLabel="مشاهده فهرست",restricted=false,loading=false}:{label:string;value:number|null;icon:string;tone?:string;to?:string;linkLabel?:string;restricted?:boolean;loading?:boolean}){
 return <article className={"aineh-metric tone-"+tone} data-metric>
  <div className="aineh-metric-top"><span>{label}</span><span className="aineh-metric-icon"><AinehIcon name={icon}/></span></div>
  <strong className={value===null?"aineh-value-unavailable":undefined}>{loading?"…":restricted?"—":value===null?"ناموجود":new Intl.NumberFormat("fa-IR").format(value)}</strong>
  <div className="aineh-metric-foot">{to&&!restricted?<Link to={to}>{linkLabel}</Link>:<span className="aineh-muted">{restricted?"خارج از سطح دسترسی":value===null?"داده تأیید نشده":"بر اساس اطلاعات سامانه"}</span>}</div>
  <div className="aineh-metric-accent"/>
 </article>;
}
export function OperationalTile({path,title,description,icon,restricted=false}:{path:string;title:string;description:string;icon:string;restricted?:boolean}){
 const content=<><span className="aineh-operation-icon"><AinehIcon name={icon}/></span><span className="aineh-operation-copy"><strong>{title}</strong><small>{restricted?"این بخش به مجوز مربوطه نیاز دارد.":description}</small></span><svg className="aineh-operation-arrow" aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round"><path d="m15 6-6 6 6 6"/></svg></>;
 return <Link className="aineh-operation-tile" to={ainehRoot+path}>{content}</Link>;
}
export function AinehNotice({message,retry}:{message:string;retry?:()=>void}){return <div className="aineh-notice" role="alert"><div><strong>اطلاعات در دسترس نیست</strong><p>{message}</p></div>{retry&&<button type="button" onClick={retry}>تلاش مجدد</button>}</div>}
export function errorMessage(status:number){return status===401?"نشست شما معتبر نیست؛ دوباره وارد شوید.":status===403?"دسترسی به این بخش تأیید نشده است؛ نقش و عضویت فعال آینه باید بررسی شود.":status===503?"خدمت موردنیاز هنوز در دسترس نیست.":`دریافت اطلاعات انجام نشد (HTTP ${status}).`;}

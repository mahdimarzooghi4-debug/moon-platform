import type {ReactNode} from "react";
import {Link,useLocation} from "react-router-dom";
import {logout} from "../../auth/oidc";
import "./index.css";
import "./project-evaluations/live-review.css";
import "./workspace.css";
export const ainehRoot="/panel/creative-house";
const assets="/assets/creative-house/dashboard";
const nav=[
 ["","داشبورد","dashboard","dashboard-nav"],["/startup-evaluations","ارزیابی استارتاپ‌ها","startups","startup-evaluations-nav"],
 ["/project-evaluations","ارزیابی پروژه‌ها","projects","project-evaluations-nav"],["/milestone-evaluations","ارزیابی مراحل پروژه","milestones","milestone-evaluations-nav"],
 ["/reports","گزارش‌ها","reports","reports-nav"],["/evaluation-history","سوابق ارزیابی","history","evaluation-history-nav"],["/settings","تنظیمات","settings","settings-nav"]
] as const;
export function AinehSidebar(){
 const {pathname}=useLocation();
 return <aside data-name="colored-sidebar" className="aineh-review-sidebar aineh-sidebar">
 <Link to={ainehRoot} data-name="brand-logo" className="aineh-review-brand"><img src={assets+"/logo.png"} alt="سامانه ماه"/></Link>
 <div data-name="panel-identity"><p>خانه خلاق و نوآوری آینه</p></div>
 <nav aria-label="پنل خانه خلاق">{nav.map(([path,label,icon,marker])=>{
 const active=path===""?pathname===ainehRoot:pathname===ainehRoot+path||pathname.startsWith(ainehRoot+path+"/")||(path==="/settings"&&pathname===ainehRoot+"/delegation");
 return <Link key={path} to={ainehRoot+path} data-name={marker} aria-current={active?"page":undefined}><img src={assets+"/nav-"+icon+".svg"} alt=""/><span>{label}</span></Link>;
 })}</nav><button type="button" onClick={()=>void logout()} data-name="logout-nav">خروج از سیستم</button></aside>;
}
export function AinehShell({title,subtitle,actions,children}:{title:string;subtitle:string;actions?:ReactNode;children:ReactNode}){
 return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace"><main data-name="Main Content" className="aineh-review-main">
 <header className="aineh-page-header"><div><p className="aineh-eyebrow">خانه خلاق و نوآوری آینه</p><h1>{title}</h1><p>{subtitle}</p></div>{actions&&<div className="aineh-header-actions">{actions}</div>}</header>{children}
 </main><AinehSidebar/></div>;
}
export function Metric({label,value,icon,tone="blue",to}:{label:string;value:number|null;icon:string;tone?:string;to?:string}){
 return <article className={"aineh-metric tone-"+tone}><div className="aineh-metric-top"><span>{label}</span><span className="aineh-metric-icon"><img alt="" src={assets+"/"+icon+".svg"}/></span></div><strong>{value===null?"ناموجود":new Intl.NumberFormat("fa-IR").format(value)}</strong>{to&&<Link to={to}>مشاهده فهرست ‹</Link>}<div className="aineh-metric-accent"/></article>;
}
export function AinehNotice({message,retry}:{message:string;retry?:()=>void}){return <div className="aineh-notice" role="alert"><div><strong>اطلاعات در دسترس نیست</strong><p>{message}</p></div>{retry&&<button type="button" onClick={retry}>تلاش مجدد</button>}</div>}
export function errorMessage(status:number){return status===401?"نشست شما معتبر نیست؛ دوباره وارد شوید.":status===403?"دسترسی به این بخش تأیید نشده است؛ نقش و عضویت فعال آینه باید بررسی شود.":status===503?"خدمت موردنیاز هنوز در دسترس نیست.":`دریافت اطلاعات انجام نشد (HTTP ${status}).`;}

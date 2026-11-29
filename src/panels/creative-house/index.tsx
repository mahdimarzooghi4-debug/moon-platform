import {useEffect,useState} from "react";
import {Link} from "react-router-dom";
import {getValidSession,logout} from "../../auth/oidc";
import "./index.css";
import "./project-evaluations/live-review.css";
import "./dashboard-live.css";

const root="/panel/creative-house";
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const fa=new Intl.NumberFormat("fa-IR");
type Snapshot={activeRegisteredStartups:number;pendingStartupApplications:number;pendingStartupActivations:number;submittedProjectReviewQueue:number;publishedProjects:number;asOfUtc:string};
const navigation=[["","داشبورد"],["/startup-evaluations","ارزیابی استارتاپ‌ها"],["/project-evaluations","ارزیابی پروژه‌ها"],["/milestone-evaluations","ارزیابی مراحل پروژه"],["/reports","گزارش‌ها"],["/evaluation-history","سوابق ارزیابی"],["/settings","تنظیمات"]] as const;
function Indicator({label,value,path}:{label:string;value:number|null;path?:string}){
 return <article className="aineh-review-card"><span>{label}</span><strong className="aineh-dashboard-value">{value===null?"ناموجود":fa.format(value)}</strong>{path&&<Link to={root+path}>مشاهده فهرست</Link>}</article>;
}
export default function AyenehMainDashboard(){
 const [snapshot,setSnapshot]=useState<Snapshot|null>(null);
 const [error,setError]=useState(false);
 const [loading,setLoading]=useState(true);
 const [revision,setRevision]=useState(0);
 useEffect(()=>{
   const controller=new AbortController();
   setSnapshot(null);setError(false);setLoading(true);
   (async()=>{
     const session=await getValidSession();
     if(!session)throw new Error("missing_session");
     const response=await fetch(base+"/api/v1/creative-house/dashboard",{signal:controller.signal,cache:"no-store",headers:{Authorization:"Bearer "+session.accessToken}});
     if(!response.ok)throw new Error("dashboard_unavailable");
     const data=await response.json() as Snapshot;
     if(!controller.signal.aborted)setSnapshot(data);
   })().catch(()=>{if(!controller.signal.aborted)setError(true);}).finally(()=>{if(!controller.signal.aborted)setLoading(false);});
   return ()=>controller.abort();
 },[revision]);
 return <div className="creative-house-dashboard aineh-live-review" dir="rtl">
   <main data-name="Main Content" className="aineh-review-main">
     <header className="aineh-dashboard-header"><div><h1>داشبورد خانه خلاق آینه</h1><p>وضعیت ثبت‌شده پرونده‌ها و صف‌های کاری</p></div><button type="button" disabled={loading} onClick={()=>setRevision(x=>x+1)}>به‌روزرسانی</button></header>
     {loading&&<p role="status">در حال دریافت اطلاعات…</p>}
     {error&&<p role="alert">دسترسی یا دریافت اطلاعات تأیید نشد؛ هیچ آمار نمونه‌ای نمایش داده نمی‌شود.</p>}
     {snapshot&&<p className="text-xs">زمان دریافت: {new Date(snapshot.asOfUtc).toLocaleString("fa-IR")}</p>}
     <h2 className="font-bold">نمای کلی</h2>
     <section className="aineh-dashboard-grid" aria-label="شاخص‌ها">
       <Indicator label="استارتاپ‌های ثبت‌شده فعال" value={snapshot?.activeRegisteredStartups??null}/>
       <Indicator label="پروژه‌های منتشرشده" value={snapshot?.publishedProjects??null}/>
       <Indicator label="پروژه‌های فعال اجرایی" value={null}/>
       <Indicator label="افراد بهره‌مند" value={null}/>
     </section>
     <h2 className="font-bold">صف‌های کاری</h2>
     <section className="aineh-dashboard-grid" aria-label="صف‌های کاری">
       <Indicator label="ثبت‌نام استارتاپ در انتظار بررسی" value={snapshot?.pendingStartupApplications??null} path="/startup-evaluations"/>
       <Indicator label="استارتاپ در انتظار فعال‌سازی" value={snapshot?.pendingStartupActivations??null} path="/startup-evaluations"/>
       <Indicator label="پروژه‌های ارسال‌شده آماده بررسی" value={snapshot?.submittedProjectReviewQueue??null} path="/project-evaluations"/>
       {["انتساب سازمان","تأیید طرح اجرایی","تأمین کامل؛ منتظر مجوز شروع","بررسی عملکرد مرحله","توقف و تعیین تکلیف"].map(label=><Indicator key={label} label={label} value={null}/>)}
     </section>
     <h2 className="font-bold">پایش مالی و اثر اجتماعی</h2>
     <section className="aineh-dashboard-grid">{["سازمان‌های مرتبط با پروژه","منابع تأییدشده پروژه‌ها","پرداخت واقعی به استارتاپ‌ها","پروژه‌های تکمیل‌شده","پروژه‌های متوقف‌شده"].map(label=><Indicator key={label} label={label} value={null}/>)}</section>
     <p className="text-sm">ناموجود به معنای صفر نیست. انتشار پروژه با شروع اجرا یا تأیید تأمین مالی یکسان نیست. صف ثبت‌نام و صف پروژه از داده‌های ثبت‌شده محاسبه می‌شوند؛ دسترسی مالی یا تصمیم جدید ایجاد نمی‌شود.</p>
   </main>
   <aside data-name="colored-sidebar" className="aineh-review-sidebar">
     <Link to={root} data-name="brand-logo" className="aineh-review-brand"><img src="/assets/creative-house/dashboard/logo.png" alt="سامانه ماه"/></Link>
     <div data-name="panel-identity"><p>خانه خلاق و نوآوری آینه</p></div>
     <nav>{navigation.map(([path,label])=><Link key={path} to={root+path} aria-current={path===""?"page":undefined}>{label}</Link>)}</nav>
     <button type="button" onClick={logout}>خروج از سیستم</button>
   </aside>
 </div>;
}

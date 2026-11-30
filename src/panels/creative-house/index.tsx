import {useEffect,useState} from "react";
import {Link} from "react-router-dom";
import {getValidSession} from "../../auth/oidc";
import {AinehShell,Metric,AinehNotice,errorMessage,ainehRoot} from "./AinehShell";
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
type Snapshot={activeRegisteredStartups:number;pendingStartupApplications:number;pendingStartupActivations:number;submittedProjectReviewQueue:number;publishedProjects:number;asOfUtc:string};
export default function AyenehMainDashboard(){
 const [snapshot,setSnapshot]=useState<Snapshot|null>(null);
 const [error,setError]=useState("");
 const [loading,setLoading]=useState(true);
 const [revision,setRevision]=useState(0);
 const retry=()=>setRevision(x=>x+1);
 useEffect(()=>{
 const controller=new AbortController();setSnapshot(null);setError("");setLoading(true);
 (async()=>{const session=await getValidSession();if(!session)throw Error(errorMessage(401));
 const response=await fetch(base+"/api/v1/creative-house/dashboard",{signal:controller.signal,cache:"no-store",headers:{Authorization:"Bearer "+session.accessToken}});
 if(!response.ok)throw Error(errorMessage(response.status));const data=await response.json() as Snapshot;
 if(!controller.signal.aborted)setSnapshot(data);
 })().catch((e:unknown)=>{if(!controller.signal.aborted)setError(e instanceof Error?e.message:"خطا در دریافت اطلاعات");}).finally(()=>{if(!controller.signal.aborted)setLoading(false);});
 return ()=>controller.abort();},[revision]);
 return <AinehShell title="داشبورد خانه خلاق آینه" subtitle="ارزیابی استارتاپ‌ها، پروژه‌ها و پیگیری اجرای طرح‌ها" actions={<><Link className="aineh-action" to={ainehRoot+"/reports"}>گزارش‌ها</Link><button disabled={loading} onClick={retry}>به‌روزرسانی</button></>}>
 {loading&&<p role="status">در حال دریافت اطلاعات…</p>}{error&&<AinehNotice message={error} retry={retry}/>}
 {snapshot&&<p className="aineh-muted">زمان دریافت: {new Date(snapshot.asOfUtc).toLocaleString("fa-IR")}</p>}
 <section><div className="aineh-section-title"><h2>نمای کلی و صف‌های کاری</h2></div><div className="aineh-metrics">
 <Metric label="استارتاپ‌های ثبت‌شده فعال" value={snapshot?.activeRegisteredStartups??null} icon="kpi-startups" tone="green"/>
 <Metric label="پروژه‌های منتشرشده" value={snapshot?.publishedProjects??null} icon="kpi-projects"/>
 <Metric label="ثبت‌نام در انتظار بررسی" value={snapshot?.pendingStartupApplications??null} icon="kpi-startups" tone="gold" to={ainehRoot+"/startup-evaluations"}/>
 <Metric label="پروژه‌های آماده بررسی" value={snapshot?.submittedProjectReviewQueue??null} icon="kpi-projects" tone="gold" to={ainehRoot+"/project-evaluations"}/>
 <Metric label="استارتاپ در انتظار فعال‌سازی" value={snapshot?.pendingStartupActivations??null} icon="kpi-startups" to={ainehRoot+"/startup-evaluations"}/>
 </div></section>
 <section className="aineh-review-card"><h2>مسیرهای عملیاتی</h2><div className="aineh-header-actions"><Link className="aineh-action" to={ainehRoot+"/milestone-evaluations"}>ارزیابی مراحل پروژه</Link><Link className="aineh-action" to={ainehRoot+"/reports"}>گزارش‌ها</Link><Link className="aineh-action" to={ainehRoot+"/evaluation-history"}>سوابق ارزیابی</Link></div></section>
 <section className="aineh-review-card"><h2>شاخص‌های نیازمند داده معتبر</h2><p className="aineh-muted">آمار اجرای پروژه، پرداخت و اثر اجتماعی تا زمان تکمیل قرارداد داده معتبر نمایش داده نمی‌شود. ناموجود به معنی صفر نیست.</p></section>
 </AinehShell>;
}

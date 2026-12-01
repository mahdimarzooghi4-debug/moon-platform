import {useEffect,useState} from "react";
import {Link} from "react-router-dom";
import {getValidSession} from "../../auth/oidc";
import {AinehShell,Metric,AinehNotice,AinehIcon,OperationalTile,errorMessage,ainehRoot} from "./AinehShell";
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
type Snapshot={activeRegisteredStartups:number|null;pendingStartupApplications:number;pendingStartupActivations:number;submittedProjectReviewQueue:number|null;publishedProjects:number|null;asOfUtc:string;accessScope:"full"|"applications_only"};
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
 const limited=snapshot?.accessScope==="applications_only";
 return <AinehShell title="داشبورد خانه خلاق آینه" subtitle="ارزیابی استارتاپ‌ها، پروژه‌ها و پیگیری اجرای طرح‌ها" actions={<>
 <button type="button" disabled={loading} onClick={retry}><svg aria-hidden="true" width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><path d="M20 7v5h-5M4 17v-5h5"/><path d="M6 8a7 7 0 0 1 12-1l2 5M4 12l2 5a7 7 0 0 0 12-1"/></svg>به‌روزرسانی</button>
 {!limited&&<Link className="aineh-action" to={ainehRoot+"/reports"}><AinehIcon name="kpi-projects"/>گزارش‌ها</Link>}</>}>
 <div className="aineh-dashboard-status" aria-live="polite">
 <span className="aineh-status-info" aria-hidden="true">i</span><span>{loading?"در حال دریافت اطلاعات داشبورد…":snapshot?"به داشبورد خانه خلاق و نوآوری آینه خوش آمدید.":"داشبورد آماده بررسی وضعیت دریافت اطلاعات است."}</span>
 {snapshot&&<time dateTime={snapshot.asOfUtc}>آخرین به‌روزرسانی: {new Date(snapshot.asOfUtc).toLocaleString("fa-IR")}</time>}
 </div>
 {error&&<AinehNotice message={error} retry={retry}/>}
 {limited&&<div className="aineh-scope-note" role="status">اطلاعات ثبت‌نام استارتاپ‌ها در دسترس است. مشاهده شاخص‌های پروژه و عملیات تخصصی به مجوز مربوطه نیاز دارد. <Link to={ainehRoot+"/settings"}>مشاهده اطلاعات حساب</Link></div>}
 <section className="aineh-dashboard-overview" aria-labelledby="aineh-overview-title"><div className="aineh-section-title"><h2 id="aineh-overview-title"><AinehIcon name="kpi-projects"/>نمای کلی و صف‌های کاری</h2></div><div className="aineh-metrics aineh-dashboard-metrics">
 <Metric label="استارتاپ‌های ثبت‌شده فعال" value={snapshot?.activeRegisteredStartups??null} icon="kpi-startups" tone="green" restricted={limited} loading={loading}/>
 <Metric label="پروژه‌های منتشرشده" value={snapshot?.publishedProjects??null} icon="kpi-projects" tone="violet" restricted={limited} loading={loading}/>
 <Metric label="ثبت‌نام در انتظار بررسی" value={snapshot?.pendingStartupApplications??null} icon="kpi-startups" tone="blue" to={ainehRoot+"/startup-evaluations"} loading={loading}/>
 <Metric label="پروژه‌های آماده بررسی" value={snapshot?.submittedProjectReviewQueue??null} icon="kpi-projects" tone="gold" to={ainehRoot+"/project-evaluations"} restricted={limited} loading={loading}/>
 <Metric label="استارتاپ در انتظار فعال‌سازی" value={snapshot?.pendingStartupActivations??null} icon="kpi-startups" tone="teal" to={ainehRoot+"/startup-evaluations"} loading={loading}/>
 </div></section>
 <section className="aineh-review-card aineh-operations" aria-labelledby="aineh-operations-title">
 <div><h2 id="aineh-operations-title"><AinehIcon name="kpi-projects"/>مسیرهای عملیاتی</h2><p className="aineh-muted">دسترسی سریع به فرآیندهای اصلی خانه خلاق و نوآوری آینه</p></div>
 <div className="aineh-operations-grid">
 <OperationalTile path="/milestone-evaluations" title="ارزیابی مراحل پروژه" description="مدیریت و پیگیری مراحل اجرای پروژه‌ها" icon="nav-milestones" restricted={limited}/>
 <OperationalTile path="/reports" title="گزارش‌ها" description="مشاهده گزارش‌های ثبت‌شده پروژه‌ها" icon="nav-reports" restricted={limited}/>
 <OperationalTile path="/evaluation-history" title="سوابق ارزیابی" description="مشاهده تاریخچه تصمیم‌های اولیه پروژه‌ها" icon="nav-history" restricted={limited}/>
 </div></section>
 <section className="aineh-review-card aineh-data-readiness" aria-labelledby="aineh-data-title">
 <div><h2 id="aineh-data-title"><AinehIcon name="kpi-projects"/>شاخص‌های نیازمند داده معتبر</h2><p className="aineh-muted">شاخص‌های اجرای پروژه، پرداخت و اثر اجتماعی پس از تکمیل قراردادهای معتبر داده نمایش داده می‌شوند. ناموجود به معنی صفر نیست.</p></div>
 <svg className="aineh-readiness-art" aria-hidden="true" viewBox="0 0 160 100" fill="none"><rect x="22" y="12" width="120" height="74" rx="14" fill="#e0edff"/><rect x="30" y="20" width="104" height="58" rx="8" fill="white" stroke="#b6d2f3" strokeWidth="2"/><path d="M43 67h78M43 32v35" stroke="#b6d2f3" strokeWidth="2"/><rect x="53" y="49" width="12" height="18" rx="3" fill="#bdd9fb"/><rect x="77" y="39" width="12" height="28" rx="3" fill="#75b0f4"/><rect x="101" y="30" width="12" height="37" rx="3" fill="#237bda"/><path d="M12 85h136l-13 9H25z" fill="#96b9e8"/></svg>
 </section>
 </AinehShell>;
}

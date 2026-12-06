import {useEffect,useState} from "react";
import {Link,useLocation,useParams} from "react-router-dom";
import {getValidSession} from "../../auth/oidc";
import {getCurrentIdentity} from "../../auth/api";
import { CompanyParticipations } from "./CompanyParticipations";
import {ContributionStatus} from "../../participation-checkout/ContributionStatus";
import {CompanySidebar} from "./components/CompanySidebar";
import {requireCompanyContext,selectPublicProject,fundingTarget,workspaceMode,type Project} from "./read-model";
import "./index.css";
import "./workspace-live.css";
const root="/panel/company";
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const fa=new Intl.NumberFormat("fa-IR");
type View={companyId:string;companyName:string;projects:Project[]};
export default function CompanyMainDashboard(){
 const {pathname}=useLocation();const {projectId}=useParams();
 return <Workspace key={pathname} path={pathname} projectId={projectId}/>;
}
function Workspace({path,projectId}:{path:string;projectId?:string}){
 const [data,setData]=useState<View|null>(null);
 const [error,setError]=useState(false);
 const [revision,setRevision]=useState(0);
 const [query,setQuery]=useState("");
 const mode=workspaceMode(path,projectId);
 useEffect(()=>{
  const controller=new AbortController();setData(null);setError(false);
  (async()=>{
   const session=await getValidSession();if(!session)throw new Error("missing_session");
   const context=requireCompanyContext(await getCurrentIdentity(session));
   let projects:Project[]=[];
   if(mode==="dashboard"||mode==="catalog"||mode==="project"){
    const response=await fetch(base+"/api/v1/public/projects",{signal:controller.signal,cache:"no-store"});
    if(!response.ok)throw new Error("catalog_unavailable");
    projects=((await response.json()) as Project[]).map(selectPublicProject);
   }
   if(!controller.signal.aborted)setData({companyId:context.organizationId,companyName:context.organizationName,projects});
  })().catch(()=>{if(!controller.signal.aborted)setError(true);});
  return ()=>controller.abort();
 },[revision,mode]);
 const active=path.startsWith(root+"/projects")?"projects":path.startsWith(root+"/participations")?"participations":path.startsWith(root+"/reports")?"reports":path.startsWith(root+"/account")?"account":"dashboard";
 const titles={dashboard:"داشبورد شرکت",projects:"پروژه‌ها",participations:"مشارکت‌های شرکت",reports:"گزارش مالی",account:"تنظیمات"};
 const project=data?.projects.find(p=>p.projectId===projectId);
 const list=data?.projects.filter(p=>[p.title,p.startup,p.impactArea??"",p.region??""].some(s=>s.toLocaleLowerCase("fa").includes(query.trim().toLocaleLowerCase("fa"))))??[];
 return <div className="company-panel-shell company-live-shell"><main className="company-dashboard company-live-main" dir="rtl">
 <header className="company-live-header"><div><span className="company-live-eyebrow">پنل شرکت‌ها</span><h1>{titles[active]}</h1><p>{data?.companyName??"اطلاعات شرکت ناموجود"}</p></div><button type="button" onClick={()=>setRevision(x=>x+1)}>به‌روزرسانی</button></header>
 {error?<p role="alert">عضویت فعال و بدون ابهام شرکت یا دریافت اطلاعات تأیید نشد.</p>:!data?<p role="status">در حال دریافت…</p>:<>
 {mode==="dashboard"&&<><section className="company-live-grid">{[["پروژه‌های منتشرشده",fa.format(data.projects.length),"kpi-projects.svg","projects"],["مشارکت‌های تأییدشده","ناموجود","kpi-participations.svg","participations"],["مبلغ مشارکت شرکت","ناموجود","kpi-amount.svg","amount"],["گواهی‌های رسمی","ناموجود","kpi-certificate.svg","certificate"]].map(([label,value,icon,tone])=><article key={label} className={"company-live-metric tone-"+tone}><div className="company-live-metric-top"><span>{label}</span><span className="company-live-metric-icon"><img src={"/assets/company-panel/"+icon} alt=""/></span></div><strong>{value}</strong><span className="company-live-metric-accent" aria-hidden="true"/></article>)}</section><section className="company-live-card"><h2>مسیر پیگیری</h2><Link to={root+"/projects"}>فهرست پروژه‌های منتشرشده</Link><Link to={root+"/participations"}>سوابق مشارکت</Link><Link to={root+"/certificates"}>گواهی ماده ۱۷۲</Link><p>انتشار پروژه به معنی امکان پرداخت نیست.</p></section></>}
 {mode==="catalog"&&<section className="company-live-card"><h2>فهرست واقعی پروژه‌های منتشرشده</h2><label>جست‌وجو<input value={query} maxLength={200} onChange={e=>setQuery(e.target.value)} placeholder="نام پروژه، استارتاپ، حوزه یا منطقه"/></label><p>{fa.format(list.length)} نتیجه؛ شرایط مشارکت مالی هنوز تأیید نشده است.</p>{list.length===0?<p>پروژه‌ای یافت نشد.</p>:list.map(p=><article className="company-live-row" key={p.projectId}><div><h3>{p.title}</h3><p>{p.startup} · {p.impactArea??"حوزه ناموجود"}</p><p>هدف ثبت‌شده: {fundingTarget(p)}</p></div><Link to={root+"/projects/"+p.projectId}>مشاهده اطلاعات</Link></article>)}</section>}
 {mode==="project"&&<section className="company-live-card"><Link to={root+"/projects"}>بازگشت به فهرست</Link>{project?<><h2>{project.title}</h2><p className="whitespace-pre-wrap">{project.description}</p><p>استارتاپ: {project.startup}</p><p>منطقه: {project.region??"ناموجود"}</p><p>جامعه هدف: {project.targetGroup??"ناموجود"}</p><p>هدف ثبت‌شده: {fundingTarget(project)}</p><p>سازمان دریافت‌کننده، دریافت تأییدشده و تاریخ رسمی شروع: ناموجود</p><ContributionStatus key={project.projectId} projectId={project.projectId}/></>:<p role="alert">پروژه منتشرشده با این شناسه یافت نشد.</p>}</section>}
 {(mode==="participations"||mode==="receipt-detail")&&<CompanyParticipations key={data.companyId+":"+revision+":"+path} receiptId={mode==="receipt-detail"?path.split("/").pop()?.toLowerCase():undefined} />}
 {mode==="account"&&<section className="company-live-card"><h2>هویت ثبت‌شده شرکت</h2><p>{data.companyName}</p><p>شناسه مجموعه: <bdi>{data.companyId}</bdi></p><p>عضویت فعال تأیید شد؛ اطلاعات حقوقی، نماینده و مدارک نیازمند قرارداد مستقل هستند. امکان ویرایش فعال نیست.</p></section>}
 {mode==="unavailable"&&<section className="company-live-card"><h2>این عملیات هنوز فعال نیست</h2><p role="status">این صفحه هیچ پرداخت، رسید، مشارکت موفق، تسویه، گزارش مالی یا تغییر حسابی را صادر یا تأیید نمی‌کند. اطلاعات باید از منبع معتبر و با دسترسی مشخص دریافت شود. نبود اطلاعات به معنای صفر نیست.</p><Link to={root}>بازگشت به داشبورد</Link></section>}
 </>}
 </main><CompanySidebar active={active} companyName={data?.companyName}/></div>;
}

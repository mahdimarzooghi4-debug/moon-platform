import {useEffect,useState} from "react";
import {Link,useLocation,useParams} from "react-router-dom";
import {getValidSession} from "../../auth/oidc";
import {getCurrentIdentity} from "../../auth/api";
import { CompanyParticipations } from "./CompanyParticipations";
import { CompanySettings } from "./CompanySettings";
import { CompanyFinancialReport } from "./CompanyFinancialReport";
import {ContributionStatus} from "../../participation-checkout/ContributionStatus";
import {CompanySidebar} from "./components/CompanySidebar";
import {requireCompanyContext,selectPublicProject,workspaceMode,countAvailableCertificates,type Project} from "./read-model";
import {validateRows,reportTotals} from "./report-model";
import {PublicProjectCard,FundingView} from "../projects/PublicProjectCatalog";
import {publicCoverUrl} from "../projects/public-api";
import "./index.css";
import "./workspace-live.css";
const root="/panel/company";
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const fa=new Intl.NumberFormat("fa-IR");
type View={companyId:string;companyName:string;projects:Project[]};
type DashboardMetrics={payments?:{count:number;amount:bigint};certificates?:number;paymentError?:boolean;certificateError?:boolean};
export default function CompanyMainDashboard(){
 const {pathname}=useLocation();const {projectId}=useParams();
 return <Workspace key={pathname} path={pathname} projectId={projectId}/>;
}
function Workspace({path,projectId}:{path:string;projectId?:string}){
 const [data,setData]=useState<View|null>(null);
 const [error,setError]=useState(false);
 const [metrics,setMetrics]=useState<DashboardMetrics>({});
 const [revision,setRevision]=useState(0);
 const [query,setQuery]=useState("");
 const [coverFailed,setCoverFailed]=useState(false);
 const mode=workspaceMode(path,projectId);
 useEffect(()=>{
  const controller=new AbortController();setData(null);setError(false);setMetrics({});
  (async()=>{
   const session=await getValidSession();if(!session)throw new Error("missing_session");
   const context=requireCompanyContext(await getCurrentIdentity(session));
   let projects:Project[]=[];
   if(mode==="dashboard"||mode==="catalog"||mode==="project"){
    const response=await fetch(base+"/api/v1/public/projects",{signal:controller.signal,cache:"no-store"});
    if(!response.ok)throw new Error("catalog_unavailable");
    projects=((await response.json()) as Project[]).map(selectPublicProject);
   }
   if(controller.signal.aborted)return;
   setData({companyId:context.organizationId,companyName:context.organizationName,projects});
   if(mode==="dashboard"){
    const read=async(path:string)=>{const response=await fetch(base+path,{signal:controller.signal,cache:"no-store",headers:{Authorization:"Bearer "+session.accessToken,Accept:"application/json"}});if(!response.ok)throw Error("dashboard_metric_unavailable");return response.json()};
    void read("/api/v1/company-panel/financial-report").then(result=>{
     if(!result||!Number.isFinite(Date.parse(result.snapshotAtUtc)))throw Error("invalid_report");
     const totals=reportTotals(validateRows(result.items));
     if(!controller.signal.aborted)setMetrics(m=>({...m,payments:{count:totals.count,amount:totals.amount}}));
    }).catch(()=>{if(!controller.signal.aborted)setMetrics(m=>({...m,paymentError:true}));});
    void read("/api/v1/company-panel/certificates").then(result=>{
     const count=countAvailableCertificates(result);
     if(!controller.signal.aborted)setMetrics(m=>({...m,certificates:count}));
    }).catch(()=>{if(!controller.signal.aborted)setMetrics(m=>({...m,certificateError:true}));});
   }
  })().catch(()=>{if(!controller.signal.aborted)setError(true);});
  return ()=>controller.abort();
 },[revision,mode]);
 const active=path.startsWith(root+"/projects")?"projects":path.startsWith(root+"/participations")?"participations":path.startsWith(root+"/reports")?"reports":path.startsWith(root+"/account")?"account":"dashboard";
 const titles={dashboard:"داشبورد شرکت",projects:"پروژه‌ها",participations:"مشارکت‌های شرکت",reports:"گزارش مالی",account:"تنظیمات"};
 const project=data?.projects.find(p=>p.projectId===projectId);
 const list=data?.projects.filter(p=>[p.title,p.startup,p.impactArea??"",p.region??"",p.receivingOrganization??""].some(s=>s.toLocaleLowerCase("fa").includes(query.trim().toLocaleLowerCase("fa"))))??[];
 return <div className="company-panel-shell company-live-shell"><main className="company-dashboard company-live-main" dir="rtl">
 <header className="company-live-header"><div><span className="company-live-eyebrow">پنل شرکت‌ها</span><h1>{titles[active]}</h1><p>{data?.companyName??"اطلاعات شرکت ناموجود"}</p></div><button type="button" onClick={()=>setRevision(x=>x+1)}>به‌روزرسانی</button></header>
 {error?<p role="alert">عضویت فعال و بدون ابهام شرکت یا دریافت اطلاعات تأیید نشد.</p>:!data?<p role="status">در حال دریافت…</p>:<>
 {mode==="dashboard"&&<><section className="company-live-grid">{[["پروژه‌های منتشرشده",fa.format(data.projects.length),"kpi-projects.svg","projects"],["مشارکت‌های تأییدشده",metrics.payments?fa.format(metrics.payments.count):"—","kpi-participations.svg","participations"],["مبلغ اولیه مشارکت (ریال)",metrics.payments?fa.format(metrics.payments.amount):"—","kpi-amount.svg","amount"],["گواهی‌های رسمی",metrics.certificates!==undefined?fa.format(metrics.certificates):"—","kpi-certificate.svg","certificate"]].map(([label,value,icon,tone])=><article key={label} className={"company-live-metric tone-"+tone}><div className="company-live-metric-top"><span>{label}</span><span className="company-live-metric-icon"><img src={"/assets/company-panel/"+icon} alt=""/></span></div><strong>{value}</strong><span className="company-live-metric-accent" aria-hidden="true"/></article>)}</section>{(metrics.paymentError||metrics.certificateError)&&<p role="alert">دریافت {metrics.paymentError&&metrics.certificateError?"شاخص‌های مالی و گواهی‌ها":metrics.paymentError?"شاخص‌های مالی":"شاخص گواهی‌ها"} انجام نشد. علامت خط تیره به معنی صفر نیست.</p>}{(!metrics.payments&&!metrics.paymentError||metrics.certificates===undefined&&!metrics.certificateError)&&<p role="status">در حال دریافت شاخص‌های شرکت…</p>}<nav className="company-quick-actions" aria-label="دسترسی سریع">{[{path:"projects",title:"فهرست پروژه‌های منتشرشده",description:"مشاهده پروژه‌ها و انتخاب مشارکت",icon:"folder",tone:"blue"},{path:"participations",title:"سوابق مشارکت",description:"مشاهده پرداخت‌های ثبت‌شده شرکت",icon:"wallet",tone:"green"},{path:"certificates",title:"گواهی ماده ۱۷۲",description:"ثبت درخواست و دریافت گواهی مالیاتی",icon:"certificate",tone:"purple"}].map(item=><Link className={"company-quick-card "+item.tone} key={item.path} to={root+"/"+item.path}><span className="company-quick-icon" aria-hidden="true"><ActionIcon kind={item.icon}/></span><span className="company-quick-copy"><strong>{item.title}</strong><small>{item.description}</small></span><span className="company-quick-arrow" aria-hidden="true">←</span></Link>)}</nav></>}
 {mode==="catalog"&&<section className="company-project-catalog" aria-label="پروژه‌های منتشرشده"><div className="company-live-card company-catalog-toolbar"><label>جست‌وجوی پروژه، سازمان یا استارتاپ<input type="search" value={query} maxLength={200} onChange={e=>setQuery(e.target.value)} placeholder="نام پروژه، سازمان، حوزه یا منطقه"/></label><p role="status">{fa.format(list.length)} پروژه</p></div>{list.length===0?<p role="status" className="company-live-card">پروژه‌ای یافت نشد.</p>:<div className="mah-public-project-grid company-project-grid">{list.map(p=><PublicProjectCard key={p.projectId} project={p} detailHref={root+"/projects/"+encodeURIComponent(p.projectId)}/>)}</div>}</section>}
 {mode==="project"&&<section className="company-project-detail"><Link to={root+"/projects"}>بازگشت به فهرست پروژه‌ها</Link>{project?<><div className="company-project-detail-grid"><article className="company-live-card company-project-story">{project.hasCoverImage&&!coverFailed?<img className="company-project-cover" src={publicCoverUrl(project.projectId)} alt={"تصویر پروژه "+project.title} onError={()=>setCoverFailed(true)}/>:<div className="company-project-cover company-project-cover-empty" role="img" aria-label="تصویر پروژه در دسترس نیست">تصویر پروژه در دسترس نیست</div>}<h2>{project.title}</h2><p className="whitespace-pre-wrap">{project.description||"توضیحات ثبت نشده است."}</p><dl className="company-project-facts"><div><dt>استارتاپ مجری</dt><dd>{project.startup}</dd></div><div><dt>سازمان دریافت‌کننده</dt><dd>{project.receivingOrganization??"در انتظار تعیین سازمان"}</dd></div><div><dt>منطقه اجرا</dt><dd>{project.region??"ثبت نشده"}</dd></div><div><dt>جامعه هدف</dt><dd>{project.targetGroup??"ثبت نشده"}</dd></div></dl></article><aside className="company-live-card company-project-payment"><header className="company-contribution-heading"><span className="company-contribution-icon" aria-hidden="true"><ActionIcon kind="wallet"/></span><div><h2>مشارکت شرکت در پروژه</h2><p>خلاصه تأمین مالی و شرایط پرداخت</p></div></header><FundingView project={project} showRemaining/><div className="company-contribution-identity"><span>هویت مشارکت‌کننده</span><strong>{data.companyName}</strong></div>{project.isClosed?<section className="mah-contribution-status company-contribution-status" aria-label="وضعیت مشارکت"><h3>وضعیت مشارکت مالی</h3><div className="company-contribution-message is-pending"><span className="company-contribution-dot" aria-hidden="true"/><p role="status">مشارکت جدید در این پروژه پذیرفته نمی‌شود.</p></div><button className="company-contribution-primary" type="button" disabled>مشارکت در پروژه</button></section>:<ContributionStatus key={project.projectId+":"+data.companyId} projectId={project.projectId} companyId={data.companyId}/>}<footer className="company-contribution-footer"><p>رسید پس از تطبیق پرداخت واقعی در سوابق شرکت نمایش داده می‌شود.</p><Link className="company-contribution-history" to={root+"/participations"}><ActionIcon kind="wallet"/><span>سوابق مشارکت شرکت</span><span aria-hidden="true">←</span></Link></footer></aside></div></>:<p role="alert">پروژه منتشرشده با این شناسه یافت نشد.</p>}</section>}
 {(mode==="participations"||mode==="receipt-detail")&&<CompanyParticipations key={data.companyId+":"+revision+":"+path} receiptId={mode==="receipt-detail"?path.split("/").pop()?.toLowerCase():undefined} />}
 {mode==="reports"&&<CompanyFinancialReport key={data.companyId+":"+revision}/>}
 {mode==="account"&&<CompanySettings key={data.companyId+":"+revision} companyName={data.companyName}/>}
 {mode==="unavailable"&&<section className="company-live-card"><h2>این عملیات هنوز فعال نیست</h2><p role="status">این صفحه هیچ پرداخت، رسید، مشارکت موفق، تسویه، گزارش مالی یا تغییر حسابی را صادر یا تأیید نمی‌کند. اطلاعات باید از منبع معتبر و با دسترسی مشخص دریافت شود. نبود اطلاعات به معنای صفر نیست.</p><Link to={root}>بازگشت به داشبورد</Link></section>}
 </>}
 </main><CompanySidebar active={active} companyName={data?.companyName}/></div>;
}

function ActionIcon({kind}:{kind:string}){return <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round">{kind==="folder"?<><path d="M3 7a2 2 0 0 1 2-2h5l2 2h7a2 2 0 0 1 2 2v10H3z"/><path d="M3 10h18"/></>:kind==="wallet"?<><rect x="3" y="5" width="18" height="14" rx="3"/><path d="M3 9h18m-5 5h5"/></>:<><path d="M6 3h8l4 4v14H6zM14 3v5h4"/><path d="m9 14 2 2 4-4"/></>}</svg>}

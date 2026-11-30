import {useEffect,useState} from "react";
import {Link,useSearchParams} from "react-router-dom";
import {getValidSession} from "../../auth/oidc";
import {ProjectLifecycle} from "../../components/ProjectLifecycle";
import {AinehShell,AinehNotice,ainehRoot,errorMessage} from "./AinehShell";
type ProjectRow={projectId:string;title:string;startupName:string};
type ProjectPage={items:ProjectRow[];hasNextPage:boolean};
type HistoryRow={id:string;projectId:string;projectTitle:string;startupName:string;decision:string;occurredAtUtc:string};
type HistoryPage={items:HistoryRow[];hasNextPage:boolean};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
function usePage<T>(path:string,page:number){
 const [result,setResult]=useState<T>();
 const [error,setError]=useState("");
 const [attempt,setAttempt]=useState(0);
 useEffect(()=>{const controller=new AbortController();setResult(undefined);setError("");
 void (async()=>{const session=await getValidSession();if(!session)throw Error(errorMessage(401));
 const response=await fetch(base+path+"?page="+page,{cache:"no-store",signal:controller.signal,headers:{Authorization:"Bearer "+session.accessToken}});
 if(!response.ok)throw Error(errorMessage(response.status));const value=await response.json() as T;
 if(!controller.signal.aborted)setResult(value);})().catch((e:unknown)=>{if(!controller.signal.aborted)setError(e instanceof Error?e.message:"دریافت اطلاعات انجام نشد.");});
 return()=>controller.abort();},[path,page,attempt]);return {result,error,retry:()=>setAttempt(x=>x+1)};
}
function Pager({page,setPage,hasNext}:{page:number;setPage:(page:number)=>void;hasNext?:boolean}){
 return <nav className="aineh-pager" aria-label="صفحه‌بندی"><button type="button" disabled={page===1} onClick={()=>setPage(page-1)}>قبلی</button><span>صفحه {new Intl.NumberFormat("fa-IR").format(page)}</span><button type="button" disabled={!hasNext} onClick={()=>setPage(page+1)}>بعدی</button></nav>;
}
function ProjectWorkspace({mode}:{mode:"stages"|"reports"}){
 const title=mode==="stages"?"ارزیابی مراحل پروژه":"گزارش‌ها";
 const path=ainehRoot+(mode==="stages"?"/milestone-evaluations":"/reports");
 const [params]=useSearchParams();const project=params.get("project");
 const [page,setPage]=useState(1);
 const {result,error,retry}=usePage<ProjectPage>("/api/v1/creative-house/project-followup",page);
 return <AinehShell title={title} subtitle={mode==="stages"?"بررسی تعهدات مراحل مصوب و وضعیت اجرای پروژه":"دسترسی به گزارش‌های ثبت‌شده مراحل و گزارش نهایی"}>
 {project&&<section className="aineh-review-card"><Link to={path}>بازگشت به فهرست پروژه‌ها</Link><ProjectLifecycle key={mode+project} projectId={project} panel="aineh" view={mode}/></section>}
 {!project&&<section className="aineh-review-card"><h2>{mode==="stages"?"انتخاب پروژه برای ارزیابی مراحل":"انتخاب پروژه برای مشاهده گزارش‌ها"}</h2><p className="aineh-muted">فهرست پروژه‌های بررسی‌شده؛ ثبت مرحله یا گزارش برای هر پروژه در پرونده همان پروژه مشخص می‌شود.</p>
 {error?<AinehNotice message={error} retry={retry}/>:!result?<p role="status">در حال دریافت پروژه‌ها…</p>:!result.items.length?<p className="aineh-empty">پروژه‌ای در این فهرست وجود ندارد.</p>:<div className="aineh-table-wrap"><table><thead><tr><th>پروژه</th><th>استارتاپ</th><th>عملیات</th></tr></thead><tbody>{result.items.map(row=><tr key={row.projectId}><td>{row.title}</td><td>{row.startupName}</td><td><Link to={path+"?"+new URLSearchParams({project:row.projectId})}>{mode==="stages"?"مشاهده مراحل":"مشاهده گزارش‌ها"}</Link></td></tr>)}</tbody></table></div>}
 <Pager page={page} setPage={setPage} hasNext={result?.hasNextPage}/></section>}
 </AinehShell>;
}
export function AinehMilestoneWorkspace(){return <ProjectWorkspace mode="stages"/>}
export function AinehReportsWorkspace(){return <ProjectWorkspace mode="reports"/>}
export function AinehHistoryWorkspace(){
 const [page,setPage]=useState(1);const {result,error,retry}=usePage<HistoryPage>("/api/v1/creative-house/evaluation-history",page);
 return <AinehShell title="سوابق ارزیابی" subtitle="تصمیم‌های اولیه ثبت‌شده پروژه‌ها">
 <section className="aineh-review-card"><h2>تاریخچه تصمیم‌های اولیه</h2><p className="aineh-muted">این فهرست فقط رویدادهای تأیید و رد اولیه ثبت‌شده را نمایش می‌دهد؛ سوابق ارزیابی مراحل و گزارش‌ها هنوز در این فهرست تجمیع نشده‌اند.</p>
 {error?<AinehNotice message={error} retry={retry}/>:!result?<p role="status">در حال دریافت سوابق…</p>:!result.items.length?<p className="aineh-empty">تصمیم اولیه‌ای در این فهرست ثبت نشده است.</p>:<div className="aineh-table-wrap"><table><thead><tr><th>عنوان فعلی پروژه</th><th>استارتاپ</th><th>تصمیم</th><th>تاریخ ثبت</th></tr></thead><tbody>{result.items.map(row=><tr key={row.id}><td>{row.projectTitle}</td><td>{row.startupName}</td><td><span className="aineh-status">{row.decision==="APPROVE"?"تأیید اولیه":row.decision==="REJECT"?"رد اولیه":"ناموجود"}</span></td><td>{new Date(row.occurredAtUtc).toLocaleString("fa-IR")}</td></tr>)}</tbody></table></div>}
 <Pager page={page} setPage={setPage} hasNext={result?.hasNextPage}/></section></AinehShell>;
}

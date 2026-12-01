import {useEffect,useState} from "react";
import {Link,useSearchParams} from "react-router-dom";
import {getValidSession} from "../../auth/oidc";
import {ProjectLifecycle} from "../../components/ProjectLifecycle";
import {AinehShell,AinehNotice,AinehIcon,Metric,ainehRoot,errorMessage} from "./AinehShell";
import "./project-workspaces.css";
type ProjectRow={projectId:string;title:string;startupName:string};
type ProjectPage={items:ProjectRow[];hasNextPage:boolean};
type HistoryRow={id:string;projectId:string;projectTitle:string;startupName:string;decision:string;occurredAtUtc:string;category?:"INITIAL"|"STAGE"|"FINAL";stageSequence?:number|null;revision?:number|null;reviewedVersionNumber?:number|null;reviewedTitle?:string|null};
type HistoryPage={items:HistoryRow[];hasNextPage:boolean};
type Access={productOwnerRole:boolean;activeAinehProductOwnerMembership:boolean;canReadProjectWorkspaces:boolean};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const fa=new Intl.NumberFormat("fa-IR");
function usePage<T>(path:string,page:number,query="",enabled=true){
 const [result,setResult]=useState<{key:string;value:T}>();
 const [failure,setFailure]=useState<{key:string;message:string;status?:number}>();
 const [attempt,setAttempt]=useState(0);
 const key=path+"?page="+page+query+":"+attempt;
 useEffect(()=>{if(!enabled)return;const controller=new AbortController();
 void (async()=>{const session=await getValidSession();if(!session)throw Error(errorMessage(401));
 const response=await fetch(base+path+"?page="+page+query,{cache:"no-store",signal:controller.signal,headers:{Authorization:"Bearer "+session.accessToken}});
 if(!response.ok){if(!controller.signal.aborted)setFailure({key,status:response.status,message:response.status===409?"سوابق ثبت‌شده نیازمند بررسی یکپارچگی هستند.":errorMessage(response.status)});return;}
 const value=await response.json() as T;
 if(!controller.signal.aborted)setResult({key,value});})().catch((e:unknown)=>{if(!controller.signal.aborted)setFailure({key,message:e instanceof Error?e.message:"دریافت اطلاعات انجام نشد."});});
 return()=>controller.abort();},[path,page,query,enabled,key]);
 return {result:enabled&&result?.key===key?result.value:undefined,error:enabled&&failure?.key===key?failure.message:"",status:enabled&&failure?.key===key?failure.status:undefined,retry:()=>setAttempt(x=>x+1)};
}
export function AccessIssue({retry}:{retry:()=>void}){
 const {result,error,retry:retryAccess}=usePage<Access>("/api/v1/creative-house/project-access",1);
 return <div className="aineh-workspace-state" role="alert">
 <span className="aineh-state-icon"><svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" aria-hidden="true"><path d="M12 3 4 6v6c0 5 4 8 8 10 4-2 8-5 8-10V6z"/><path d="M12 8v5m0 3h.01"/></svg></span>
 <h3>دسترسی به اطلاعات پروژه تأیید نشده است</h3>
 <p>{result?result.canReadProjectWorkspaces?"شرایط پایه حساب برقرار است؛ پاسخ سرویس پروژه هنوز دسترسی را تأیید نکرده است.":!result.productOwnerRole&&!result.activeAinehProductOwnerMembership?"نقش مدیر محصول در نشست و عضویت فعال متناظر آینه تأیید نشده‌اند.":!result.productOwnerRole?"نقش مدیر محصول در نشست ورود تأیید نشده است.":"عضویت فعال مدیر محصول در آینه تأیید نشده است.":error?"علت دقیق دسترسی از سرویس هویت دریافت نشد.":"در حال بررسی شرایط دسترسی حساب…"}</p>
 <div className="aineh-state-actions"><Link className="aineh-action" to={ainehRoot+"/settings"}>بررسی اطلاعات حساب</Link><button type="button" onClick={()=>{retryAccess();retry();}}>تلاش مجدد</button></div>
 </div>;
}
function Empty({icon,message,description}:{icon:string;message:string;description:string}){
 return <div className="aineh-workspace-state"><span className="aineh-state-icon"><AinehIcon name={icon}/></span><h3>{message}</h3><p>{description}</p></div>;
}
function Pager({page,setPage,hasNext,ready}:{page:number;setPage:(page:number)=>void;hasNext?:boolean;ready:boolean}){
 return <nav className="aineh-pager" aria-label="صفحه‌بندی"><button type="button" disabled={!ready||page===1} onClick={()=>setPage(page-1)}>قبلی</button><span>صفحه {fa.format(page)}</span><button type="button" disabled={!ready||!hasNext} onClick={()=>setPage(page+1)}>بعدی</button></nav>;
}
function ProjectWorkspace({mode}:{mode:"stages"|"reports"}){
 const isStages=mode==="stages";
 const title=isStages?"ارزیابی مراحل پروژه":"گزارش‌ها";
 const icon=isStages?"nav-milestones":"nav-reports";
 const path=ainehRoot+(isStages?"/milestone-evaluations":"/reports");
 const [params]=useSearchParams();const project=params.get("project");
 const validId=!project||/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(project);
 const [page,setPage]=useState(1);
 const [search,setSearch]=useState("");
 const {result,error,status,retry}=usePage<ProjectPage>("/api/v1/creative-house/project-followup",page,"",!project);
 const filtered=result?.items.filter(row=>[row.title,row.startupName].some(value=>value.toLocaleLowerCase("fa-IR").includes(search.trim().toLocaleLowerCase("fa-IR"))));
 return <AinehShell title={title} subtitle={isStages?"بررسی تعهدات مراحل مصوب و وضعیت اجرای پروژه":"دسترسی به گزارش‌های ثبت‌شده مراحل و گزارش نهایی"} actions={project?<Link className="aineh-action" to={path}>بازگشت به فهرست پروژه‌ها</Link>:<button type="button" onClick={retry}>به‌روزرسانی</button>}>
 {project?(validId?<section className="aineh-review-card aineh-lifecycle-workspace"><ProjectLifecycle key={mode+project} projectId={project} panel="aineh" view={mode}/></section>:<AinehNotice message="شناسه پروژه معتبر نیست."/>):<>
 <section className="aineh-review-card aineh-workspace-intro"><span className="aineh-intro-icon"><AinehIcon name={icon}/></span><div><h2>{isStages?"انتخاب پروژه برای ارزیابی مراحل":"انتخاب پروژه برای مشاهده گزارش‌ها"}</h2><p className="aineh-muted">{isStages?"تعهدات، شواهد و تصمیم‌های هر مرحله را در پرونده همان پروژه بررسی کنید.":"گزارش‌های مراحل و گزارش جامع نهایی را از پرونده پروژه دریافت و بررسی کنید."}</p></div><div className="aineh-intro-count"><strong>{result?fa.format(result.items.length):"—"}</strong><small>پروژه در این صفحه</small></div></section>
 <section className="aineh-review-card aineh-workspace-list"><div className="aineh-section-title"><h2>فهرست پروژه‌ها</h2></div>
 {status===403?<AccessIssue retry={retry}/>:error?<AinehNotice message={error} retry={retry}/>:!result?<p role="status" className="aineh-workspace-loading">در حال دریافت پروژه‌ها…</p>:!result.items.length?<Empty icon={icon} message="پروژه‌ای در این فهرست وجود ندارد." description="پس از ثبت تصمیم پروژه، پرونده‌های قابل پیگیری در این بخش نمایش داده می‌شوند."/>:<>
 <div className="aineh-workspace-toolbar"><label>جست‌وجو در همین صفحه<input type="search" value={search} onChange={event=>setSearch(event.target.value)} placeholder="نام پروژه یا استارتاپ" maxLength={200}/></label><button type="button" onClick={()=>setSearch("")}>پاک کردن</button></div>
 {!filtered?.length?<Empty icon={icon} message="پروژه‌ای مطابق جست‌وجو یافت نشد." description="عبارت جست‌وجو را تغییر دهید."/>:<div className="aineh-workspace-table"><table><thead><tr><th scope="col">پروژه</th><th scope="col">استارتاپ</th><th scope="col">عملیات</th></tr></thead><tbody>{filtered.map(row=><tr key={row.projectId}><td><span className="aineh-workspace-project"><AinehIcon name="kpi-projects"/><strong>{row.title}</strong></span></td><td>{row.startupName}</td><td><Link className="aineh-action" to={path+"?"+new URLSearchParams({project:row.projectId})}>{isStages?"مشاهده مراحل":"مشاهده گزارش‌ها"} <span aria-hidden="true">‹</span></Link></td></tr>)}</tbody></table></div>}
 </>}
 <div className="aineh-workspace-footer"><span className="aineh-muted">{result?fa.format(filtered?.length??0)+" پروژه از "+fa.format(result.items.length)+" مورد دریافت‌شده":""}</span><Pager page={page} setPage={setPage} hasNext={result?.hasNextPage} ready={Boolean(result)}/></div></section>
 </>}
 </AinehShell>;
}
export function AinehMilestoneWorkspace(){return <ProjectWorkspace mode="stages"/>}
export function AinehReportsWorkspace(){return <ProjectWorkspace mode="reports"/>}
const categories:Record<string,string>={INITIAL:"ارزیابی اولیه",STAGE:"ارزیابی مرحله",FINAL:"گزارش نهایی"};
export function AinehHistoryWorkspace(){
 const [page,setPage]=useState(1);
 const [category,setCategory]=useState("");
 const [decision,setDecision]=useState("");
 const query=(category?"&category="+encodeURIComponent(category):"")+(decision?"&decision="+encodeURIComponent(decision):"");
 const {result,error,status,retry}=usePage<HistoryPage>("/api/v1/creative-house/evaluation-history",page,query);
 const count=(d:string)=>result?result.items.filter(row=>row.decision===d).length:null;
 return <AinehShell title="سوابق ارزیابی" subtitle="مرور تصمیم‌های ثبت‌شده اولیه، مراحل و گزارش نهایی پروژه‌ها" actions={<button type="button" onClick={retry}>به‌روزرسانی</button>}>
 <section aria-labelledby="history-metrics"><div className="aineh-section-title"><h2 id="history-metrics"><AinehIcon name="kpi-projects"/>خلاصه سوابق همین صفحه</h2></div><div className="aineh-metrics aineh-history-metrics">
 <Metric label="تصمیم‌های ثبت‌شده" value={result?.items.length??null} icon="kpi-projects" loading={!result&&!error}/>
 <Metric label="تأییدشده" value={count("APPROVE")} icon="kpi-projects" tone="green" loading={!result&&!error}/>
 <Metric label="ردشده" value={count("REJECT")} icon="kpi-projects" tone="gold" loading={!result&&!error}/>
 </div></section>
 <section className="aineh-review-card aineh-workspace-list"><div className="aineh-section-title"><h2>تاریخچه تصمیم‌ها</h2></div><p className="aineh-muted">فقط تصمیم‌های ثبت‌شده نمایش داده می‌شوند. تأیید گزارش به معنی پرداخت یا انتشار نیست.</p>
 <div className="aineh-workspace-toolbar"><label>نوع ارزیابی<select value={category} onChange={e=>{setPage(1);setCategory(e.target.value);}}><option value="">همه انواع</option>{Object.entries(categories).map(([key,label])=><option key={key} value={key}>{label}</option>)}</select></label><label>نتیجه تصمیم<select value={decision} onChange={e=>{setPage(1);setDecision(e.target.value);}}><option value="">همه تصمیم‌ها</option><option value="APPROVE">تأیید</option><option value="REJECT">رد</option></select></label><button type="button" onClick={()=>{setPage(1);setCategory("");setDecision("");}}>پاک کردن فیلترها</button></div>
 {status===403?<AccessIssue retry={retry}/>:error?<AinehNotice message={error} retry={retry}/>:!result?<p role="status" className="aineh-workspace-loading">در حال دریافت سوابق…</p>:!result.items.length?<Empty icon="nav-history" message="تصمیم اولیه‌ای در این فهرست ثبت نشده است." description="تصمیم‌های منطبق با فیلترهای فعلی پس از ثبت معتبر در این بخش نمایش داده می‌شوند."/>:<div className="aineh-workspace-table"><table><thead><tr><th scope="col">پروژه / استارتاپ</th><th scope="col">نوع ارزیابی</th><th scope="col">نسخه بررسی‌شده</th><th scope="col">تصمیم</th><th scope="col">تاریخ ثبت</th></tr></thead><tbody>{result.items.map(row=><tr key={row.id}><td><strong>{row.reviewedTitle??row.projectTitle}</strong><small>{row.startupName}{!row.reviewedTitle?" · عنوان فعلی پروژه":""}</small></td><td>{categories[row.category??"INITIAL"]??"ناموجود"}{row.stageSequence!=null&&<small>مرحله {fa.format(row.stageSequence)}</small>}</td><td>{row.reviewedVersionNumber!=null?fa.format(row.reviewedVersionNumber):"ثبت نشده"}{row.revision!=null&&<small>بازبینی {fa.format(row.revision)}</small>}</td><td><span className={"aineh-history-badge "+(row.decision==="APPROVE"?"approved":row.decision==="REJECT"?"rejected":"")}>{row.decision==="APPROVE"?"تأیید":row.decision==="REJECT"?"رد":"ناموجود"}</span></td><td>{new Date(row.occurredAtUtc).toLocaleString("fa-IR",{timeZone:"Asia/Tehran"})}</td></tr>)}</tbody></table></div>}
 <div className="aineh-workspace-footer"><span className="aineh-muted">{result?fa.format(result.items.length)+" تصمیم در این صفحه":""}</span><Pager page={page} setPage={setPage} hasNext={result?.hasNextPage} ready={Boolean(result)}/></div></section></AinehShell>;
}

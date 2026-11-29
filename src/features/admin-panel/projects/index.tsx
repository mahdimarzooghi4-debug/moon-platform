import {useEffect,useState} from "react";
import {Link,useParams} from "react-router-dom";
import {getValidSession} from "../../../auth/oidc";
import {AdminSidebar} from "../components/AdminSidebar";
import "../index.css";
import "../users-flow.css";
import "../list-flow.css";
type Row={projectId:string;startupId:string;startupName:string;status:string;currentVersionNumber:number;versionId:string|null;title:string|null;isLocked:boolean|null;fundingTargetMinor:string|null;fundingTargetCurrency:string|null;createdAtUtc:string};
type Page={items:Row[];page:number;total:number;pageSize:number};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const root="/panel/admin/projects";
const fa=new Intl.NumberFormat("fa-IR");
const labels=new Map([["draft","پیش‌نویس"],["submitted","ارسال‌شده"],["approved","تأییدشده"],["rejected","ردشده"],["published","منتشرشده"]]);
function target(row:Row){return row.fundingTargetMinor&&/^\d+$/.test(row.fundingTargetMinor)&&row.fundingTargetCurrency?fa.format(BigInt(row.fundingTargetMinor))+" "+(row.fundingTargetCurrency==="IRR"?"ریال":row.fundingTargetCurrency+" (واحد ثبت‌شده)"):"ناموجود";}
async function read<T>(suffix:string,signal:AbortSignal){
 const session=await getValidSession();if(!session)throw Error("missing_session");
 const res=await fetch(base+"/api/v1/admin/management/projects"+suffix,{signal,cache:"no-store",headers:{Authorization:"Bearer "+session.accessToken}});
 if(!res.ok)throw Error("project_oversight_unavailable");return await res.json() as T;
}
export default function AdminProjects(){
 const {projectId}=useParams();return <Workspace key={projectId??"list"} id={projectId}/>;
}
function Workspace({id}:{id?:string}){
 const [data,setData]=useState<Page|null>(null);const [row,setRow]=useState<Row|null>(null);const [error,setError]=useState(false);const [input,setInput]=useState("");const [q,setQ]=useState("");const [page,setPage]=useState(1);
 useEffect(()=>{const c=new AbortController();setData(null);setRow(null);setError(false);
 (async()=>{if(id){const x=await read<Row>("/"+encodeURIComponent(id),c.signal);if(x.projectId!==id)throw Error("scope");if(!c.signal.aborted)setRow(x);}else{const x=await read<Page>("?"+new URLSearchParams({page:String(page),q}),c.signal);if(!c.signal.aborted)setData(x);}})().catch(()=>{if(!c.signal.aborted)setError(true);});return()=>c.abort();},[id,page,q]);
 return <div className="admin-panel-shell"><main className="admin-users-main" dir="rtl"><header className="admin-users-header"><div className="admin-users-heading"><h1>{id?"پرونده پروژه":"پایش پروژه‌ها"}</h1><p>نمای فقط‌خواندنی پروژه‌های ثبت‌شده؛ بدون اختیار تأیید یا تغییر وضعیت</p></div>{id&&<Link to={root}>بازگشت</Link>}</header>
 {!id&&<form className="admin-form-card" onSubmit={e=>{e.preventDefault();setPage(1);setQ(input.trim());}}><label>عنوان یا استارتاپ<input className="admin-users-control" value={input} onChange={e=>setInput(e.target.value)} maxLength={200}/></label><button type="submit" className="admin-users-button">جست‌وجو</button></form>}
 {error?<p role="alert">اطلاعات معتبر دریافت نشد.</p>:id?row?<section className="admin-form-card"><h2>{row.title??"نسخه جاری ناموجود"}</h2><p>استارتاپ: {row.startupName}</p><p>وضعیت ثبت‌شده: {labels.get(row.status)??row.status}</p><p>نسخه: {fa.format(row.currentVersionNumber)}؛ {row.isLocked===null?"ناموجود":row.isLocked?"قفل‌شده":"قفل‌نشده"}</p><p>هدف مالی ثبت‌شده: {target(row)}</p><p>دریافت تأییدشده، سازمان دریافت‌کننده، مجوز شروع، مرحله اجرا و تسویه: ناموجود</p></section>:<p role="status">در حال دریافت…</p>:data?<section className="admin-form-card"><h2>{fa.format(data.total)} پروژه ثبت‌شده</h2>{data.items.length===0?<p>پروژه‌ای یافت نشد.</p>:data.items.map(x=><article key={x.projectId} style={{padding:"12px 0",borderBottom:"1px solid #e4ebf1"}}><Link to={root+"/"+x.projectId}>{x.title??"نسخه جاری ناموجود"}</Link><p>{x.startupName} — {labels.get(x.status)??x.status}</p><p>{target(x)}</p></article>)}<nav>{page>1&&<button type="button" onClick={()=>setPage(x=>x-1)}>قبلی</button>}{page*data.pageSize<data.total&&<button type="button" onClick={()=>setPage(x=>x+1)}>بعدی</button>}</nav></section>:<p role="status">در حال دریافت…</p>}
 </main><AdminSidebar active="projects"/></div>;
}

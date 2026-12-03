import { downloadCsv } from "../export-csv";
import {useEffect,useState} from "react";
import {Link,useLocation,useParams} from "react-router-dom";
import {getValidSession} from "../../../auth/oidc";
import {AdminSidebar} from "../components/AdminSidebar";
import {AdminProjectFee} from "./AdminProjectFee";
import {AdminProjectFinance} from "../../../components/AdminProjectFinance";
import {FinancialCorrections} from "../../../components/FinancialCorrections";
import {SettlementStatus} from "../../../components/SettlementStatus";
import "../index.css";
import "../users-flow.css";
import "../list-flow.css";
import "../../../panels/creative-house/AinehShell";
import "../../startup-panel/startup-workspace.css";
import "../dashboard-live.css";
type Row={projectId:string;startupId:string;startupName:string;status:string;currentVersionNumber:number;versionId:string|null;title:string|null;isLocked:boolean|null;fundingTargetMinor:string|null;fundingTargetCurrency:string|null;createdAtUtc:string};
type Page={items:Row[];page:number;total:number;pageSize:number};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const root="/panel/admin/projects";
const fa=new Intl.NumberFormat("fa-IR");
const labels=new Map([["draft","پیش‌نویس"],["submitted","ارسال‌شده"],["approved","تأییدشده"],["rejected","ردشده"],["published","منتشرشده"]]);
function target(row:Row){if(!row.fundingTargetMinor||!/^\d+$/.test(row.fundingTargetMinor)||!row.fundingTargetCurrency)return "ثبت نشده";const amount=BigInt(row.fundingTargetMinor);if(row.fundingTargetCurrency!=="IRR")return fa.format(amount)+" "+row.fundingTargetCurrency;const fraction=amount%10n;return fa.format(amount/10n)+(fraction?"٫"+fa.format(fraction):"")+" تومان";}
async function read<T>(suffix:string,signal:AbortSignal){
 const session=await getValidSession();if(!session)throw Error("missing_session");
 const res=await fetch(base+"/api/v1/admin/management/projects"+suffix,{signal,cache:"no-store",headers:{Authorization:"Bearer "+session.accessToken}});
 if(!res.ok)throw Error("project_oversight_unavailable");return await res.json() as T;
}
export default function AdminProjects(){
 const {projectId}=useParams();const financial=/^\/panel\/admin\/funding(?:\/|$)/.test(useLocation().pathname);return <Workspace key={(financial?"funding:":"project:")+(projectId??"list")} id={projectId} financial={financial}/>;
}
function Workspace({id,financial}:{id?:string;financial:boolean}){
 const [data,setData]=useState<Page|null>(null);const [row,setRow]=useState<Row|null>(null);const [error,setError]=useState(false);const [input,setInput]=useState("");const [q,setQ]=useState("");const [page,setPage]=useState(1);const [financeRevision,setFinanceRevision]=useState(0);
 useEffect(()=>{const c=new AbortController();setData(null);setRow(null);setError(false);
 (async()=>{if(id){const x=await read<Row>("/"+encodeURIComponent(id),c.signal);if(x.projectId!==id)throw Error("scope");if(!c.signal.aborted)setRow(x);}else{const x=await read<Page>("?"+new URLSearchParams({page:String(page),q}),c.signal);if(!c.signal.aborted)setData(x);}})().catch(()=>{if(!c.signal.aborted)setError(true);});return()=>c.abort();},[id,page,q]);
 return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace"><main data-name="Main Content" className="aineh-review-main"><header className="aineh-page-header"><div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>{id?"پرونده پروژه":financial?"پایش تأمین مالی":"پایش پروژه‌ها"}</h1><p>پایش پروژه‌های ثبت‌شده؛ بررسی مالی مستقل از تصمیم و تأیید آینه</p></div>{id&&<Link className="aineh-action" to={financial?"/panel/admin/funding":root}>{financial?"بازگشت به تأمین مالی":"بازگشت به پروژه‌ها"}</Link>}</header>
 {!id&&<form className="aineh-review-card" onSubmit={e=>{e.preventDefault();setPage(1);setQ(input.trim());}}><label>عنوان یا استارتاپ<input className="admin-users-control" value={input} onChange={e=>setInput(e.target.value)} maxLength={200}/></label><button type="submit" className="aineh-action">جست‌وجو</button></form>}
 {error?<p role="alert">اطلاعات معتبر دریافت نشد.</p>:id?row?<><section className="aineh-review-card"><h2>{row.title??"نسخه جاری ناموجود"}</h2><p>استارتاپ: {row.startupName}</p><p>وضعیت ثبت‌شده: {labels.get(row.status)??row.status}</p><p>هدف مالی ثبت‌شده: {target(row)}</p></section><section className="aineh-review-card"><h2>کارمزد توافقی پروژه</h2><AdminProjectFee key={row.projectId} projectId={row.projectId}/></section><section className="aineh-review-card"><h2>سوابق مالی پروژه</h2><AdminProjectFinance projectId={row.projectId} key={financeRevision}/></section><section className="aineh-review-card"><h2>درخواست‌های اصلاح مالی</h2><FinancialCorrections projectId={row.projectId} onChanged={()=>setFinanceRevision(x=>x+1)}/></section><section className="aineh-review-card"><h2>وضعیت تسویه مالی</h2><SettlementStatus projectId={row.projectId} key={financeRevision}/></section></>:<p role="status">در حال دریافت…</p>:data?<section className="aineh-review-card"><h2>{fa.format(data.total)} پروژه ثبت‌شده</h2><div className="aineh-header-actions"><button type="button" disabled={!data.items.length} onClick={()=>downloadCsv("moon-projects-"+page,[{label:"پروژه",value:item=>item.title},{label:"استارتاپ",value:item=>item.startupName},{label:"وضعیت",value:item=>labels.get(item.status)??item.status},{label:"هدف مالی",value:target}],data.items)}>خروجی CSV این صفحه</button></div>{data.items.length===0?<p>پروژه‌ای یافت نشد.</p>:data.items.map(x=><article key={x.projectId} style={{padding:"12px 0",borderBottom:"1px solid #e4ebf1"}}><Link to={(financial?"/panel/admin/funding":root)+"/"+x.projectId}>{x.title??"نسخه جاری ناموجود"}</Link><p>{x.startupName} — {labels.get(x.status)??x.status}</p><p>{target(x)}</p></article>)}<nav>{page>1&&<button type="button" onClick={()=>setPage(x=>x-1)}>قبلی</button>}{page*data.pageSize<data.total&&<button type="button" onClick={()=>setPage(x=>x+1)}>بعدی</button>}</nav></section>:<p role="status">در حال دریافت…</p>}
 </main><AdminSidebar active={financial?"funding":"projects"} shared/></div>;
}

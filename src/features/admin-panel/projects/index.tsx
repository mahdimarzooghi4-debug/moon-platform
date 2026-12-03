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
import "../organizations/directory-workspace.css";
import "./project-workspace.css";
type PlanField={label:string;value:string|null};
type PlanSection={title:string;fields:PlanField[];rows:{number:number;fields:PlanField[]}[]};
type Row={projectId:string;startupId:string;startupName:string;status:string;currentVersionNumber:number;versionId:string|null;title:string|null;isLocked:boolean|null;fundingTargetMinor:string|null;fundingTargetCurrency:string|null;createdAtUtc:string;description?:string|null;planSections?:PlanSection[]|null};
type Page={items:Row[];page:number;total:number;pageSize:number};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const root="/panel/admin/projects";
const fa=new Intl.NumberFormat("fa-IR");
const date=new Intl.DateTimeFormat("fa-IR",{dateStyle:"medium",timeZone:"Asia/Tehran"});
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
 const listPath=financial?"/panel/admin/funding":root;
 const openLabel=financial?"پروندهٔ مالی":"پروندهٔ پروژه";
 return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
  <main data-name="Main Content" className="aineh-review-main moon-project-workspace">
   <header className="aineh-page-header">
    <div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>{id?openLabel:financial?"پایش تأمین مالی":"پایش پروژه‌ها"}</h1></div>
    {id&&<Link className="aineh-action" to={listPath}>بازگشت به فهرست</Link>}
   </header>
   {!id&&<section className="aineh-review-card"><form className="moon-directory-filters" onSubmit={event=>{event.preventDefault();setPage(1);setQ(input.trim());}}>
    <input aria-label="عنوان پروژه یا استارتاپ" placeholder="جست‌وجوی عنوان پروژه یا استارتاپ" value={input} onChange={event=>setInput(event.target.value)} maxLength={200}/>
    <button type="submit" className="aineh-action">جست‌وجو</button>
    {(input||q)&&<button type="button" className="aineh-action" onClick={()=>{setInput("");setQ("");setPage(1);}}>پاک کردن</button>}
   </form></section>}
   {error?<p role="alert">دریافت اطلاعات پروژه انجام نشد.</p>:id?row?<>
    <section className="aineh-review-card">
     <h2>{row.title??"پروژه بدون عنوان"}</h2><dl className="moon-project-facts">
      <div><dt>استارتاپ</dt><dd>{row.startupName}</dd></div>
      <div><dt>وضعیت پروژه</dt><dd><span className="aineh-status">{labels.get(row.status)??row.status}</span></dd></div>
      <div><dt>هدف مالی</dt><dd>{target(row)}</dd></div>
      <div><dt>تاریخ ثبت</dt><dd>{date.format(new Date(row.createdAtUtc))}</dd></div>
     </dl>
     {row.description&&<p className="moon-project-description">{row.description}</p>}
     {financial&&<Link className="aineh-action" to={root+"/"+encodeURIComponent(row.projectId)}>مشاهدهٔ طرح پروژه</Link>}
    </section>
    {!financial&&row.planSections?.length? <section className="aineh-review-card"><h2>طرح اجرایی و مالی پروژه</h2>
      {row.planSections.map(section=><details className="moon-project-plan" key={section.title} open>
        <summary>{section.title}</summary>
        <PlanFields fields={section.fields}/>
        {section.rows.map(item=><div key={item.number} className="moon-project-plan-row">
          <h3>ردیف {fa.format(item.number)}</h3><PlanFields fields={item.fields}/>
        </div>)}
      </details>)}
    </section>:null}
    <section className="aineh-review-card"><h2>کارمزد توافقی پروژه</h2><AdminProjectFee key={row.projectId} projectId={row.projectId}/></section>
    <section className="aineh-review-card"><h2>سوابق مالی پروژه</h2><AdminProjectFinance projectId={row.projectId} key={financeRevision}/></section>
    <section className="aineh-review-card"><h2>درخواست‌های اصلاح مالی</h2><FinancialCorrections projectId={row.projectId} onChanged={()=>setFinanceRevision(x=>x+1)}/></section>
    <section className="aineh-review-card"><h2>وضعیت تسویه مالی</h2><SettlementStatus projectId={row.projectId} key={financeRevision}/></section>
   </>:<p role="status">در حال دریافت پرونده…</p>:data?<section className="aineh-review-card">
    <div className="aineh-section-title">
     <h2>{fa.format(data.total)} پروژه</h2>
     <button type="button" className="aineh-action" disabled={!data.items.length} onClick={()=>downloadCsv("moon-projects-"+page,[{label:"پروژه",value:item=>item.title},{label:"استارتاپ",value:item=>item.startupName},{label:"وضعیت",value:item=>labels.get(item.status)??item.status},{label:"هدف مالی",value:target}],data.items)}>خروجی CSV این صفحه</button>
    </div>
    <div className="aineh-table-wrap moon-directory-table"><table>
     <thead><tr><th scope="col">پروژه</th><th scope="col">استارتاپ</th><th scope="col">وضعیت</th><th scope="col">هدف مالی</th><th scope="col">تاریخ ثبت</th><th scope="col">پرونده</th></tr></thead>
     <tbody>{data.items.length?data.items.map(item=><tr key={item.projectId}>
      <th scope="row">{item.title??"پروژه بدون عنوان"}</th><td>{item.startupName}</td>
      <td><span className="aineh-status">{labels.get(item.status)??item.status}</span></td><td>{target(item)}</td>
      <td>{date.format(new Date(item.createdAtUtc))}</td>
      <td><Link className="aineh-action" to={listPath+"/"+encodeURIComponent(item.projectId)}>مشاهدهٔ {openLabel}</Link></td>
     </tr>):<tr><td className="moon-directory-empty" colSpan={6}>پروژه‌ای یافت نشد.</td></tr>}</tbody>
    </table></div>
    {(page>1||page*data.pageSize<data.total)&&<nav className="aineh-pager" aria-label="صفحه‌بندی"><button type="button" disabled={page===1} onClick={()=>setPage(x=>x-1)}>قبلی</button><span>صفحهٔ {fa.format(page)}</span><button type="button" disabled={page*data.pageSize>=data.total} onClick={()=>setPage(x=>x+1)}>بعدی</button></nav>}
   </section>:<p role="status">در حال دریافت پروژه‌ها…</p>}
  </main><AdminSidebar active={financial?"funding":"projects"} shared/>
 </div>;
}

function PlanFields({fields}:{fields:PlanField[]}){
 return fields.length?<dl className="moon-project-facts">{fields.map(field=><div key={field.label}>
   <dt>{field.label}</dt><dd>{field.value?.replace(/[0-9]/g,digit=>"۰۱۲۳۴۵۶۷۸۹"[Number(digit)])??"ثبت نشده"}</dd>
 </div>)}</dl>:null;
}

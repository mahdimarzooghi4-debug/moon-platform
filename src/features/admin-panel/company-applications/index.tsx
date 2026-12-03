import { useEffect, useRef, useState } from "react";
import { Link } from "react-router-dom";
import { getValidSession, toPersianLoginDigits } from "../../../auth/oidc";
import { AdminSidebar } from "../components/AdminSidebar";
import "../index.css";
import "../../../panels/creative-house/AinehShell";
import "../../startup-panel/startup-workspace.css";
import "../dashboard-live.css";
import "./layout.css";

const path = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "") + "/api/v1/admin/company-applications";
type Summary = { id: string; name: string; trackingCode: string; status: string; submittedAtUtc: string; representativeFirstName: string; representativeLastName: string; mobile: string };
type Detail = Summary & Record<string,string|null>;
const labels: Record<string,string> = {
 name:"نام شرکت",nationalIdentifier:"شناسه ملی",registrationNumber:"شماره ثبت",legalForm:"نوع شخصیت حقوقی",
 registrationDate:"تاریخ ثبت",activityField:"حوزه فعالیت",website:"وب‌سایت",province:"استان",city:"شهر",address:"نشانی",postalCode:"کد پستی",
 representativeFirstName:"نام نماینده",representativeLastName:"نام خانوادگی نماینده",representativeNationalId:"کد ملی نماینده",
 representativePosition:"سمت",mobile:"موبایل",email:"ایمیل",telephone:"تلفن",economicCode:"کد اقتصادی",
 taxIdentifier:"شناسه مالیاتی",taxFileStatus:"وضعیت پرونده مالیاتی",taxOfficeCode:"کد اداره امور مالیاتی",taxOffice:"نام اداره امور مالیاتی",notes:"توضیحات",trackingCode:"کد پیگیری"
};
const dossierGroups = [
  ["مشخصات شرکت", ["name", "nationalIdentifier", "registrationNumber", "legalForm", "registrationDate", "activityField", "trackingCode"]],
  ["نماینده و اطلاعات تماس", ["representativeFirstName", "representativeLastName", "representativeNationalId", "representativePosition", "mobile", "telephone", "email"]],
  ["نشانی و وب‌سایت", ["province", "city", "address", "postalCode", "website"]],
  ["اطلاعات مالیاتی", ["economicCode", "taxIdentifier", "taxFileStatus", "taxOfficeCode", "taxOffice", "notes"]],
] as const;
const numeric = new Set(["nationalIdentifier","registrationNumber","registrationDate","postalCode","representativeNationalId","mobile","telephone","economicCode","taxIdentifier","taxOfficeCode","trackingCode"]);
const docs = { representativeLetter:"معرفی‌نامه نماینده",establishmentNotice:"آگهی تأسیس",articlesOfAssociation:"اساسنامه",latestChangesNotice:"آخرین آگهی تغییرات" };
async function request(suffix:string, signal?:AbortSignal) {
 const session=await getValidSession();
 if(!session) throw new Error("ابتدا وارد حساب مجاز شوید.");
 const res=await fetch(path+suffix,{headers:{Authorization:"Bearer "+session.accessToken},cache:"no-store",signal});
 if(!res.ok) throw new Error(res.status===403?"دسترسی بررسی پرونده شرکت‌ها فعال یا مجاز نیست.":"دریافت اطلاعات انجام نشد.");
 return res;
}
export default function CompanyApplications() {
 const [items,setItems]=useState<Summary[]>([]);
 const [detail,setDetail]=useState<Detail|null>(null);
 const [selected,setSelected]=useState("");
 const [page,setPage]=useState(1);
 const [searchInput,setSearchInput]=useState("");
 const [search,setSearch]=useState("");
 const [loading,setLoading]=useState(true);
 const [error,setError]=useState("");
 const [busy,setBusy]=useState(false);
 const [confirmed,setConfirmed]=useState(false);
 const approvalLock=useRef(false);
 useEffect(()=>setConfirmed(false),[selected]);
 useEffect(()=>{
   const controller=new AbortController();
   setItems([]);setDetail(null);setSelected("");setLoading(true);setError("");
   request("?"+new URLSearchParams({page:String(page),q:search}).toString(),controller.signal).then(r=>r.json()).then(data=>{if(!controller.signal.aborted)setItems(data);})
     .catch(e=>{if(!controller.signal.aborted)setError(e.message);}).finally(()=>{if(!controller.signal.aborted)setLoading(false);});
   return()=>controller.abort();
 },[page,search]);
 useEffect(()=>{
   if(!selected)return;
   const controller=new AbortController();setDetail(null);setError("");
   request("/"+encodeURIComponent(selected),controller.signal).then(r=>r.json()).then(data=>{if(!controller.signal.aborted)setDetail(data);})
      .catch(e=>{if(!controller.signal.aborted)setError(e.message);});
   return()=>controller.abort();
 },[selected]);
 const dossier=useRef<HTMLElement>(null);
 useEffect(()=>{
   if(detail?.id===selected&&dossier.current) dossier.current.focus();
 },[detail?.id,selected]);
 async function approve(){
   if(!detail||busy||!confirmed||approvalLock.current)return;
   const id=detail.id; approvalLock.current=true;setBusy(true);setError("");
   try {
     const session=await getValidSession();
     if(!session)throw new Error("ابتدا وارد حساب مجاز شوید.");
     const response=await fetch(path+"/"+encodeURIComponent(id)+"/approve",{method:"POST",headers:{Authorization:"Bearer "+session.accessToken,"Content-Type":"application/json"},body:JSON.stringify({confirmReview:true})});
     const refreshed=await request("/"+encodeURIComponent(id)).then(r=>r.json()) as Detail;
     setDetail(current=>current?.id===id?refreshed:current);
     setItems(old=>old.map(item=>item.id===id?{...item,status:refreshed.status}:item));
     if(!response.ok)throw new Error(response.status===403?"اختیار فعال‌سازی یا تنظیمات انتشار مجاز نیست.":response.status===409?"تعارض هویت یا فعال‌سازی؛ نیازمند بررسی مدیر سامانه.":"فعال‌سازی تأیید نشد. وضعیت پرونده را دوباره بررسی کنید.");
     if(refreshed.status!=="approved")throw new Error("فعال‌سازی هنوز تأیید نشده است.");
   }catch(e){setError(e instanceof Error?e.message:"فعال‌سازی تأیید نشد.");}
   finally{approvalLock.current=false;setBusy(false);setConfirmed(false);}
 }
 const [rejection,setRejection]=useState<{id:string;reason:string}>();
 async function reject(){
   if(!detail||detail.status!=="pending_review"||busy||approvalLock.current||rejection?.id!==detail.id||!rejection.reason.trim())return;
   const id=detail.id;approvalLock.current=true;setBusy(true);setError("");
   try {
     const session=await getValidSession();
     if(!session)throw new Error("ابتدا وارد حساب مجاز شوید.");
     const response=await fetch(path+"/"+encodeURIComponent(id)+"/reject",{method:"POST",headers:{Authorization:"Bearer "+session.accessToken,"Content-Type":"application/json"},body:JSON.stringify({reason:rejection.reason.trim()})});
     if(!response.ok)throw new Error(response.status===409?"وضعیت درخواست تغییر کرده است. پرونده را دوباره باز کنید.":"ثبت رد درخواست انجام نشد.");
     setDetail(current=>current?.id===id?{...current,status:"rejected"}:current);
     setItems(old=>old.map(item=>item.id===id?{...item,status:"rejected"}:item));
     setRejection(undefined);
   }catch(e){setError(e instanceof Error?e.message:"ثبت رد درخواست انجام نشد.");}
   finally{approvalLock.current=false;setBusy(false);}
 }
 async function download(kind:string){
   if(!detail||busy)return;setBusy(true);setError("");
   try {
     const res=await request("/"+encodeURIComponent(detail.id)+"/documents/"+encodeURIComponent(kind));
     const name=res.headers.get("Content-Disposition")?.match(/filename="?([a-zA-Z0-9.]+)"?/)?.[1]??kind;
     const url=URL.createObjectURL(await res.blob());const anchor=document.createElement("a");
     anchor.href=url;anchor.download=name;anchor.click();setTimeout(()=>URL.revokeObjectURL(url),1000);
   } catch(e){setError(e instanceof Error?e.message:"دریافت مدرک انجام نشد.");}finally{setBusy(false);}
 }
 return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace"><main data-name="Main Content" className="aineh-review-main"><header className="aineh-page-header"><div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>درخواست‌های ثبت‌نام شرکت‌ها</h1></div><Link to="/panel/admin/companies" className="aineh-action">بازگشت به شرکت‌ها</Link></header>
 {error&&<p role="alert" className="my-4 rounded-lg bg-red-50 p-3 text-red-700">{error}</p>}
 <section className="aineh-review-card"><form className="mb-4 flex flex-wrap items-end gap-3" onSubmit={e=>{e.preventDefault();if(busy)return;setPage(1);setSearch(searchInput.trim());}}><label className="flex min-w-0 flex-1 flex-col gap-1 text-sm"><span>جست‌وجوی درخواست‌ها</span><input className="rounded-lg border p-2" value={searchInput} maxLength={200} disabled={busy} onChange={e=>setSearchInput(e.target.value)} placeholder="نام شرکت، نام نماینده یا موبایل"/></label><button type="submit" disabled={busy} className="rounded-lg bg-[#1476b9] px-4 py-2 text-white">جست‌وجو</button><button type="button" disabled={busy} className="rounded-lg border px-4 py-2" onClick={()=>{setSearchInput("");setSearch("");setPage(1);}}>پاک کردن</button></form>{loading?<p role="status">در حال دریافت...</p>:!items.length?<p>{error?"فهرست در دسترس نیست.":"در این صفحه پرونده‌ای وجود ندارد."}</p>:<div className="aineh-table-wrap"><table>
 <thead><tr><th scope="col">شرکت</th><th scope="col">نماینده</th><th scope="col">کد پیگیری</th><th scope="col">وضعیت</th><th scope="col">اقدام</th></tr></thead>
 <tbody>{items.map(item=><tr key={item.id}>
  <th scope="row">{item.name}</th><td>{[item.representativeFirstName,item.representativeLastName].filter(Boolean).join(" ")||"—"}</td>
  <td><bdi>{toPersianLoginDigits(item.trackingCode)}</bdi></td>
  <td><span className="aineh-status">{({pending_review:"در انتظار بررسی",pending_activation:"در انتظار فعال‌سازی",approved:"تأییدشده",rejected:"ردشده"} as Record<string,string>)[item.status]??item.status}</span></td>
  <td><button type="button" disabled={busy} aria-expanded={selected===item.id} onClick={()=>setSelected(item.id)}>{item.status==="pending_review"?"بررسی و تصمیم":"مشاهدهٔ پرونده"}</button></td>
 </tr>)}</tbody>
 </table></div>}

 <div className="mt-4 flex gap-4"><button disabled={page===1||loading||busy} onClick={()=>setPage(x=>x-1)}>صفحه قبل</button><span>{toPersianLoginDigits(String(page))}</span><button disabled={loading||busy||items.length<50} onClick={()=>setPage(x=>x+1)}>صفحه بعد</button></div></section>
 {selected&&!detail&&!error&&<p role="status" className="mt-4">در حال دریافت پرونده...</p>}
 {detail&&<section ref={dossier} tabIndex={-1} aria-label="پروندهٔ ثبت‌نام شرکت" className="aineh-review-card"><div className="flex justify-between"><h2 className="font-bold">{detail.name}</h2><button disabled={busy} onClick={()=>{setSelected("");setDetail(null);}}>بستن پرونده</button></div><div className="admin-company-dossier-tables">
  {dossierGroups.map(([title, keys]) => (
    <table className="admin-company-dossier-table" key={title}>
      <caption>{title}</caption>
      <thead><tr><th scope="col">عنوان</th><th scope="col">اطلاعات ثبت‌شده</th></tr></thead>
      <tbody>{keys.map(key => {
        const value = detail[key]?.trim();
        return <tr key={key}>
          <th scope="row">{labels[key]}</th>
          <td><bdi>{value ? numeric.has(key) || /^\d+$/.test(value) ? toPersianLoginDigits(value) : value : "—"}</bdi></td>
        </tr>;
      })}</tbody>
    </table>
  ))}
</div><h3 className="font-bold">مدارک ثبت‌شده</h3><div className="mt-3 grid gap-3 sm:grid-cols-2">{Object.entries(docs).map(([key,label])=><button key={key} disabled={busy} onClick={()=>void download(key)} className="rounded-lg border p-3 text-[#1476b9]">دریافت {label}</button>)}</div>{(detail.status==="pending_review"||detail.status==="pending_activation")&&rejection?.id!==detail.id&&<div className="mt-6 border-t pt-4"><label className="flex items-start gap-2 text-sm"><input type="checkbox" disabled={busy} checked={confirmed} onChange={e=>setConfirmed(e.target.checked)}/>بررسی اطلاعات و مدارک انجام شده و فعال‌سازی حساب شرکت را تأیید می‌کنم.</label><button type="button" disabled={busy||!confirmed} onClick={()=>void approve()} className="mt-3 rounded-xl bg-[#1476b9] px-5 py-3 text-white disabled:opacity-50">{detail.status==="pending_activation"?"تکمیل فعال‌سازی":"تأیید و فعال‌سازی حساب"}</button></div>}{detail.status==="pending_review"&&(rejection?.id===detail.id?<form className="grid gap-3" onSubmit={event=>{event.preventDefault();void reject();}}>
 <label className="grid gap-2">دلیل رد درخواست<textarea required rows={3} maxLength={2000} disabled={busy} value={rejection.reason} onChange={event=>setRejection({id:detail.id,reason:event.target.value})}/></label>
 <div className="aineh-header-actions"><button type="submit" disabled={busy||!rejection.reason.trim()}>ثبت رد درخواست</button><button type="button" disabled={busy} onClick={()=>setRejection(undefined)}>بازگشت</button></div>
 </form>:<button type="button" className="aineh-action" disabled={busy} onClick={()=>{setConfirmed(false);setRejection({id:detail.id,reason:""});}}>رد درخواست</button>)}{detail.status==="rejected"&&<p role="status">درخواست شرکت رد شده است.</p>}{detail.status==="approved"&&<p role="status" className="mt-4 text-green-700">حساب سازمانی فعال شده است.</p>}</section>}
 </main><AdminSidebar active="companies" shared/></div>;
}

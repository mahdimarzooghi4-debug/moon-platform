import {useEffect,useState} from "react";
import {getValidSession,logout} from "../../auth/oidc";
import "./index.css";

type Context={organizationId:string;name:string};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const capabilities=["پروژه‌های منتسب","دریافت‌های تأییدشده","پرداخت به استارتاپ‌ها","گواهی‌های مجاز","گزارش‌ها و تسویه"];
export default function OrganizationPanel(){
  const [contexts,setContexts]=useState<Context[]|null>(null);
  const [selected,setSelected]=useState("");
  const [error,setError]=useState("");
  const [revision,setRevision]=useState(0);
  useEffect(()=>{
    const controller=new AbortController();
    setContexts(null);setSelected("");setError("");
    (async()=>{
      const session=await getValidSession();
      if(!session)throw new Error("missing_session");
      const response=await fetch(base+"/api/v1/organization-panel/contexts",{headers:{Authorization:"Bearer "+session.accessToken},cache:"no-store",signal:controller.signal});
      if(!response.ok)throw new Error(response.status===403?"forbidden":"unavailable");
      const rows=await response.json() as Context[];
      if(!controller.signal.aborted){setContexts(rows);if(rows.length===1)setSelected(rows[0].organizationId);}
    })().catch(e=>{if(!controller.signal.aborted)setError(e.message==="forbidden"?"عضویت فعال و مجاز سازمانی تأیید نشد.":"دریافت اطلاعات سازمان انجام نشد.");});
    return ()=>controller.abort();
  },[revision]);
  const current=contexts?.find(x=>x.organizationId===selected);
  return <div className="moon-organization-shell" dir="rtl">
    <aside className="moon-organization-sidebar"><div className="moon-organization-brand"><img src="/assets/emdad/dashboard/logo.png" alt="سامانه ماه"/></div><strong>پنل سازمان</strong>{current&&<span className="break-words">{current.name}</span>}<button type="button" onClick={logout}>خروج از سیستم</button></aside>
    <main className="moon-organization-main">
      <header><h1>پنل مشترک سازمان‌ها</h1><p>نمای فقط‌خواندنی عضویت و هویت سازمان ثبت‌شده</p></header>
      {error?<div role="alert">{error}<button type="button" onClick={()=>setRevision(x=>x+1)}>تلاش مجدد</button></div>:contexts===null?<p role="status">در حال بررسی دسترسی سازمانی…</p>:contexts.length===0?<p>سازمان مجاز یافت نشد.</p>:<>
        <label>سازمان فعال<select value={selected} onChange={e=>setSelected(e.target.value)}><option value="">انتخاب سازمان</option>{contexts.map(x=><option key={x.organizationId} value={x.organizationId}>{x.name}</option>)}</select></label>
        {current?<><section className="moon-organization-card"><h2>{current.name}</h2><p>شناسه سازمان: <bdi>{current.organizationId}</bdi></p><p>عضویت فعال در این سازمان تأیید شده است؛ این تأیید مجوز مالی یا صدور گواهی نیست.</p></section><section className="moon-organization-grid" aria-label="حوزه‌های عملیاتی">{capabilities.map(label=><article key={label} className="moon-organization-card"><h2>{label}</h2><p>هنوز در دسترس نیست</p></article>)}</section><p>داده یا مجوز عملیاتی ناموجود به معنای صفر یا تأیید نیست.</p></>:<p>برای مشاهده هویت ثبت‌شده، سازمان موردنظر را انتخاب کنید.</p>}
      </>}
    </main>
  </div>;
}

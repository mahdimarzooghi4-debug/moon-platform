import {useEffect,useState} from "react";
import {Link} from "react-router-dom";
import {getValidSession} from "../../../auth/oidc";
import {getCurrentIdentity,type CurrentIdentity} from "../../../auth/api";
import {AinehShell,AinehNotice,errorMessage,ainehRoot} from "../AinehShell";
export default function AyenehSettings(){
 const [identity,setIdentity]=useState<CurrentIdentity>();
 const [error,setError]=useState("");
 const [attempt,setAttempt]=useState(0);
 useEffect(()=>{let alive=true;setIdentity(undefined);setError("");void (async()=>{const session=await getValidSession();if(!session)throw Error(errorMessage(401));const value=await getCurrentIdentity(session);if(alive)setIdentity(value);})().catch((e:unknown)=>{if(alive)setError(e instanceof Error?e.message:"دریافت حساب انجام نشد.");});return()=>{alive=false};},[attempt]);
 return <AinehShell title="تنظیمات حساب" subtitle="اطلاعات واقعی حساب، عضویت و امنیت ورود">
 {error?<AinehNotice message={error} retry={()=>setAttempt(x=>x+1)}/>:!identity?<p role="status">در حال دریافت حساب…</p>:<section className="aineh-review-card"><h2>حساب داخلی</h2><dl><div><dt>نام نمایشی</dt><dd>{identity.displayName??"ثبت نشده"}</dd></div><div><dt>وضعیت حساب</dt><dd>{identity.isActive?"فعال":"غیرفعال"}</dd></div></dl><h3>عضویت‌های خانه خلاق</h3>{identity.memberships.filter(m=>m.organizationType==="creative_house").map(m=><p key={m.membershipId}>{m.organizationName} · {m.roleName}</p>)}{!identity.memberships.some(m=>m.organizationType==="creative_house")&&<p>عضویت خانه خلاق در اطلاعات حساب مشاهده نشد.</p>}</section>}
 <section className="aineh-review-card"><h2>مدیریت اختیارات</h2><p>انتصاب و تفویض مجوز مدیر آینه طبق قرارداد مستقل این پنل انجام می‌شود.</p><Link className="aineh-action" to={ainehRoot+"/delegation"}>مدیریت اختیارات و پذیرش انتصاب</Link></section>
 </AinehShell>;
}

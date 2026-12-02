import {useEffect,useState} from "react";
import {getValidSession,logout} from "../../../auth/oidc";
import {getCurrentIdentity,type CurrentIdentity} from "../../../auth/api";
import {requireStartupContext} from "../projects/read-model";
import {StartupHeader} from "../StartupLayout";
import {AinehNotice} from "../../../panels/creative-house/AinehShell";
export default function StartupSettings(){
 const [data,setData]=useState<{name:string;identity:CurrentIdentity}>(),[error,setError]=useState(false),[retry,setRetry]=useState(0);
 useEffect(()=>{let active=true;setData(undefined);setError(false);
 void(async()=>{const session=await getValidSession();if(!session)throw Error("session");const identity=await getCurrentIdentity(session);const member=requireStartupContext(identity);if(active)setData({name:member.organizationName,identity});})().catch(()=>{if(active)setError(true)});
 return()=>{active=false};},[retry]);
 return <div className="startup-view"><StartupHeader title="تنظیمات" subtitle="پروفایل استارتاپ و حساب کاربری"/>
 {error?<AinehNotice message="دریافت اطلاعات حساب انجام نشد." retry={()=>setRetry(x=>x+1)}/>:!data?<p role="status">در حال دریافت حساب…</p>:<><section className="aineh-review-card"><h2>اطلاعات استارتاپ</h2><p>{data.name}</p><p className="aineh-muted">عضویت فعال استارتاپ</p></section><section className="aineh-review-card"><h2>نماینده و حساب کاربری</h2><p>{data.identity.displayName||"نام نماینده ثبت نشده است"}</p><p>ورود با کد یک‌بارمصرف پیامکی</p><p className="aineh-muted">ویرایش اطلاعات ثبتی و تغییر شماره ورود هنوز در دسترس نیست.</p></section></>}
 <section className="aineh-review-card"><h2>امنیت حساب</h2><button className="aineh-action" type="button" onClick={logout}>خروج از سیستم</button></section></div>;
}

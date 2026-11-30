import {useEffect,useState} from "react";
import {getValidSession} from "../auth/oidc";
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
type Status={organizationId:string;revision:number;status:string;evidenceSourceAvailable?:boolean};
export function OfficialAccountStatus({organizationId,moon=false}:{organizationId:string;moon?:boolean}){
 const [data,setData]=useState<Status>(),[error,setError]=useState(""),[retry,setRetry]=useState(0);
 useEffect(()=>{const c=new AbortController();setData(undefined);setError("");
  void (async()=>{const session=await getValidSession();if(!session)throw Error("access");
   const res=await fetch(base+(moon?"/api/v1/admin-panel/organizations/":"/api/v1/organization-panel/")+encodeURIComponent(organizationId)+"/official-account",{signal:c.signal,cache:"no-store",headers:{Authorization:"Bearer "+session.accessToken}});
   if(!res.ok)throw Error(res.status===403?"access":"history");
   const value=await res.json() as Status;if(value.organizationId!==organizationId)throw Error("history");if(!c.signal.aborted)setData(value);
  })().catch(e=>{if(!c.signal.aborted)setError(e.message==="access"?"مجوز مشاهده حساب رسمی تأیید نشد.":"سوابق حساب رسمی قابل دریافت نیست.");});
  return()=>c.abort();
 },[organizationId,moon,retry]);
 return <><h2>وضعیت ثبت حساب رسمی سازمان</h2>{error?<p role="alert">{error}</p>:!data||data.organizationId!==organizationId?<p role="status">در حال دریافت…</p>:<><p>{data.status==="verification_recorded"?"سابقه تأیید ثبت شده است":data.status==="registration_recorded"?"ثبت شده؛ تأیید ثبت نشده":data.status==="not_recorded"?"سابقه‌ای ثبت نشده است":"نیازمند بررسی"}</p><p>نسخه سابقه: {data.revision}</p>{!data.evidenceSourceAvailable&&<p>منبع معتبر مستندات حساب برای ثبت یا تأیید عملیاتی هنوز در دسترس نیست.</p>}</>}<p>تأیید تاریخی به معنی فعال بودن حساب بانکی یا مجوز دریافت و پرداخت فعلی نیست.</p><button type="button" onClick={()=>setRetry(x=>x+1)}>به‌روزرسانی</button></>;
}

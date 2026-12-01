import {useEffect,useRef,useState} from "react";
import {getValidSession} from "../auth/oidc";
type Permission={userId:string;operation:string;revision:number;recordedGrant:boolean};
type View={userId:string;displayName:string|null;eligible:boolean;permissions:Permission[]};
const labels:Record<string,string>={"organization.register":"ثبت سازمان","organization.account.verify":"تأیید حساب رسمی سازمان","company.activate":"فعال‌سازی شرکت","finance.correction.approve":"تأیید اصلاح مالی","finance.settlement.verify":"تأیید تسویه","finance.own.read":"مشاهده درآمد و صندوق ماه","finance.own.record":"ثبت درآمد و صندوق ماه"};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"")+"/api/v1/panel-access/moon/delegation";
async function request(path:string,signal?:AbortSignal,body?:object){
 const session=await getValidSession();if(!session)throw Error("access");
 const response=await fetch(base+path,{signal,cache:"no-store",method:body?"POST":"GET",headers:{Authorization:"Bearer "+session.accessToken,Accept:"application/json",...(body?{"Content-Type":"application/json"}:{})},...(body?{body:JSON.stringify(body)}:{})});
 if(!response.ok)throw Error(response.status===403?"access":response.status===404?"ineligible":response.status===409?"conflict":"unavailable");
 return response.json();
}
export function MoonUserDelegation({userId}:{userId:string}){
 const [data,setData]=useState<View>(),[error,setError]=useState(""),[message,setMessage]=useState(""),[revision,setRevision]=useState(0),[busy,setBusy]=useState(false);
 const pending=useRef(false);
 useEffect(()=>{const controller=new AbortController();setData(undefined);setError("");
  void request("/user/"+encodeURIComponent(userId),controller.signal).then((v:View)=>{if(!controller.signal.aborted){if(v.userId!==userId||!Array.isArray(v.permissions)||v.permissions.some(x=>x.userId!==userId||!Object.hasOwn(labels,x.operation)))throw Error("scope");setData(v);}}).catch(e=>{if(!controller.signal.aborted)setError(e.message==="access"?"فقط مدیر اصلی پذیرفته‌شده ماه می‌تواند اختیارات را مدیریت کند.":e.message==="ineligible"?"صلاحیت این حساب برای دریافت اختیار داخلی ماه تأیید نشد یا سابقه اختیاری ندارد.":"دریافت اختیارات انجام نشد.");});
  return()=>controller.abort();
 },[userId,revision]);
 async function change(p:Permission){
  if(pending.current||!data||data.userId!==userId||p.userId!==userId||(!p.recordedGrant&&!data.eligible))return;
  pending.current=true;setBusy(true);setMessage("");
  try{await request("/permission",undefined,{targetUserId:userId,operation:p.operation,grant:!p.recordedGrant,expectedRevision:p.revision,commandId:crypto.randomUUID()});setMessage("تغییر ثبت شد؛ وضعیت جدید دریافت می‌شود.");setData(undefined);setRevision(x=>x+1);}
  catch(e){setData(undefined);setMessage(e instanceof Error&&e.message==="conflict"?"نسخه اختیار تغییر کرده؛ دوباره به‌روزرسانی کنید.":"ثبت تغییر انجام نشد؛ صلاحیت و وضعیت حساب را بررسی کنید.");}
  finally{pending.current=false;setBusy(false);}
 }
 return <section className="admin-form-card" dir="rtl"><h2>اختیارات داخلی ماه</h2><p>صدور اختیار جدید مستلزم تأیید حساب فعال و نقش داخلی ماه در Keycloak است. ثبت اختیار به معنی ایجاد نقش یا مجوز قانونی نیست.</p>
 {error?<p role="alert">{error}</p>:data?.userId===userId?<><p>{data.eligible?"صلاحیت حساب برای تفویض اختیار تأیید شد.":"صلاحیت فعلی تأیید نشد؛ فقط لغو اختیار ثبت‌شده ممکن است."}</p><table><thead><tr><th>عملیات</th><th>وضعیت ثبت‌شده</th><th>نسخه</th><th>اقدام</th></tr></thead><tbody>{data.permissions.map(p=><tr key={p.operation}><td>{labels[p.operation]}</td><td>{p.recordedGrant?"تفویض شده":"تفویض نشده"}</td><td>{p.revision}</td><td><button type="button" disabled={busy||(!p.recordedGrant&&!data.eligible)} onClick={()=>void change(p)}>{p.recordedGrant?"لغو اختیار":"تفویض اختیار"}</button></td></tr>)}</tbody></table></>:!message?<p role="status">در حال دریافت…</p>:null}
 {message&&<p role="status">{message}</p>}<button type="button" disabled={busy} onClick={()=>{setMessage("");setRevision(x=>x+1);}}>به‌روزرسانی</button>
 <p>انتصاب مدیر اصلی، ایجاد حساب و تغییر شماره موبایل در این صفحه انجام نمی‌شود.</p></section>;
}

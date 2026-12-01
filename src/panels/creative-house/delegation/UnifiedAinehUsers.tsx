import {useEffect,useRef,useState,type FormEvent} from "react";
import {getCurrentIdentity} from "../../../auth/api";
import {getValidSession,normalizeIranMobile,toPersianLoginDigits} from "../../../auth/oidc";

const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const prefix="/api/v1/panel-access/aineh/internal-user-requests";
const delegation="/api/v1/panel-access/aineh/delegation/permission";
const labels:Record<string,string>={
 "project.approve_assign":"تأیید پروژه و انتساب","project.reject":"رد پروژه","project.start.authorize":"مجوز شروع پروژه",
 "project.stop":"توقف پروژه","stage.performance.approve":"تأیید عملکرد مرحله","stage.report.review":"بررسی گزارش مرحله",
 "project.final_report.approve":"تأیید گزارش نهایی","project.revise":"بررسی اصلاح طرح"
};
const states:Record<string,string>={active:"فعال",inactive:"غیرفعال",membership_unavailable:"عضویت نیازمند بررسی",defined:"ثبت قدیمی ناقص",
 approved_pending_provisioning:"در انتظار ساخت حساب",creation_unconfirmed:"نیازمند بررسی نتیجه ساخت حساب",
 disabled_account_pending_verification:"در انتظار بررسی حساب",disabled_account_verified:"در انتظار فعال‌سازی",
 activation_pending:"فعال‌سازی تکمیل نشده",cancelled:"ثبت لغوشده"};
type Row={id:string;mobile:string|null;state:string;firstName?:string|null;lastName?:string|null;userId?:string|null;displayName?:string|null;initialOperations?:string[]|null;canDeactivate?:boolean;canCancel?:boolean};
type Page={items:Row[];hasNextPage:boolean;operations:string[]};
type Input={commandId:string;mobile:string;firstName:string;lastName:string;operations:string[]};
type Permission={userId:string;operation:string;revision:number;recordedGrant:boolean};
class ApiError extends Error{constructor(readonly status:number){super(String(status));}}
async function request<T>(path:string,signal?:AbortSignal,body?:object):Promise<T>{
 const session=await getValidSession();if(!session)throw new ApiError(401);
 const response=await fetch(base+path,{signal,cache:"no-store",method:body===undefined?"GET":"POST",
  headers:{Authorization:"Bearer "+session.accessToken,...(body===undefined?{}:{"Content-Type":"application/json"})},
  body:body===undefined?undefined:JSON.stringify(body)});
 if(!response.ok)throw new ApiError(response.status);
 return response.json() as Promise<T>;
}
function message(error:unknown){return error instanceof ApiError&&error.status===403?"اختیار مدیریت کاربران تأیید نشد.":
 error instanceof ApiError&&error.status===409?"ثبت تکراری، تغییر اطلاعات یا وضعیت ناسازگار؛ فهرست را بررسی کنید.":
 "نتیجه عملیات تأیید نشد؛ وضعیت ثبت‌شده را بررسی کنید.";}
function canResume(row:Row):row is Row&{mobile:string;firstName:string;lastName:string;initialOperations:string[]}{return !!row.mobile&&!!row.firstName&&!!row.lastName&&Array.isArray(row.initialOperations)&&
 ["approved_pending_provisioning","disabled_account_pending_verification","disabled_account_verified","activation_pending"].includes(row.state);}
export function UnifiedAinehUsers(){
 const [scope,setScope]=useState<string>(),[data,setData]=useState<Page>(),[page,setPage]=useState(1),[refresh,setRefresh]=useState(0);
 const [first,setFirst]=useState(""),[last,setLast]=useState(""),[mobile,setMobile]=useState(""),[selected,setSelected]=useState<string[]>([]);
 const [busy,setBusy]=useState(false),[error,setError]=useState(""),[loadError,setLoadError]=useState(""),[notice,setNotice]=useState("");
 const [editing,setEditing]=useState<string>(),[permissions,setPermissions]=useState<Permission[]>();
 const [permissionError,setPermissionError]=useState("");
 const [confirming,setConfirming]=useState<string>();
 const deactivationCommands=useRef(new Map<string,string>());
 const cancellationCommands=useRef(new Map<string,string>());
 const [cancelConfirm,setCancelConfirm]=useState<string>();
 const lock=useRef(false),retry=useRef<{fingerprint:string;input:Input}|undefined>(undefined);
 useEffect(()=>{const c=new AbortController();setScope(undefined);setLoadError("");
  void (async()=>{const session=await getValidSession();if(!session)throw new ApiError(401);
   const identity=await getCurrentIdentity(session);const houses=identity.memberships.filter(m=>m.organizationType==="creative_house");
   if(!identity.isActive||houses.length!==1)throw new ApiError(403);
   if(!c.signal.aborted)setScope(houses[0].organizationId);
  })().catch(e=>{if(!c.signal.aborted)setLoadError(message(e));});return()=>c.abort();
 },[]);
 useEffect(()=>{if(!scope)return;const c=new AbortController();setData(undefined);setLoadError("");
  void request<Page>(prefix+"/workspace?"+new URLSearchParams({organizationId:scope,page:String(page)}),c.signal)
   .then(value=>{if(!Array.isArray(value.items)||!Array.isArray(value.operations)||value.operations.some(x=>!labels[x]))throw Error("catalog");
    if(!c.signal.aborted)setData(value);})
   .catch(e=>{if(!c.signal.aborted)setLoadError(message(e));});return()=>c.abort();
 },[scope,page,refresh]);
 const editRow=data?.items.find(x=>x.userId===editing&&x.state==="active");
 useEffect(()=>{setPermissions(undefined);setPermissionError("");if(!editing||!editRow||!data)return;
  const c=new AbortController();const target=editing;
  void Promise.all(data.operations.map(operation=>request<Permission>(delegation+"?"+new URLSearchParams({targetUserId:target,operation}),c.signal)
    .then(value=>{if(value.userId!==target||value.operation!==operation||!Number.isInteger(value.revision)||value.revision<0||typeof value.recordedGrant!=="boolean")throw Error("permission");return value;})))
   .then(values=>{if(!c.signal.aborted)setPermissions(values);}).catch(e=>{if(!c.signal.aborted)setPermissionError(message(e));});
  return()=>c.abort();
 },[editing,editRow,data]);
 async function perform(action:()=>Promise<void>){if(lock.current)return;lock.current=true;setBusy(true);setError("");setNotice("");
  try{await action();}catch(e){setError(message(e));}finally{setRefresh(x=>x+1);setBusy(false);lock.current=false;}}
 async function create(input:Input){
  if(!scope)throw new ApiError(403);
  const row=await request<Row>(prefix+"/unified?"+new URLSearchParams({organizationId:scope}),undefined,input);
  if(row.id!==input.commandId||row.mobile!==input.mobile||row.firstName!==input.firstName||row.lastName!==input.lastName||
     row.state!=="active"||!row.userId)throw Error("activation");
  setNotice("کاربر افزوده و فعال شد.");setPage(1);setEditing(undefined);
 }
 function submit(e:FormEvent<HTMLFormElement>){e.preventDefault();
  const canonical=normalizeIranMobile(mobile),firstName=first.trim(),lastName=last.trim();
  if(!/^09[0-9]{9}$/.test(canonical)||!firstName||!lastName||!data||selected.some(x=>!data.operations.includes(x))){
   setError("نام، نام خانوادگی و شماره موبایل معتبر را وارد کنید.");return;
  }
  const payload={mobile:canonical,firstName,lastName,operations:[...selected].sort()};
  const fingerprint=JSON.stringify(payload);
  const input=retry.current?.fingerprint===fingerprint?retry.current.input:{commandId:crypto.randomUUID(),...payload};
  retry.current={fingerprint,input};
  void perform(async()=>{await create(input);retry.current=undefined;setFirst("");setLast("");setMobile("");setSelected([]);});
 }
 function resume(row:Row){if(!canResume(row))return;
  void perform(()=>create({commandId:row.id,mobile:row.mobile,firstName:row.firstName!,lastName:row.lastName!,operations:row.initialOperations!}));}
 function deactivate(row:Row){
  if(!row.userId||row.canDeactivate!==true||row.state!=="active")return;
  const target=row.userId;
  const commandId=deactivationCommands.current.get(target)??crypto.randomUUID();
  deactivationCommands.current.set(target,commandId);
  void perform(async()=>{
   const result=await request<{code:string;userId:string;active:boolean}>(
    prefix+"/users/"+encodeURIComponent(target)+"/deactivate?"+new URLSearchParams({organizationId:scope??""}),
    undefined,{commandId});
   if(result.userId!==target||result.active!==false||!["applied","already_applied"].includes(result.code))throw Error("deactivation");
   deactivationCommands.current.delete(target);setConfirming(undefined);setEditing(undefined);
   setNotice("دسترسی این کاربر به آینه غیرفعال شد؛ حساب مرکزی حذف نشده است.");
  });
 }
 function cancel(row:Row){
  if(row.canCancel!==true||row.state==="cancelled"||!scope)return;
  const commandId=cancellationCommands.current.get(row.id)??crypto.randomUUID();
  cancellationCommands.current.set(row.id,commandId);
  void perform(async()=>{
   const result=await request<{code:string;id:string;state:string}>(prefix+"/"+encodeURIComponent(row.id)+"/cancel?"+new URLSearchParams({organizationId:scope}),undefined,{commandId});
   if(result.id!==row.id||result.state!=="cancelled"||!["applied","already_applied"].includes(result.code))throw Error("cancellation");
   cancellationCommands.current.delete(row.id);setCancelConfirm(undefined);
   setNotice("ثبت کاربر لغو شد؛ سابقه و رزرو شماره برای جلوگیری از حساب تکراری محفوظ است.");
  });
 }
 function toggle(p:Permission){if(!editRow||p.userId!==editRow.userId)return;
  void perform(async()=>{await request(delegation,undefined,{targetUserId:p.userId,operation:p.operation,grant:!p.recordedGrant,expectedRevision:p.revision,commandId:crypto.randomUUID()});
   setNotice("اختیار به‌روزرسانی شد.");});
 }
 return <section className="aineh-unified-users" dir="rtl" aria-label="کاربران داخلی">
  <h2>افزودن کاربر</h2>
  {notice&&<p role="status">{notice}</p>}{error&&<p role="alert">{error}</p>}
  {loadError?<><p role="alert">{loadError}</p><button type="button" onClick={()=>scope?setRefresh(x=>x+1):window.location.reload()}>تلاش مجدد</button></>:!data?<p role="status">در حال دریافت کاربران…</p>:<>
   <form onSubmit={submit} className="aineh-unified-form">
    <div className="aineh-user-fields">
     <label>نام<input required maxLength={99} value={first} disabled={busy} onChange={e=>setFirst(e.target.value)}/></label>
     <label>نام خانوادگی<input required maxLength={99} value={last} disabled={busy} onChange={e=>setLast(e.target.value)}/></label>
     <label>شماره موبایل<input required type="tel" inputMode="tel" dir="ltr" maxLength={25} value={mobile} disabled={busy} onChange={e=>setMobile(toPersianLoginDigits(e.target.value))}/></label>
    </div>
    <fieldset disabled={busy}><legend>اختیارات عملیاتی</legend><div className="aineh-user-checks">{data.operations.map(op=>
     <label key={op}><input type="checkbox" checked={selected.includes(op)} onChange={e=>setSelected(old=>e.target.checked?[...old,op]:old.filter(x=>x!==op))}/>{labels[op]}</label>)}</div></fieldset>
    <button className="aineh-user-submit" type="submit" disabled={busy}>{busy?"در حال ثبت…":"افزودن کاربر"}</button>
   </form>
   <div className="aineh-users-heading"><h2>فهرست کاربران</h2><button type="button" disabled={busy} onClick={()=>setRefresh(x=>x+1)}>به‌روزرسانی</button></div>
   {!data.items.length?<p>هنوز کاربری تعریف نشده است.</p>:<div className="aineh-users-table"><table><thead><tr><th>نام و نام خانوادگی</th><th>شماره موبایل</th><th>وضعیت</th><th>مدیریت</th></tr></thead><tbody>
    {data.items.map(row=><tr key={row.id}><td>{row.firstName&&row.lastName?row.firstName+" "+row.lastName:row.displayName||"ثبت نشده"}</td><td><bdi dir="ltr">{row.mobile?toPersianLoginDigits(row.mobile):"—"}</bdi></td><td>{states[row.state]??"نامشخص"}{row.state==="creation_unconfirmed"&&<small className="aineh-request-note">نتیجه ساخت حساب هنوز تأیید نشده است؛ ثبت مجدد انجام ندهید.</small>}</td><td>
     {row.state==="active"&&row.userId?<div className="aineh-user-row-actions">
       <button type="button" disabled={busy} onClick={()=>setEditing(editing===row.userId?undefined:row.userId!)}>ویرایش اختیارات</button>
       {row.canDeactivate===true&&(confirming===row.userId?
        <><button type="button" disabled={busy} onClick={()=>deactivate(row)}>تأیید غیرفعال‌سازی</button>
         <button type="button" disabled={busy} onClick={()=>setConfirming(undefined)}>انصراف</button></>:
        <button type="button" disabled={busy} onClick={()=>setConfirming(row.userId!)}>حذف دسترسی از آینه</button>)}
      </div>:<div className="aineh-user-row-actions">
       {canResume(row)&&<button type="button" disabled={busy} onClick={()=>resume(row)}>تکمیل فعال‌سازی</button>}
       {row.canCancel===true&&(cancelConfirm===row.id?<><small className="aineh-request-note">فقط ثبت آینه لغو می‌شود؛ حساب مرکزی و شماره محفوظ می‌ماند.</small><button type="button" className="aineh-danger-action" disabled={busy} onClick={()=>cancel(row)}>تأیید لغو ثبت</button><button type="button" disabled={busy} onClick={()=>setCancelConfirm(undefined)}>انصراف</button></>:<button type="button" className="aineh-danger-action" disabled={busy} onClick={()=>setCancelConfirm(row.id)}>لغو ثبت کاربر</button>)}
       {row.state==="activation_pending"&&<small className="aineh-request-note">لغو نیازمند بررسی فعال‌سازی حساب مرکزی است.</small>}
      </div>}
    </td></tr>)}</tbody></table></div>}
   {editRow&&<div className="aineh-user-editor"><div className="aineh-users-heading"><h3>اختیارات {editRow.firstName&&editRow.lastName?editRow.firstName+" "+editRow.lastName:editRow.displayName||"کاربر"}</h3><button type="button" onClick={()=>setEditing(undefined)} disabled={busy}>بستن</button></div>
    {permissionError?<p role="alert">{permissionError}</p>:!permissions?<p role="status">در حال دریافت اختیارات…</p>:<div className="aineh-user-checks">{permissions.map(p=><label key={p.operation}><input type="checkbox" checked={p.recordedGrant} disabled={busy} onChange={()=>toggle(p)}/>{labels[p.operation]}</label>)}</div>}
   </div>}
   {(page>1||data.hasNextPage)&&<nav aria-label="صفحه‌بندی کاربران"><button disabled={busy||page===1} onClick={()=>{setEditing(undefined);setPage(x=>x-1);}}>قبلی</button><span>صفحه {new Intl.NumberFormat("fa-IR").format(page)}</span><button disabled={busy||!data.hasNextPage} onClick={()=>{setEditing(undefined);setPage(x=>x+1);}}>بعدی</button></nav>}
  </>}
 </section>;
}

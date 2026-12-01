import {useEffect,useState} from "react";
import {Link} from "react-router-dom";
import {getValidSession} from "../../../auth/oidc";
import {getCurrentIdentity,type CurrentIdentity} from "../../../auth/api";
import {AinehShell,AinehNotice,AinehIcon,errorMessage,ainehRoot} from "../AinehShell";
import "./settings.css";
type Access={creativeHouseManagerRole?:boolean;effectiveCreativeHouseManager?:boolean;canReadProjectWorkspaces:boolean;canReadProjectReview?:boolean;canReadProjectFollowup?:boolean};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
const roleNames:Record<string,string>={creative_house_manager:"مدیر خانه خلاق",creative_house_user:"کاربر داخلی خانه خلاق",product_owner:"دسترسی انتقالی آینه",evaluator:"ارزیاب",system_admin:"مدیر سامانه",finance:"مالی",supervisor:"ناظر"};
function membershipRoleName(membership: CurrentIdentity["memberships"][number]) {
 return roleNames[membership.roleCode] ?? membership.roleName;
}
function Flag({value}:{value:boolean|undefined}){
 return <span className={"aineh-setting-flag "+(value===true?"yes":value===false?"no":"unknown")}><i aria-hidden="true"/>{value===true?"تأیید شده":value===false?"تأیید نشده":"نامشخص"}</span>;
}
export default function AyenehSettings(){
 const [identity,setIdentity]=useState<CurrentIdentity>();
 const [access,setAccess]=useState<Access>();
 const [error,setError]=useState("");
 const [accessError,setAccessError]=useState("");
 const [attempt,setAttempt]=useState(0);
 useEffect(()=>{
  let alive=true;const controller=new AbortController();setIdentity(undefined);setAccess(undefined);setError("");setAccessError("");
  void (async()=>{
   const session=await getValidSession();if(!session)throw Error(errorMessage(401));
   const value=await getCurrentIdentity(session);if(!alive)return;setIdentity(value);
   try{
    const response=await fetch(base+"/api/v1/creative-house/project-access",{signal:controller.signal,cache:"no-store",headers:{Authorization:"Bearer "+session.accessToken}});
    if(!response.ok)throw Error(errorMessage(response.status));const diagnostic=await response.json() as Access;
    if(typeof diagnostic.canReadProjectWorkspaces!=="boolean")throw Error("پاسخ تشخیص دسترسی معتبر نیست.");
    if(alive)setAccess(diagnostic);
   }catch(e){if(alive)setAccessError(e instanceof Error?e.message:"بررسی دسترسی انجام نشد.");}
  })().catch((e:unknown)=>{if(alive)setError(e instanceof Error?e.message:"دریافت حساب انجام نشد.");});
  return()=>{alive=false;controller.abort();};
 },[attempt]);
 const retry=()=>setAttempt(x=>x+1);
 const memberships=identity?.memberships.filter(m=>m.organizationType==="creative_house")??[];
 const worker=identity?.identityRoles.includes("creative_house_user")===true;
 return <AinehShell title="تنظیمات حساب" subtitle="اطلاعات واقعی حساب، عضویت و امنیت ورود" actions={<button type="button" onClick={retry}>به‌روزرسانی</button>}>
 {error?<AinehNotice message={error} retry={retry}/>:!identity?<section className="aineh-review-card"><p role="status">در حال دریافت حساب…</p></section>:<>
 <section className="aineh-review-card aineh-settings-hero"><span className="aineh-settings-avatar"><AinehIcon name="kpi-startups"/></span><div><p className="aineh-muted">حساب داخلی آینه</p><h2>{identity.displayName??"ثبت نشده"}</h2><p>{memberships.map(membershipRoleName).join("، ")||"عضویت آینه مشاهده نشد"}</p></div><span className={"aineh-setting-flag "+(identity.isActive?"yes":"no")}><i/>{identity.isActive?"حساب فعال":"حساب غیرفعال"}</span></section>
 <div className="aineh-settings-grid">
 <section className="aineh-review-card aineh-settings-card"><h2><AinehIcon name="kpi-startups"/>اطلاعات حساب</h2><dl><div><dt>نام نمایشی</dt><dd>{identity.displayName??"ثبت نشده"}</dd></div><div><dt>وضعیت حساب</dt><dd>{identity.isActive?"فعال":"غیرفعال"}</dd></div><div><dt>نقش‌های نشست ورود</dt><dd>{identity.identityRoles.map(role=>roleNames[role]??role).join("، ")||"نقشی ثبت نشده"}</dd></div></dl></section>
 <section className="aineh-review-card aineh-settings-card"><h2><AinehIcon name="nav-settings"/>امنیت ورود</h2><dl><div><dt>روش تعریف‌شده برای ورود کاربران داخلی</dt><dd>شماره موبایل و کد یک‌بارمصرف</dd></div><div><dt>تغییر رمز موقت</dt><dd>در این پنل تعریف نشده است</dd></div></dl><p className="aineh-muted">این اطلاعات سیاست ورود سامانه را توضیح می‌دهند؛ اثبات روش استفاده‌شده در نشست فعلی نیستند.</p></section>
 <section className="aineh-review-card aineh-settings-card"><h2><AinehIcon name="kpi-projects"/>عضویت سازمانی</h2>{memberships.length?memberships.map(m=><dl key={m.membershipId}><div><dt>سازمان</dt><dd>{m.organizationName}</dd></div><div><dt>نقش سازمانی</dt><dd>{membershipRoleName(m)}</dd></div></dl>):<p className="aineh-muted">عضویت فعال خانه خلاق در اطلاعات حساب مشاهده نشد.</p>}</section>
 {!worker&&<section className="aineh-review-card aineh-settings-card"><h2><AinehIcon name="nav-settings"/>مدیریت اختیارات</h2><p className="aineh-muted">انتصاب، پذیرش و تفویض مجوز مطابق قرارداد مستقل آینه انجام می‌شود.</p><Link className="aineh-settings-link" to={ainehRoot+"/delegation"}>مدیریت اختیارات و پذیرش انتصاب <span aria-hidden="true">‹</span></Link></section>}
 </div>
 <section className="aineh-review-card aineh-settings-card"><h2><AinehIcon name="nav-settings"/>وضعیت دسترسی به اطلاعات پروژه</h2><p className="aineh-muted">نتیجه بررسی مستقیم Backend؛ عنوان عضویت به تنهایی مجوز ثبت تصمیم نیست.</p>
 {accessError&&<AinehNotice message={accessError} retry={retry}/>}
 {!access&&!accessError&&<p role="status">در حال بررسی مجوزها…</p>}
 {worker?<dl className="aineh-access-checks"><div><dt>بررسی اولیه پروژه‌ها</dt><dd><Flag value={access?.canReadProjectReview}/></dd></div><div><dt>پیگیری اجرای پروژه‌ها</dt><dd><Flag value={access?.canReadProjectFollowup}/></dd></div></dl>:<dl className="aineh-access-checks"><div><dt>نقش مدیر خانه خلاق در نشست</dt><dd><Flag value={access?.creativeHouseManagerRole}/></dd></div><div><dt>اختیار فعال مدیر خانه خلاق</dt><dd><Flag value={access?.effectiveCreativeHouseManager}/></dd></div><div><dt>شرایط پایه مشاهده اطلاعات پروژه‌ها</dt><dd><Flag value={access?.canReadProjectWorkspaces}/></dd></div></dl>}
 {access&&!access.canReadProjectWorkspaces&&<p className="aineh-scope-note">برای رفع محدودیت، شرایط تأییدنشده باید توسط مسئول مجاز بررسی شود. این صفحه هیچ مجوزی ایجاد نمی‌کند.</p>}
 </section></>}
 </AinehShell>;
}

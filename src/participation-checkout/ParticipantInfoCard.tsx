import { useEffect, useState } from "react";
import { toFaDigits, toLatinDigits } from "./checkout-utils";

const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
type Challenge={challengeId:string;expiresAtUtc:string};
export default function ParticipantInfoCard({projectId}:{projectId:string}) {
  const [phone,setPhone]=useState("");
  const [mehradAvailable,setMehradAvailable]=useState(false);
  const [useMehrad,setUseMehrad]=useState(false);
  const [providerContact,setProviderContact]=useState(false);
  const [useProviderContact,setUseProviderContact]=useState(false);
  const [code,setCode]=useState("");
  const [available,setAvailable]=useState(false);
  const [challenge,setChallenge]=useState<Challenge|null>(null);
  const [confirmed,setConfirmed]=useState(false);
  const [busy,setBusy]=useState(false);
  const [message,setMessage]=useState("");
  const path=base+"/api/v1/public/projects/"+encodeURIComponent(projectId)+"/guest-mobile";
  useEffect(()=>{
    const controller=new AbortController();
    fetch(path,{signal:controller.signal,credentials:"same-origin",cache:"no-store"})
      .then(async r=>{if(r.ok){const v=await r.json();if(!controller.signal.aborted){
        setAvailable(v.available===true);
        setMehradAvailable(v.mehradMobileAvailable===true);
        setUseMehrad(v.mehradMobileAvailable===true);
        setProviderContact(v.mehradProviderContactAvailable===true);
        setUseProviderContact(v.mehradProviderContactAvailable===true);
      }}})
      .catch(()=>{});
    return ()=>controller.abort();
  },[path]);
  async function send(){
    if(useProviderContact||!available||busy||(!useMehrad&&!/^09\d{9}$/.test(phone)))return;
    setBusy(true);setMessage("");setChallenge(null);setConfirmed(false);setCode("");
    try{
      const response=await fetch(path+"/send",{method:"POST",credentials:useMehrad?"same-origin":"omit",cache:"no-store",headers:{"Content-Type":"application/json",...(useMehrad?{"X-Moon-Mehrad-Confirm":"guest-mobile-otp"}:{})},body:JSON.stringify(useMehrad?{mobile:null,fromMehrad:true}:{mobile:phone})});
      if(!response.ok){setMessage(response.status===429?"ارسال مجدد محدود شده است. کمی بعد دوباره اقدام کنید.":"ارسال کد تأیید انجام نشد.");return;}
      const next=await response.json() as Challenge;
      if(typeof next.challengeId!=="string"||!Number.isFinite(Date.parse(next.expiresAtUtc)))throw Error("invalid_challenge");
      setChallenge(next);setMessage("کد تأیید ارسال شد.");
    }catch{setMessage("نتیجه ارسال تأیید نشد؛ دوباره بررسی کنید.");}
    finally{setBusy(false);}
  }
  async function verify(){
    if(useProviderContact||!challenge||busy||confirmed||!/^\d{6}$/.test(code))return;
    setBusy(true);setMessage("");
    try{
      const response=await fetch(path+"/verify",{method:"POST",credentials:useMehrad?"same-origin":"omit",cache:"no-store",headers:{"Content-Type":"application/json",...(useMehrad?{"X-Moon-Mehrad-Confirm":"guest-mobile-otp"}:{})},body:JSON.stringify({mobile:useMehrad?null:phone,fromMehrad:useMehrad,challengeId:challenge.challengeId,code})});
      if(response.status===204){setConfirmed(true);setCode("");setMessage("شماره موبایل تأیید شد.");}
      else setMessage("کد تأیید معتبر نیست یا منقضی شده است.");
    }catch{setMessage("نتیجه تأیید دریافت نشد. در صورت نیاز کد جدید بگیرید.");}
    finally{setBusy(false);}
  }
  return <section className="mah-checkout-card mah-checkout-participant-card" dir="rtl">
    <h1>۱. اطلاعات مشارکت‌کننده</h1>
    <p className="mah-checkout-small-note">برای مشارکت فردی حساب کاربری سازمانی لازم نیست.</p>
    <div className="mah-checkout-contact-fields">
      {providerContact&&<button type="button" className="mah-checkout-otp-action" disabled={busy}
        onClick={()=>{setUseProviderContact(!useProviderContact);setChallenge(null);setConfirmed(false);setCode("");setMessage("");}}>
        {useProviderContact?"استفاده از شماره دیگر":"استفاده از شماره ثبت‌شده در مهراد"}
      </button>}
      {useProviderContact?<div role="status">
        <p>شماره موبایل از مهراد دریافت شد.</p>
        <p className="mah-checkout-small-note">در این مسیر پیامک مجدد ارسال نمی‌شود. ارتباط هویت با این نشست هنوز تأیید نشده است.</p>
      </div>:<>
      {mehradAvailable&&<button type="button" className="mah-checkout-otp-action" disabled={busy}
        onClick={()=>{setUseMehrad(!useMehrad);setChallenge(null);setConfirmed(false);setCode("");setMessage("");}}>
        {useMehrad?"استفاده از شماره دیگر":"استفاده از شماره ثبت‌شده در مهراد"}
      </button>}
      {useMehrad?<p className="mah-checkout-small-note">کد تأیید به شماره ثبت‌شده در مهراد ارسال می‌شود. برای تأیید، کد پیامک را وارد کنید.</p>:
      <label htmlFor="individual-phone">شماره موبایل
        <input id="individual-phone" value={toFaDigits(phone)} disabled={busy}
          onChange={event=>{setPhone(toLatinDigits(event.target.value).replace(/\D/g,"").slice(0,11));setChallenge(null);setConfirmed(false);setCode("");setMessage("");}}
          inputMode="numeric" autoComplete="tel" placeholder="۰۹۱۲۱۲۳۴۵۶۷" dir="ltr"/>
      </label>}
      <button type="button" disabled={!available||busy||confirmed||(!useMehrad&&!/^09\d{9}$/.test(phone))} className="mah-checkout-otp-action" onClick={send}>{challenge&&!confirmed?"ارسال مجدد کد":"دریافت کد تأیید"}</button>
      {challenge&&!confirmed&&<div className="mah-checkout-code-entry">
        <label htmlFor="individual-otp">کد تأیید شش‌رقمی<input id="individual-otp" value={toFaDigits(code)} disabled={busy}
          onChange={event=>setCode(toLatinDigits(event.target.value).replace(/\D/g,"").slice(0,6))} inputMode="numeric" autoComplete="one-time-code" dir="ltr"/></label>
        <button type="button" className="mah-checkout-otp-action" disabled={busy||code.length!==6} onClick={verify}>تأیید شماره موبایل</button>
      </div>}
      </>}
     </div>
    {!available&&!useProviderContact&&<p className="mah-checkout-service-note" role="status">تأیید شماره در مسیر مشارکت فردی در دسترس نیست؛ شماره موبایل از این فرم ارسال یا ذخیره نمی‌شود.</p>}
    {message&&<p role="status" className="mah-checkout-service-note">{message}</p>}
    {confirmed&&<p className="mah-checkout-small-note">تأیید شماره به معنی ثبت مشارکت یا پرداخت نیست.</p>}
  </section>;
}

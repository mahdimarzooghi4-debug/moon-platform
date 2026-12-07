import { useState } from "react";
import { toFaDigits, toLatinDigits } from "./checkout-utils";

export default function ParticipantInfoCard() {
  const [phone, setPhone] = useState("");
  const [name, setName] = useState("");
  // Login/notification SMS availability does not establish a guest checkout OTP contract.
  // Never simulate verification or submit contact details without that contract.
  return <section className="mah-checkout-card mah-checkout-participant-card" dir="rtl">
    <h1>۱. اطلاعات مشارکت‌کننده</h1>
    <p className="mah-checkout-small-note">برای مشارکت فردی حساب کاربری سازمانی لازم نیست.</p>
    <div className="mah-checkout-contact-fields">
      <label htmlFor="individual-phone">شماره موبایل
        <input id="individual-phone" value={toFaDigits(phone)}
          onChange={event => setPhone(toLatinDigits(event.target.value).replace(/\D/g,"").slice(0,11))}
          inputMode="numeric" autoComplete="tel" placeholder="۰۹۱۲۱۲۳۴۵۶۷" dir="ltr"/>
      </label>
      <button type="button" disabled className="mah-checkout-otp-disabled">دریافت کد تأیید</button>
      <label htmlFor="participant-name" className="mah-checkout-name-field">نام مشارکت‌کننده (اختیاری)
        <input id="participant-name" value={name} onChange={event=>setName(event.target.value)}
          autoComplete="name" placeholder="نام و نام خانوادگی" dir="rtl"/>
      </label>
    </div>
    <p className="mah-checkout-service-note" role="status">تأیید شماره در مسیر مشارکت فردی هنوز فعال نشده است؛ شماره موبایل و نام از این فرم ارسال یا ذخیره نمی‌شوند.</p>
  </section>;
}

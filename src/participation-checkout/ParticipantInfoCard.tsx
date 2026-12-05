import React, { useState } from "react";
import { checkoutAssets, toFaDigits, toLatinDigits } from "./checkout-utils";

export default function ParticipantInfoCard() {
  const [phone, setPhone] = useState("");
  const [name, setName] = useState("");

  const changePhone = (value: string) => {
    setPhone(toLatinDigits(value).replace(/\D/g, "").slice(0, 11));
  };

  return (
    <section className="flex w-full flex-col gap-5 rounded-3xl border border-[#e4ebf1] bg-white p-8 text-right shadow-[0_4px_16px_rgba(23,46,71,0.08)]" dir="rtl">
      <div className="flex w-full flex-col items-start gap-2 text-right">
        <h1 className="m-0 w-full text-right text-[20px] font-extrabold leading-[31px]">۱. تأیید اطلاعات و شماره موبایل</h1>
        <p className="m-0 w-full text-right text-[14px] leading-[22px] text-[#60758a]">برای مشارکت حقیقی حساب کاربری لازم نیست. تأیید شماره پس از اتصال سرویس پیامک فعال می‌شود.</p>
      </div>
      <div className="h-px w-full bg-[#e4ebf1]" />

      <div className="grid w-full gap-6 lg:grid-cols-2" dir="ltr">
        <div className="flex w-full flex-col items-start gap-4 rounded-2xl border border-[#e4ebf1] bg-[#fcfbf8] p-6 text-right" dir="rtl">
          <div className="flex w-full flex-col items-start gap-1 text-right">
            <strong className="w-full text-right text-[14px]">تأیید شماره موبایل</strong>
            <span className="w-full text-right text-[12px] text-[#60758a]">کد تأیید تا زمان اتصال سرویس پیامک ارسال نمی‌شود.</span>
          </div>
          <div className="flex w-full justify-center gap-2.5" dir="ltr" aria-label="کد تأیید غیرفعال است">
            {Array.from({ length: 6 }, (_, index) => (
              <input
                key={index}
                value=""
                disabled
                inputMode="numeric"
                maxLength={1}
                aria-label={`رقم ${index + 1} کد تأیید`}
                className="h-12 w-11 rounded-[10px] border border-[#e4ebf1] bg-[#f7f9fb] px-0 text-center text-[18px] text-[#60758a]"
              />
            ))}
          </div>
          <button type="button" disabled className="min-h-11 w-full cursor-not-allowed rounded-xl border border-[#e4ebf1] bg-white px-5 py-[11px] text-[14px] font-medium text-[#60758a] opacity-60">ارسال و تأیید کد فعلاً غیرفعال است</button>
        </div>

        <div className="flex w-full flex-col items-start gap-4 text-right" dir="rtl">
          <div className="flex w-full flex-col items-start gap-2 text-right">
            <label htmlFor="individual-phone" className="w-full text-right text-[14px] font-bold">شماره موبایل</label>
            <div className="flex w-full items-center gap-3 rounded-xl border border-[#e4ebf1] bg-white p-3.5" dir="ltr">
              <img src={checkoutAssets.phone} alt="" className="h-4 w-4 shrink-0" />
              <input
                id="individual-phone"
                value={toFaDigits(phone)}
                onChange={(event) => changePhone(event.target.value)}
                inputMode="numeric"
                autoComplete="tel"
                placeholder="۰۹۱۲۱۲۳۴۵۶۷"
                className="min-w-0 flex-1 border-0 bg-transparent p-0 text-right text-[14px] text-[#17324d] outline-none placeholder:text-[#9aa9b6]"
                dir="ltr"
              />
            </div>
            <span className="w-full text-right text-[12px] text-[#60758a]">این شماره تا فعال‌شدن مسیر مشارکت ذخیره یا ارسال نمی‌شود.</span>
          </div>
        </div>
      </div>

      <div className="flex w-full flex-col items-start gap-2 pt-3 text-right" dir="rtl">
        <label htmlFor="participant-name" className="w-full text-right text-[14px] font-bold">نام مشارکت‌کننده <span className="font-normal text-[#60758a]">(اختیاری)</span></label>
        <span className="w-full text-right text-[12px] text-[#60758a]">در صورت تمایل، نام برای رسید مشارکت درج می‌شود.</span>
        <input id="participant-name" value={name} onChange={(event) => setName(event.target.value)} placeholder="مثلاً مریم احمدی" className="w-full rounded-xl border border-[#e4ebf1] bg-[#fcfbf8] p-3.5 text-right text-[14px] text-[#17324d] placeholder:text-[#60758a]" dir="rtl" />
      </div>
      <p className="m-0 rounded-xl bg-[#fff8e8] p-3 text-right text-[12px] leading-5 text-[#76500b]">درگاه پرداخت و ثبت مشارکت هنوز فعال نیست؛ اطلاعات این فرم ارسال یا ذخیره نمی‌شود.</p>
    </section>
  );
}

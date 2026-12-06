import React from "react";
import { checkoutAssets, formatAmount, toFaDigits as toPersianDigits } from "./checkout-utils";
import { formatMoney, publicCoverUrl, type PublicProject } from "../features/projects/public-api";

function Row({ label, value, valueClass = "" }: { label: string; value: string; valueClass?: string }) {
  return (
    <div className="flex w-full items-start justify-between text-[13px] leading-5" dir="ltr">
      <span className={`font-bold text-[#17324d] ${valueClass}`} dir="rtl">{value}</span>
      <span className="text-right text-[#60758a]" dir="rtl">{label}</span>
    </div>
  );
}

function TrustItem({ icon, title, description }: { icon: string; title: string; description: string }) {
  return (
    <div className="flex w-full items-center justify-end gap-3" dir="ltr">
      <div className="flex min-w-0 flex-1 flex-col items-start gap-0.5 text-right" dir="rtl">
        <strong className="w-full text-right text-[13px] leading-5 text-[#17324d]">{title}</strong>
        <span className="w-full text-right text-[11px] leading-[17px] text-[#60758a]">{description}</span>
      </div>
      <div className="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg bg-[#eaf5fd]">
        <img src={icon} alt="" className="h-4 w-4" />
      </div>
    </div>
  );
}

export default function CheckoutSidebar({ amount, project, onProject, onCompany }: { amount: number; project: PublicProject | null; onProject: () => void; onCompany: () => void }) {
  const rawProgress = project?.fundingPercent;
  const progress = typeof rawProgress === "number" && Number.isFinite(rawProgress)
    ? Math.max(0, Math.min(100, rawProgress))
    : null;
  const [unavailableCoverId, setUnavailableCoverId] = React.useState<string | null>(null);
  return (
    <aside className="flex w-full shrink-0 flex-col lg:w-[min(34%,370px)] gap-6 text-right" dir="rtl">
      <section className="mah-checkout-card mah-checkout-project-card flex w-full flex-col gap-5 rounded-3xl border border-[#e4ebf1] bg-white p-6 shadow-[0_4px_16px_rgba(23,46,71,0.08)]" dir="rtl">
        <div className="relative flex h-40 w-full items-end overflow-hidden rounded-2xl bg-[linear-gradient(135deg,#eaf5fd,#d8ecf5_55%,#c9e6d9)] p-5">
          {project?.hasCoverImage && unavailableCoverId !== project.projectId && <img src={publicCoverUrl(project.projectId)} alt={`تصویر پروژه ${project.title}`} className="absolute inset-0 h-full w-full object-cover" decoding="async" onError={() => setUnavailableCoverId(project.projectId)} />}
          <span className="relative z-10 rounded-full bg-white/90 px-3 py-1 text-[12px] font-bold text-[#17324d]">{project?.hasCoverImage && unavailableCoverId === project.projectId ? "تصویر قابل نمایش نیست" : "پروژه اثر اجتماعی"}</span>
        </div>
        <div className="flex w-full flex-col items-start gap-2 text-right">
          <span className="w-full text-right text-[12px] text-[#2094e3]">{project?.impactArea ? "حوزه: " + toPersianDigits(project.impactArea) : "پروژه اثر اجتماعی"}{project?.region ? " | منطقه: " + toPersianDigits(project.region) : ""}</span>
          <strong className="w-full text-right text-[18px] leading-7">{project ? toPersianDigits(project.title) : "در حال دریافت پروژه"}</strong>
          <span className="w-full text-right text-[13px] text-[#60758a]">استارتاپ مجری: {project ? toPersianDigits(project.startup) : "—"}</span>
        </div>
        <div className="h-px w-full bg-[#e4ebf1]" />
        <div className="flex flex-col gap-3">
          <Row label="سازمان دریافت‌کننده" value={project?.receivingOrganization ? toPersianDigits(project.receivingOrganization) : "هنوز تعیین نشده"} />
          {project?.targetGroup && <Row label="جامعه هدف" value={toPersianDigits(project.targetGroup)} />}
          <div className="flex flex-col gap-1.5">
            <div className="flex w-full items-start justify-between text-[13px]" dir="ltr">
              <strong className="text-[#2094e3]" dir="rtl">{progress === null ? "پیشرفت ثبت نشده" : new Intl.NumberFormat("fa-IR",{maximumFractionDigits:1}).format(progress) + "٪ تأمین شده"}</strong>
              <span className="text-[#60758a]" dir="rtl">هدف: {formatMoney(project?.targetMinor ?? null, project?.fundingCurrency ?? null)}</span>
            </div>
            <div aria-hidden="true" className={`relative h-2 w-full overflow-hidden rounded ${progress === null ? "bg-[repeating-linear-gradient(135deg,#e4ebf1_0_5px,#f8fafc_5px_10px)]" : "bg-[#e4ebf1]"}`}>
              {progress === null ? null : <div className="absolute inset-y-0 right-0 bg-[#2094e3]" style={{ width: `${progress}%` }} />}
            </div>
          </div>
          <Row label="تأمین‌شده" value={formatMoney(project?.raisedMinor ?? null, project?.fundingCurrency ?? null)} />
        </div>
        <div className="h-px w-full bg-[#e4ebf1]" />
        <button type="button" onClick={onProject} className="cursor-pointer border-0 bg-transparent p-0 text-center text-[13px] text-[#2094e3] underline">مشاهده جزئیات کامل پروژه</button>
      </section>

      <section className="mah-checkout-card mah-checkout-summary flex w-full flex-col gap-4 rounded-3xl border border-[#e4ebf1] bg-white p-6 shadow-[0_4px_16px_rgba(23,46,71,0.08)]" dir="rtl">
        <strong className="w-full text-right text-[16px]">خلاصه مشارکت</strong>
        <div className="flex flex-col gap-3">
          <Row label="مبلغ مشارکت" value={formatAmount(amount)} />
          <Row label="هزینه اضافی (کارمزد)" value="۰ تومان" />
          <div className="h-px w-full bg-[#e4ebf1]" />
          <Row label="مبلغ قابل پرداخت" value={formatAmount(amount)} valueClass="text-[18px] !text-[#2094e3]" />
          <div className="h-px w-full bg-[#e4ebf1]" />
        </div>
        <div className="rounded-xl bg-[#f8fafc] p-3 text-center text-[11px] leading-[18px] text-[#60758a]">🔒 سامانه ماه اطلاعات کارت بانکی شما را دریافت یا ذخیره نمی‌کند.</div>
      </section>

      <section className="mah-checkout-card mah-checkout-trust flex w-full flex-col gap-4 rounded-[20px] border border-[#e4ebf1] bg-white p-5" dir="rtl">
        <TrustItem icon={checkoutAssets.paymentLock} title="وضعیت پرداخت" description="تا اتصال درگاه، پرداخت یا مشارکت در سامانه ثبت نمی‌شود." />
        <TrustItem icon={checkoutAssets.phoneTrack} title="وضعیت اطلاعات تماس" description="در وضعیت فعلی شماره موبایل و نام از این فرم ارسال یا ذخیره نمی‌شوند." />
        <TrustItem icon={checkoutAssets.report} title="گزارش‌های پروژه" description="گزارش‌های تأییدشدهٔ پروژه در صفحهٔ عمومی همان پروژه نمایش داده می‌شوند." />
      </section>

      <section className="mah-checkout-personal-note flex w-full flex-col items-start gap-3 rounded-2xl bg-[#eaf5fd] p-5 text-right" dir="rtl">
        <strong className="w-full text-right text-[13px] text-[#2094e3]">ثبت مشارکت به صورت حقیقی</strong>
        <p className="m-0 w-full text-right text-[12px] leading-5 text-[#60758a]">برای مشارکت فردی نیازی به حساب کاربری سازمانی نیست و گواهی مالیاتی موضوع ماده ۱۷۲ برای اشخاص حقیقی صادر نمی‌شود.</p>
        <button type="button" onClick={onCompany} className="cursor-pointer border-0 bg-transparent p-0 text-right text-[12px] font-bold text-[#2094e3] underline">مشارکت از طرف شرکت و دریافت گواهی مالیاتی ←</button>
      </section>
    </aside>
  );
}

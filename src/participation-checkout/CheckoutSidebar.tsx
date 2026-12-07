import { useState } from "react";
import { formatAmount, toFaDigits as toPersianDigits } from "./checkout-utils";
import { publicCoverUrl, type PublicProject } from "../features/projects/public-api";

function Row({ label, value, valueClass = "" }: { label: string; value: string; valueClass?: string }) {
  return <div className="mah-checkout-summary-row"><span>{label}</span><strong className={valueClass}>{value}</strong></div>;
}

export default function CheckoutSidebar({ amount, project, onProject, onCompany }: { amount: number; project: PublicProject | null; onProject: () => void; onCompany: () => void }) {
  const [unavailableCoverId, setUnavailableCoverId] = useState<string | null>(null);
  return <aside className="mah-checkout-compact-sidebar" dir="rtl">
    <section className="mah-checkout-card mah-checkout-project-card mah-checkout-merged-card" aria-label="پروژه و خلاصه مشارکت">
      {project && <>
        <div className="mah-checkout-cover">
          {project.hasCoverImage && unavailableCoverId !== project.projectId
            ? <img src={publicCoverUrl(project.projectId)} alt={"تصویر پروژه " + toPersianDigits(project.title)} decoding="async" onError={() => setUnavailableCoverId(project.projectId)}/>
            : <span className="mah-checkout-cover-placeholder">{project.hasCoverImage ? "تصویر قابل نمایش نیست" : "تصویر پروژه ثبت نشده است"}</span>}
          {project.receivingOrganization && <span className="mah-project-image-recipient" aria-label="سازمان دریافت‌کننده">{toPersianDigits(project.receivingOrganization)}</span>}
        </div>
        <div className="mah-checkout-project-copy">
          <span>{[project.impactArea && "حوزه: " + project.impactArea, project.region && "منطقه: " + project.region].filter(Boolean).map(x => toPersianDigits(x!)).join(" | ")}</span>
          <strong>{toPersianDigits(project.title)}</strong>
          <button type="button" onClick={onProject}>مشاهده جزئیات پروژه</button>
        </div>
      </>}
      <div className="mah-checkout-summary-divider"/>
      <h2>خلاصه مشارکت</h2>
      <Row label="مبلغ مشارکت" value={formatAmount(amount)}/>
      <Row label="کارمزد" value="۰ تومان"/>
      <div className="mah-checkout-summary-divider"/>
      <Row label="مبلغ قابل پرداخت" value={formatAmount(amount)} valueClass="mah-checkout-total"/>
      <p className="mah-checkout-small-note">سامانه ماه اطلاعات کارت بانکی شما را دریافت یا ذخیره نمی‌کند.</p>
      {project && !project.isClosed && project.receivingOrganization && <div className="mah-checkout-company-note">
        <p>در مسیر مشارکت فردی گواهی مالیاتی صادر نمی‌شود.</p>
        <button type="button" onClick={onCompany}>مشارکت از طرف شرکت و دریافت گواهی مالیاتی</button>
      </div>}
    </section>
  </aside>;
}

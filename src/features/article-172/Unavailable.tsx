import { Link } from "react-router-dom";

function CertificateUnavailable({ company }: { company: boolean }) {
  return (
    <main dir="rtl" className="mx-auto flex min-h-screen max-w-3xl items-center px-4 py-12">
      <section className="w-full rounded-2xl border border-slate-200 bg-white p-6 sm:p-8 text-right">
        <h1 className="mb-4 text-xl font-bold text-[#17324d]">{company ? "گواهی مالیاتی" : "بررسی و صدور گواهی مالیاتی"}</h1>
        <p role="status" className="leading-8 text-slate-700">
          {company ? "ثبت درخواست و مشاهدهٔ گواهی مالیاتی هنوز از این بخش فعال نیست." : "فهرست درخواست‌های گواهی و ثبت نتیجهٔ صدور هنوز از این بخش فعال نیست."}
          {" "}{company ? "شرکت درخواست را در پنل خود ثبت می‌کند؛ کمیتهٔ امداد گواهی را در سامانهٔ ماه صادر می‌کند و شرکت آن را در پنل خود می‌بیند." : "کاربر کمیتهٔ امداد درخواست شرکت را بررسی می‌کند، شمارهٔ نامه را از سامانهٔ بیرونی وارد می‌کند و گواهی را در ماه صادر می‌کند."} این صفحه هنوز به پروندهٔ پایدار و فایل گواهی متصل نیست.
        </p>
        <p className="mt-4 text-sm leading-7 text-slate-600">تا اتصال این فرایند، شماره یا گواهی نمونه نمایش داده نمی‌شود.</p>
        <Link to={company ? "/panel/company" : "/panel/emdad"} className="mt-6 inline-block rounded-xl bg-[#1476b9] px-5 py-3 text-sm text-white">بازگشت به پنل</Link>
      </section>
    </main>
  );
}
export function CompanyCertificateUnavailable() { return <CertificateUnavailable company={true} />; }
export function EmdadCertificateUnavailable() { return <CertificateUnavailable company={false} />; }

import { useEffect, useState, type FormEvent } from "react";
import { AinehShell, Metric } from "../AinehShell";
import "../index.css";
import {
  approveStartupApplication,
  downloadStartupAttachment,
  listStartupApplications,
  startupApplicationStatus,
  type StartupApplication,
  type StartupAttachment,
} from "../../../features/startup-registration/api";

const attachments = [
  ["hasPitchDeck", "pitchDeck", "فایل معرفی"],
  ["hasLogo", "logo", "لوگو"],
  ["hasLegalDocument", "legalDocument", "مدرک حقوقی"],
  ["hasIdentityDocument", "identityDocument", "مدرک هویتی"],
] as const satisfies readonly (readonly [keyof StartupApplication, StartupAttachment | "pitchDeck", string])[];

export default function LiveStartupEvaluations() {
  const [page, setPage] = useState(1);
  const [revision, setRevision] = useState(0);
  const [items, setItems] = useState<StartupApplication[] | null>(null);
  const [loadingError, setLoadingError] = useState("");
  const [approvalError, setApprovalError] = useState("");
  const [pending, setPending] = useState("");
  const [notice, setNotice] = useState("");

  useEffect(() => {
    const controller = new AbortController();
    setItems(null);
    setLoadingError("");
    listStartupApplications(page, controller.signal)
      .then((result) => { if (!controller.signal.aborted) setItems(result); })
      .catch((cause: Error) => { if (!controller.signal.aborted) setLoadingError(cause.message); });
    return () => controller.abort();
  }, [page, revision]);

  async function approve(event: FormEvent<HTMLFormElement>, application: StartupApplication) {
    event.preventDefault();
    if (pending) return;
    const form = event.currentTarget;
    const confirmed = new FormData(form).get("confirmReview") === "yes";
    if (!confirmed || !["pending_review", "pending_activation"].includes(application.status)) return;
    setNotice("");
    setPending(application.id);
    setApprovalError("");
    try {
      await approveStartupApplication(application.id, confirmed);
      form.reset();
      setNotice("تأیید و فعال‌سازی حساب ثبت شد. ورود استارتاپ با شماره موبایل و کد یک‌بارمصرف انجام می‌شود.");
      setRevision((value) => value + 1);
    } catch (cause) {
      setApprovalError(cause instanceof Error ? cause.message : "تأیید انجام نشد.");
    } finally {
      setPending("");
    }
  }

  return (
    <AinehShell title="ارزیابی استارتاپ‌ها" subtitle="بررسی پرونده‌ها، مستندات و فعال‌سازی حساب" actions={<button type="button" onClick={()=>setRevision(x=>x+1)}>به‌روزرسانی</button>}>
        <section><div className="aineh-section-title"><h2>وضعیت پرونده‌های همین صفحه</h2></div><div className="aineh-metrics">
          <Metric label="در انتظار بررسی" value={items?items.filter(x=>x.status==="pending_review").length:null} icon="kpi-startups" tone="gold"/>
          <Metric label="در انتظار فعال‌سازی" value={items?items.filter(x=>x.status==="pending_activation").length:null} icon="kpi-startups"/>
          <Metric label="فعال شده" value={items?items.filter(x=>x.status==="approved").length:null} icon="kpi-startups" tone="green"/>
          <Metric label="کل پرونده‌های این صفحه" value={items?.length??null} icon="kpi-startups" tone="slate"/>
        </div></section>
        <section aria-labelledby="startup-applications-title" className="rounded-xl border border-[#dde7f0] bg-white">
          <h2 id="startup-applications-title" className="border-b border-[#dde7f0] px-5 py-4 text-base font-bold">
            پرونده‌های ثبت‌نام
          </h2>
          {loadingError && <p className="px-5 py-4 text-red-700" role="alert">{loadingError}</p>}
          {approvalError && <p className="px-5 py-4 text-red-700" role="alert">{approvalError}</p>}
          {notice && <p className="aineh-approval-success" role="status">{notice}</p>}
          {!items && !loadingError && <p className="px-5 py-4" role="status">در حال دریافت پرونده‌ها…</p>}
          {items?.length === 0 && <p className="px-5 py-4">در این صفحه پرونده‌ای وجود ندارد.</p>}
          {items?.map((item) => (
            <details key={item.id} className="group border-b border-[#dde7f0] last:border-b-0">
              <summary className="flex cursor-pointer list-none flex-wrap items-center justify-between gap-3 px-5 py-4 hover:bg-[#f5f8fb]">
                <div className="flex min-w-0 items-center gap-3">
                  <span aria-hidden="true" className="transition-transform group-open:-rotate-90">‹</span>
                  <div><span className="break-words font-semibold">{item.name}</span><p className="aineh-muted">{item.contactName} · {new Date(item.submittedAtUtc).toLocaleDateString("fa-IR")}</p></div>
                </div>
                <span className="rounded-full bg-[#eaf5fd] px-3 py-1 text-xs font-medium text-[#17324d]">
                  {startupApplicationStatus(item.status)}
                </span>
              </summary>
              <div className="space-y-5 border-t border-[#dde7f0] bg-[#f8fafc] p-5">
                <dl className="grid gap-4 text-sm sm:grid-cols-2 lg:grid-cols-4">
                  <ReviewField label="نماینده" value={item.contactName} />
                  <ReviewField label="شماره موبایل" value={item.mobile} />
                  <ReviewField label="ایمیل" value={item.email} />
                  <ReviewField label="کد ملی نماینده" value={item.nationalId} />
                </dl>
                <dl className="grid gap-4 border-t border-[#dde7f0] pt-4 text-sm lg:grid-cols-2">
                  <ReviewField label="راهکار و اطلاعات تکمیلی" value={item.description} />
                  <ReviewField label="محصول" value={item.product} />
                  <ReviewField label="تیم" value={item.team} />
                  <ReviewField label="جامعهٔ هدف" value={item.audience} />
                </dl>
                {attachments.some(([flag]) => item[flag]) && (
                  <section className="space-y-2">
                    <h3 className="text-sm font-semibold">مدارک پرونده</h3>
                    <div className="flex flex-wrap gap-2">
                      {attachments.map(([flag, kind, label]) => item[flag] && (
                        <button key={kind} type="button"
                          className="rounded-lg border border-[#c6dcea] bg-white px-3 py-2 text-sm text-[#1267a5] hover:bg-[#eaf5fd]"
                          onClick={() => {
                            setApprovalError("");
                            void downloadStartupAttachment(item.id, kind).catch((cause: Error) => setApprovalError(cause.message));
                          }}>دریافت {label}</button>
                      ))}
                    </div>
                  </section>
                )}
                {["pending_review","pending_activation"].includes(item.status) && (
                  <section className="aineh-approval-box" aria-label="تصمیم نهایی پرونده">
                    <div className="aineh-approval-heading">
                      <div><h3>تصمیم و فعال‌سازی حساب</h3><p>حساب استارتاپ با شماره موبایل ثبت‌شده فعال می‌شود. هیچ رمز موقتی توسط مدیر تعیین نمی‌شود.</p></div>
                      <span className="aineh-status">ورود پیامکی</span>
                    </div>
                    {item.status === "pending_activation" && <p className="aineh-muted">درخواست تأیید قبلاً ثبت شده است. ادامه فعال‌سازی، همان حساب ثبت‌شده را پیگیری می‌کند و حساب جدیدی نمی‌سازد.</p>}
                    <form onSubmit={(event) => approve(event, item)} className="aineh-approval-form">
                      <label className="aineh-approval-confirm"><input name="confirmReview" type="checkbox" value="yes" required disabled={Boolean(pending)}/>
                        <span>{item.status === "pending_activation" ? "ادامه فعال‌سازی همین پرونده را تأیید می‌کنم." : "اطلاعات و مدارک پرونده را بررسی کرده‌ام و تأیید نهایی را ثبت می‌کنم."}</span>
                      </label>
                      <button type="submit" disabled={Boolean(pending)} className="aineh-approval-primary">
                        {pending === item.id ? "در حال ثبت و فعال‌سازی…" : item.status === "pending_activation" ? "ادامهٔ فعال‌سازی" : "تأیید و فعال‌سازی ورود پیامکی"}
                      </button>
                    </form>
                  </section>
                )}
                {item.status === "approved" && <p className="aineh-approval-success">حساب استارتاپ تأیید و فعال شده است.</p>}
              </div>
            </details>
          ))}
        </section>
        {(page > 1 || items?.length === 50) && (
          <nav aria-label="صفحه‌بندی پرونده‌ها" className="flex gap-4 text-sm text-[#1267a5]">
            {page > 1 && <button type="button" onClick={() => setPage(page - 1)}>صفحهٔ قبل</button>}
            {items?.length === 50 && <button type="button" onClick={() => setPage(page + 1)}>صفحهٔ بعد</button>}
          </nav>
        )}
    </AinehShell>
  );
}

function ReviewField({ label, value }: { label: string; value?: string }) {
  if (!value) return null;
  return (
    <div className="min-w-0">
      <dt className="mb-1 font-semibold text-[#60758a]">{label}</dt>
      <dd className="whitespace-pre-wrap break-words"><bdi>{value}</bdi></dd>
    </div>
  );
}

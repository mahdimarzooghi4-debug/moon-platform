import { downloadCsv } from "../features/admin-panel/export-csv";
import { useEffect, useState } from "react";
import { getValidSession } from "../auth/oidc";

type Contribution = {
  receiptId: string;
  kind: "INDIVIDUAL" | "COMPANY";
  contributor: string | null;
  amountRial: string;
  receivedAtUtc: string;
};

const contributionDate = new Intl.DateTimeFormat("fa-IR", { dateStyle: "medium", timeZone: "Asia/Tehran" });
const contributionType = (row: Contribution) => row.kind === "COMPANY" ? "شرکت" : "فرد حقیقی";

type Finance = { projectId: string; organizationId: string | null; organizationName: string | null;
  status: string; originalReceiptsRial: string | null; originalPayoutsRial: string | null;
  correctedReceiptsRial: string | null; correctedPayoutsRial: string | null; approvedCorrectionCount: number | null; contributions: Contribution[] };
const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const fa = new Intl.NumberFormat("fa-IR");
const rial = (value: string | null) => value !== null && /^-?[0-9]+$/.test(value) ? fa.format(BigInt(value)) + " ریال" : "ناموجود";
const statuses: Record<string, string> = {
  not_assigned: "سازمان دریافت‌کننده ثبت نشده است.",
  no_records: "دریافت یا پرداخت معتبر برای نمایش ثبت نشده است.",
  correction_pending: "اصلاح مالی در انتظار تأیید است؛ جمع اصلاح‌شده فعلاً قابل نمایش نیست.",
  requires_review: "تاریخچه مالی نیازمند بررسی است.",
};
export function AdminProjectFinance({ projectId }: { projectId: string }) {
  const [attempt, setAttempt] = useState(0);
  const [result, setResult] = useState<{ id: string; data?: Finance; error?: string }>();
  useEffect(() => {
    const c = new AbortController();
    setResult(undefined);
    async function load() {
      const session = await getValidSession();
      if (!session) throw Error("access");
      const response = await fetch(base + "/api/v1/admin-panel/projects/" + encodeURIComponent(projectId) + "/finance", {
        signal: c.signal, cache: "no-store", headers: { Authorization: "Bearer " + session.accessToken, Accept: "application/json" },
      });
      if (!response.ok) throw Error(response.status === 403 ? "access" : "unavailable");
      const data = await response.json() as Finance;
      if (data.projectId !== projectId) throw Error("scope");
      if (!c.signal.aborted) setResult({ id: projectId, data });
    }
    void load().catch((e: unknown) => {
      if (!c.signal.aborted) setResult({ id: projectId, error: e instanceof Error && e.message === "access"
        ? "اختیار مشاهدهٔ اطلاعات مالی تأیید نشد." : "اطلاعات مالی دریافت نشد." });
    });
    return () => c.abort();
  }, [projectId, attempt]);
  if (!result || result.id !== projectId) return <p role="status">در حال دریافت سوابق مالی…</p>;
  if (result.error) return <div role="alert"><p>{result.error}</p><button type="button" onClick={() => setAttempt(x => x + 1)}>تلاش مجدد</button></div>;
  const data = result.data;
  if (!data) return null;
  const contributions = data.contributions ?? [];
  function exportContributions() {
    downloadCsv<Contribution>(`project-${projectId}-contributions`, [
      { label: "نوع مشارکت‌کننده", value: contributionType },
      { label: "نام شرکت یا موبایل پوشیده", value: row => row.contributor },
      { label: "مبلغ ثبت‌شده (ریال)", value: row => row.amountRial },
      { label: "تاریخ دریافت", value: row => contributionDate.format(new Date(row.receivedAtUtc)) },
      { label: "شناسه رسید", value: row => row.receiptId },
    ], contributions);
  }

  return <>
    <p>سازمان دریافت‌کننده: {data.organizationName ?? "ناموجود"}</p>
    {data.status === "recorded" ? <div className="overflow-x-auto">
      <table aria-label="جمع مبالغ ثبت‌شده"><thead><tr><th scope="col">نوع سوابق</th><th scope="col">مبلغ اولیه</th><th scope="col">پس از اصلاح تأییدشده</th></tr></thead>
      <tbody><tr><th scope="row">دریافت‌های مستقیم سازمان</th><td>{rial(data.originalReceiptsRial)}</td><td>{rial(data.correctedReceiptsRial)}</td></tr>
      <tr><th scope="row">پرداخت‌های ثبت‌شده به استارتاپ</th><td>{rial(data.originalPayoutsRial)}</td><td>{rial(data.correctedPayoutsRial)}</td></tr></tbody></table>
      <p>اصلاحات تأییدشده: {data.approvedCorrectionCount === null ? "ناموجود" : fa.format(data.approvedCorrectionCount)}</p>
    </div> : <p role="status">{statuses[data.status] ?? statuses.requires_review}</p>}
    <p>این ارقام تنها جمع دسته‌های ثبت‌شده هستند؛ موجودی قابل برداشت، درآمد ماه یا تأیید تسویه نیستند.</p>
    <section className="aineh-review-card" aria-labelledby="project-contributions-title">
      <h3 id="project-contributions-title">مشارکت‌کنندگان پروژه</h3>
      <p>مبلغ هر ردیف از رسید اولیهٔ ثبت‌شده خوانده می‌شود.</p>
      {contributions.length === 0 ? <p>هنوز رسید مشارکتی برای این پروژه ثبت نشده است.</p> : (
        <>
          <button type="button" className="aineh-button" onClick={exportContributions}>دریافت خروجی CSV</button>
          <div className="overflow-x-auto">
            <table aria-label="رسیدهای مشارکت پروژه">
              <thead><tr><th scope="col">نوع</th><th scope="col">مشارکت‌کننده</th><th scope="col">مبلغ</th><th scope="col">تاریخ دریافت</th><th scope="col">شناسه رسید</th></tr></thead>
              <tbody>{contributions.map(row => (
                <tr key={row.receiptId}>
                  <td>{contributionType(row)}</td>
                  <td><bdi>{row.contributor ?? "ناموجود"}</bdi></td>
                  <td>{rial(row.amountRial)}</td>
                  <td>{contributionDate.format(new Date(row.receivedAtUtc))}</td>
                  <td><bdi dir="ltr">{row.receiptId}</bdi></td>
                </tr>
              ))}</tbody>
            </table>
          </div>
        </>
      )}
    </section>
    <button type="button" onClick={() => setAttempt(x => x + 1)}>به‌روزرسانی سوابق مالی</button>
  </>;
}

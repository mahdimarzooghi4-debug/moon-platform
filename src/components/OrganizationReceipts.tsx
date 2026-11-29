import { useEffect, useState } from "react";
import { getValidSession } from "../auth/oidc";
import { CorrectionRequest, correctionLabel } from "./FinancialCorrections";

type Receipt = { receiptId: string; projectId: string; projectTitle: string; amountRial: string;
  receivedAtUtc: string; correctionStatus: string; canRequestCorrection: boolean };
type ReceiptPage = { items: Receipt[]; hasNextPage: boolean };

const apiBase = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const currency = new Intl.NumberFormat("fa-IR");
const date = new Intl.DateTimeFormat("fa-IR", { dateStyle: "medium", timeStyle: "short", timeZone: "Asia/Tehran" });

export function OrganizationReceipts({ organizationId }: { organizationId: string }) {
  const [page, setPage] = useState(1);
  const [attempt, setAttempt] = useState(0);
  const [result, setResult] = useState<{ page: number; data?: ReceiptPage; error?: string }>();

  useEffect(() => {
    const controller = new AbortController();
    setResult(undefined);
    async function load() {
      const session = await getValidSession();
      if (!session) throw new Error("access");
      const response = await fetch(`${apiBase}/api/v1/organization-panel/${encodeURIComponent(organizationId)}/receipts?page=${page}`, {
        cache: "no-store",
        signal: controller.signal,
        headers: { Accept: "application/json", Authorization: `Bearer ${session.accessToken}` },
      });
      if (!response.ok) throw new Error(response.status === 403 ? "access" : "unavailable");
      const data = await response.json() as ReceiptPage;
      if (!controller.signal.aborted) setResult({ page, data });
    }
    void load().catch((error: unknown) => {
      if (!controller.signal.aborted) setResult({ page, error: error instanceof Error && error.message === "access"
        ? "اختیار مالی برای مشاهدهٔ دریافت‌های این سازمان تأیید نشد."
        : "دریافت فهرست رسیدها انجام نشد." });
    });
    return () => controller.abort();
  }, [organizationId, page, attempt]);

  if (!result || result.page !== page) return <p role="status">در حال دریافت رسیدها…</p>;
  if (result.error) return <div role="alert"><p>{result.error}</p>
    <button type="button" onClick={() => setAttempt(value => value + 1)}>تلاش مجدد</button></div>;

  const data = result.data;
  return <>
    {data?.items.length ? <div className="overflow-x-auto">
      <table aria-label="رسیدهای ثبت‌شده">
        <thead><tr><th scope="col">پروژه</th><th scope="col">مبلغ ثبت اولیه</th><th scope="col">زمان دریافت</th><th scope="col">وضعیت اصلاح</th></tr></thead>
        <tbody>{data.items.map(receipt => <tr key={receipt.receiptId}>
          <td>{receipt.projectTitle || <bdi>{receipt.projectId}</bdi>}</td>
          <td>{currency.format(BigInt(receipt.amountRial))} ریال</td>
          <td>{date.format(new Date(receipt.receivedAtUtc))}</td>
          <td>{correctionLabel(receipt.correctionStatus)}
            {receipt.canRequestCorrection && <CorrectionRequest organizationId={organizationId} projectId={receipt.projectId}
              recordId={receipt.receiptId} kind="RECEIPT" amountRial={receipt.amountRial} onComplete={() => setAttempt(x => x + 1)} />}
          </td>
        </tr>)}</tbody>
      </table>
    </div> : <p>رسیدی برای نمایش وجود ندارد.</p>}
    {(page > 1 || data?.hasNextPage) && <nav aria-label="صفحه‌بندی رسیدها">
      <button type="button" disabled={page === 1} onClick={() => setPage(value => value - 1)}>صفحهٔ قبل</button>
      <span> صفحهٔ {currency.format(page)} </span>
      <button type="button" disabled={!data?.hasNextPage} onClick={() => setPage(value => value + 1)}>صفحهٔ بعد</button>
    </nav>}
  </>;
}

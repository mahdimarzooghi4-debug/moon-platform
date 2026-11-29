import { useEffect, useState } from "react";
import {Link} from "react-router-dom";
import { getValidSession } from "../../auth/oidc";

type Receipt = { receiptId: string; projectId: string; projectTitle: string; organizationName: string;
  amountRial: string; receivedAtUtc: string; correctionStatus: string };
type Page = { items: Receipt[]; hasNextPage: boolean };

const apiBase = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const number = new Intl.NumberFormat("fa-IR");
const date = new Intl.DateTimeFormat("fa-IR", { dateStyle: "medium", timeStyle: "short", timeZone: "Asia/Tehran" });

export function CompanyParticipations({receiptId}:{receiptId?:string}={}) {
  const [page, setPage] = useState(1);
  const [attempt, setAttempt] = useState(0);
  const [state, setState] = useState<{ page: number; data?: Page; error?: string }>();
  useEffect(() => {
    const controller = new AbortController();
    setState(undefined);
    async function load() {
      const session = await getValidSession();
      if (!session) throw new Error("access");
      const response = await fetch(receiptId?`${apiBase}/api/v1/company-panel/receipts/${encodeURIComponent(receiptId)}`:`${apiBase}/api/v1/company-panel/receipts?page=${page}`, {
        cache: "no-store", signal: controller.signal,
        headers: { Accept: "application/json", Authorization: `Bearer ${session.accessToken}` },
      });
      if (!response.ok) throw new Error(response.status === 403 ? "access" : response.status === 409 ? "history" : "unavailable");
      const body=await response.json();
      if(receiptId&&body.receiptId!==receiptId)throw Error("history");
      const data:Page=receiptId?{items:[body as Receipt],hasNextPage:false}:body as Page;
      if (!controller.signal.aborted) setState({ page, data });
    }
    void load().catch((error: unknown) => {
      const code = error instanceof Error ? error.message : "";
      if (!controller.signal.aborted) setState({ page, error: code === "access"
        ? "دسترسی فعال شما به سوابق شرکت تأیید نشد."
        : code === "history" ? "سوابق مشارکت نیاز به بررسی دارد." : "دریافت سوابق مشارکت انجام نشد." });
    });
    return () => controller.abort();
  }, [page, attempt, receiptId]);

  const current = state?.page === page ? state : undefined;
  const data = current?.data;
  return <section className="company-live-card">
    <h2>{receiptId?"جزئیات رسید ثبت‌شده":"رسیدهای تطبیق‌شدهٔ شرکت"}</h2>
    {receiptId&&<Link to="/panel/company/participations">بازگشت به سوابق مشارکت</Link>}
    {!current ? <p role="status">در حال دریافت رسیدها…</p>
      : current.error ? <div role="alert"><p>{current.error}</p>
        <button type="button" onClick={() => setAttempt(value => value + 1)}>تلاش مجدد</button></div>
      : data?.items.length ? <div className="overflow-x-auto">
        <table aria-label="رسیدهای شرکت">
          <thead><tr><th scope="col">پروژه</th><th scope="col">سازمان دریافت‌کننده</th><th scope="col">مبلغ ثبت اولیه</th>
            <th scope="col">زمان دریافت</th><th scope="col">وضعیت اصلاح</th></tr></thead>
          <tbody>{data.items.map(receipt => <tr key={receipt.receiptId}>
            <td>{receipt.projectTitle || <bdi>{receipt.projectId}</bdi>}{!receiptId&&<><br/><Link to={"/panel/company/participations/"+receipt.receiptId}>جزئیات رسید</Link></>}</td>
            <td>{receipt.organizationName}</td>
            <td>{number.format(BigInt(receipt.amountRial))} ریال</td>
            <td>{date.format(new Date(receipt.receivedAtUtc))}</td>
            <td>{receipt.correctionStatus === "approved" ? "اصلاح تأیید شده"
              : receipt.correctionStatus === "pending" ? "اصلاح در انتظار تأیید" : receipt.correctionStatus==="none"?"بدون اصلاح":"نیازمند بررسی"}</td>
          </tr>)}</tbody>
        </table>
      </div> : <p>رسید تطبیق‌شده‌ای برای شرکت ثبت نشده است.</p>}
    {!current?.error && (page > 1 || data?.hasNextPage) && <nav aria-label="صفحه‌بندی رسیدهای شرکت">
      <button type="button" disabled={page === 1} onClick={() => setPage(value => value - 1)}>صفحهٔ قبل</button>
      <button type="button" disabled={!data?.hasNextPage} onClick={() => setPage(value => value + 1)}>صفحهٔ بعد</button>
    </nav>}
  </section>;
}

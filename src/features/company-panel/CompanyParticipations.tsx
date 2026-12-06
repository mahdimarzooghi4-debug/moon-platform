import {companyAccessMessage} from "./company-access";
import { useEffect, useState } from "react";
import {Link} from "react-router-dom";
import { getValidSession } from "../../auth/oidc";

type Receipt = { receiptId: string; projectId: string; projectTitle: string; organizationName: string;
  amountRial: string; receivedAtUtc: string; correctionStatus: string };
type Page = { items: Receipt[]; hasNextPage: boolean };

const apiBase = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const number = new Intl.NumberFormat("fa-IR");
const date = new Intl.DateTimeFormat("fa-IR", { dateStyle: "medium", timeStyle: "short", timeZone: "Asia/Tehran" });

export function CompanyParticipations({receiptId,financialReport=false}:{receiptId?:string;financialReport?:boolean}={}) {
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
      if (response.status === 403) { const message=await companyAccessMessage("دسترسی فعال شما به سوابق شرکت تأیید نشد.",controller.signal); if(!controller.signal.aborted)setState({page,error:message}); return; }
      if (!response.ok) throw new Error(response.status === 409 ? "history" : "unavailable");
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
    <h2>{receiptId?"جزئیات رسید ثبت‌شده":financialReport?"گزارش پرداخت‌های شرکت":"سوابق پرداخت‌های شرکت"}</h2>
    <p>فقط پرداخت‌های دارای رسید تطبیق‌شده نمایش داده می‌شوند. مبلغ ثبت اولیه، مبلغ خالص پس از اصلاح نیست.</p>
    {receiptId&&<Link to="/panel/company/participations">بازگشت به سوابق مشارکت</Link>}
    <div className="company-payment-table-wrap">

        <table aria-label="پرداخت‌های شرکت">
          <thead><tr><th scope="col">ردیف</th><th scope="col">پروژه</th><th scope="col">سازمان دریافت‌کننده</th><th scope="col">مبلغ ثبت اولیه (ریال)</th><th scope="col">تاریخ و زمان دریافت</th><th scope="col">وضعیت</th><th scope="col">جزئیات</th></tr></thead>
          <tbody>{!current?<tr><td className="company-payment-empty" colSpan={7}><p role="status">در حال دریافت رسیدها…</p></td></tr>:current.error?<tr><td className="company-payment-empty" colSpan={7}><div role="alert"><p>{current.error}</p><p>خطای دسترسی به معنی نبود پرداخت نیست؛ در صورت تداوم، وضعیت حساب شرکت را با مدیر ماه بررسی کنید.</p><button type="button" onClick={()=>setAttempt(value=>value+1)}>تلاش مجدد</button></div></td></tr>:data?.items.length?data.items.map((receipt,index) => <tr key={receipt.receiptId}>
            <td>{number.format((page-1)*25+index+1)}</td><td>{receipt.projectTitle || <bdi>{receipt.projectId}</bdi>}</td>
            <td>{receipt.organizationName}</td><td>{number.format(BigInt(receipt.amountRial))}</td>
            <td>{date.format(new Date(receipt.receivedAtUtc))}</td>
            <td><span className={"company-payment-status "+(receipt.correctionStatus==="none"?"is-recorded":"is-review")}>{receipt.correctionStatus === "approved" ? "اصلاح تأییدشده" : receipt.correctionStatus === "pending" ? "اصلاح در انتظار تأیید" : receipt.correctionStatus==="none"?"تطبیق‌شده":"نیازمند بررسی"}</span></td>
            <td>{receiptId?<bdi>{receipt.receiptId}</bdi>:<Link className="company-payment-detail" to={"/panel/company/participations/"+receipt.receiptId}>مشاهده رسید</Link>}</td>
          </tr>):<tr><td className="company-payment-empty" colSpan={7}>هنوز پرداخت تطبیق‌شده‌ای برای شرکت ثبت نشده است.</td></tr>}</tbody>
        </table>
      </div>
    {current?.data && (page > 1 || data?.hasNextPage) && <nav aria-label="صفحه‌بندی رسیدهای شرکت">
      <button type="button" disabled={page === 1} onClick={() => setPage(value => value - 1)}>صفحهٔ قبل</button>
      <button type="button" disabled={!data?.hasNextPage} onClick={() => setPage(value => value + 1)}>صفحهٔ بعد</button>
    </nav>}
  </section>;
}

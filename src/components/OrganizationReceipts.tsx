import { useEffect, useState } from "react";
import { getValidSession } from "../auth/oidc";
import { CorrectionRequest, correctionLabel } from "./FinancialCorrections";

type Receipt = { receiptId: string; projectId: string; projectTitle: string; amountRial: string;
  receivedAtUtc: string; correctionStatus: string; canRequestCorrection: boolean; contributorKind?: string | null };
type PendingReservation = {
  reservationId: string;
  projectId: string;
  projectTitle: string;
  amountRial: string;
  reservedAtUtc: string;
};
type FinancePage<T> = { items: T[]; hasNextPage: boolean };

const apiBase = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const currency = new Intl.NumberFormat("fa-IR");
const date = new Intl.DateTimeFormat("fa-IR", { dateStyle: "medium", timeStyle: "short", timeZone: "Asia/Tehran" });

function useFinancePage<T>(organizationId: string, resource: "receipts" | "pending-reservations", label: string) {
  const [page, setPage] = useState(1);
  const [attempt, setAttempt] = useState(0);
  const [result, setResult] = useState<{ page: number; data?: FinancePage<T>; error?: string }>();

  useEffect(() => {
    const controller = new AbortController();
    setResult(undefined);
    async function load() {
      const session = await getValidSession();
      if (!session) throw new Error("access");
      const response = await fetch(`${apiBase}/api/v1/organization-panel/${encodeURIComponent(organizationId)}/${resource}?page=${page}`, {
        cache: "no-store",
        signal: controller.signal,
        headers: { Accept: "application/json", Authorization: `Bearer ${session.accessToken}` },
      });
      if (!response.ok) throw new Error(response.status === 403 ? "access" : "unavailable");
      const data = await response.json() as FinancePage<T>;
      if (!controller.signal.aborted) setResult({ page, data });
    }
    void load().catch((error: unknown) => {
      if (!controller.signal.aborted) setResult({ page, error: error instanceof Error && error.message === "access"
        ? "اختیار مالی برای مشاهدهٔ اطلاعات این سازمان تأیید نشد."
        : `دریافت فهرست ${label} انجام نشد.` });
    });
    return () => controller.abort();
  }, [organizationId, resource, label, page, attempt]);

  return { page, setPage, result, refresh: () => { setResult(undefined); setAttempt(value => value + 1); } };
}

function FinancePagination({ page, hasNextPage, label, setPage }: {
  page: number; hasNextPage?: boolean; label: string; setPage: (page: number) => void;
}) {
  if (page === 1 && !hasNextPage) return null;
  return <nav aria-label={`صفحه‌بندی ${label}`}>
    <button type="button" disabled={page === 1} onClick={() => setPage(page - 1)}>صفحهٔ قبل</button>
    <span> صفحهٔ {currency.format(page)} </span>
    <button type="button" disabled={!hasNextPage} onClick={() => setPage(page + 1)}>صفحهٔ بعد</button>
  </nav>;
}

function TableState({columns,loading,error,empty,refresh}:{columns:number;loading:boolean;error?:string;empty:string;refresh:()=>void}){
  return <tr><td colSpan={columns}><div className="moon-organization-table-state">
    <span role={error?"alert":"status"}>{error || (loading?"در حال دریافت اطلاعات…":empty)}</span>
    {error&&<button type="button" onClick={refresh}>تلاش مجدد</button>}
  </div></td></tr>;
}

function RecordedReceipts({ organizationId }: { organizationId: string }) {
  const { page, setPage, result, refresh } = useFinancePage<Receipt>(organizationId, "receipts", "رسیدها");
  const current=result?.page===page?result:undefined;
  const data=current?.error?undefined:current?.data;
  return <>
    <div className="moon-organization-table-wrap">
      <table className="moon-organization-table" aria-label="رسیدهای ثبت‌شده">
        <thead><tr><th scope="col">پروژه</th><th scope="col">مبلغ ثبت اولیه</th><th scope="col">نوع مشارکت‌کننده</th><th scope="col">زمان دریافت</th><th scope="col">وضعیت اصلاح</th></tr></thead>
        <tbody>{!data?.items.length&&<TableState columns={5} loading={!current} error={current?.error} empty="رسیدی برای نمایش وجود ندارد." refresh={refresh}/>}
        {data?.items.map(receipt => <tr key={receipt.receiptId}>
          <td>{receipt.projectTitle || "عنوان پروژه ثبت نشده"}</td>
          <td>{currency.format(BigInt(receipt.amountRial))} ریال</td>
          <td>{receipt.contributorKind === "COMPANY" ? "شرکت" : receipt.contributorKind === "INDIVIDUAL" ? "حقیقی" : "نامشخص"}</td>
          <td>{date.format(new Date(receipt.receivedAtUtc))}</td>
          <td>{correctionLabel(receipt.correctionStatus)}
            {receipt.canRequestCorrection && <CorrectionRequest organizationId={organizationId} projectId={receipt.projectId}
              recordId={receipt.receiptId} kind="RECEIPT" amountRial={receipt.amountRial} onComplete={refresh} />}
          </td>
        </tr>)}</tbody>
      </table>
    </div>
    {data&&<FinancePagination page={page} hasNextPage={data.hasNextPage} label="رسیدها" setPage={setPage} />}
  </>;
}

function PendingReservations({ organizationId }: { organizationId: string }) {
  const { page, setPage, result, refresh } = useFinancePage<PendingReservation>(
    organizationId, "pending-reservations", "رزروهای در انتظار تطبیق",
  );
  const current=result?.page===page?result:undefined;
  const data=current?.error?undefined:current?.data;
  return <>
    <div className="moon-organization-table-wrap">
      <table className="moon-organization-table" aria-label="رزروهای در انتظار تطبیق">
        <thead><tr><th scope="col">پروژه</th><th scope="col">مبلغ رزرو</th><th scope="col">زمان رزرو</th></tr></thead>
        <tbody>{!data?.items.length&&<TableState columns={3} loading={!current} error={current?.error} empty="رزروی در انتظار تطبیق نیست." refresh={refresh}/>}
        {data?.items.map(reservation => <tr key={reservation.reservationId}>
          <td>{reservation.projectTitle || "عنوان پروژه ثبت نشده"}</td>
          <td>{currency.format(BigInt(reservation.amountRial))} ریال</td>
          <td>{date.format(new Date(reservation.reservedAtUtc))}</td>
        </tr>)}</tbody>
      </table>
    </div>
    {data&&<FinancePagination page={page} hasNextPage={data.hasNextPage} label="رزروها" setPage={setPage} />}
  </>;
}

export function OrganizationReceipts({ organizationId }: { organizationId: string }) {
  return <>
    <section className="moon-organization-finance-subcard" aria-label="رسیدهای ثبت‌شده">
      <h3>رسیدهای ثبت‌شده</h3>
      <RecordedReceipts key={organizationId} organizationId={organizationId} />
    </section>
    <section className="moon-organization-finance-subcard" aria-label="رزروهای در انتظار تطبیق">
      <h3>رزروهای در انتظار تطبیق</h3>
      <PendingReservations key={organizationId} organizationId={organizationId} />
    </section>
  </>;
}

import { useEffect, useState } from "react";
import { getValidSession } from "../auth/oidc";

type Project = { projectId: string; title: string; status: string; assignedAtUtc: string };
type Payout = { auditId: string; projectId: string; title: string; amountRial: string; paidAtUtc: string;
  isAdvance: boolean; stageSequence: number | null };
type ActivityPage = { items: (Project | Payout)[]; hasNextPage: boolean };

const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const number = new Intl.NumberFormat("fa-IR");
const date = new Intl.DateTimeFormat("fa-IR", { dateStyle: "medium", timeStyle: "short", timeZone: "Asia/Tehran" });
const status: Record<string, string> = {
  draft: "پیش‌نویس",
  submitted: "در حال بررسی",
  approved: "تأییدشده",
  rejected: "ردشده",
  published: "منتشرشده",
  stopped: "متوقف‌شده",
  started: "در حال اجرا",
  operationally_closed: "پایان اجرا",
};

export function OrganizationProjectActivity({ organizationId, section }: {
  organizationId: string;
  section: "projects" | "payouts";
}) {
  const [page, setPage] = useState(1);
  const [attempt, setAttempt] = useState(0);
  const path = `/api/v1/organization-panel/${encodeURIComponent(organizationId)}/${section}?page=${page}`;
  const [result, setResult] = useState<{ path: string; data?: ActivityPage; error?: string }>();

  useEffect(() => {
    const controller = new AbortController();
    setResult(undefined);
    async function load() {
      const session = await getValidSession();
      if (!session) throw new Error("access");
      const response = await fetch(base + path, {
        cache: "no-store",
        signal: controller.signal,
        headers: { Accept: "application/json", Authorization: `Bearer ${session.accessToken}` },
      });
      if (!response.ok) throw new Error(response.status === 403 ? "access" : response.status === 409 ? "history" : "unavailable");
      const data = await response.json() as ActivityPage;
      if (!controller.signal.aborted) setResult({ path, data });
    }
    void load().catch((error: unknown) => {
      const code = error instanceof Error ? error.message : "";
      if (!controller.signal.aborted) setResult({ path, error: code === "access"
        ? "اختیار مشاهدهٔ اطلاعات این سازمان تأیید نشد."
        : code === "history" ? "سوابق پرداخت نیاز به بررسی دارد." : "دریافت اطلاعات انجام نشد." });
    });
    return () => controller.abort();
  }, [path, attempt]);

  if (!result || result.path !== path) return <p role="status">در حال دریافت اطلاعات…</p>;
  if (result.error) return <div role="alert"><p>{result.error}</p>
    <button type="button" onClick={() => setAttempt(value => value + 1)}>تلاش مجدد</button></div>;

  const data = result.data;
  const payouts = section === "payouts";
  return <>
    {data?.items.length ? <div className="overflow-x-auto">
      <table aria-label={payouts ? "سوابق پرداخت به استارتاپ‌ها" : "پروژه‌های منتسب"}>
        <thead><tr><th scope="col">پروژه</th>
          <th scope="col">{payouts ? "زمان پرداخت" : "زمان انتساب"}</th>
          <th scope="col">{payouts ? "نوع پرداخت" : "وضعیت پروژه"}</th>
          {payouts && <th scope="col">مبلغ ثبت اولیه</th>}
        </tr></thead>
        <tbody>{data.items.map(row => "auditId" in row ? <tr key={row.auditId}>
          <td>{row.title || <bdi>{row.projectId}</bdi>}</td>
          <td>{date.format(new Date(row.paidAtUtc))}</td>
          <td>{row.isAdvance ? "پیش‌پرداخت" : row.stageSequence === null
            ? "پرداخت پروژه" : `پرداخت مرحلهٔ ${number.format(row.stageSequence)}`}</td>
          <td>{number.format(BigInt(row.amountRial))} ریال</td>
        </tr> : <tr key={row.projectId}>
          <td>{row.title || <bdi>{row.projectId}</bdi>}</td>
          <td>{date.format(new Date(row.assignedAtUtc))}</td>
          <td>{status[row.status] ?? "نیازمند بررسی"}</td>
        </tr>)}</tbody>
      </table>
    </div> : <p>{payouts ? "پرداختی برای نمایش ثبت نشده است." : "پروژه‌ای به این سازمان منتسب نشده است."}</p>}
    {(page > 1 || data?.hasNextPage) && <nav aria-label="صفحه‌بندی اطلاعات">
      <button type="button" disabled={page === 1} onClick={() => setPage(value => value - 1)}>صفحهٔ قبل</button>
      <span> صفحهٔ {number.format(page)} </span>
      <button type="button" disabled={!data?.hasNextPage} onClick={() => setPage(value => value + 1)}>صفحهٔ بعد</button>
    </nav>}
  </>;
}

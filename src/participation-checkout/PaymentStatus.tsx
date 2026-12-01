import { useEffect, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { getValidSession } from "../auth/oidc";
import PublicSiteHeader from "../shared/PublicSiteHeader";

const apiBase = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const messages: Record<string, string> = {
  payment_pending: "پرداخت در انتظار بررسی و تطبیق مالی است.",
  no_payment_recorded: "بررسی این سفارش پایان یافت و پرداختی برای آن ثبت نشده است.",
  receipt_recorded: "پرداخت تطبیق داده شد و رسید در ماه ثبت شده است.",
  sign_in_required: "برای مشاهده وضعیت، با همان شماره موبایل وارد ماه شوید.",
  not_found: "سفارشی برای نمایش یافت نشد.",
  unavailable: "دریافت وضعیت پرداخت ممکن نیست. دوباره بررسی کنید.",
};

export default function PaymentStatus() {
  const { projectId, reservationId } = useParams();
  const [attempt, setAttempt] = useState(0);
  const [result, setResult] = useState<{ code: string; receiptId?: string }>();
  const valid = Boolean(projectId && guid.test(projectId) && reservationId && guid.test(reservationId));

  useEffect(() => {
    if (!valid) return;
    const request = new AbortController();
    setResult(undefined);
    async function readStatus() {
      const session = await getValidSession();
      if (!session) return { code: "sign_in_required" };
      const response = await fetch(
        `${apiBase}/api/v1/public/projects/${projectId}/contribution-checkout/${reservationId}`,
        {
          cache: "no-store",
          signal: request.signal,
          headers: { Accept: "application/json", Authorization: `Bearer ${session.accessToken}` },
        },
      );
      if (response.status === 401 || response.status === 403) return { code: "sign_in_required" };
      if (response.status === 404) return { code: "not_found" };
      if (!response.ok) return { code: "unavailable" };
      const data = await response.json() as { code: string; receiptId?: string };
      if (data.code === "receipt_recorded" && (!data.receiptId || !guid.test(data.receiptId)))
        return { code: "unavailable" };
      return data;
    }
    void readStatus().then(value => {
      if (!request.signal.aborted) setResult(value);
    }).catch(() => {
      if (!request.signal.aborted) setResult({ code: "unavailable" });
    });
    return () => request.abort();
  }, [projectId, reservationId, valid, attempt]);

  const code = valid ? result?.code : "not_found";
  return <div className="main-container mah-live-project-detail" dir="rtl">
    <PublicSiteHeader />
    <section className="mah-public-project-results">
      <article className="mah-public-project-card">
        <h1>وضعیت پرداخت مشارکت</h1>
        <p role="status">{code ? messages[code] ?? messages.unavailable : "در حال دریافت وضعیت پرداخت…"}</p>
        {code === "receipt_recorded" && <p>شناسه رسید ماه <bdi>{result?.receiptId}</bdi></p>}
        {valid && result && code !== "receipt_recorded" && code !== "no_payment_recorded" &&
          <button type="button" onClick={() => setAttempt(value => value + 1)}>بررسی مجدد</button>}
        <p><Link to={projectId && guid.test(projectId) ? `/projects/${projectId}` : "/projects"}>بازگشت به پروژه‌ها</Link></p>
      </article>
    </section>
  </div>;
}

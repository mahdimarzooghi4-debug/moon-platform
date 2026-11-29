import { useEffect, useState } from "react";
import { getValidSession } from "../auth/oidc";

type Settlement = { projectId: string; title: string; status: string };

const apiBase = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const statuses: Record<string, string> = {
  not_recorded: "تسویه ثبت نشده است",
  reported: "گزارش تسویه در انتظار تأیید ماه",
  verified: "تسویه تأییدشده",
  corrected_reported: "گزارش تسویهٔ مجدد در انتظار تأیید ماه",
  corrected_verified: "تسویهٔ مجدد تأییدشده",
  requires_review: "سوابق تسویه نیاز به بررسی دارد",
};

export function SettlementStatus({ projectId, organizationId }: { projectId?: string; organizationId?: string }) {
  const path = organizationId
    ? `/api/v1/organization-panel/${encodeURIComponent(organizationId)}/settlements`
    : `/api/v1/admin-panel/projects/${encodeURIComponent(projectId ?? "")}/settlement`;
  const [result, setResult] = useState<{ path: string; rows?: Settlement[]; message?: string }>();
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    setResult(undefined);
    async function load() {
      const session = await getValidSession();
      if (!session) throw new Error("access");
      const response = await fetch(apiBase + path, {
        headers: { Accept: "application/json", Authorization: `Bearer ${session.accessToken}` },
        cache: "no-store",
        signal: controller.signal,
      });
      if (response.status === 404 && projectId) {
        if (!controller.signal.aborted)
          setResult({ path, message: "سازمان دریافت‌کننده‌ای برای این پروژه ثبت نشده است." });
        return;
      }
      if (!response.ok) throw new Error(response.status === 403 ? "access" : "unavailable");
      const data = await response.json() as Settlement | Settlement[];
      if (!controller.signal.aborted)
        setResult({ path, rows: Array.isArray(data) ? data : [data] });
    }
    void load().catch((error: unknown) => {
      if (!controller.signal.aborted)
        setResult({ path, message: error instanceof Error && error.message === "access"
          ? "دسترسی مالی شما برای مشاهدهٔ تسویه تأیید نشد."
          : "دریافت وضعیت تسویه انجام نشد." });
    });
    return () => controller.abort();
  }, [path, projectId, attempt]);

  const current = result?.path === path ? result : undefined;
  if (!current) return <p role="status">در حال دریافت وضعیت تسویه…</p>;
  if (current.message) return <div role="status"><p>{current.message}</p>
    <button type="button" onClick={() => setAttempt(value => value + 1)}>تلاش مجدد</button></div>;
  if (!current.rows?.length) return <p>گزارش تسویه‌ای برای این سازمان ثبت نشده است.</p>;
  return <ul>{current.rows.map(row => <li key={row.projectId}>
    {organizationId && <><strong>{row.title || <bdi>{row.projectId}</bdi>}</strong>{" — "}</>}
    {statuses[row.status] ?? statuses.requires_review}
  </li>)}</ul>;
}

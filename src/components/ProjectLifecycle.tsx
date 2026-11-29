import { useEffect, useState } from "react";
import { getValidSession } from "../auth/oidc";

type Lifecycle = {
  projectId: string;
  title: string;
  status: string;
  fundingStatus: string;
  receivingOrganization: string | null;
  startedAtUtc: string | null;
  stoppedAtUtc: string | null;
  completedAtUtc: string | null;
  reports: { stage: number | null; status: string }[];
};

const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const number = new Intl.NumberFormat("fa-IR");
const date = new Intl.DateTimeFormat("fa-IR", { dateStyle: "medium", timeZone: "Asia/Tehran" });
const stages: Record<string, string> = {
  draft: "پیش‌نویس",
  submitted: "در انتظار بررسی آینه",
  approved: "تأییدشده",
  rejected: "ردشده",
  published: "منتشرشده",
  started: "در حال اجرا",
  stopped: "متوقف‌شده",
  operationally_closed: "پایان اجرا",
};
const funding: Record<string, string> = {
  not_closed: "پایان تأمین مالی ثبت نشده",
  FULL: "تأمین مالی کامل ثبت شده",
  SHORTFALL_REDESIGN_REQUIRED: "کسری منابع در پایان تأمین مالی ثبت شده",
  ZERO_NO_VIABLE_START: "پایان تأمین مالی بدون دریافت ثبت شده",
};
const reports: Record<string, string> = {
  EMPTY: "ثبت نشده",
  SUBMITTED: "در انتظار بررسی",
  APPROVED: "تأییدشده",
  REJECTED: "ردشده",
  PUBLISHED: "منتشرشده",
};

export function ProjectLifecycle({ projectId, panel }: { projectId: string; panel: "startup" | "aineh" }) {
  const path = panel === "startup" ? `/api/v1/startup-panel/projects/${encodeURIComponent(projectId)}/lifecycle`
    : `/api/v1/creative-house/project-followup/${encodeURIComponent(projectId)}`;
  const [attempt, setAttempt] = useState(0);
  const [state, setState] = useState<{ path: string; data?: Lifecycle; error?: string }>();
  useEffect(() => {
    const controller = new AbortController();
    setState(undefined);
    async function load() {
      const session = await getValidSession();
      if (!session) throw new Error("access");
      const response = await fetch(base + path, {
        cache: "no-store", signal: controller.signal,
        headers: { Accept: "application/json", Authorization: `Bearer ${session.accessToken}` },
      });
      if (!response.ok) throw new Error(response.status === 403 ? "access" : "unavailable");
      const data = await response.json() as Lifecycle;
      if (data.projectId !== projectId) throw new Error("unavailable");
      if (!controller.signal.aborted) setState({ path, data });
    }
    void load().catch((error: unknown) => {
      if (!controller.signal.aborted) setState({ path, error: error instanceof Error && error.message === "access"
        ? "دسترسی به وضعیت اجرایی این پروژه تأیید نشد." : "دریافت وضعیت اجرایی انجام نشد." });
    });
    return () => controller.abort();
  }, [path, projectId, attempt]);

  const current = state?.path === path ? state : undefined;
  if (!current) return <p role="status">در حال دریافت وضعیت اجرایی…</p>;
  if (current.error) return <div role="alert"><p>{current.error}</p>
    <button type="button" onClick={() => setAttempt(value => value + 1)}>تلاش مجدد</button></div>;
  const data = current.data;
  if (!data) return null;
  return <>
    {panel === "aineh" && <h2>{data.title}</h2>}
    <dl>
      <dt>وضعیت پروژه</dt><dd>{stages[data.status] ?? "نیازمند بررسی"}</dd>
      <dt>سازمان دریافت‌کننده</dt><dd>{data.receivingOrganization ?? "ثبت نشده"}</dd>
      <dt>تأمین مالی</dt><dd>{funding[data.fundingStatus] ?? "نیازمند بررسی"}</dd>
      <dt>مجوز شروع</dt><dd>{data.startedAtUtc ? date.format(new Date(data.startedAtUtc)) : "ثبت نشده"}</dd>
      {data.stoppedAtUtc && <><dt>تاریخ توقف</dt><dd>{date.format(new Date(data.stoppedAtUtc))}</dd></>}
      {data.completedAtUtc && <><dt>تاریخ پایان اجرا</dt><dd>{date.format(new Date(data.completedAtUtc))}</dd></>}
    </dl>
    {data.reports.length > 0 && <><h3>گزارش‌های مراحل و گزارش نهایی</h3><ul>
      {data.reports.map(report => <li key={report.stage ?? "final"}>
        {report.stage === null ? "گزارش نهایی" : `مرحلهٔ ${number.format(report.stage)}`} · {reports[report.status] ?? "نیازمند بررسی"}
      </li>)}
    </ul></>}
  </>;
}

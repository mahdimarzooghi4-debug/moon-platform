import { useEffect, useState, type FormEvent } from "react";
import { getValidSession } from "../auth/oidc";

type Settlement = {
  projectId: string;
  title: string;
  status: string;
  reportAuditId?: string;
  canSubmitEvidence: boolean;
  canVerify: boolean;
};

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
  if (!current.rows?.length) return <p>پروژه‌ای برای تسویه در این سازمان یافت نشد.</p>;
  return <ul>{current.rows.map(row => <li key={row.projectId}>
    {organizationId && <><strong>{row.title || <bdi>{row.projectId}</bdi>}</strong>{" — "}</>}
    {statuses[row.status] ?? statuses.requires_review}
    {(row.canSubmitEvidence || row.canVerify) && <SettlementAction row={row} path={path}
      onComplete={() => setAttempt(value => value + 1)} />}
  </li>)}</ul>;
}

function SettlementAction({ row, path, onComplete }: { row: Settlement; path: string; onComplete: () => void }) {
  const corrected = row.status === "requires_review" || row.status === "corrected_reported";
  const action = row.canVerify
    ? corrected ? "تأیید تسویهٔ مجدد" : "تأیید تسویه"
    : corrected ? "ثبت گزارش تسویهٔ مجدد" : "ثبت گزارش تسویه";
  const [reportId, setReportId] = useState("");
  const [digest, setDigest] = useState("");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    setBusy(true);
    setMessage("");
    try {
      const session = await getValidSession();
      if (!session) throw new Error("access");
      const commandId = crypto.randomUUID();
      const response = await fetch(apiBase + path + (row.canVerify ? "/verify" : "/" + encodeURIComponent(row.projectId)), {
        method: "POST",
        cache: "no-store",
        headers: { "Content-Type": "application/json", Authorization: `Bearer ${session.accessToken}` },
        body: JSON.stringify(row.canVerify ? { reportAuditId: row.reportAuditId, commandId }
          : { reportId: reportId.trim(), reportDigest: digest.trim().toLowerCase(), commandId }),
      });
      if (response.status === 503) throw new Error("evidence");
      if (response.status === 403) throw new Error("access");
      if (!response.ok) {
        const data = await response.json() as { code?: string };
        throw new Error(data.code ?? "failed");
      }
      onComplete();
    } catch (error) {
      const code = error instanceof Error ? error.message : "failed";
      const errors: Record<string, string> = {
        access: "اختیار مالی برای این اقدام تأیید نشد.",
        evidence: "منبع شواهد مالی در دسترس نیست.",
        settlement_evidence_unverified: "اعتبار شواهد این گزارش تأیید نشد.",
        settlement_history_unresolved: "سوابق مالی برای تسویه آماده نیست.",
        moon_settlement_verification_required: "شواهد برای تأیید مستقل ماه کافی نیست.",
        settlement_already_verified: "این گزارش قبلاً تأیید شده است.",
        settlement_report_already_recorded: "گزارش این تسویه قبلاً ثبت شده است.",
      };
      setMessage(errors[code] ?? "ثبت اقدام انجام نشد. وضعیت گزارش را دوباره بررسی کنید.");
    } finally {
      setBusy(false);
    }
  }

  return <form onSubmit={submit}>
    {row.canSubmitEvidence && <>
      <label>شناسهٔ گزارش از منبع شواهد
        <input dir="ltr" required value={reportId} onChange={event => setReportId(event.target.value)}
          pattern="[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}" />
      </label>
      <label>اثر انگشت SHA-256 گزارش
        <input dir="ltr" required value={digest} onChange={event => setDigest(event.target.value)}
          pattern="[0-9a-fA-F]{64}" maxLength={64} />
      </label>
    </>}
    <button type="submit" disabled={busy || (row.canVerify && !row.reportAuditId)}>
      {busy ? "در حال بررسی…" : action}
    </button>
    {message && <p role="alert">{message}</p>}
  </form>;
}

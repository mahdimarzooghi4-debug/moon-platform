import { useEffect, useRef, useState, type FormEvent } from "react";
import { getValidSession } from "../auth/oidc";

const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const currency = new Intl.NumberFormat("fa-IR");
const date = new Intl.DateTimeFormat("fa-IR", { dateStyle: "medium", timeStyle: "short", timeZone: "Asia/Tehran" });

export const correctionLabel = (status: string) => status === "approved" ? "اصلاح تأییدشده"
  : status === "pending" ? "اصلاح در انتظار تأیید" : status === "none" ? "بدون اصلاح" : "نیازمند بررسی";

async function send(path: string, body: object) {
  const session = await getValidSession();
  if (!session) throw new Error("access");
  const response = await fetch(base + path, {
    method: "POST", cache: "no-store",
    headers: { Authorization: `Bearer ${session.accessToken}`, "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });
  if (response.status === 403) throw new Error("access");
  if (response.status === 503) throw new Error("evidence");
  if (!response.ok) {
    const data = await response.json().catch(() => ({})) as { code?: string };
    throw new Error(data.code ?? "failed");
  }
}
function errorMessage(error: unknown) {
  const code = error instanceof Error ? error.message : "failed";
  const labels: Record<string, string> = {
    access: "اختیار انجام این عملیات تأیید نشد.",
    evidence: "منبع معتبر شواهد مالی در دسترس نیست.",
    correction_evidence_unverified: "اعتبار مستندات اصلاح تأیید نشد.",
    correction_baseline_changed: "رکورد اولیه تغییر کرده است؛ فهرست را دوباره دریافت کنید.",
    correction_already_recorded: "برای این رکورد قبلاً درخواست ثبت شده است.",
    correction_already_approved: "این اصلاح قبلاً تأیید شده است.",
    correction_request_changed: "درخواست معتبر و جاری یافت نشد.",
    invalid_correction_request: "مبلغ یا مستندات واردشده معتبر نیست.",
  };
  return labels[code] ?? "ثبت انجام نشد؛ وضعیت سوابق را دوباره بررسی کنید.";
}

export function CorrectionRequest({ organizationId, projectId, recordId, kind, amountRial, onComplete }: {
  organizationId: string; projectId: string; recordId: string; kind: "RECEIPT" | "PAYOUT"; amountRial: string; onComplete: () => void;
}) {
  const [open, setOpen] = useState(false);
  const [amount, setAmount] = useState("");
  const [reason, setReason] = useState("");
  const [evidence, setEvidence] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const inFlight = useRef(false);
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (inFlight.current) return;
    const normalized = amount.trim().replace(/[۰-۹]/g, c => String(c.charCodeAt(0) - 1776))
      .replace(/[٠-٩]/g, c => String(c.charCodeAt(0) - 1632));
    if (!/^[0-9]{1,19}$/.test(normalized) || BigInt(normalized) === BigInt(amountRial)
      || BigInt(normalized) > 9223372036854775807n || !reason.trim()) {
      setError("مبلغ اصلاح‌شده به ریال و دلیل معتبر را وارد کنید.");
      return;
    }
    inFlight.current = true;
    setBusy(true); setError("");
    try {
      await send(`/api/v1/organization-panel/${encodeURIComponent(organizationId)}/corrections`, {
        projectId, recordId, kind, expectedAmountRial: amountRial, correctedAmountRial: normalized,
        reason: reason.trim(), evidenceId: evidence.trim(), commandId: crypto.randomUUID(),
      });
      onComplete();
    } catch (e) { setError(errorMessage(e)); }
    finally { inFlight.current = false; setBusy(false); }
  }
  if (!open) return <button type="button" onClick={() => setOpen(true)}>درخواست اصلاح</button>;
  return <form onSubmit={submit}>
    <p>مبلغ اولیه: {currency.format(BigInt(amountRial))} ریال</p>
    <label>مبلغ اصلاح‌شده (ریال)<input required inputMode="numeric" maxLength={19} dir="ltr" value={amount}
      onChange={e => setAmount(e.target.value)} disabled={busy} /></label>
    <label>دلیل اصلاح<textarea required maxLength={4000} value={reason} onChange={e => setReason(e.target.value)} disabled={busy} /></label>
    <label>شناسهٔ مستند از منبع معتبر<input required dir="ltr" value={evidence} onChange={e => setEvidence(e.target.value)}
      pattern="[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}" disabled={busy} /></label>
    <p>ثبت درخواست باعث انتقال وجه یا تغییر رکورد اولیه نمی‌شود.</p>
    <button type="submit" disabled={busy}>{busy ? "در حال ثبت…" : "ثبت درخواست اصلاح"}</button>
    <button type="button" disabled={busy} onClick={() => setOpen(false)}>انصراف</button>
    {error && <p role="alert">{error}</p>}
  </form>;
}

type Correction = { requestAuditId: string; projectId: string; projectTitle: string; kind: string;
  recordId: string; originalAmountRial: string; correctedAmountRial: string; reason: string; evidenceRef: string;
  requestedAtUtc: string; status: string; canApprove: boolean };
type Page = { items: Correction[]; hasNextPage: boolean };

export function FinancialCorrections({ organizationId, projectId, onChanged }: { organizationId?: string; projectId?: string; onChanged?: () => void }) {
  const [page, setPage] = useState(1);
  const [attempt, setAttempt] = useState(0);
  const path = organizationId ? `/api/v1/organization-panel/${encodeURIComponent(organizationId)}/corrections`
    : `/api/v1/admin-panel/projects/${encodeURIComponent(projectId ?? "")}/corrections`;
  const url = path + "?page=" + page;
  const [result, setResult] = useState<{ url: string; data?: Page; error?: string }>();
  useEffect(() => {
    const controller = new AbortController();
    setResult(undefined);
    async function load() {
      const session = await getValidSession();
      if (!session) throw new Error("access");
      const response = await fetch(base + url, { signal: controller.signal, cache: "no-store",
        headers: { Authorization: `Bearer ${session.accessToken}`, Accept: "application/json" } });
      if (!response.ok) throw new Error(response.status === 403 ? "access" : response.status === 409 ? "history" : "failed");
      const data = await response.json() as Page;
      if (!controller.signal.aborted) setResult({ url, data });
    }
    void load().catch((e: unknown) => {
      if (!controller.signal.aborted) setResult({ url, error: e instanceof Error && e.message === "history"
        ? "سوابق اصلاح معتبر نیست و نیاز به بررسی دارد." : errorMessage(e) });
    });
    return () => controller.abort();
  }, [url, attempt]);
  if (!result || result.url !== url) return <p role="status">در حال دریافت سوابق اصلاح…</p>;
  if (result.error) return <div role="alert"><p>{result.error}</p><button type="button" onClick={() => setAttempt(x => x + 1)}>تلاش مجدد</button></div>;
  return <>
    <p>درخواست و تأیید اصلاح، مستقل از بازگشت یا انتقال واقعی پول است.</p>
    {result.data?.items.length ? <div className="overflow-x-auto"><table aria-label="سوابق اصلاح مالی">
      <thead><tr><th>پروژه / نوع رکورد</th><th>مبلغ اولیه</th><th>مبلغ اصلاح‌شده</th><th>دلیل و مستند</th><th>وضعیت</th></tr></thead>
      <tbody>{result.data.items.map(row => <tr key={row.requestAuditId}>
        <td>{row.projectTitle} — {row.kind === "RECEIPT" ? "دریافت" : "پرداخت"}<br />{date.format(new Date(row.requestedAtUtc))}</td>
        <td>{currency.format(BigInt(row.originalAmountRial))} ریال</td>
        <td>{currency.format(BigInt(row.correctedAmountRial))} ریال</td>
        <td>{row.reason}<br /><bdi>{row.evidenceRef}</bdi></td>
        <td>{correctionLabel(row.status)}
          {row.canApprove && <ApproveCorrection path={path} requestAuditId={row.requestAuditId} onComplete={() => { setAttempt(x => x + 1); onChanged?.(); }} />}
          {!organizationId && row.status === "pending" && !row.canApprove && <p>تأیید مستقل در دسترس نیست.</p>}
        </td>
      </tr>)}</tbody>
    </table></div> : <p>درخواست اصلاحی برای نمایش ثبت نشده است.</p>}
    {(page > 1 || result.data?.hasNextPage) && <nav aria-label="صفحه‌بندی اصلاحات">
      <button type="button" disabled={page === 1} onClick={() => setPage(x => x - 1)}>صفحهٔ قبل</button>
      <span> صفحهٔ {currency.format(page)} </span>
      <button type="button" disabled={!result.data?.hasNextPage} onClick={() => setPage(x => x + 1)}>صفحهٔ بعد</button>
    </nav>}
  </>;
}
function ApproveCorrection({ path, requestAuditId, onComplete }: { path: string; requestAuditId: string; onComplete: () => void }) {
  const [confirmed, setConfirmed] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const inFlight = useRef(false);
  async function approve() {
    if (!confirmed || inFlight.current) return;
    inFlight.current = true;
    setBusy(true); setError("");
    try { await send(path + "/approve", { requestAuditId, commandId: crypto.randomUUID() }); onComplete(); }
    catch (e) { setError(errorMessage(e)); }
    finally { inFlight.current = false; setBusy(false); }
  }
  return <div><label><input type="checkbox" checked={confirmed} onChange={e => setConfirmed(e.target.checked)} disabled={busy} />
    مبلغ، دلیل و مستندات را بررسی کرده‌ام.</label>
    <button type="button" disabled={!confirmed || busy} onClick={() => void approve()}>{busy ? "در حال بررسی…" : "تأیید اصلاح"}</button>
    {error && <p role="alert">{error}</p>}
  </div>;
}

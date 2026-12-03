import { useEffect, useRef, useState, type FormEvent } from "react";
import { getValidSession } from "../../../auth/oidc";

const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const fa = new Intl.NumberFormat("fa-IR");

async function feeRequest(projectId: string, signal?: AbortSignal, amountToman?: string) {
  const session = await getValidSession();
  if (!session) throw new Error("access");
  const response = await fetch(base + "/api/v1/admin-panel/projects/" + encodeURIComponent(projectId) + "/fee", {
    method: amountToman === undefined ? "GET" : "POST", cache: "no-store", signal,
    headers: { Authorization: "Bearer " + session.accessToken, "Content-Type": "application/json" },
    body: amountToman === undefined ? undefined : JSON.stringify({ amountToman }),
  });
  if (!response.ok) throw new Error(String(response.status));
  return response.json() as Promise<{ amountToman: string | null }>;
}

export function AdminProjectFee({ projectId }: { projectId: string }) {
  const [recorded, setRecorded] = useState<string | null | undefined>();
  const [input, setInput] = useState("");
  const [attempt, setAttempt] = useState(0);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const inFlight = useRef(false);
  useEffect(() => {
    const controller = new AbortController();
    setRecorded(undefined);
    setMessage("");
    void feeRequest(projectId, controller.signal).then(result => {
      if (!controller.signal.aborted) setRecorded(result.amountToman);
    }).catch(() => {
      if (!controller.signal.aborted) setMessage("دریافت وضعیت کارمزد انجام نشد.");
    });
    return () => controller.abort();
  }, [projectId, attempt]);

  const normalized = input.trim().replace(/[۰-۹٠-٩]/g, digit => String(digit.charCodeAt(0) - (digit >= "۰" ? 1776 : 1632)));
  const valid = /^\d{1,19}$/.test(normalized) && BigInt(normalized) > 0n && BigInt(normalized) <= 9223372036854775807n;
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (inFlight.current || !valid || recorded !== null) return;
    inFlight.current = true;
    setBusy(true);
    setMessage("");
    try {
      const result = await feeRequest(projectId, undefined, normalized);
      setRecorded(result.amountToman);
    } catch (error) {
      setMessage(error instanceof Error && error.message === "409" ? "برای این پروژه قبلاً کارمزد ثبت شده است." : "نتیجهٔ ثبت تأیید نشد. وضعیت کارمزد را دوباره بررسی کنید.");
    } finally {
      inFlight.current = false;
      setBusy(false);
    }
  }

  return <>
    {recorded === undefined && !message && <p role="status">در حال دریافت کارمزد…</p>}
    {recorded && <p>مبلغ ثبت‌شده <strong>{fa.format(BigInt(recorded))} تومان</strong></p>}
    {recorded === null && <form onSubmit={submit} className="aineh-header-actions">
      <label>مبلغ توافق‌شده (تومان) <input required inputMode="numeric" maxLength={19} value={input} disabled={busy} onChange={event => setInput(event.target.value)} /></label>
      <button type="submit" className="aineh-action primary" disabled={busy || !valid}>{busy ? "در حال ثبت…" : "ثبت کارمزد"}</button>
    </form>}
    {message && <div role="alert"><p>{message}</p><button type="button" onClick={()=>setAttempt(value=>value+1)}>بررسی وضعیت</button></div>}
  </>;
}

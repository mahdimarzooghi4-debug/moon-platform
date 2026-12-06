import { useEffect, useState, type FormEvent } from "react";
import { getValidSession } from "../auth/oidc";
import { CorrectionRequest, correctionLabel } from "./FinancialCorrections";

type Project = { projectId: string; title: string; status: string; assignedAtUtc: string; canRecordPayout?: boolean; canReadPayoutDestination?: boolean };
type Payout = { auditId: string; projectId: string; title: string; amountRial: string; paidAtUtc: string;
  isAdvance: boolean; stageSequence: number | null; correctionStatus: string; canRequestCorrection: boolean };
type StoppedProject = { projectId: string; title: string; stoppedAtUtc: string; reconciliationStatus: string;
  shareCount: number | null; recordedReturns: number | null; recordedTransfers: number | null; canReconcile?: boolean; dispositionOptions?: DispositionOption[] };
type DispositionOption = {
  stopAuditId: string;
  reconciliationAuditId: string;
  instructionAuditId: string;
  selectionAuditId?: string;
  reservationAuditId?: string;
  destinationProjectId?: string;
  amountRial: string;
};
type ActivityPage = { items: (Project | Payout | StoppedProject)[]; hasNextPage: boolean };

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

export function OrganizationProjectActivity({ organizationId, section, projectId }: {
  organizationId: string;
  projectId?: string;
  section: "projects" | "payouts" | "stopped";
}) {
  const [page, setPage] = useState(1);
  const [attempt, setAttempt] = useState(0);
  const resource = section === "stopped" ? "stopped-projects" : section;
  const path = `/api/v1/organization-panel/${encodeURIComponent(organizationId)}/${resource}?page=${page}${projectId ? "&projectId=" + encodeURIComponent(projectId) : ""}`;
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
  const stopped = section === "stopped";
  return <>
    {data?.items.length ? <div className="overflow-x-auto">
      <table aria-label={payouts ? "سوابق پرداخت به استارتاپ‌ها" : stopped ? "پروژه‌های متوقف‌شده" : "پروژه‌های منتسب"}>
        <thead><tr><th scope="col">پروژه</th>
          <th scope="col">{payouts ? "زمان پرداخت" : stopped ? "زمان توقف" : "زمان انتساب"}</th>
          <th scope="col">{payouts ? "نوع پرداخت" : stopped ? "وضعیت تطبیق منابع" : "وضعیت پروژه"}</th>
          {payouts && <><th scope="col">مبلغ ثبت اولیه</th><th scope="col">وضعیت اصلاح</th></>}
          {stopped && <th scope="col">سهم‌ها و اقدامات ثبت‌شده</th>}
        </tr></thead>
        <tbody>{data.items.map(row => "auditId" in row ? <tr key={row.auditId}>
          <td>{row.title || "عنوان پروژه ثبت نشده"}</td>
          <td>{date.format(new Date(row.paidAtUtc))}</td>
          <td>{row.isAdvance ? "پیش‌پرداخت" : row.stageSequence === null
            ? "پرداخت پروژه" : `پرداخت مرحلهٔ ${number.format(row.stageSequence)}`}</td>
          <td>{number.format(BigInt(row.amountRial))} ریال</td>
          <td>{correctionLabel(row.correctionStatus)}{row.canRequestCorrection && <CorrectionRequest organizationId={organizationId}
            projectId={row.projectId} recordId={row.auditId} kind="PAYOUT" amountRial={row.amountRial} onComplete={() => setAttempt(x => x + 1)} />}</td>
        </tr> : "stoppedAtUtc" in row ? <tr key={row.projectId}>
          <td>{row.title || "عنوان پروژه ثبت نشده"}</td>
          <td>{date.format(new Date(row.stoppedAtUtc))}</td>
          <td>{row.reconciliationStatus === "reconciled" ? "تطبیق ثبت‌شده"
            : row.reconciliationStatus === "not_recorded" ? "تطبیق ثبت نشده" : "نیازمند بررسی"}
            {row.canReconcile && <ResidualReconciliation organizationId={organizationId} projectId={row.projectId}
              onComplete={() => setAttempt(value => value + 1)} />}
          </td>
          <td>{row.shareCount !== null && row.recordedReturns !== null && row.recordedTransfers !== null
            ? `${number.format(row.shareCount)} سهم، ${number.format(row.recordedReturns)} بازگشت، ${number.format(row.recordedTransfers)} انتقال`
            : "—"}
            {!!row.dispositionOptions?.length && <DispositionForm key={row.projectId}
              organizationId={organizationId} projectId={row.projectId} options={row.dispositionOptions}
              onComplete={() => setAttempt(value => value + 1)} />}
          </td>
        </tr> : <tr key={row.projectId}>
          <td>{row.title || "عنوان پروژه ثبت نشده"}</td>
          <td>{date.format(new Date(row.assignedAtUtc))}</td>
          <td>{status[row.status] ?? "نیازمند بررسی"}
            {row.canReadPayoutDestination && <PayoutDestination key={row.projectId} organizationId={organizationId} projectId={row.projectId} />}
            {row.canRecordPayout && <PayoutEvidenceForm organizationId={organizationId} projectId={row.projectId} />}
          </td>
        </tr>)}</tbody>
      </table>
    </div> : <p>{payouts ? "پرداختی برای نمایش ثبت نشده است." : stopped ? "پروژهٔ متوقف‌شده‌ای برای این سازمان ثبت نشده است." : "پروژه‌ای به این سازمان منتسب نشده است."}</p>}
    {(page > 1 || data?.hasNextPage) && <nav aria-label="صفحه‌بندی اطلاعات">
      <button type="button" disabled={page === 1} onClick={() => setPage(value => value - 1)}>صفحهٔ قبل</button>
      <span> صفحهٔ {number.format(page)} </span>
      <button type="button" disabled={!data?.hasNextPage} onClick={() => setPage(value => value + 1)}>صفحهٔ بعد</button>
    </nav>}
  </>;
}

function PayoutDestination({ organizationId, projectId }: { organizationId: string; projectId: string }) {
  const [destination, setDestination] = useState<{ startupName: string; sheba: string | null }>();
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);

  async function reveal() {
    setBusy(true);
    setDestination(undefined);
    setMessage("");
    try {
      const session = await getValidSession();
      if (!session) throw new Error("session");
      const path = `/api/v1/organization-panel/${encodeURIComponent(organizationId)}/projects/${encodeURIComponent(projectId)}/payout-destination`;
      const response = await fetch(base + path, {
        cache: "no-store",
        headers: { Accept: "application/json", Authorization: `Bearer ${session.accessToken}` },
      });
      if (!response.ok) throw new Error("destination");
      setDestination(await response.json());
    } catch {
      setMessage("دریافت شبای مقصد برای این پروژه تأیید نشد.");
    } finally {
      setBusy(false);
    }
  }

  return <div>
    {!destination && <button type="button" disabled={busy} onClick={() => void reveal()}>
      {busy ? "در حال دریافت…" : "مشاهده شبای مقصد"}
    </button>}
    {destination && <>
      <p>استارتاپ: {destination.startupName}</p>
      {destination.sheba ? <>
        <p>شبای ثبت‌شده: <bdi dir="ltr">{destination.sheba}</bdi></p>
        <p>مالکیت حساب بانکی را پیش از واریز بررسی کنید.</p>
      </> : <p>استارتاپ هنوز شماره شبا ثبت نکرده است.</p>}
      <button type="button" onClick={() => setDestination(undefined)}>بستن اطلاعات مقصد</button>
    </>}
    {message && <p role="alert">{message}</p>}
  </div>;
}

function PayoutEvidenceForm({ organizationId, projectId }: { organizationId: string; projectId: string }) {
  const [isAdvance, setIsAdvance] = useState(false);
  const [evidenceId, setEvidenceId] = useState("");
  const [advanceAuditId, setAdvanceAuditId] = useState("");
  const [stage, setStage] = useState("");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const guidPattern = "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    setBusy(true);
    setMessage("");
    try {
      const session = await getValidSession();
      if (!session) {
        setMessage("برای ثبت پرداخت دوباره وارد ماه شوید.");
        return;
      }
      const path = `/api/v1/organization-panel/${encodeURIComponent(organizationId)}/projects/${encodeURIComponent(projectId)}/payouts`;
      const response = await fetch(base + path, {
        method: "POST",
        cache: "no-store",
        headers: { "Content-Type": "application/json", Authorization: `Bearer ${session.accessToken}` },
        body: JSON.stringify({
          evidenceId, commandId: crypto.randomUUID(),
          advanceAuditId: isAdvance ? advanceAuditId : null,
          stageSequence: stage ? Number(stage) : null,
        }),
      });
      if (response.ok) {
        setEvidenceId("");
        setMessage("پرداخت در سوابق سازمان ثبت شد.");
      } else if (response.status === 503) setMessage("منبع شواهد بانکی در دسترس نیست.");
      else if (response.status === 403) setMessage("اختیار ثبت پرداخت برای این سازمان تأیید نشد.");
      else setMessage("پرداخت ثبت نشد. شناسه مدرک، مجوز و مرحله را بررسی کنید.");
    } catch {
      setMessage("ارتباط برقرار نشد. وضعیت پرداخت را در سوابق سازمان بررسی کنید.");
    } finally {
      setBusy(false);
    }
  }

  return <details>
    <summary>ثبت پرداخت انجام‌شده</summary>
    <form onSubmit={submit}>
      <label>نوع پرداخت
        <select value={isAdvance ? "advance" : "stage"} onChange={event => {
          setIsAdvance(event.target.value === "advance");
          setStage("");
        }}>
          <option value="stage">پرداخت مرحله‌ای</option>
          <option value="advance">پیش‌پرداخت</option>
        </select>
      </label>
      <label>شناسه مدرک بانکی
        <input dir="ltr" required pattern={guidPattern} value={evidenceId} onChange={event => setEvidenceId(event.target.value)} />
      </label>
      {isAdvance && <label>شناسه مجوز پیش‌پرداخت
        <input dir="ltr" required pattern={guidPattern} value={advanceAuditId} onChange={event => setAdvanceAuditId(event.target.value)} />
      </label>}
      <label>{isAdvance ? "شماره مرحله، در صورت قید در مجوز" : "شماره مرحله"}
        <input type="number" min={1} max={2147483647} required={!isAdvance} value={stage} onChange={event => setStage(event.target.value)} />
      </label>
      <button type="submit" disabled={busy}>{busy ? "در حال بررسی…" : "ثبت پرداخت"}</button>
      {message && <p role="status">{message}</p>}
    </form>
  </details>;
}

function ResidualReconciliation({ organizationId, projectId, onComplete }: {
  organizationId: string; projectId: string; onComplete: () => void;
}) {
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");

  async function reconcile() {
    if (busy) return;
    setBusy(true);
    setMessage("");
    try {
      const session = await getValidSession();
      if (!session) {
        setMessage("برای ثبت تطبیق دوباره وارد ماه شوید.");
        return;
      }
      const path = `/api/v1/organization-panel/${encodeURIComponent(organizationId)}/stopped-projects/${encodeURIComponent(projectId)}/reconcile`;
      const response = await fetch(base + path, {
        method: "POST",
        cache: "no-store",
        headers: { "Content-Type": "application/json", Authorization: `Bearer ${session.accessToken}` },
        body: JSON.stringify({ commandId: crypto.randomUUID() }),
      });
      if (response.ok) onComplete();
      else if (response.status === 503) setMessage("منبع شواهد مالی در دسترس نیست.");
      else if (response.status === 403) setMessage("اختیار ثبت تطبیق تأیید نشد.");
      else setMessage("سابقه مالی یا شواهد مانده هنوز برای تطبیق آماده نیست.");
    } catch {
      setMessage("ارتباط برقرار نشد. وضعیت تطبیق را دوباره بررسی کنید.");
    } finally {
      setBusy(false);
    }
  }

  return <div>
    <button type="button" disabled={busy} onClick={() => void reconcile()}>
      {busy ? "در حال بررسی…" : "تطبیق و ثبت مانده"}
    </button>
    {message && <p role="status">{message}</p>}
  </div>;
}

function DispositionForm({ organizationId, projectId, options, onComplete }: {
  organizationId: string; projectId: string; options: DispositionOption[]; onComplete: () => void;
}) {
  const [instruction, setInstruction] = useState("");
  const [evidenceId, setEvidenceId] = useState("");
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const selected = options.find(option => option.instructionAuditId === instruction);
    if (!selected || busy) return;
    setBusy(true);
    setMessage("");
    try {
      const session = await getValidSession();
      if (!session) {
        setMessage("برای ثبت دوباره وارد ماه شوید.");
        return;
      }
      const path = `/api/v1/organization-panel/${encodeURIComponent(organizationId)}/stopped-projects/${encodeURIComponent(projectId)}/dispositions`;
      const { amountRial: _amount, ...identifiers } = selected;
      const response = await fetch(base + path, {
        method: "POST",
        cache: "no-store",
        headers: { "Content-Type": "application/json", Authorization: `Bearer ${session.accessToken}` },
        body: JSON.stringify({ ...identifiers, evidenceId, commandId: crypto.randomUUID() }),
      });
      if (response.ok) onComplete();
      else if (response.status === 503) setMessage("منبع شواهد بانکی در دسترس نیست.");
      else if (response.status === 403) setMessage("اختیار ثبت عملیات تأیید نشد.");
      else setMessage("ثبت انجام نشد. دستور مالی و مدرک بانکی را بررسی کنید.");
    } catch {
      setMessage("نتیجه ثبت مشخص نیست. ابتدا وضعیت پروژه را دوباره بررسی کنید.");
    } finally {
      setBusy(false);
    }
  }

  return <details>
    <summary>ثبت استرداد یا انتقال انجام‌شده</summary>
    <form onSubmit={submit}>
      <label>دستور مالی ثبت‌شده
        <select required value={instruction} onChange={event => setInstruction(event.target.value)}>
          <option value="">انتخاب کنید</option>
          {options.map(option => <option key={option.instructionAuditId} value={option.instructionAuditId}>
            {option.destinationProjectId ? "انتقال" : "استرداد"} · {number.format(BigInt(option.amountRial))} ریال · {option.instructionAuditId}
          </option>)}
        </select>
      </label>
      <label>شناسه مدرک بانکی
        <input dir="ltr" required value={evidenceId} onChange={event => setEvidenceId(event.target.value)}
          pattern="[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}" />
      </label>
      <button type="submit" disabled={busy}>{busy ? "در حال بررسی…" : "ثبت عملیات انجام‌شده"}</button>
      {message && <p role="status">{message}</p>}
    </form>
  </details>;
}

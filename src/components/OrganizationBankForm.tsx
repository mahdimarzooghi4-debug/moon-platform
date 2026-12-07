import { PersianDatePicker } from "./PersianDatePicker";
import { useState, type FormEvent } from "react";
import { getValidSession } from "../auth/oidc";

const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const codes: Record<string, string> = {
  bank_transaction_already_recorded: "این تراکنش بانکی قبلاً ثبت شده است.",
  receipt_command_already_recorded: "این ثبت قبلاً انجام شده است.",
  command_already_recorded: "این ثبت قبلاً انجام شده است.",
  receipt_evidence_unverified: "مدرک بانکی یا حساب رسمی در تاریخ دریافت قابل تأیید نبود.",
  payment_evidence_unverified: "مدرک بانکی یا حساب رسمی در تاریخ پرداخت قابل تأیید نبود.",
  stage_payment_capacity_exceeded: "مبلغ و کسر پیش‌پرداخت با ماندهٔ مصوب مرحله سازگار نیست.",
  stage_payment_terms_changed: "شرایط پرداخت واردشده با پرداخت‌های قبلی این مرحله سازگار نیست.",
  stage_release_request_required: "درخواست معتبر آزادسازی برای این گزارش یافت نشد.",
  payment_before_authorization: "تاریخ پرداخت باید پس از تأیید و مجوز مربوط باشد.",
  receipt_baseline_changed: "مشخصات پروژه یا سازمان تغییر کرده است. صفحه را به‌روزرسانی کنید.",
};

function asciiDigits(text: string) {
  return text.replace(/[۰-۹٠-٩]/g, digit => String(digit.charCodeAt(0) - (digit >= "۰" ? 0x06f0 : 0x0660)));
}

export function OrganizationBankForm({ organizationId, projectId, reportId, onSaved }: {
  organizationId: string; projectId: string; reportId?: string; onSaved: () => void;
}) {
  const [kind, setKind] = useState("INDIVIDUAL");
  const [occurredDay,setOccurredDay]=useState("");
  const [companyQuery, setCompanyQuery] = useState("");
  const [companies, setCompanies] = useState<{ id: string; name: string }[]>([]);
  const [companyId, setCompanyId] = useState("");
  const [companyMessage, setCompanyMessage] = useState("");
  const [searching, setSearching] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const [commandId, setCommandId] = useState(() => crypto.randomUUID());
  const workspace = base + `/api/v1/organization-panel/${encodeURIComponent(organizationId)}/workspace`;
  const project = workspace + `/projects/${encodeURIComponent(projectId)}`;

  async function findCompany() {
    setCompanyId("");
    setSearching(true);
    setCompanyMessage("");
    setCompanies([]);
    try {
      const session = await getValidSession();
      if (!session) throw new Error();
      const response = await fetch(workspace + "/receipt-companies?search=" + encodeURIComponent(companyQuery.trim()), {
        headers: { Authorization: `Bearer ${session.accessToken}` }, cache: "no-store",
      });
      if (!response.ok) throw new Error();
      const rows = await response.json() as { id: string; name: string }[];
      setCompanies(rows);
      if (rows.length === 0) setCompanyMessage("شرکت فعالی با این نام پیدا نشد.");
    } catch {
      setCompanyMessage("جست‌وجوی شرکت انجام نشد.");
    } finally { setSearching(false); }
  }

  async function register(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy) return;
    const form = event.currentTarget;
    const data = new FormData(form);
    const time = String(data.get("occurredAtTime") ?? "");
    const occurred = new Date(occurredDay && /^\d{2}:\d{2}$/.test(time) ? occurredDay + "T" + time : NaN);
    const amount = asciiDigits(String(data.get("amount"))).trim();
    const offset = asciiDigits(String(data.get("offset") ?? "0")).trim();
    if (!/^\d+$/.test(amount) || !Number.isSafeInteger(Number(amount)) || Number(amount) <= 0
        || !/^\d+$/.test(offset) || !Number.isSafeInteger(Number(offset))
        || !Number.isFinite(occurred.valueOf()) || (!reportId && kind === "COMPANY" && !companyId)) {
      setMessage("مبلغ، تاریخ و طرف تراکنش را بررسی کنید.");
      return;
    }
    const evidence = {
      amountRial: Number(amount), occurredAtUtc: occurred.toISOString(),
      transactionReference: String(data.get("transactionReference")),
      source: String(data.get("source")), sourceReference: String(data.get("sourceReference")),
      statementMatched: data.has("statementMatched"),
    };
    setBusy(true);
    setMessage("");
    try {
      const session = await getValidSession();
      if (!session) throw new Error();
      const path = reportId ? `/release-requests/${encodeURIComponent(reportId)}/record-payment` : "/record-receipt";
      const body = reportId ? { commandId, evidence, stageOffsetRial: Number(offset) } : {
        commandId, evidence, contributorKind: kind, companyId: kind === "COMPANY" ? companyId : null,
        mobile: kind === "INDIVIDUAL" ? asciiDigits(String(data.get("mobile"))) : null,
      };
      const response = await fetch(project + path, {
        method: "POST", headers: { "Content-Type": "application/json", Authorization: `Bearer ${session.accessToken}` },
        body: JSON.stringify(body),
      });
      if (!response.ok) {
        const problem = await response.json().catch(() => null) as { code?: string } | null;
        setMessage(response.status === 403 ? "اختیار ثبت مالی تأیید نشد." :
          codes[problem?.code ?? ""] ?? "ثبت تراکنش انجام نشد. اطلاعات و شرایط پروژه را بررسی کنید.");
        return;
      }
      form.reset();
      setOccurredDay("");
      setCompanyId("");
      setCommandId(crypto.randomUUID());
      onSaved();
    } catch {
      setMessage("نتیجهٔ ثبت دریافت نشد. با همین اطلاعات دوباره تلاش کنید.");
    } finally { setBusy(false); }
  }

  return <details className="moon-organization-bank-entry">
    <summary>{reportId ? "ثبت پرداخت آزادسازی" : "ثبت دریافت مشارکت"}</summary>
    <form onSubmit={register}>
      {!reportId && <>
        <label>نوع مشارکت‌کننده<select value={kind} onChange={event => {
          setKind(event.target.value);
          setCompanyId("");
        }}>
          <option value="INDIVIDUAL">حقیقی</option><option value="COMPANY">شرکت</option>
        </select></label>
        {kind === "COMPANY" ? <>
          <label>نام شرکت<input value={companyQuery} onChange={event => {
            setCompanyQuery(event.target.value);
            setCompanyId("");
            setCompanies([]);
          }} maxLength={100} /></label>
          <button type="button" disabled={searching || companyQuery.trim().length < 2} onClick={() => void findCompany()}>
            جست‌وجوی شرکت
          </button>
          {companyMessage && <p role="status">{companyMessage}</p>}
          <label>شرکت مشارکت‌کننده<select required value={companyId} onChange={e => setCompanyId(e.target.value)}>
            <option value="">انتخاب شرکت</option>
            {companies.map(company => <option key={company.id} value={company.id}>{company.name}</option>)}
          </select></label>
        </> : <label>موبایل مشارکت‌کننده<input name="mobile" type="tel" dir="ltr" maxLength={15} required /></label>}
      </>}
      <label>مبلغ به ریال<input name="amount" inputMode="numeric" dir="ltr" maxLength={16} required /></label>
      <div className="moon-persian-field"><span>تاریخ بانکی (شمسی، به وقت دستگاه)</span><PersianDatePicker label="تاریخ بانکی" value={occurredDay} onChange={setOccurredDay} disabled={busy}/></div>
      <label>ساعت بانکی (به وقت دستگاه)<input name="occurredAtTime" type="time" required /></label>
      <label>شمارهٔ پیگیری تراکنش<input name="transactionReference" dir="ltr" maxLength={100} required /></label>
      <label>نوع مدرک بانکی<select name="source">
        <option value="statement">صورتحساب رسمی بانک</option><option value="confirmation">تأییدیهٔ رسمی بانک</option>
      </select></label>
      <label>مرجع مدرک بانکی<input name="sourceReference" maxLength={120} required /></label>
      {reportId && <label>پیش‌پرداخت قابل کسر طبق توافق، به ریال
        <input name="offset" inputMode="numeric" dir="ltr" defaultValue="0" maxLength={16} required />
      </label>}
      <label className="moon-organization-bank-confirm">
        <input type="checkbox" name="statementMatched" required />
        مشخصات تراکنش و طرف حساب را با مدرک رسمی بانک تطبیق دادم.
      </label>
      <button type="submit" disabled={busy}>{busy ? "در حال ثبت…" : "ثبت در سوابق مالی"}</button>
      {message && <p role="alert">{message}</p>}
    </form>
  </details>;
}

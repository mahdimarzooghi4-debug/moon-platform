import {companyAccessMessage} from "../company-panel/company-access";
import { useEffect, useRef, useState, type FormEvent } from "react";
import { Link, useParams } from "react-router-dom";
import { getValidSession } from "../../auth/oidc";
import { getCurrentIdentity } from "../../auth/api";
import { requireCompanyContext } from "../company-panel/read-model";
import { CompanySidebar } from "../company-panel/components/CompanySidebar";
import "../company-panel/index.css";
import "../company-panel/workspace-live.css";
import "./tax-certificates.css";

type Certificate = {
  receiptId: string; companyName: string; nationalIdentifier: string; organizationName: string;
  projectTitle: string; amountRial: string; requestedAtUtc: string; letterNumber?: string;
  issuedAtUtc?: string; receiptUnderCorrection: boolean;
  document?: {taxOffice:string;taxOfficeCode:string;receivedAtUtc:string;signerName:string;signerTitle:string;signatureRevision:string;signatureDigest:string;signaturePngBase64:string;templateVersion:string};
};

type Receipt = { receiptId: string; projectTitle: string; organizationName: string; amountRial: string; receivedAtUtc: string; correctionStatus: string };
type ReceiptPage = { items: Receipt[]; hasNextPage: boolean };
type OrganizationQueue = { items: Certificate[]; canIssue: boolean; automaticNumbering?: boolean; automaticNumberingReady?: boolean; signatureApproved?: boolean };
const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const companyPath = "/api/v1/company-panel/certificates";
const panelRoot = "/panel/company/certificates";
const numbers = new Intl.NumberFormat("fa-IR");
const dates = new Intl.DateTimeFormat("fa-IR", { dateStyle: "medium", timeZone: "Asia/Tehran" });
const money = (amount: string) => numbers.format(BigInt(amount)) + " ریال";
const date = (value: string) => dates.format(new Date(value));

const messages: Record<string, string> = {
  certificate_issuer_unavailable: "صدور گواهی برای سازمان دریافت‌کنندهٔ این مشارکت فعال نیست.",
  certificate_receipt_under_correction: "این رسید در چرخهٔ اصلاح مالی است.",
  certificate_receipt_incomplete: "اطلاعات هویتی شرکت یا رسید برای درخواست گواهی کامل نیست.",
  certificate_already_issued: "برای این رسید پیش‌تر گواهی صادر شده است.",
  certificate_letter_in_use: "این شمارهٔ نامه قبلاً برای گواهی دیگری ثبت شده است.",
  invalid_official_letter_number: "شمارهٔ نامهٔ رسمی را بررسی کنید.",
  automatic_letter_number_required: "شمارهٔ نامه در سامانه تولید می‌شود.",
  certificate_numbering_unavailable: "شماره‌گذاری مجاز نامه هنوز پیکربندی نشده است.",
  certificate_signature_not_approved: "امضای مجاز مسئول تأیید نشده است.",
  certificate_tax_office_missing: "نام و کد اداره مالیاتی در پرونده شرکت کامل نیست.",
  certificate_document_unverified: "اصالت اطلاعات نسخه صادرشده تأیید نشد."
};

async function call(path: string, signal?: AbortSignal, data?: object) {
  const session = await getValidSession();
  if (!session) throw new Error("نشست کاربری در دسترس نیست.");
  const response = await fetch(base + path, {
    method: data ? "POST" : "GET", signal, cache: "no-store",
    headers: { Authorization: `Bearer ${session.accessToken}`, ...(data ? { "Content-Type": "application/json" } : {}) },
    ...(data ? { body: JSON.stringify(data) } : {}),
  });
  if (!response.ok) {
    const problem = await response.json().catch(() => null) as { code?: string } | null;
    throw new Error(response.status === 403 ? (path.startsWith("/api/v1/company-panel/") ? await companyAccessMessage("دسترسی به این عملیات تأیید نشد.",signal) : "دسترسی به این عملیات تأیید نشد.") :
      messages[problem?.code ?? ""] ?? "دریافت یا ثبت اطلاعات گواهی انجام نشد.");
  }
  return response;
}

function isIssued(row: Certificate) {
  return Boolean(row.issuedAtUtc && row.letterNumber && !row.receiptUnderCorrection);
}

function status(row: Certificate) {
  return row.receiptUnderCorrection ? "نیازمند بررسی مالی" : isIssued(row) ? "صادرشده" : "در انتظار بررسی و صدور امداد";
}

function digits(value:string) { return value.replace(/[0-9]/g, digit => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)]); }
function amountWords(value:string):string {
  const ones=["","یک","دو","سه","چهار","پنج","شش","هفت","هشت","نه"];
  const teens=["ده","یازده","دوازده","سیزده","چهارده","پانزده","شانزده","هفده","هجده","نوزده"];
  const tens=["","","بیست","سی","چهل","پنجاه","شصت","هفتاد","هشتاد","نود"];
  const hundreds=["","صد","دویست","سیصد","چهارصد","پانصد","ششصد","هفتصد","هشتصد","نهصد"];
  const scales=["","هزار","میلیون","میلیارد","تریلیون","کوادریلیون","کوینتیلیون"];
  let n=BigInt(value); if(n===0n)return "صفر";
  const parts:string[]=[];let i=0;
  while(n>0n){const v=Number(n%1000n),r=v%100;if(v){const group=[hundreds[Math.floor(v/100)],r>=10&&r<20?teens[r-10]:[tens[Math.floor(r/10)],ones[r%10]].filter(Boolean).join(" و ")].filter(Boolean).join(" و ");parts.unshift(group+(scales[i]?" "+scales[i]:""));}n/=1000n;i++;}
  return parts.join(" و ");
}
function CertificateLetter({ certificate }: { certificate: Certificate }) {
  const d=certificate.document;
  return <article className="mah-tax-letter" dir="rtl" aria-label="نامه گواهی مالیاتی">
    <header>
      <div className="mah-tax-letter-organization"><img src="/assets/company-panel/emdad-logo-official.png" alt="نشان رنگی کمیته امداد" /><p>{certificate.organizationName}</p></div>
      <div className="mah-tax-letter-heading"><p>بسمه تعالی</p><h2>گواهی مالیاتی</h2></div>
      <dl><dt>شماره:</dt><dd><bdi>{digits(certificate.letterNumber!)}</bdi></dd>
        <dt>تاریخ:</dt><dd>{date(certificate.issuedAtUtc!)}</dd></dl>
    </header>
    {d ? <>
      <div className="mah-tax-letter-body">
        <p className="mah-tax-letter-subject">مدیریت محترم اداره امور مالیاتی {d.taxOffice} (کد {digits(d.taxOfficeCode)})</p>
        <p className="mah-tax-letter-subject">موضوع: تأییدیه مشارکت مالی شرکت {certificate.companyName}</p>
        <p>سلام علیکم</p>
        <p>پس از حمد خدا و صلوات بر محمد و آل محمد (ص)، احتراماً، در ارتباط با ماده ۱۷۲ قانون مالیات‌های مستقیم، به استحضار می‌رساند شرکت <strong>{certificate.companyName}</strong> به شناسه ملی <bdi>{digits(certificate.nationalIdentifier)}</bdi>، مبلغ <strong>{money(certificate.amountRial)}</strong>، معادل {amountWords(certificate.amountRial)} ریال، در تاریخ {date(d.receivedAtUtc)}، در راستای ایفای مسئولیت اجتماعی و حمایت از اجرای پروژه «{certificate.projectTitle}» از طریق سامانه ماه، به {certificate.organizationName} پرداخت نموده است.</p>
        <p>بدین‌وسیله دریافت مبلغ مذکور بر اساس سوابق مالی تأییدشده مورد تأیید قرار گرفته و این گواهی جهت بررسی و بهره‌مندی از مزایای قانونی ماده یادشده، در صورت احراز شرایط قانونی، صادر می‌گردد.</p>
      </div>
      <div className="mah-tax-letter-signature"><p>با احترام</p><strong>{d.signerName}</strong><p>{d.signerTitle}</p><img className="mah-tax-signature-image" src={"data:image/png;base64,"+d.signaturePngBase64} alt="تصویر امضای تأییدشده مسئول صادرکننده" draggable={false}/></div>
      <div className="mah-tax-letter-copy"><strong>رونوشت:</strong><p>شرکت {certificate.companyName}، جهت استحضار و پیگیری امور مالیاتی.</p></div>
    </> : <div className="mah-tax-letter-body"><p>گواهی تاریخی — نسخه پیشین بدون تصویر امضای ثبت‌شده در ماه.</p><p>شرکت {certificate.companyName}، شناسه ملی {digits(certificate.nationalIdentifier)}، پروژه {certificate.projectTitle}، مبلغ {money(certificate.amountRial)}.</p><p>این نسخه نباید به عنوان گواهی دارای امضای تأییدشده جدید تلقی شود.</p></div>}
    <footer>سامانه ماه — سابقهٔ صدور گواهی مالیاتی</footer>
  </article>;
}

export default function CompanyTaxCertificates() {
  const { certificateId } = useParams();
  return <CompanyCertificateWorkspace key={certificateId ?? "list"} certificateId={certificateId} />;
}

function CompanyCertificateWorkspace({ certificateId }: { certificateId?: string }) {
  const [companyName, setCompanyName] = useState<string>();
  const [rows, setRows] = useState<Certificate[] | null>(null);
  const [receipts, setReceipts] = useState<ReceiptPage | null>(null);
  const [notice, setNotice] = useState("");
  const [error, setError] = useState("");
  const [page, setPage] = useState(1);
  const [revision, setRevision] = useState(0);
  const [busy, setBusy] = useState("");
  const printController = useRef<AbortController | null>(null);
  useEffect(() => () => printController.current?.abort(), []);
  function invalidate() {
    setRows(null);
    setReceipts(null);
    setError("");
  }
  function refresh() {
    invalidate();
    setRevision(value => value + 1);
  }
  function changePage(next: number) {
    invalidate();
    setPage(next);
  }
  useEffect(() => {
    const controller = new AbortController();
    setError("");
    void (async () => {
      const session = await getValidSession();
      if (!session) throw new Error("نشست کاربری در دسترس نیست.");
      const identity = requireCompanyContext(await getCurrentIdentity(session));
      if (controller.signal.aborted) return;
      setCompanyName(identity.organizationName);
      const result = await call(certificateId ? companyPath + "/" + encodeURIComponent(certificateId) : companyPath, controller.signal);
      const certificates = certificateId ? [await result.json() as Certificate] : await result.json() as Certificate[];
      if(certificateId && certificates[0].receiptId!==certificateId)throw Error("نسخه گواهی مطابقت ندارد.");
      const receiptPage = certificateId ? null : await (await call(`/api/v1/company-panel/receipts?page=${page}`, controller.signal)).json() as ReceiptPage;
      if (!controller.signal.aborted) {
        setRows(certificates);
        setReceipts(receiptPage);
      }
    })().catch((cause: Error) => {
      if (!controller.signal.aborted) {
        setRows(null); setReceipts(null); setCompanyName(undefined);
        setError(cause.message);
      }
    });
    return () => controller.abort();
  }, [page, revision, certificateId]);

  async function submit(receiptId: string) {
    setBusy(receiptId);
    setNotice("");
    try {
      await call(companyPath, undefined, { receiptId });
      setNotice("درخواست گواهی ثبت شد؛ وضعیت آن را در همین بخش پیگیری کنید.");
    } catch (cause) {
      setNotice((cause as Error).message);
    } finally { refresh(); setBusy(""); }
  }

  async function printCertificate(displayed: Certificate) {
    const controller = new AbortController();
    printController.current?.abort();
    printController.current = controller;
    setBusy("print");
    setNotice("");
    try {
      const result = await call(companyPath + "/" + encodeURIComponent(displayed.receiptId), controller.signal);
      const latest = await result.json() as Certificate;
      if (controller.signal.aborted) return;
      if (!latest || !isIssued(latest) || JSON.stringify(latest) !== JSON.stringify(displayed)) {
        setNotice("وضعیت گواهی تغییر کرده است؛ اطلاعات به‌روز را بررسی کنید.");
        refresh();
        return;
      }
      await document.fonts.ready;
      await Promise.all(Array.from(document.querySelectorAll<HTMLImageElement>(".mah-tax-letter img"), img=>img.decode()));
      if (!controller.signal.aborted) window.print();
    } catch (cause) {
      if (!controller.signal.aborted) {
        invalidate();
        setError((cause as Error).message);
      }
    } finally { if (!controller.signal.aborted) setBusy(""); }
  }

  const certificate = rows?.find(row => row.receiptId === certificateId);
  const existing = new Map(rows?.map(row => [row.receiptId,row]));
  return <div className="company-panel-shell company-live-shell mah-tax-workspace">
    <main className="company-dashboard company-live-main" dir="rtl">
      <header className="company-live-header mah-tax-hide-print"><div><span className="company-live-eyebrow">پنل شرکت‌ها</span><h1>گواهی مالیاتی</h1><p>{companyName ?? "پیگیری درخواست و دریافت گواهی"}</p></div>
        <div>{certificateId && <Link to={panelRoot}>بازگشت به فهرست</Link>} <button type="button" disabled={!!busy} onClick={refresh}>به‌روزرسانی</button></div>
      </header>
      {certificateId && error && <section className="company-live-card mah-tax-hide-print"><p role="alert">{error}</p><p>تا زمان تأیید دسترسی، اطلاعات پرداخت و گواهی قابل نمایش نیست. اگر خطا ادامه دارد، وضعیت حساب شرکت را با مدیر ماه بررسی کنید.</p><button type="button" disabled={!!busy} onClick={refresh}>تلاش مجدد</button></section>}
      {notice && <p role="status" className="mah-tax-hide-print">{notice}</p>}
      {certificateId ? (error ? null : rows === null ? <p role="status">در حال دریافت گواهی‌ها…</p> : certificate ? <section className="company-live-card">
          {isIssued(certificate)
            ? <><CertificateLetter certificate={certificate} />
              <button type="button" className="mah-tax-hide-print" disabled={!!busy} onClick={() => void printCertificate(certificate)}>چاپ / ذخیره گواهی به صورت PDF</button></>
            : <p>{certificate.projectTitle} · {status(certificate)}</p>}
        </section> : !error && <p>گواهی برای این مشارکت یافت نشد.</p>
      ) : <>
        <section className="company-live-card mah-tax-hide-print">
          <h2>گواهی مالیاتی پرداخت‌های شرکت</h2>
          <p>برای هر پرداخت تطبیق‌شده یک درخواست مستقل ثبت کنید. پس از بررسی و صدور توسط کاربر مجاز امداد، گواهی همان پرداخت از این جدول قابل دریافت است.</p>
          <div className="mah-tax-table company-payment-table-wrap"><table aria-label="گواهی مالیاتی پرداخت‌ها"><thead><tr>
            <th scope="col">پروژه</th><th scope="col">سازمان دریافت‌کننده</th><th scope="col">مبلغ ثبت اولیه</th><th scope="col">تاریخ دریافت</th><th scope="col">تاریخ درخواست</th><th scope="col">وضعیت گواهی</th><th scope="col">شماره نامه</th><th scope="col">عملیات</th>
          </tr></thead><tbody>
            {error ? <tr><td className="company-payment-empty" colSpan={8}><div role="alert"><p>{error}</p><p>تا زمان تأیید دسترسی، اطلاعات پرداخت و گواهی قابل نمایش نیست. خطای دسترسی به معنی نبود پرداخت نیست.</p><button type="button" disabled={!!busy} onClick={refresh}>تلاش مجدد</button></div></td></tr> : rows === null || receipts === null ? <tr><td className="company-payment-empty" colSpan={8}><p role="status">در حال دریافت گواهی‌ها…</p></td></tr> : !receipts.items.length ? <tr><td className="company-payment-empty" colSpan={8}>هنوز پرداخت تطبیق‌شده‌ای برای شرکت ثبت نشده است.</td></tr> : null}
            {!error && rows !== null && receipts?.items.map(receipt => {
              const row=existing.get(receipt.receiptId);
              const blocked=receipt.correctionStatus!=="none"||row?.receiptUnderCorrection===true;
              const issued=!!row&&!blocked&&isIssued(row);
              return <tr key={receipt.receiptId}>
                <td>{receipt.projectTitle}</td><td>{receipt.organizationName}</td><td>{money(receipt.amountRial)}</td><td>{date(receipt.receivedAtUtc)}</td>
                <td>{row?date(row.requestedAtUtc):"—"}</td><td><span className={"company-payment-status "+(issued?"is-recorded":blocked||row?"is-review":"")}>{blocked?"نیازمند بررسی مالی":row?status(row):"درخواست نشده"}</span></td>
                <td>{issued?<bdi>{row?.letterNumber}</bdi>:"—"}</td>
                <td>{blocked?"—":row?<Link className="company-payment-detail" to={panelRoot+"/"+receipt.receiptId}>{issued?"دریافت گواهی":"مشاهده درخواست"}</Link>:<button type="button" disabled={!!busy} onClick={()=>void submit(receipt.receiptId)}>درخواست گواهی</button>}</td>
              </tr>;
            })}
          </tbody></table></div>
          {!error && rows !== null && receipts !== null && (page > 1 || receipts.hasNextPage) && <nav aria-label="صفحه‌بندی رسیدها">
            <button type="button" disabled={page === 1 || !!busy} onClick={() => changePage(page - 1)}>صفحهٔ قبل</button>
            <button type="button" disabled={!receipts?.hasNextPage || !!busy} onClick={() => changePage(page + 1)}>صفحهٔ بعد</button>
          </nav>}
        </section>
      </>}
    </main>
    <CompanySidebar active="certificates" companyName={companyName} />
  </div>;
}

export function OrganizationTaxCertificates({ organizationId }: { organizationId: string }) {
  const path = `/api/v1/organization-panel/${encodeURIComponent(organizationId)}/workspace/certificates`;
  const [queue, setQueue] = useState<OrganizationQueue | null>(null);
  const [error, setError] = useState("");
  const [revision, setRevision] = useState(0);
  const [notice, setNotice] = useState("");
  const [busy, setBusy] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    setError("");
    void call(path, controller.signal).then(result => result.json())
      .then(data => { if (!controller.signal.aborted) setQueue(data); })
      .catch(cause => { if (!controller.signal.aborted) { setQueue(null); setError(cause.message); } });
    return () => controller.abort();
  }, [path, revision]);

  async function issue(event: FormEvent<HTMLFormElement>, receiptId: string) {
    event.preventDefault();
    if (busy || !queue?.canIssue || queue.signatureApproved === false || (queue.automaticNumbering && !queue.automaticNumberingReady)) return;
    const letterNumber = String(new FormData(event.currentTarget).get("letterNumber") ?? "");
    setBusy(receiptId);
    setNotice("");
    try {
      await call(path + "/" + encodeURIComponent(receiptId) + "/issue", undefined, queue.automaticNumbering ? {} : { letterNumber });
      setNotice("گواهی صادر شد و در پنل شرکت قرار گرفت.");
    } catch (cause) {
      setNotice((cause as Error).message);
    } finally { setQueue(null); setRevision(value => value + 1); setBusy(""); }
  }

  return <>
    {notice && <p role="status">{notice}</p>}
    {error && <p role="alert">{error}</p>}
    <button type="button" disabled={!!busy} onClick={() => { setQueue(null); setError(""); setRevision(value => value + 1); }}>به‌روزرسانی درخواست‌ها</button>
    {queue && !queue.canIssue && <p>صدور گواهی با حساب صادرکنندهٔ مجاز امداد انجام می‌شود.</p>}
    {queue?.canIssue && queue.signatureApproved === false && <p role="alert">امضای مجاز مسئول هنوز تأیید نشده است.</p>}
    {queue?.canIssue && queue.automaticNumbering && !queue.automaticNumberingReady && <p role="alert">شماره‌گذاری مجاز نامه هنوز پیکربندی نشده است.</p>}
    <div className="mah-tax-table"><table className="moon-organization-table">
      <thead><tr><th>شرکت</th><th>پروژه</th><th>مبلغ مشارکت</th><th>تاریخ درخواست</th><th>وضعیت</th><th>شمارهٔ نامه و صدور</th></tr></thead>
      <tbody>
        {!queue?.items.length && <tr><td colSpan={6}>{queue ? "درخواستی ثبت نشده است." : error || "در حال دریافت درخواست‌ها…"}</td></tr>}
        {queue?.items.map(row => <tr key={row.receiptId}>
          <td>{row.companyName}</td><td>{row.projectTitle}</td><td>{money(row.amountRial)}</td>
          <td>{date(row.requestedAtUtc)}</td><td>{status(row)}</td>
          <td>{row.issuedAtUtc ? <><bdi>{row.letterNumber}</bdi> · {date(row.issuedAtUtc)}</>
            : queue.canIssue && !row.receiptUnderCorrection ? (
              <form className="mah-tax-issue" onSubmit={event => void issue(event, row.receiptId)}>
                {queue.automaticNumbering ? <p>شمارهٔ نامه هنگام صدور در ماه تولید می‌شود.</p> : <label>شمارهٔ نامهٔ بیرونی<input name="letterNumber" maxLength={100} required /></label>}
                <button type="submit" disabled={!!busy || queue.signatureApproved === false || (queue.automaticNumbering === true && !queue.automaticNumberingReady)}>صدور گواهی</button>
              </form>
            ) : "—"}</td>
        </tr>)}
      </tbody>
    </table></div>
  </>;
}

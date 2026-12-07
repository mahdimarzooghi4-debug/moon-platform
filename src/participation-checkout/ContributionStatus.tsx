import { useEffect, useRef, useState, type FormEvent } from "react";
import { getValidSession } from "../auth/oidc";
import {getCurrentIdentity} from "../auth/api";
import {requireCompanyContext} from "../features/company-panel/read-model";
import {fetchContributionOptions,formatMoney,type PublicContributionOptions} from "../features/projects/public-api";
const apiBase = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");

const states:Record<string,string>={
 checkout_available:"امکان آغاز سفارش مشارکت فراهم است.",
 funding_closed:"مهلت یا چرخه جذب منابع پایان یافته است.",
 financial_history_unverified:"سابقه مالی برای تعیین ظرفیت قابل پرداخت تأیید نشده است.",
 observed_excess_requires_review:"دریافت مازاد نیازمند بررسی سازمان است.",
 official_account_unverified:"تأیید معتبر حساب رسمی سازمان در دسترس نیست.",
 recorded_capacity_insufficient:"مانده ثبت‌شده کمتر از حداقل مشارکت است.",
 payment_source_unavailable:"منبع معتبر پرداخت هنوز فعال نیست."
};
export function ContributionStatus({projectId,companyId}:{projectId:string;companyId?:string}){
 const [data,setData]=useState<PublicContributionOptions|null|undefined>(),[error,setError]=useState(false),[retry,setRetry]=useState(0);
 useEffect(()=>{const c=new AbortController();setData(undefined);setError(false);
  fetchContributionOptions(projectId,c.signal).then(v=>{if(!c.signal.aborted)setData(v)}).catch(()=>{if(!c.signal.aborted)setError(true)});
  return()=>c.abort();
 },[projectId,retry]);
 if(companyId)return <section aria-label="وضعیت مشارکت" className="mah-contribution-status company-contribution-status"><h3>وضعیت مشارکت مالی</h3><div className={"company-contribution-message "+(data?.canInitiate?"is-ready":"is-pending")}><span className="company-contribution-dot" aria-hidden="true"/><p role={error?"alert":"status"}>{error?"دریافت وضعیت مشارکت انجام نشد.":data===undefined?"در حال بررسی وضعیت…":data===null?"پروژه منتشرشده یافت نشد.":states[data.status]??"امکان پرداخت تأیید نشده است."}</p></div><dl className="company-contribution-facts">{[["هدف مصوب",data?.targetRial],["مانده ثبت‌شده",data?.recordedRemainingRial],["حداقل مبلغ",data?.minimumRial],["گام مبلغ",data?.incrementRial]].map(([label,amount])=><div key={label}><dt>{label}</dt><dd>{formatMoney(amount??null,"IRR")}</dd></div>)}</dl><p className="company-contribution-note">مانده ثبت‌شده، ظرفیت قطعی بانکی یا مجوز پرداخت نیست.</p>{!error&&data?.canInitiate?<ContributionOrderForm projectId={projectId} options={data} companyId={companyId}/>:<button className="company-contribution-primary" type="button" disabled>مشارکت در پروژه</button>}<button className="company-contribution-refresh" type="button" onClick={()=>{setData(undefined);setError(false);setRetry(x=>x+1)}}>بررسی مجدد</button></section>;
 return <section aria-label="وضعیت مشارکت" className="mah-contribution-status mah-public-contribution-status">
 <div className="mah-project-section-heading"><span>شفافیت مالی</span><h2>وضعیت مشارکت مالی</h2></div>
 {error?<p className="mah-financial-state is-unavailable" role="alert">دریافت وضعیت مشارکت انجام نشد.</p>:data===undefined?<p className="mah-financial-state" role="status">در حال بررسی وضعیت…</p>:data===null?<p className="mah-financial-state is-unavailable">پروژه منتشرشده یافت نشد.</p>:<>
 <p className={"mah-financial-state "+(data.canInitiate?"is-ready":"is-unavailable")} role="status"><span aria-hidden="true"/>{states[data.status]??"امکان پرداخت تأیید نشده است."}</p>
 <dl className="mah-financial-facts">{[["هدف مصوب",data.targetRial],["مانده بر اساس سوابق ثبت‌شده",data.recordedRemainingRial],["حداقل مبلغ",data.minimumRial],["گام مبلغ",data.incrementRial]].map(([label,amount])=><div key={label}><dt>{label}</dt><dd>{formatMoney(amount,"IRR")}</dd></div>)}</dl>
 <p className="mah-financial-note">مانده ثبت‌شده صرفاً اطلاعات داخلی ثبت‌شده است و ظرفیت قطعی بانکی یا مجوز پرداخت محسوب نمی‌شود.</p>
 {data.canInitiate && <ContributionOrderForm projectId={projectId} options={data} companyId={companyId} />}
 </>}<button className="mah-financial-refresh" type="button" onClick={()=>setRetry(x=>x+1)}>بررسی مجدد</button></section>

}

function ContributionOrderForm({ projectId, options, companyId }: { projectId: string; options: PublicContributionOptions; companyId?:string }) {
  const storageKey = companyId ? `moon-contribution-order:company:${companyId}:${projectId}` : `moon-contribution-order:${projectId}`;
  const [saved] = useState(() => {
    try {
      const value = JSON.parse(sessionStorage.getItem(storageKey) ?? "null");
      if (typeof value?.commandId === "string" && typeof value?.amountRial === "string"
        && /^\d{1,19}$/.test(value.amountRial) && BigInt(value.amountRial) % 10n === 0n)
        return value as { commandId: string; amountRial: string };
    } catch {
      // Checkout still works when browser storage is unavailable.
    }
    return null;
  });
  const [amount, setAmount] = useState(saved ? (BigInt(saved.amountRial) / 10n).toString() : "");
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const [retry, setRetry] = useState(saved !== null);
  const submitting = useRef(false);
  const order = useRef(saved);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (submitting.current) return;
    const normalized = amount.trim().replace(/[۰-۹٠-٩]/g, digit =>
      String(digit.charCodeAt(0) - (digit >= "۰" ? 0x06f0 : 0x0660)));
    if (!/^[0-9]{1,18}$/.test(normalized)) {
      setMessage("مبلغ را به تومان و به صورت عدد وارد کنید.");
      return;
    }
    const rial = BigInt(normalized) * 10n;
    if (!retry && (rial < BigInt(options.minimumRial) || rial % BigInt(options.incrementRial) !== 0n)) {
      setMessage("مبلغ باید با حداقل و گام مبلغ پروژه مطابقت داشته باشد.");
      return;
    }

    submitting.current = true;
    setBusy(true);
    setMessage("");
    try {
      const session = await getValidSession();
      if (!session) {
        setMessage("برای ادامه پرداخت، ابتدا با شماره موبایل وارد ماه شوید.");
        return;
      }
      if(companyId && requireCompanyContext(await getCurrentIdentity(session)).organizationId!==companyId){setMessage("هویت شرکت تغییر کرده است؛ صفحه را دوباره باز کنید.");return;}
      const request = retry && order.current ? order.current : { commandId: crypto.randomUUID(), amountRial: rial.toString() };
      order.current = request;
      try { sessionStorage.setItem(storageKey, JSON.stringify(request)); } catch { /* Keep the in-memory order. */ }
      const response = await fetch(`${apiBase}/api/v1/public/projects/${encodeURIComponent(projectId)}/contribution-checkout`, {
        cache: "no-store",
        method: "POST",
        headers: {
          Accept: "application/json",
          "Content-Type": "application/json",
          Authorization: `Bearer ${session.accessToken}`,
        },
        body: JSON.stringify(request),
      });
      if (response.status === 401 || response.status === 403) {
        setRetry(true);
        setMessage("برای ادامه پرداخت، ابتدا با شماره موبایل وارد ماه شوید.");
        return;
      }
      const result = await response.json() as { code?: string; redirectUri?: string };
      if (response.status === 200 && result.code === "checkout_ready" && result.redirectUri) {
        const redirect = new URL(result.redirectUri);
        if (redirect.protocol === "https:" && !redirect.username && !redirect.password) {
          window.location.assign(redirect.href);
          return;
        }
      }
      if (response.status === 202 && result.code === "gateway_order_pending") {
        setRetry(true);
        setMessage("سفارش در انتظار پاسخ درگاه است. پیگیری دوباره با همان شناسه انجام می‌شود.");
        return;
      }
      if (response.status === 400 || response.status === 409 || response.status === 503) {
        setMessage(states[result.code ?? ""] ?? "در حال حاضر امکان ادامه این سفارش فراهم نیست.");
        if (!retry && !result.code?.startsWith("gateway_")) {
          order.current = null;
          try { sessionStorage.removeItem(storageKey); } catch { /* Storage is optional. */ }
        }
        return;
      }
      setRetry(true);
      setMessage("وضعیت سفارش مشخص نیست. همین سفارش را دوباره پیگیری کنید.");
    } catch {
      setRetry(order.current !== null);
      setMessage("ارتباط برقرار نشد. دوباره تلاش کنید.");
    } finally {
      setBusy(false);
      submitting.current = false;
    }
  }

  return <form onSubmit={submit}>
    <label>
      مبلغ مشارکت (تومان)
      <input value={amount} onChange={event => setAmount(event.target.value)}
        inputMode="numeric" maxLength={18} readOnly={retry || busy} required />
    </label>
    <button className={companyId?"company-contribution-primary":undefined} type="submit" disabled={busy}>{busy ? "در حال بررسی…" : retry ? "پیگیری سفارش" : companyId?"مشارکت در پروژه":"ادامه و پرداخت"}</button>
    {message && <p role="status">{message}</p>}
  </form>;
}

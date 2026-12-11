import { useEffect, useRef, useState } from "react";
import { getCurrentIdentity, type CurrentIdentity } from "./api";
import { getValidSession } from "./oidc";

type Status = "login-required" | "loading" | "ready" | "submitting"
  | "linked" | "continued" | "linking-blocked" | "account-error" | "expired" | "conflict" | "request-error";

const LOGIN_URL = "/auth?returnTo=%2Fmehrad%2Fconfirm";
const LINK_URL = "/api/v1/integrations/mehrad/sso/link-existing";
const CONTINUE_URL = "/api/v1/integrations/mehrad/sso/continue-linked";
const PREVIEW_URL = "/api/v1/integrations/mehrad/sso/handoff-preview";

type ProviderPreview = { mehradSubject: string; expiresAtUtc: string; linkState: "matched" | "unlinked" | "conflict" | "linking_blocked" };

/** Existing-account linkage only. No Mehrad secrets or handoff proofs are read in JS. */
export default function MehradConfirmPage() {
  const submitting = useRef(false);
  const [identity, setIdentity] = useState<CurrentIdentity | null>(null);
  const [provider, setProvider] = useState<ProviderPreview | null>(null);
  const [agreed, setAgreed] = useState(false);
  const [status, setStatus] = useState<Status>("loading");

  useEffect(() => {
    let active = true;
    async function load() {
      try {
        const session = await getValidSession();
        if (!active) return;
        if (!session) { setStatus("login-required"); return; }
        // Never allow account linking without a verified, unconsumed Mehrad handoff.
        const response = await fetch(PREVIEW_URL, {
          method: "GET",
          credentials: "same-origin",
          cache: "no-store",
          headers: {
            Accept: "application/json",
            Authorization: "Bearer " + session.accessToken,
          },
        });
        if (!active) return;
        if (!response.ok) {
          setStatus(response.status === 401 || response.status === 403
            ? "account-error" : [400, 404, 410].includes(response.status)
              ? "expired" : "request-error");
          return;
        }
        const verified = (await response.json()) as ProviderPreview;
        if (!/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(verified.mehradSubject) ||
            !Number.isFinite(Date.parse(verified.expiresAtUtc)) ||
            Date.parse(verified.expiresAtUtc) <= Date.now()) {
          if (active) setStatus("expired");
          return;
        }

        if (!["matched", "unlinked", "conflict", "linking_blocked"].includes(verified.linkState)) { setStatus("request-error"); return; }
        const current = await getCurrentIdentity(session);
        if (!active) return;
        if (!current.isActive || !current.externalSubject || current.externalSubject !== session.subject) { setStatus("account-error"); return; }
        setProvider(verified);
        setIdentity(current);
        setStatus(verified.linkState === "conflict" ? "conflict"
          : verified.linkState === "linking_blocked" ? "linking-blocked" : "ready");
      } catch {
        if (active) setStatus("request-error");
      }
    }
    void load();
    return () => { active = false; };
  }, []);

  async function submit() {
    if (submitting.current || !identity?.isActive || !provider || status !== "ready") return;
    if (provider.linkState !== "matched" && (provider.linkState !== "unlinked" || !agreed)) return;
    const continuing = provider.linkState === "matched";
    if (Date.parse(provider.expiresAtUtc) <= Date.now()) { setStatus("expired"); return; }
    submitting.current = true;
    setStatus("submitting");
    try {
      const session = await getValidSession();
      if (!session || session.subject !== identity.externalSubject) { setStatus("account-error"); return; }
      // The API and web must share an HTTPS origin. Origin and proof are verified server-side.
      const response = await fetch(continuing ? CONTINUE_URL : LINK_URL, {
        method: "POST",
        credentials: "same-origin",
        cache: "no-store",
        headers: {
          Accept: "application/json",
          Authorization: "Bearer " + session.accessToken,
          "X-Moon-Mehrad-Confirm": continuing ? "continue-linked" : "link-account",
          "X-Moon-Mehrad-Subject": provider.mehradSubject,
          "X-Moon-Account-Subject": identity.externalSubject,
        },
      });
      if (response.ok) {
        const result = await response.json();
        setStatus(continuing ? (result.continued === true ? "continued" : "request-error")
          : (result.linked === true ? "linked" : "request-error"));
      }
      else if (response.status === 409) {
        const failure = await response.json().catch(() => null);
        setStatus(failure?.code === "handoff_changed" ? "expired"
          : failure?.code === "mehrad_linking_blocked" ? "linking-blocked" : "conflict");
      }
      else if (response.status === 400 || response.status === 404) setStatus("expired");
      else if (response.status === 401 || response.status === 403) setStatus("account-error");
      else setStatus("request-error");
    } catch {
      // A lost acknowledgment may have consumed the one-use proof; never auto-retry.
      setStatus("request-error");
    }
  }

  const messages: Record<Status, string> = {
    "login-required": "برای اتصال حساب موجود، ابتدا از مسیر مستقل ماه وارد شوید.",
    loading: "در حال بررسی حساب فعلی شما در ماه…",
    ready: "شناسه تأییدشده مهراد و حساب ماه را بررسی کنید؛ اتصال فقط با تأیید شما انجام می‌شود.",
    submitting: "در حال ثبت اتصال امن حساب‌ها…",
    linked: "اتصال حساب‌ها ثبت شد. ورود مستقل ماه همچنان در دسترس است.",
    "linking-blocked": "اتصال حساب جدید هنوز فعال نشده است. می‌توانید از مسیر مستقل ماه استفاده کنید.",
    continued: "حساب‌های شما قبلاً متصل بوده‌اند. می‌توانید با همان نشست معتبر ماه ادامه دهید.",
    "account-error": "حساب فعلی ماه شناسایی نشد یا فعال نیست. لطفاً دوباره وارد شوید.",
    expired: "درخواست اتصال منقضی یا استفاده‌شده است. لطفاً دوباره از مهراد آغاز کنید.",
    conflict: "یکی از این حساب‌ها به حساب دیگری متصل شده است. با پشتیبانی ماه تماس بگیرید.",
    "request-error": "نتیجه درخواست قطعی نیست. برای پیشگیری از ثبت تکراری، آن را خودکار تکرار نمی‌کنیم.",
  };

  const busy = status === "loading" || status === "submitting";
  return (
    <main dir="rtl" className="min-h-screen bg-[#f6f9fb] px-4 py-12 text-[#243247]"
      style={{ fontFamily: "'Vazirmatn', sans-serif" }}>
      <section className="mx-auto w-full max-w-lg rounded-2xl border border-[#dce7ef] bg-white p-4 sm:p-7 shadow-sm"
        aria-labelledby="mehrad-confirm-title">
        <header className="mb-5 flex items-center justify-between gap-3">
          <span className="text-sm font-semibold text-[#217bc7]">سامانه ماه</span>
          <span className="rounded-full bg-[#eff6fc] px-3 py-1 text-xs text-[#315e88]">اتصال امن مهراد</span>
        </header>
        <h1 id="mehrad-confirm-title" className="mb-3 text-2xl font-bold">تأیید اتصال حساب</h1>
        <p className="mb-5 text-sm leading-7 text-[#546579]">
          ادامه با حساب از قبل متصل‌شده نیازمند نشست معتبر ماه است.
          اتصال جدید و ورود مستقیم مهراد هنوز برای استفاده واقعی فعال نشده‌اند.
        </p>
        {provider && (
          <div className="mb-5 rounded-xl border border-[#cde8db] bg-[#f3fcf8] p-4 text-sm leading-7">
            <p className="font-semibold">شناسه تأییدشده حساب مهراد</p>
            <p dir="ltr" className="break-all text-xs text-[#456e5a]">{provider.mehradSubject}</p>
            <p className="text-xs text-[#526d60]">این شناسه از توکن امضاشده مهراد آمده است؛ نام یا شماره همراه از روی آن حدس زده نشده است.</p>
          </div>
        )}
        {identity && (
          <div className="mb-5 rounded-xl border border-[#d7e5ef] bg-[#f8fbfe] p-4 text-sm leading-7">
            <p className="font-semibold">حساب شناسایی‌شده در ماه</p>
            <p>{identity.displayName?.trim() || "بدون نام نمایشی"}</p>
            <p dir="ltr" className="break-all text-xs text-[#64758a]">{identity.userId}</p>
          </div>
        )}
        <p role="status" aria-live="polite" className="mb-5 text-sm leading-7 text-[#43566b]">
          {status === "ready" && provider?.linkState === "matched"
            ? "حساب مهراد با حساب فعلی ماه مطابقت دارد. اتصال مجدد لازم نیست."
            : messages[status]}
        </p>
        {status === "ready" && provider?.linkState === "unlinked" && (
          <>
            <label className="mb-4 flex cursor-pointer items-start gap-3 text-sm leading-7">
              <input type="checkbox" checked={agreed} onChange={(e) => setAgreed(e.target.checked)}
                className="mt-2 h-4 w-4 shrink-0" />
              <span>تأیید می‌کنم این حساب ماه متعلق به من است و می‌خواهم آن را به حساب مهرادم متصل کنم.</span>
            </label>
            <button type="button" onClick={() => void submit()} disabled={!agreed}
              className="w-full rounded-xl bg-[#117ac2] px-4 py-3 font-semibold text-white disabled:cursor-not-allowed disabled:opacity-40">
              تأیید و اتصال حساب‌ها
            </button>
          </>
        )}
        {status === "ready" && provider?.linkState === "matched" && (
          <button type="button" onClick={() => void submit()}
            className="w-full rounded-xl bg-[#117ac2] px-4 py-3 font-semibold text-white">
            ادامه با حساب فعلی ماه
          </button>
        )}
        {(status === "login-required" || status === "account-error") && (
          <a href={LOGIN_URL} className="inline-block rounded-xl bg-[#117ac2] px-5 py-3 text-sm font-semibold text-white">
            ورود به حساب موجود ماه
          </a>
        )}
        {busy && <p className="text-xs text-[#64758a]">در حال بررسی؛ درخواست تکراری ارسال نمی‌شود.</p>}
        <div className="mt-6 border-t border-[#e8eef3] pt-5">
          <a href="/" className="text-sm font-semibold text-[#217bc7]">بازگشت به صفحه اصلی ماه</a>
        </div>
        <p className="mt-4 text-xs leading-6 text-[#718096]">
          ماه در این صفحه رمز یا کد ورود مهراد را درخواست نمی‌کند و اتصال حساب، نقش مدیریتی ایجاد نمی‌کند.
        </p>
      </section>
    </main>
  );
}

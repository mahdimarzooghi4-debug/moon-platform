import { useEffect, useRef, useState, type FormEvent } from "react";
import { getCurrentIdentity } from "../auth/api";
import { getValidSession, normalizeIranMobile, toPersianLoginDigits } from "../auth/oidc";
import "./internal-user-requests.css";

type Panel = "moon" | "aineh" | "organization";
type RequestState = keyof typeof stateLabels;
type UserRequest = { id: string; mobile: string; state: RequestState };
type RequestPage = { items: UserRequest[]; hasNextPage: boolean };

const apiBase = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const stateLabels = {
  defined: "در انتظار تأیید مدیر",
  approved_pending_provisioning: "تأیید شده، در انتظار ساخت حساب",
  creation_unconfirmed: "نتیجه ساخت حساب نامشخص است",
  disabled_account_pending_verification: "در انتظار بررسی حساب غیرفعال",
  disabled_account_verified: "آماده فعال‌سازی",
  activation_pending: "در انتظار تکمیل فعال‌سازی",
  active: "فعال",
} as const;

class RequestError extends Error {
  constructor(public readonly status: number) { super(String(status)); }
}

async function request<T>(path: string, signal?: AbortSignal, body?: object): Promise<T> {
  const session = await getValidSession();
  if (!session) throw new RequestError(401);
  const response = await fetch(apiBase + path, {
    signal,
    cache: "no-store",
    method: body === undefined ? "GET" : "POST",
    headers: {
      Authorization: "Bearer " + session.accessToken,
      ...(body === undefined ? {} : { "Content-Type": "application/json" }),
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (!response.ok) throw new RequestError(response.status);
  return response.json() as Promise<T>;
}

function errorMessage(error: unknown, fallback: string) {
  if (error instanceof RequestError) {
    if (error.status === 401) return "نشست ورود منقضی شده است.";
    if (error.status === 403) return "فقط مدیر تأییدشدهٔ این پنل به مدیریت کاربران داخلی دسترسی دارد.";
    if (error.status === 409) return "درخواست تکراری است یا وضعیت فعلی آن اجازهٔ این عملیات را نمی‌دهد.";
  }
  return fallback;
}

function Requests({ panel, organizationId }: { panel: Panel; organizationId?: string }) {
  const [page, setPage] = useState(1);
  const [refresh, setRefresh] = useState(0);
  const [data, setData] = useState<RequestPage>();
  const [loadError, setLoadError] = useState("");
  const [notice, setNotice] = useState("");
  const [actionError, setActionError] = useState("");
  const [busy, setBusy] = useState(false);
  const [mobile, setMobile] = useState("");
  const [confirmation, setConfirmation] = useState<UserRequest>();
  const defineKeys = useRef(new Map<string, string>());
  const approvalKeys = useRef(new Map<string, string>());
  const prefix = "/api/v1/panel-access/" + panel + "/internal-user-requests";
  const scope = organizationId ? "?organizationId=" + encodeURIComponent(organizationId) : "";

  useEffect(() => {
    const controller = new AbortController();
    setData(undefined);
    setLoadError("");
    void request<RequestPage>(prefix + "/" + scope + (scope ? "&" : "?") + "page=" + page, controller.signal)
      .then(result => { if (!controller.signal.aborted) setData(result); })
      .catch(error => {
        if (!controller.signal.aborted) setLoadError(errorMessage(error, "فهرست کاربران داخلی دریافت نشد."));
      });
    return () => controller.abort();
  }, [page, prefix, refresh, scope]);

  async function perform(action: () => Promise<void>) {
    if (busy) return;
    setBusy(true);
    setNotice("");
    setActionError("");
    try {
      await action();
    } catch (error) {
      setActionError(errorMessage(error, "نتیجهٔ عملیات دریافت نشد. وضعیت تازهٔ درخواست را بررسی کنید."));
    } finally {
      setConfirmation(undefined);
      setData(undefined);
      setRefresh(value => value + 1);
      setBusy(false);
    }
  }

  function define(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const canonical = normalizeIranMobile(mobile);
    if (!/^09[0-9]{9}$/.test(canonical)) {
      setActionError("شماره موبایل را با ۰۹ و در ۱۱ رقم وارد کنید.");
      return;
    }
    void perform(async () => {
      const commandId = defineKeys.current.get(canonical) ?? crypto.randomUUID();
      defineKeys.current.set(canonical, commandId);
      await request<UserRequest>(prefix + "/" + scope, undefined, { commandId, mobile: canonical });
      defineKeys.current.delete(canonical);
      setMobile("");
      setPage(1);
      setNotice("درخواست کاربر داخلی ثبت شد.");
    });
  }

  function decide(row: UserRequest) {
    void perform(async () => {
      const path = prefix + "/" + encodeURIComponent(row.id);
      if (row.state === "defined") {
        const commandId = approvalKeys.current.get(row.id) ?? crypto.randomUUID();
        approvalKeys.current.set(row.id, commandId);
        await request<UserRequest>(path + "/approve" + scope, undefined, { commandId });
        approvalKeys.current.delete(row.id);
        setNotice("درخواست تأیید شد.");
        return;
      }

      if (row.state === "approved_pending_provisioning" || row.state === "disabled_account_pending_verification") {
        const prepared = await request<UserRequest>(path + "/provision-disabled" + scope, undefined, {});
        if (prepared.id !== row.id || prepared.state !== "disabled_account_verified") {
          throw new Error("disabled_account_not_verified");
        }
      }
      const result = await request<UserRequest>(path + "/activate" + scope, undefined, {});
      if (result.id !== row.id || result.state !== "active") throw new Error("activation_not_verified");
      setNotice("حساب کاربر داخلی فعال شد.");
    });
  }

  return <section className="internal-user-requests" dir="rtl" aria-label="کاربران داخلی">
    <h2>کاربران داخلی</h2>
    {notice && <p role="status">{notice}</p>}
    {actionError && <p role="alert">{actionError}</p>}
    {loadError ? <>
      <p role="alert">{loadError}</p>
      <button type="button" onClick={() => setRefresh(value => value + 1)}>تلاش مجدد</button>
    </> : !data ? <p role="status">در حال دریافت کاربران داخلی…</p> : <>
      <form className="internal-user-form" onSubmit={define}>
        <label>شماره موبایل کاربر
          <input required inputMode="tel" type="tel" dir="ltr" value={mobile} maxLength={25}
            onChange={event => setMobile(toPersianLoginDigits(event.target.value))} disabled={busy || !!confirmation} />
        </label>
        <button type="submit" disabled={busy || !!confirmation}>ثبت درخواست</button>
      </form>
      {data.items.length === 0 ? <p>درخواستی ثبت نشده است.</p> : <ul className="internal-user-list">
        {data.items.map(row => {
          const canAct = row.state !== "active" && row.state !== "creation_unconfirmed";
          return <li key={row.id}>
            <bdi>{toPersianLoginDigits(row.mobile)}</bdi>
            <span>{stateLabels[row.state] ?? "وضعیت نامشخص"}</span>
            {canAct && stateLabels[row.state] && <button type="button" disabled={busy || !!confirmation}
              onClick={() => setConfirmation(row)}>{row.state === "defined" ? "تأیید درخواست" : "فعال‌سازی حساب"}</button>}
          </li>;
        })}
      </ul>}
      {confirmation && <div className="internal-user-confirm">
        <p>{confirmation.state === "defined" ? "تأیید درخواست" : "فعال‌سازی حساب"} برای <bdi>{toPersianLoginDigits(confirmation.mobile)}</bdi></p>
        <button type="button" disabled={busy} onClick={() => decide(confirmation)}>تأیید نهایی</button>
        <button type="button" disabled={busy} onClick={() => setConfirmation(undefined)}>انصراف</button>
      </div>}
      {(page > 1 || data.hasNextPage) && <nav aria-label="صفحه‌بندی کاربران داخلی">
        <button type="button" disabled={page === 1 || busy || !!confirmation} onClick={() => { setData(undefined); setPage(page - 1); }}>قبلی</button>
        <button type="button" disabled={!data.hasNextPage || busy || !!confirmation} onClick={() => { setData(undefined); setPage(page + 1); }}>بعدی</button>
      </nav>}
    </>}
  </section>;
}

export function InternalUserRequests({ panel, organizationId }: { panel: Panel; organizationId?: string }) {
  const [ainehScope, setAinehScope] = useState<string | null>();
  const [retry, setRetry] = useState(0);
  useEffect(() => {
    if (panel !== "aineh") return;
    const controller = new AbortController();
    void (async () => {
      const session = await getValidSession();
      if (!session) return null;
      const identity = await getCurrentIdentity(session);
      const houses = identity.memberships.filter(item => item.organizationType === "creative_house");
      return identity.isActive && houses.length === 1 ? houses[0].organizationId : null;
    })().then(scope => { if (!controller.signal.aborted) setAinehScope(scope); })
      .catch(() => { if (!controller.signal.aborted) setAinehScope(null); });
    return () => controller.abort();
  }, [panel, retry]);

  if (panel === "aineh" && !ainehScope) return <section className="internal-user-requests" dir="rtl" aria-label="کاربران داخلی">
    <h2>کاربران داخلی</h2>
    {ainehScope === undefined ? <p role="status">در حال بررسی عضویت آینه…</p> : <>
      <p role="alert">عضویت آینه برای مدیریت کاربران داخلی تأیید نشد.</p>
      <button type="button" onClick={() => { setAinehScope(undefined); setRetry(value => value + 1); }}>تلاش مجدد</button>
    </>}
  </section>;
  const scope = panel === "aineh" ? ainehScope ?? undefined : organizationId;
  if (panel === "organization" && !scope) return null;
  return <Requests key={panel + ":" + (scope ?? "")} panel={panel} organizationId={scope} />;
}

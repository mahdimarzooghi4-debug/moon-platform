import { useEffect, useState, type FormEvent } from "react";
import { getValidSession } from "../auth/oidc";

const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
type Status = {
  organizationId: string; revision: number; status: string;
  lastFour?: string; documentationReference?: string;
};

export function OfficialAccountStatus({ organizationId, moon = false }: { organizationId: string; moon?: boolean }) {
  const [data, setData] = useState<Status>();
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [retry, setRetry] = useState(0);
  const [busy, setBusy] = useState(false);
  const path = base + (moon ? "/api/v1/admin-panel/organizations/" : "/api/v1/organization-panel/")
    + encodeURIComponent(organizationId) + "/official-account";

  useEffect(() => {
    const controller = new AbortController();
    setData(undefined);
    setError("");
    void (async () => {
      const session = await getValidSession();
      if (!session) throw Error("access");
      const response = await fetch(path, {
        signal: controller.signal, cache: "no-store", headers: { Authorization: "Bearer " + session.accessToken },
      });
      if (!response.ok) throw Error(response.status === 403 ? "access" : "history");
      const value = await response.json() as Status;
      if (value.organizationId !== organizationId) throw Error("history");
      if (!controller.signal.aborted) setData(value);
    })().catch(cause => {
      if (!controller.signal.aborted) setError(cause.message === "access"
        ? "مجوز مشاهده حساب رسمی تأیید نشد." : "سوابق حساب رسمی قابل دریافت نیست.");
    });
    return () => controller.abort();
  }, [path, organizationId, retry]);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!data || busy) return;
    const form = event.currentTarget;
    const fields = new FormData(form);
    setBusy(true);
    setNotice("");
    try {
      const session = await getValidSession();
      if (!session) throw Error();
      const response = await fetch(path + "/document", {
        method: "POST",
        headers: { Authorization: "Bearer " + session.accessToken, "Content-Type": "application/json" },
        body: JSON.stringify({
          sheba: fields.get("sheba"), documentationReference: fields.get("reference"),
          confirmed: fields.has("confirmed"), expectedRevision: data.revision, commandId: crypto.randomUUID(),
        }),
      });
      if (!response.ok) {
        setNotice(response.status === 403 ? "اختیار ثبت حساب تأیید نشد." :
          response.status === 400 ? "شماره شبا و مرجع مستند بانکی را بررسی کنید." :
          moon ? "شبا با ثبت امداد مطابقت ندارد یا وضعیت حساب تغییر کرده است." : "ثبت حساب انجام نشد. وضعیت حساب را به‌روزرسانی کنید.");
        return;
      }
      form.reset();
      setNotice(moon ? "تأیید حساب رسمی ثبت شد." : "حساب ثبت شد و در انتظار تأیید مدیر ماه است.");
      setRetry(value => value + 1);
    } catch { setNotice("پاسخ ثبت حساب دریافت نشد. ابتدا وضعیت حساب را به‌روزرسانی کنید."); }
    finally { setBusy(false); }
  }

  return <section className="moon-organization-settings-block">
    <h3>حساب رسمی سازمان</h3>
    {error ? <p role="alert">{error}</p> : !data ? <p role="status">در حال دریافت…</p> : <>
      <p>{data.status === "verification_recorded" ? "تأییدشده" :
        data.status === "registration_recorded" ? "در انتظار تأیید مدیر ماه" : "حسابی ثبت نشده است."}</p>
      {data.lastFour && <p>چهار رقم آخر شبا <bdi>{data.lastFour.replace(/[0-9]/g, digit => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)])}</bdi></p>}
      {moon && data.documentationReference && <p>مرجع مستند ثبت <bdi>{data.documentationReference}</bdi></p>}
      {(!moon || (data.status === "registration_recorded" && data.lastFour)) && (
        <details>
          <summary>{moon ? "تأیید حساب بر اساس مستند بانک" : data.status === "not_recorded" ? "ثبت حساب رسمی" : "ثبت حساب جایگزین"}</summary>
          <form onSubmit={submit}>
            <label>شماره شبا<input name="sheba" dir="ltr" autoComplete="off" maxLength={96} required /></label>
            <label>{moon ? "مرجع مدرک تأیید مالکیت از بانک" : "شمارهٔ مرجع گواهی حساب از بانک"}
              <input name="reference" maxLength={120} required />
            </label>
            <label className="moon-organization-settings-confirm">
              <input type="checkbox" name="confirmed" required />
              {moon ? "مالکیت حساب به نام سازمان و اعتبار آن را با مستند رسمی بانک تطبیق دادم."
                : "شبا را از مستند رسمی حسابِ به‌نام سازمان وارد کردم."}
            </label>
            {!moon && data.status !== "not_recorded" && <p>حساب جایگزین پس از تأیید مستقل مدیر ماه قابل استفاده است.</p>}
            <button type="submit" disabled={busy}>{moon ? "ثبت تأیید حساب" : "ثبت برای تأیید"}</button>
          </form>
        </details>
      )}
    </>}
    {notice && <p role="status">{notice}</p>}
    <button type="button" disabled={busy} onClick={() => setRetry(value => value + 1)}>به‌روزرسانی وضعیت حساب</button>
  </section>;
}

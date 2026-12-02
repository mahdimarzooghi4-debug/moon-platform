import { useEffect, useRef, useState, type FormEvent } from "react";
import { getValidSession } from "../../../auth/oidc";
import { ApiError, apiRequest } from "../../../lib/api/client";

type ShebaStatus = { lastFour: string | null };

export function StartupShebaCard({ organizationId }: { organizationId: string }) {
  const path = `/api/v1/startup-panel/organizations/${encodeURIComponent(organizationId)}/sheba`;
  const [status, setStatus] = useState<ShebaStatus>();
  const [input, setInput] = useState("");
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [editing, setEditing] = useState(false);
  const [saving, setSaving] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const inFlight = useRef(false);

  useEffect(() => {
    let active = true;
    setError("");
    void (async () => {
      const session = await getValidSession();
      if (!session) throw new Error("session");
      const data = await apiRequest<ShebaStatus>(path, { accessToken: session.accessToken, cache: "no-store" });
      if (active) setStatus(data);
    })().catch((reason: unknown) => {
      if (active) setError(reason instanceof ApiError && reason.status === 403
        ? "ثبت شماره شبا پس از تأیید ثبت‌نام استارتاپ توسط آینه فعال می‌شود."
        : "وضعیت شماره شبا دریافت نشد.");
    });
    return () => { active = false; };
  }, [path, attempt]);

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (inFlight.current) return;
    inFlight.current = true;
    setSaving(true);
    setError("");
    setNotice("");
    try {
      const session = await getValidSession();
      if (!session) throw new Error("session");
      const data = await apiRequest<ShebaStatus>(path, {
        method: "PUT", accessToken: session.accessToken, body: { sheba: input }, cache: "no-store",
      });
      setStatus(data);
      setInput("");
      setEditing(false);
      setNotice("شماره شبا ذخیره شد.");
    } catch (reason) {
      setError(reason instanceof ApiError && reason.code === "invalid_startup_sheba"
        ? "شماره شبا معتبر نیست. شماره را با IR و ۲۴ رقم وارد کنید."
        : "ذخیره شماره شبا تأیید نشد.");
    } finally {
      inFlight.current = false;
      setSaving(false);
    }
  }

  return <section className="aineh-review-card startup-settings-card">
    <h2>شماره شبا</h2>
    {!status && !error && <p role="status">در حال دریافت شماره شبا…</p>}
    {status && !editing && <>
      <dl className="startup-setting-fields">
        <div className="startup-setting-field is-wide">
          <dt>شبای استارتاپ</dt>
          <dd>{status.lastFour ? <bdi dir="ltr">IR••••{status.lastFour}</bdi> : "ثبت نشده"}</dd>
        </div>
      </dl>
      <button type="button" className="aineh-action startup-settings-logout" onClick={() => { setEditing(true); setNotice(""); }}>
        {status.lastFour ? "تغییر شماره شبا" : "ثبت شماره شبا"}
      </button>
    </>}
    {status && editing && <form onSubmit={event => void save(event)}>
      <label className="startup-editor-field">
        <span>شماره شبا</span>
        <input dir="ltr" type="text" placeholder="IR" value={input} maxLength={96} required
          autoComplete="off" spellCheck={false} disabled={saving} onChange={event => setInput(event.currentTarget.value)} />
      </label>
      <div className="startup-editor-actions">
        <button type="submit" className="aineh-action" disabled={saving}>{saving ? "در حال ذخیره…" : "ذخیره شماره شبا"}</button>
        <button type="button" className="aineh-action" disabled={saving}
          onClick={() => { setEditing(false); setInput(""); setError(""); }}>لغو</button>
      </div>
    </form>}
    {error && <p role="alert">{error}</p>}
    {!status && error === "وضعیت شماره شبا دریافت نشد." &&
      <button type="button" className="aineh-action startup-settings-logout" onClick={() => setAttempt(value => value + 1)}>تلاش دوباره</button>}
    {notice && <p role="status">{notice}</p>}
  </section>;
}

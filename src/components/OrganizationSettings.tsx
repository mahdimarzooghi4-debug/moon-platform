import { useEffect, useState, type FormEvent } from "react";
import { getValidSession } from "../auth/oidc";
import "./organization-settings.css";

const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
type Issuer = {
  supported?: boolean; hasIssuer: boolean; issuerName?: string; revision?: string;
  selectedUserId?: string; candidates?: { userId: string; name: string | null }[];
  signatureRevision?: string; signatureApproved?: boolean; signatureTitle?: string; signatureDigest?: string;
};

async function send(path: string, signal?: AbortSignal, input?: object) {
  const session = await getValidSession();
  if (!session) throw new Error("access");
  return fetch(base + path, {
    method: input ? "POST" : "GET",
    signal, cache: "no-store",
    headers: {
      Authorization: "Bearer " + session.accessToken,
      ...(input ? { "Content-Type": "application/json" } : {}),
    },
    ...(input ? { body: JSON.stringify(input) } : {}),
  });
}

export function OrganizationProfile({ organizationId, name, onSaved }: {
  organizationId: string; name: string; onSaved: (name: string) => void;
}) {
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState("");
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    setNotice("");
    try {
      const value = new FormData(event.currentTarget).get("name");
      const response = await send("/api/v1/organization-panel/" + encodeURIComponent(organizationId) + "/workspace/profile",
        undefined, { name: value, expectedName: name });
      if (!response.ok) {
        setNotice(response.status === 403 ? "ویرایش مشخصات در اختیار مدیر اصلی پذیرفته‌شده است."
          : response.status === 409 ? "اطلاعات سازمان تغییر کرده است. صفحه را به‌روزرسانی کنید." : "ثبت نام سازمان انجام نشد.");
        return;
      }
      const result = await response.json() as { name: string };
      onSaved(result.name);
      setNotice("نام سازمان به‌روزرسانی شد.");
    } catch { setNotice("دریافت نتیجهٔ ثبت نام سازمان انجام نشد."); }
    finally { setBusy(false); }
  }

  return <section className="moon-organization-settings-block">
    <h3>مشخصات سازمان</h3>
    <form onSubmit={save} key={name}>
      <label>نام سازمان<input name="name" defaultValue={name} maxLength={200} required /></label>
      <button type="submit" disabled={busy}>ذخیرهٔ نام سازمان</button>
    </form>
    {notice && <p role="status">{notice}</p>}
  </section>;
}

export function TaxCertificateIssuerSetting({ organizationId, moon = false }: { organizationId: string; moon?: boolean }) {
  const path = (moon ? "/api/v1/admin-panel/organizations/" : "/api/v1/organization-panel/")
    + encodeURIComponent(organizationId) + (moon ? "" : "/workspace") + "/certificate-issuer";
  const [value, setValue] = useState<Issuer>();
  const [notice, setNotice] = useState("");
  const [reload, setReload] = useState(0);
  const [unsupported, setUnsupported] = useState(false);
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    const controller = new AbortController();
    void (async () => {
      const response = await send(path, controller.signal);
      if (response.status === 404) {
        if (!controller.signal.aborted) setUnsupported(true);
        return;
      }
      if (!response.ok) throw Error();
      const data = await response.json() as Issuer;
      if (!controller.signal.aborted) setValue(data);
    })().catch(() => { if (!controller.signal.aborted) setNotice("وضعیت صادرکننده قابل دریافت نیست."); });
    return () => controller.abort();
  }, [path, reload]);

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    const form = event.currentTarget;
    const fields = new FormData(form);
    try {
      const response = await send(path, undefined, {
        userId: fields.get("user") || null, evidenceReference: fields.get("evidence"),
        expectedRevision: value?.revision ?? null,
      });
      if (response.status === 409) {
        setReload(current => current + 1);
        setNotice("رکورد تغییر کرده است. وضعیت تازه را بررسی کنید.");
      } else if (response.ok) {
        form.reset();
        setNotice("وضعیت صادرکنندهٔ گواهی ثبت شد.");
        setReload(current => current + 1);
      } else setNotice("ثبت صادرکننده انجام نشد. عضویت کاربر و شمارهٔ مستند اختیار را بررسی کنید.");
    } catch { setNotice("پاسخ ثبت صادرکننده دریافت نشد."); }
    finally { setBusy(false); }
  }

  if (unsupported || value?.supported === false) return null;
  return <section className="moon-organization-settings-block">
    <h3>صادرکنندهٔ گواهی مالیاتی</h3>
    {value && <p>{value.hasIssuer ? value.issuerName || "حساب مجاز تعیین شده است." : "صادرکننده تعیین نشده است."}</p>}
    {!value && !notice && <p role="status">در حال دریافت…</p>}
    {moon && value && <form onSubmit={save} key={value.revision ?? value.selectedUserId ?? "issuer"}>
      <label>حساب مجاز امداد
        <select name="user" defaultValue={value.selectedUserId ?? ""}>
          <option value="">بدون صادرکننده</option>
          {value.candidates?.map(person => <option key={person.userId} value={person.userId}>
            {person.name || "حساب سازمان بدون نام ثبت‌شده"}
          </option>)}
        </select>
      </label>
      <label>شمارهٔ مستند اختیار صدور یا لغو
        <input name="evidence" maxLength={120} required />
      </label>
      <button type="submit" disabled={busy}>ثبت اختیار صادرکننده</button>
    </form>}
    {moon && value && <SignatureApproval key={(value.revision ?? "") + (value.signatureRevision ?? "")} path={path} value={value} onChanged={() => setReload(x => x + 1)}/>}
    {!moon && value?.signatureApproved === false && <p>امضای مجاز هنوز تأیید نشده است.</p>}
    {notice && <p role="status">{notice}</p>}
  </section>;
}

function SignatureApproval({path, value, onChanged}: {path: string; value: Issuer; onChanged: () => void}) {
  const [preview, setPreview] = useState("");
  const [notice, setNotice] = useState("");
  const [busy, setBusy] = useState(false);
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (busy || !value.revision) return;
    const fields = new FormData(event.currentTarget);
    const approve = fields.get("action") === "approve";
    if (approve && (!preview || fields.get("confirmed") !== "on")) {
      setNotice("تصویر و تأیید صریح امضا الزامی است."); return;
    }
    setBusy(true);
    try {
      const response = await send(path + "/signature", undefined, {
        expectedIssuerRevision: value.revision, expectedSignatureRevision: value.signatureRevision ?? null,
        approve, title: approve ? fields.get("title") : null, evidenceReference: fields.get("evidence"),
        pngBase64: approve ? preview.split(",")[1] : null,
      });
      if (response.ok || response.status === 409) {
        setPreview(""); onChanged();
        setNotice(response.ok ? "عملیات امضا ثبت شد." : "نسخه تنظیمات تغییر کرده است؛ دوباره بررسی کنید.");
      } else setNotice("ثبت امضا انجام نشد.");
    } catch { setNotice("نتیجه ثبت دریافت نشد؛ وضعیت را دوباره بررسی کنید."); }
    finally { setBusy(false); }
  }
  return <section>
    <h4>تأیید امضای مجاز مسئول</h4>
    <p>{value.signatureApproved ? "امضای فعال تأیید شده است." : "امضای فعال تأیید نشده است."}</p>
    {value.signatureTitle && <p>{value.signatureTitle}</p>}
    {!value.revision || !value.selectedUserId ? <p>ابتدا اختیار صادرکننده را ثبت کنید.</p> : <form onSubmit={save}>
      <label>نوع عملیات<select name="action"><option value="approve">تأیید / جایگزینی امضا</option><option value="revoke">ابطال امضا</option></select></label>
      <label>عنوان سمت رسمی<input name="title" maxLength={120}/></label>
      <label>تصویر امضا (PNG)<input type="file" accept="image/png" disabled={busy} onChange={event => {
        setPreview("");
        const file = event.target.files?.[0];
        if (!file || file.type !== "image/png" || file.size > 524288) { setNotice("فایل PNG حداکثر ۵۱۲ کیلوبایت انتخاب کنید."); return; }
        const reader = new FileReader();
        reader.onload = () => { if (typeof reader.result === "string") setPreview(reader.result); };
        reader.onerror = () => setNotice("خواندن تصویر انجام نشد.");
        reader.readAsDataURL(file);
      }}/></label>
      {preview && <img src={preview} alt="پیش‌نمایش امضا برای تأیید" style={{maxWidth:"100%",maxHeight:100}}/>}
      <label>مرجع مستند اختیار امضا یا ابطال<input name="evidence" required maxLength={120}/></label>
      <label><input type="checkbox" name="confirmed"/> تصویر و اختیار امضای مسئول را بررسی و تأیید می‌کنم.</label>
      <button type="submit" disabled={busy}>ثبت عملیات امضا</button>
    </form>}
    {notice && <p role="status">{notice}</p>}
  </section>;
}

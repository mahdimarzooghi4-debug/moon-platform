import { useCallback, useEffect, useState, type FormEvent } from "react";
import { PUBLIC_FOOTER_CONTACT_UPDATED } from "../../../shared/public-footer-contact-events";
import {
  getAdminFooterContactSettings,
  getPublicFooterContactSettings,
  saveAdminFooterContactSettings,
  type AdminFooterContactSettings,
} from "../management-api";

type EditableField = "phone" | "email" | "address" | "instagramUrl" | "linkedInUrl" | "telegramUrl" | "baleUrl";

function formatUpdatedAt(value: string) {
  const date = new Date(value);
  return Number.isNaN(date.getTime())
    ? "زمان ذخیره نامشخص"
    : date.toLocaleString("fa-IR", { dateStyle: "short", timeStyle: "short" });
}

function isRevisionConflict(error: unknown) {
  const message = error instanceof Error ? error.message : "";
  return message.includes("409") || message.includes("revision_conflict");
}

function errorText(error: unknown) {
  const message = error instanceof Error ? error.message : "";
  if (message.includes("409") || message.includes("revision_conflict")) {
    return "اطلاعات توسط مدیر دیگری تغییر کرده است؛ ابتدا آخرین نسخه را بارگذاری کنید.";
  }
  if (message.includes("invalid_footer_contact_settings")) return "اطلاعات تماس یا آدرس شبکه اجتماعی معتبر نیست. لینک کامل با http:// یا https:// وارد کنید.";
  if (message.includes("401")) return "نشست ورود منقضی شده است.";
  if (message.includes("403")) return "دسترسی مدیریت اطلاعات فوتر تأیید نشد.";
  return "اطلاعات تماس فوتر دریافت یا ذخیره نشد.";
}

export function FooterContactSettingsEditor() {
  const [settings, setSettings] = useState<AdminFooterContactSettings | null>(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [revisionConflict, setRevisionConflict] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    setError("");
    setRevisionConflict(false);
    try {
      setSettings(await getAdminFooterContactSettings());
    } catch (reason) {
      setError(errorText(reason));
      setRevisionConflict(isRevisionConflict(reason));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  function update(field: EditableField, value: string) {
    setSettings(current => current ? { ...current, [field]: value } : current);
    setNotice("");
  }

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!settings || saving) return;
    setSaving(true);
    setError("");
    setNotice("");
    try {
      const submitted = {
        revision: settings.revision,
        phone: settings.phone?.trim() || null,
        email: settings.email?.trim() || null,
        address: settings.address?.trim() || null,
        instagramUrl: settings.instagramUrl?.trim() || null,
        linkedInUrl: settings.linkedInUrl?.trim() || null,
        telegramUrl: settings.telegramUrl?.trim() || null,
        baleUrl: settings.baleUrl?.trim() || null,
      };
      const result = await saveAdminFooterContactSettings(submitted);
      const confirmed = await getAdminFooterContactSettings();
      const fields: EditableField[] = ["phone","email","address","instagramUrl","linkedInUrl","telegramUrl","baleUrl"];
      if (result.revision !== submitted.revision + 1 || confirmed.revision !== result.revision ||
          fields.some(field => confirmed[field] !== submitted[field] || result[field] !== submitted[field])) {
        setSettings(confirmed);
        setRevisionConflict(true);
        setError("نتیجه ذخیره با نسخه خوانده‌شده از سرور یکسان نیست؛ آخرین نسخه را بررسی کنید.");
        return;
      }
      setSettings(confirmed);
      setRevisionConflict(false);
      window.dispatchEvent(new Event(PUBLIC_FOOTER_CONTACT_UPDATED));
      // Admin persistence alone does not establish that the public route exposes the same settings.
      try {
        const published = await getPublicFooterContactSettings();
        if (published.revision !== confirmed.revision || fields.some(field => published[field] !== confirmed[field])) {
          setError("اطلاعات ذخیره شد، اما نسخه عمومی فوتر با آن یکسان نیست؛ انتشار عمومی تأیید نشد.");
          return;
        }
        setNotice("اطلاعات تماس فوتر ذخیره شد و نمایش عمومی آن تأیید شد.");
      } catch {
        setError("اطلاعات ذخیره شد، اما دریافت نسخه عمومی فوتر ممکن نبود؛ انتشار عمومی تأیید نشد.");
      }
    } catch (reason) {
      setError(errorText(reason));
      setRevisionConflict(isRevisionConflict(reason));
    } finally {
      setSaving(false);
    }
  }

  if (loading) return <section className="footer-contact-editor" dir="rtl"><p role="status">در حال دریافت تنظیمات فوتر…</p></section>;
  if (!settings) return <section className="footer-contact-editor" dir="rtl">
    <p role="alert">{error || "تنظیمات فوتر در دسترس نیست."}</p>
    <button type="button" onClick={() => void load()}>بارگذاری مجدد</button>
  </section>;

  return <section className="footer-contact-editor" dir="rtl">
    {error && <p role="alert">{error}</p>}
    {notice && <p role="status">{notice}</p>}
    {revisionConflict && <button type="button" onClick={() => void load()} disabled={loading || saving}>بارگذاری آخرین نسخه</button>}
    <form onSubmit={save}>
      <label>شماره تماس
        <input type="tel" inputMode="tel" maxLength={40} value={settings.phone ?? ""}
          onChange={event => update("phone", event.target.value)} disabled={saving} />
      </label>
      <label>ایمیل
        <input type="email" maxLength={254} dir="ltr" value={settings.email ?? ""}
          onChange={event => update("email", event.target.value)} disabled={saving} />
      </label>
      <label className="footer-contact-editor__wide">نشانی
        <textarea rows={3} maxLength={500} value={settings.address ?? ""}
          onChange={event => update("address", event.target.value)} disabled={saving} />
      </label>
      <div className="footer-contact-editor__divider">شبکه‌های اجتماعی <small>آدرس کامل لینک</small></div>
      <label>اینستاگرام
        <input type="url" maxLength={500} dir="ltr" placeholder="https:// یا http://…"
          value={settings.instagramUrl ?? ""} onChange={event => update("instagramUrl", event.target.value)} disabled={saving} />
      </label>
      <label>لینکدین
        <input type="url" maxLength={500} dir="ltr" placeholder="https:// یا http://…"
          value={settings.linkedInUrl ?? ""} onChange={event => update("linkedInUrl", event.target.value)} disabled={saving} />
      </label>
      <label>تلگرام
        <input type="url" maxLength={500} dir="ltr" placeholder="https:// یا http://…"
          value={settings.telegramUrl ?? ""} onChange={event => update("telegramUrl", event.target.value)} disabled={saving} />
      </label>
      <label>بله
        <input type="url" maxLength={500} dir="ltr" placeholder="https:// یا http://…"
          value={settings.baleUrl ?? ""} onChange={event => update("baleUrl", event.target.value)} disabled={saving} />
      </label>
      <div className="footer-contact-editor__actions">
        <span>آخرین ویرایش: {formatUpdatedAt(settings.updatedAtUtc)}</span>
        <button type="submit" disabled={saving}>{saving ? "در حال ذخیره…" : "ذخیره اطلاعات فوتر"}</button>
      </div>
    </form>
  </section>;
}

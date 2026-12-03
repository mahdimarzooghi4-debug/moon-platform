import { useCallback, useEffect, useState, type FormEvent } from "react";
import {
  getAdminFooterContactSettings,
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

function errorText(error: unknown) {
  const message = error instanceof Error ? error.message : "";
  if (message.includes("409") || message.includes("revision_conflict")) {
    return "اطلاعات توسط مدیر دیگری تغییر کرده است؛ ابتدا آخرین نسخه را بارگذاری کنید.";
  }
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

  const load = useCallback(async () => {
    setLoading(true);
    setError("");
    try {
      setSettings(await getAdminFooterContactSettings());
    } catch (reason) {
      setError(errorText(reason));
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
      const result = await saveAdminFooterContactSettings({
        revision: settings.revision,
        phone: settings.phone?.trim() || null,
        email: settings.email?.trim() || null,
        address: settings.address?.trim() || null,
        instagramUrl: settings.instagramUrl?.trim() || null,
        linkedInUrl: settings.linkedInUrl?.trim() || null,
        telegramUrl: settings.telegramUrl?.trim() || null,
        baleUrl: settings.baleUrl?.trim() || null,
      });
      setSettings(result);
      setNotice("اطلاعات تماس فوتر ذخیره شد؛ در بارگذاری بعدی صفحات عمومی نمایش داده می‌شود.");
    } catch (reason) {
      setError(errorText(reason));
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
      <div className="footer-contact-editor__divider">شبکه‌های اجتماعی</div>
      <label>اینستاگرام
        <input type="url" maxLength={500} dir="ltr" placeholder="https://…"
          value={settings.instagramUrl ?? ""} onChange={event => update("instagramUrl", event.target.value)} disabled={saving} />
      </label>
      <label>لینکدین
        <input type="url" maxLength={500} dir="ltr" placeholder="https://…"
          value={settings.linkedInUrl ?? ""} onChange={event => update("linkedInUrl", event.target.value)} disabled={saving} />
      </label>
      <label>تلگرام
        <input type="url" maxLength={500} dir="ltr" placeholder="https://…"
          value={settings.telegramUrl ?? ""} onChange={event => update("telegramUrl", event.target.value)} disabled={saving} />
      </label>
      <label>بله
        <input type="url" maxLength={500} dir="ltr" placeholder="https://…"
          value={settings.baleUrl ?? ""} onChange={event => update("baleUrl", event.target.value)} disabled={saving} />
      </label>
      <div className="footer-contact-editor__actions">
        <span>آخرین ویرایش: {formatUpdatedAt(settings.updatedAtUtc)}</span>
        <button type="submit" disabled={saving}>{saving ? "در حال ذخیره…" : "ذخیره اطلاعات فوتر"}</button>
      </div>
    </form>
  </section>;
}

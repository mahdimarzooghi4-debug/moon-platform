import { useEffect, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { getValidSession, logout } from "../../auth/oidc";
import { sections, organizationSection, sectionTitle } from "./route-model";
import "./index.css";

type Context = { organizationId: string; name: string };

const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const root = "/panel/organization";
const sectionDescriptions: Record<string, string> = {
  projects: "پروژه‌های مرتبط با سازمان را ببینید؛ پرداخت‌های هر پروژه در جزئیات همان پروژه قرار می‌گیرد.",
  "release-requests": "درخواست آزادسازی فقط برای پروژه‌هایی در دسترس است که خانه خلاق تأیید کرده باشد.",
  transactions: "سوابق دریافت و پرداخت سازمان را در یک فهرست پیگیری کنید.",
  certificates: "وضعیت گواهی‌های مالیاتی سازمان را مشاهده کنید.",
  reports: "گزارش‌های مربوط به پروژه‌ها و گردش مالی سازمان را ببینید.",
  settings: "اطلاعات سازمان و دسترسی‌های آن را مدیریت کنید.",
};

const sectionNotes: Record<string, string> = {
  projects: "فهرست پروژه‌های منتسب هنوز از سرویس پنل سازمان دریافت نمی‌شود.",
  "release-requests": "ثبت درخواست آزادسازی از این صفحه هنوز به گردش‌کار اجرایی متصل نیست.",
  transactions: "سوابق واقعی دریافت و پرداخت هنوز از دفتر مالی سازمان دریافت نمی‌شود.",
  certificates: "صدور رسمی گواهی در این صفحه فعال نیست.",
  reports: "گزارش‌ها تا اتصال داده‌های معتبر مالی و پروژه‌ای در دسترس نیستند.",
  settings: "تغییر اطلاعات رسمی و دسترسی کاربران هنوز در این صفحه فعال نیست.",
};

export default function OrganizationPanel() {
  const { section } = useParams();
  const mode = organizationSection(section);
  const [contexts, setContexts] = useState<Context[] | null>(null);
  const [selected, setSelected] = useState("");
  const [error, setError] = useState("");
  const [revision, setRevision] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    setContexts(null);
    setSelected("");
    setError("");

    (async () => {
      const session = await getValidSession();
      if (!session) throw new Error("missing_session");
      const response = await fetch(`${base}/api/v1/organization-panel/contexts`, {
        headers: { Authorization: `Bearer ${session.accessToken}` },
        cache: "no-store",
        signal: controller.signal,
      });
      if (!response.ok) throw new Error(response.status === 403 ? "forbidden" : "unavailable");
      const rows = (await response.json()) as Context[];
      if (!controller.signal.aborted) {
        setContexts(rows);
        if (rows.length === 1) setSelected(rows[0].organizationId);
      }
    })()
      .catch((cause: unknown) => {
        if (!controller.signal.aborted) {
          const reason = cause instanceof Error ? cause.message : "unavailable";
          setError(reason === "forbidden" ? "عضویت فعال و مجاز سازمانی تأیید نشد." : "دریافت اطلاعات سازمان انجام نشد.");
        }
      });

    return () => controller.abort();
  }, [revision]);

  const current = contexts?.find((item) => item.organizationId === selected);
  const dashboard = mode === "";

  return (
    <div className="moon-organization-shell" dir="rtl">
      <aside className="moon-organization-sidebar">
        <Link to={root} className="moon-organization-brand" aria-label="داشبورد سامانه ماه">
          <img src="/assets/emdad/dashboard/logo.png" alt="سامانه ماه" />
        </Link>
        <div className="moon-organization-identity">
          <strong>پنل سازمان</strong>
          {current && <span>{current.name}</span>}
        </div>
        <nav className="moon-organization-nav" aria-label="منوی سازمان">
          {sections.map(([id, label]) => (
            <Link key={id} to={id ? `${root}/${id}` : root} aria-current={mode === id ? "page" : undefined}>
              {label}
            </Link>
          ))}
        </nav>
        <button className="moon-organization-logout" type="button" onClick={logout}>خروج از سیستم</button>
      </aside>

      <main className="moon-organization-main">
        <header className="moon-organization-header">
          <div>
            <h1>{sectionTitle(mode)}</h1>
            <p>پنل مشترک سازمان‌ها — اطلاعات ثبت‌شده و دسترسی کنترل‌شده</p>
          </div>
          <button type="button" onClick={() => setRevision((value) => value + 1)} disabled={contexts === null}>
            به‌روزرسانی
          </button>
        </header>

        {error ? (
          <section className="moon-organization-card" role="alert">
            <p>{error}</p>
            <button type="button" onClick={() => setRevision((value) => value + 1)}>تلاش دوباره</button>
          </section>
        ) : contexts === null ? (
          <p className="moon-organization-status" role="status">در حال بررسی دسترسی سازمانی…</p>
        ) : contexts.length === 0 ? (
          <section className="moon-organization-card" role="status">سازمان مجاز یافت نشد.</section>
        ) : (
          <>
            {contexts.length > 1 && (
              <label className="moon-organization-picker">
                <span>سازمان فعال</span>
                <select value={selected} onChange={(event) => setSelected(event.target.value)}>
                  <option value="">انتخاب سازمان</option>
                  {contexts.map((item) => <option key={item.organizationId} value={item.organizationId}>{item.name}</option>)}
                </select>
              </label>
            )}

            {current ? (
              <>
                <section className="moon-organization-card moon-organization-context">
                  <div>
                    <span className="moon-organization-eyebrow">سازمان فعال</span>
                    <h2>{current.name}</h2>
                  </div>
                  <span className="moon-organization-badge">عضویت فعال</span>
                </section>

                {dashboard ? (
                  <>
                    <section className="moon-organization-section-heading">
                      <h2>دسترسی‌های سازمان</h2>
                      <p>برای مشاهده هر بخش، آن را انتخاب کنید.</p>
                    </section>
                    <section className="moon-organization-grid" aria-label="بخش‌های پنل سازمان">
                      {sections.filter(([id]) => id !== "" && id !== "settings").map(([id, label]) => (
                        <Link key={id} className="moon-organization-card moon-organization-action-card" to={`${root}/${id}`}>
                          <span className="moon-organization-card-title">{label}</span>
                          <span className="moon-organization-card-description">{sectionDescriptions[id]}</span>
                          <span className="moon-organization-card-link">ورود به بخش ←</span>
                        </Link>
                      ))}
                      <Link className="moon-organization-card moon-organization-action-card" to={`${root}/settings`}>
                        <span className="moon-organization-card-title">تنظیمات</span>
                        <span className="moon-organization-card-description">{sectionDescriptions.settings}</span>
                        <span className="moon-organization-card-link">ورود به بخش ←</span>
                      </Link>
                    </section>
                    <p className="moon-organization-footnote">عضویت فعال به‌تنهایی مجوز مالی یا اختیار صدور گواهی ایجاد نمی‌کند.</p>
                  </>
                ) : (
                  <section className="moon-organization-card moon-organization-section-card">
                    <div className="moon-organization-section-heading">
                      <h2>{sectionTitle(mode)}</h2>
                      <p>{sectionDescriptions[mode] ?? "اطلاعات این بخش را مشاهده کنید."}</p>
                    </div>
                    {mode === "settings" && (
                      <div className="moon-organization-setting-row">
                        <span>نام سازمان</span>
                        <strong>{current.name}</strong>
                      </div>
                    )}
                    <p className="moon-organization-unavailable" role="status">{sectionNotes[mode] ?? "اطلاعات این بخش در دسترس نیست."}</p>
                    <Link className="moon-organization-back" to={root}>بازگشت به داشبورد</Link>
                  </section>
                )}
              </>
            ) : (
              <section className="moon-organization-card" role="status">برای مشاهده بخش‌ها، سازمان موردنظر را انتخاب کنید.</section>
            )}
          </>
        )}
      </main>
    </div>
  );
}

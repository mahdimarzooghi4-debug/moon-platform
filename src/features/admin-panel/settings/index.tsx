import { InternalUserRequests } from "../../../components/InternalUserRequests";
import { AdminSidebar } from "../components/AdminSidebar";
import { FooterContactSettingsEditor } from "./FooterContactSettingsEditor";
import "../index.css";
import "../final-flow.css";
import "./settings.css";

export default function AdminSettings() {
  return (
    <div className="admin-panel-shell admin-settings-page" data-node-id="2266:2">
      <main className="admin-final-main admin-settings-main" dir="rtl">
        <header className="admin-final-header">
          <div className="admin-final-heading">
            <h1>تنظیمات سامانه</h1>
            <p>مدیریت کاربران داخلی و اطلاعات تماس نمایش‌داده‌شده در فوتر عمومی ماه</p>
          </div>
        </header>

        <section className="admin-settings-live-grid">
          <InternalUserRequests panel="moon" />
          <article className="admin-settings-live-card">
            <header>
              <h2>مدیریت تماس با ما در فوتر</h2>
              <p>اطلاعاتی که در بخش ارتباط با ما در تمام صفحات عمومی نمایش داده می‌شوند</p>
            </header>
            <FooterContactSettingsEditor />
          </article>
        </section>

        <aside className="admin-settings-note">
          <strong>قاعده مدیریت تنظیمات</strong>
          <span>ایجاد کاربر داخلی با نقش مصوب سامانه انجام می‌شود. تغییر اطلاعات عمومی فوتر نسخه‌بندی و در سابقه مدیریتی ثبت می‌شود؛ این صفحه اختیارات عملیاتی نقش‌ها را تغییر نمی‌دهد.</span>
        </aside>
      </main>
      <AdminSidebar active="settings" />
    </div>
  );
}

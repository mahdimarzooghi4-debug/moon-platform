import { Link } from "react-router-dom";
import { AdminSidebar } from "../components/AdminSidebar";
import "../index.css";
import "../users-flow.css";
import "../final-flow.css";

const fields = [
  ["شرکت", "یک کاربر فعال؛ سوابق مشارکت و رسیدهای متعلق به شرکت"],
  ["استارتاپ", "یک کاربر فعال؛ پروژه‌ها و گزارش‌های اجرایی خودش"],
  ["آینه", "مدیر اصلی و اختیارات تفویض‌شده؛ ارزیابی و تأیید تخصصی"],
  ["سازمان", "مدیر اصلی و اختیارات تفویض‌شده؛ ثبت دریافت و پرداخت مستقیم"],
  ["مدیریت ماه", "مدیر اصلی، کاربران داخلی، صندوق، درآمد و نظارت کلان"],
] as const;

export default function AdminAccessPolicy() {
  return (
    <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace" data-node-id="2273:674">
      <main data-name="Main Content" className="aineh-review-main admin-users-main admin-access-policy-main" dir="rtl">
        <header className="admin-users-header">
          <div className="admin-users-heading">
            <h1>سیاست سطح دسترسی</h1>
            <p>تعریف مرز دسترسی نقش‌ها و اصول کنترل دسترسی سامانه</p>
          </div>
          <div className="admin-users-actions">
            <Link className="admin-users-button admin-users-button-wide" to="/panel/admin/settings">بازگشت به تنظیمات</Link>
          </div>
        </header>

        <section className="admin-form-card">
          <h2>مرز دسترسی نقش‌ها</h2>
          <p>هر نقش فقط به داده‌ها و عملیات موردنیاز وظیفه خود دسترسی دارد.</p>
          <div className="admin-form-grid">
            {fields.map(([label, value]) => (
              <div className="admin-form-field" key={label}>
                <label>{label}</label>
                <div className="admin-detail-value admin-access-policy-field">{value}</div>
              </div>
            ))}
          </div>
        </section>

        <aside className="admin-info-note admin-info-note-tall">تفویض اختیار به معنی ایجاد اختیار قانونی نیست. ماه جایگزین عملیات مالی سازمان یا تصمیم تخصصی آینه نمی‌شود. صندوق بخشی از مدیریت ماه است، نه پنل مستقل.</aside>

        <section className="admin-form-actions admin-access-actions">
          <Link className="admin-users-button" to="/panel/admin/settings">بازگشت تنظیمات</Link>
          <Link className="admin-users-button" to="/panel/admin/settings/principal-appointments">انتصاب مدیران آینه و سازمان‌ها</Link>
          <p className="admin-form-actions-note">سیاست‌های دسترسی این صفحه فقط برای مرور مدیریتی نمایش داده می‌شوند و ویرایش policy در Backend انجام می‌شود.</p>
        </section>
      </main>
      <AdminSidebar active="settings" shared />
    </div>
  );
}

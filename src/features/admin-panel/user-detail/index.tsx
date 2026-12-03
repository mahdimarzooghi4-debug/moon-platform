import { adminRoleLabel } from "../role-labels";
import { useEffect, useMemo, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { AdminSidebar } from "../components/AdminSidebar";
import {
  getAdminUser,
  setAdminMembershipActive,
  setAdminUserActive,
  type AdminUser,
} from "../api";
import "../index.css";
import "../users-flow.css";
import "../../../panels/creative-house/AinehShell";
import "../../startup-panel/startup-workspace.css";
import "../dashboard-live.css";

const fa = new Intl.NumberFormat("fa-IR");
const organizationTypeLabels: Readonly<Record<string, string>> = {
  creative_house: "خانهٔ خلاق",
  startup: "استارتاپ",
  company: "شرکت",
  emdad: "سازمان دریافت‌کننده",
  supervisor: "سازمان دریافت‌کننده",
  fund: "صندوق",
};

export default function AdminUserDetail() {
  const { userId } = useParams();
  const [user, setUser] = useState<AdminUser | null>(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");

  const refresh = async () => {
    if (!userId) return;
    const next = await getAdminUser(userId);
    setUser(next);
  };

  useEffect(() => {
    let active = true;
    if (!userId) {
      setError("شناسه کاربر معتبر نیست.");
      setLoading(false);
      return () => {
        active = false;
      };
    }

    getAdminUser(userId)
      .then((next) => {
        if (active) setUser(next);
      })
      .catch(() => {
        if (active) setError("دریافت اطلاعات کاربر از سرور ناموفق بود.");
      })
      .finally(() => {
        if (active) setLoading(false);
      });

    return () => {
      active = false;
    };
  }, [userId]);

  const fields = useMemo(() => {
    if (!user) return [];
    const activeMemberships = user.memberships.filter((membership) => membership.isActive);
    return [
      ["نام نمایشی", user.displayName || "ثبت نشده"],
      
      ["شماره موبایل", user.mobile?.replace(/[0-9]/g, digit => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)]) ?? "در دسترس نیست"],
      ["سازمان‌های فعال", activeMemberships.map((membership) => membership.organizationName).join("، ") || "بدون سازمان"],
      ["نقش‌های فعال", [...(user.isSystemAdmin ? ["مدیر ماه"] : []), ...activeMemberships.map((membership) => adminRoleLabel(membership.roleCode, membership.roleName))].join("، ") || "بدون نقش سازمانی"],
      ["تعداد عضویت‌ها", fa.format(user.memberships.length)],
      ["وضعیت حساب", user.isActive ? "فعال" : "غیرفعال"],
    ] as const;
  }, [user]);

  const toggleUser = async () => {
    if (!user || saving) return;
    setSaving(true);
    setError("");
    try {
      await setAdminUserActive(user.userId, !user.isActive);
      await refresh();
    } catch {
      setError(user.isActive ? "غیرفعال‌کردن حساب انجام نشد." : "فعال‌کردن حساب انجام نشد.");
    } finally {
      setSaving(false);
    }
  };

  const toggleMembership = async (membershipId: string, nextActive: boolean) => {
    if (saving) return;
    setSaving(true);
    setError("");
    try {
      await setAdminMembershipActive(membershipId, nextActive);
      await refresh();
    } catch {
      setError("تغییر وضعیت عضویت انجام نشد.");
    } finally {
      setSaving(false);
    }
  };

  return (
    <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
      <main data-name="Main Content" className="aineh-review-main admin-user-workspace">
        <header className="aineh-page-header">
          <div >
            <h1>جزئیات کاربر</h1>
            <p>مدیریت حساب و دسترسی‌های سازمانی کاربر</p>
          </div>
          <div className="admin-users-actions">
            <Link className="admin-users-button admin-users-button-wide" to="/panel/admin/users">بازگشت به کاربران</Link>
          </div>
        </header>

        <section className="admin-form-card">
          <h2>اطلاعات حساب کاربری</h2>
          {loading ? <p className="admin-form-actions-note">در حال دریافت اطلاعات…</p> : null}
          {error ? <p className="admin-form-actions-note">{error}</p> : null}
          <div className="admin-form-grid">
            {fields.map(([label, value]) => (
              <div className="admin-form-field" key={label}>
                <label>{label}</label>
                <div className="admin-detail-value">{value}</div>
              </div>
            ))}
          </div>
        </section>

        {user ? (
          <section className="admin-users-table-card">
            <h2>عضویت‌ها و نقش‌ها</h2>
            <div className="admin-users-table admin-membership-table">
              <div className="admin-users-row admin-users-table-head"><span>سازمان</span><span>نوع</span><span>نقش</span><span>وضعیت</span><span>اقدام</span></div>
              {user.memberships.map((membership) => (
                <div className="admin-users-row" key={membership.membershipId}>
                  <span>{membership.organizationName}</span>
                  <span>{organizationTypeLabels[membership.organizationType] ?? "سایر مجموعه‌ها"}</span>
                  <span>{adminRoleLabel(membership.roleCode, membership.roleName)}</span>
                  <span className={`admin-status-pill ${membership.isActive ? "admin-status-active" : "admin-status-review"}`}>{membership.isActive ? "فعال" : "غیرفعال"}</span>
                  <button className="admin-user-action" type="button" disabled={saving} onClick={() => toggleMembership(membership.membershipId, !membership.isActive)}>{membership.isActive ? "لغو دسترسی" : "فعال‌سازی"}</button>
                </div>
              ))}
            </div>
          </section>
        ) : null}


        <section className="admin-form-actions">
          <button className="admin-users-button admin-users-button-primary" type="button" disabled={!user || saving} onClick={toggleUser}>{saving ? "در حال ثبت…" : user?.isActive ? "لغو دسترسی کاربر" : "تأیید دسترسی کاربر"}</button>
          <Link className="admin-users-button" to="/panel/admin/users/new">افزودن دسترسی جدید</Link>
        </section>
      </main>
      <AdminSidebar active="users" shared />
    </div>
  );
}

import { adminRoleLabel } from "../role-labels";
import PrincipalAppointments from "../principal-appointments";
import { useEffect, useMemo, useState } from "react";
import { Link } from "react-router-dom";
import { AdminSidebar } from "../components/AdminSidebar";
import { listAdminRoles, listAdminUsers, type AdminRole, type AdminUser } from "../api";
import { downloadCsv } from "../export-csv";
import {
  ADMIN_PROVISIONING_CHANGED,
  ADMIN_PROVISIONING_STORE_KEY,
  readAdminProvisioningRecords,
  type AdminProvisioningRecord,
} from "../provisioning-store";
import "../index.css";
import "../users-flow.css";
import "../../../panels/creative-house/AinehShell";
import "../../startup-panel/startup-workspace.css";
import "../dashboard-live.css";

const ASSET_ROOT = "/assets/admin-panel";
const numberFa = new Intl.NumberFormat("fa-IR");
const isDevelopment = Boolean(import.meta.env.DEV);
const legacyRoleFilterCodes = new Set(["product_owner", "evaluator", "finance", "auditor"]);

function primaryMembership(user: AdminUser) {
  return user.memberships.find((membership) => membership.isActive) ?? user.memberships[0];
}

const faDigits = (value:string) => value.replace(/[0-9]/g, digit => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)]);
function normalizeSearchDigits(value: string) {
  return value
    .replace(/[۰-۹]/g, digit => String("۰۱۲۳۴۵۶۷۸۹".indexOf(digit)))
    .replace(/[٠-٩]/g, digit => String("٠١٢٣٤٥٦٧٨٩".indexOf(digit)));
}
export default function AdminUsersRoles() {
  const [users, setUsers] = useState<AdminUser[]>([]);
  const [roles, setRoles] = useState<AdminRole[]>([]);
  const [provisioned, setProvisioned] = useState<AdminProvisioningRecord[]>([]);
  const [loading, setLoading] = useState(true);
  const [failed, setFailed] = useState(false);
  const [query, setQuery] = useState("");
  const [roleFilter, setRoleFilter] = useState("");
  const [statusFilter, setStatusFilter] = useState("");

  useEffect(() => {
    let active = true;
    const refreshProvisioned = () => { if (active) setProvisioned(isDevelopment ? readAdminProvisioningRecords() : []); };
    const handleStorage = (event: StorageEvent) => { if (event.key === ADMIN_PROVISIONING_STORE_KEY) refreshProvisioned(); };
    refreshProvisioned();
    window.addEventListener(ADMIN_PROVISIONING_CHANGED, refreshProvisioned);
    window.addEventListener("storage", handleStorage);
    Promise.all([listAdminUsers(), listAdminRoles()])
      .then(([nextUsers, nextRoles]) => { if (!active) return; setUsers(nextUsers); setRoles(nextRoles); setFailed(false); })
      .catch(() => { if (active) setFailed(true); })
      .finally(() => { if (active) setLoading(false); });
    return () => { active = false; window.removeEventListener(ADMIN_PROVISIONING_CHANGED, refreshProvisioned); window.removeEventListener("storage", handleStorage); };
  }, []);

  const normalizedQuery = normalizeSearchDigits(query.trim()).toLocaleLowerCase("fa");
  const filteredUsers = useMemo(() => users.filter((user) => {
    const memberships = user.memberships.filter((membership) => membership.isActive);
    const matchesQuery = !normalizedQuery || (user.displayName ?? "").toLocaleLowerCase("fa").includes(normalizedQuery) || user.mobile?.includes(normalizedQuery) || user.externalSubject.toLocaleLowerCase("fa").includes(normalizedQuery) || memberships.some((membership) => membership.organizationName.toLocaleLowerCase("fa").includes(normalizedQuery));
    const matchesRole = !roleFilter || (roleFilter === "system_admin" && user.isSystemAdmin) || memberships.some((membership) => membership.roleCode === roleFilter);
    const matchesStatus = !statusFilter || (statusFilter === "active" ? user.isActive : statusFilter === "inactive" ? !user.isActive : false);
    return matchesQuery && matchesRole && matchesStatus;
  }), [normalizedQuery, roleFilter, statusFilter, users]);

  const filteredProvisioned = useMemo(() => provisioned.filter((record) => {
    const matchesQuery = !normalizedQuery || record.displayName.toLocaleLowerCase("fa").includes(normalizedQuery) || record.mobile.includes(normalizedQuery) || record.organizationName.toLocaleLowerCase("fa").includes(normalizedQuery);
    return matchesQuery && (!roleFilter || record.roleCode === roleFilter) && (!statusFilter || statusFilter === "invited");
  }), [normalizedQuery, provisioned, roleFilter, statusFilter]);

  const activeCount = users.filter((user) => user.isActive).length;
  const blockedCount = users.filter((user) => !user.isActive).length;
  const totalFiltered = filteredUsers.length + filteredProvisioned.length;
  const kpis = [
    { label: "کاربران فعال", value: numberFa.format(activeCount), detail: "حساب همگام‌شده و فعال", icon: "users-active.svg" },
    { label: "دعوت‌شده", value: isDevelopment ? numberFa.format(provisioned.length) : "—", detail: isDevelopment ? "داده محلی محیط توسعه" : "در Production از داده محلی استفاده نمی‌شود", icon: "users-review.svg" },
    { label: "کاربران مسدود", value: numberFa.format(blockedCount), detail: "دسترسی غیرفعال", icon: "users-blocked.svg" },
  ] as const;

  const exportUsers = () => {
    const rows = [
      ...filteredProvisioned.map((record) => ({ name: record.displayName, organization: record.organizationName || "بدون سازمان", role: adminRoleLabel(record.roleCode, record.roleName), status: "دعوت‌شده", identifier: record.mobile, access: "در انتظار ورود" })),
      ...filteredUsers.map((user) => {
        const membership = primaryMembership(user);
        return { name: user.displayName || "کاربر بدون نام", organization: membership?.organizationName ?? "بدون سازمان", role: user.isSystemAdmin ? "مدیر سامانه" : (membership ? adminRoleLabel(membership.roleCode, membership.roleName) : "بدون نقش سازمانی"), status: user.isActive ? "فعال" : "غیرفعال", identifier: user.mobile ?? user.externalSubject, access: (user.isSystemAdmin || membership?.isActive) ? "فعال" : "بدون عضویت" };
      }),
    ];
    downloadCsv("admin-users", [
      { label: "نام", value: (item) => item.name }, { label: "سازمان", value: (item) => item.organization }, { label: "نقش", value: (item) => item.role }, { label: "وضعیت", value: (item) => item.status }, { label: "شماره موبایل", value: (item) => item.identifier }, { label: "دسترسی", value: (item) => item.access },
    ], rows);
  };

  return (
    <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
      <main data-name="Main Content" className="aineh-review-main admin-user-workspace">
        <header className="aineh-page-header">
          <div ><h1>کاربران و نقش‌ها</h1><p>تعریف اشخاص، تخصیص نقش و مدیریت حساب‌های همگام‌شده سامانه ماه</p></div>
          <div className="admin-users-actions"><button className="admin-users-button" type="button" onClick={exportUsers}>خروجی کاربران</button><Link className="admin-users-button admin-users-button-primary" to="/panel/admin/users/new">تعریف کاربر</Link></div>
        </header>

        <section className="admin-users-kpis" aria-label="شاخص‌های کاربران">{kpis.map((kpi) => <article className="admin-users-kpi" key={kpi.label}><img src={`${ASSET_ROOT}/${kpi.icon}`} alt="" /><span>{kpi.label}</span><strong>{loading ? "…" : kpi.value}</strong><small>{kpi.detail}</small></article>)}</section>

        <section className="admin-users-toolbar" aria-label="فیلتر کاربران">
          <input className="admin-users-control" aria-label="جستجو" placeholder="جستجو در نام، موبایل، سازمان یا شناسه" value={query} onChange={(event) => setQuery(event.target.value)} />
          <select className="admin-users-control" aria-label="نقش" value={roleFilter} onChange={(event) => setRoleFilter(event.target.value)}><option value="">همه نقش‌ها</option>{roles.filter((role) => !legacyRoleFilterCodes.has(role.code)).map((role) => <option value={role.code} key={role.roleId}>{adminRoleLabel(role.code, role.name)}</option>)}</select>
          <select className="admin-users-control" aria-label="وضعیت" value={statusFilter} onChange={(event) => setStatusFilter(event.target.value)}><option value="">همه وضعیت‌ها</option><option value="active">فعال</option><option value="invited">دعوت‌شده</option><option value="inactive">غیرفعال</option></select>
          <span className="admin-users-count">{numberFa.format(totalFiltered)} کاربر</span>
        </section>

        <section className="admin-users-table-card">
          <h2>فهرست کاربران سامانه</h2><span className="admin-users-table-count">{loading ? "…" : `${numberFa.format(totalFiltered)} کاربر`}</span>
          {failed ? <p className="admin-form-actions-note">دریافت کاربران همگام‌شده از سرور ناموفق بود؛ فهرست تا زمان اتصال به سرور قابل اتکا نیست.</p> : null}
          <div className="admin-users-table" role="table" aria-label="فهرست کاربران سامانه">
            <div className="admin-users-row admin-users-table-head" role="row"><span>کاربر / سازمان</span><span>نقش</span><span>وضعیت</span><span>شماره موبایل</span><span>دسترسی</span><span>اقدام</span></div>
            {!loading && filteredProvisioned.map((record) => <div className="admin-users-row" role="row" key={record.id}><span className="admin-user-cell"><strong>{record.displayName}</strong><small>{record.organizationName || "بدون سازمان"}</small></span><span title={adminRoleLabel(record.roleCode, record.roleName)}>{adminRoleLabel(record.roleCode, record.roleName)}</span><span className="admin-status-pill admin-status-review">دعوت‌شده</span><span dir="ltr">{faDigits(record.mobile)}</span><span className="admin-access-pill admin-access-limited">در انتظار ورود</span><span className="admin-user-action">{record.notificationStatus === "queued" ? "اعلان در صف" : "پیامک متصل نیست"}</span></div>)}
            {!loading && filteredUsers.map((user) => { const membership = primaryMembership(user); const hasAccess = Boolean(user.isSystemAdmin || membership?.isActive); return <div className="admin-users-row" role="row" key={user.userId}><span className="admin-user-cell"><strong>{user.displayName || "کاربر بدون نام"}</strong><small>{membership?.organizationName ?? "بدون سازمان"}</small></span><span title={user.isSystemAdmin ? "مدیر سامانه" : (membership ? adminRoleLabel(membership.roleCode, membership.roleName) : "بدون نقش سازمانی")}>{user.isSystemAdmin ? "مدیر سامانه" : (membership ? adminRoleLabel(membership.roleCode, membership.roleName) : "بدون نقش سازمانی")}</span><span className={`admin-status-pill ${user.isActive ? "admin-status-active" : "admin-status-review"}`}>{user.isActive ? "فعال" : "غیرفعال"}</span><span dir="ltr">{user.mobile ? faDigits(user.mobile) : "—"}</span><span className={`admin-access-pill ${hasAccess ? "admin-access-full" : "admin-access-limited"}`}>{hasAccess ? "فعال" : "بدون عضویت"}</span><Link className="admin-user-action" to={`/panel/admin/users/${user.userId}`}>مدیریت دسترسی</Link></div>; })}
          </div>
          <div className="admin-pagination"><span>{loading ? "در حال دریافت…" : `نمایش ${numberFa.format(totalFiltered)} کاربر`}</span><div className="admin-pagination-controls"><button className="admin-page-control" type="button" disabled>‹</button><span className="admin-page-number">۱</span><button className="admin-page-control" type="button" disabled>›</button></div></div>
        </section>
        <aside className="admin-info-note">شرکت‌ها مرحله تأیید مدیر سامانه ندارند. مدیر شخص و نقش را تعریف می‌کند و می‌تواند از همین فهرست خروجی فیلترشده بگیرد.</aside>
        <details id="manager-appointments" className="aineh-review-card"><summary>انتصاب و عزل مدیران آینه و سازمان‌ها</summary><PrincipalAppointments embedded/></details>
      </main>
      <AdminSidebar active="users" shared />
    </div>
  );
}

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
import "../users-friendly.css";
import "../organizations/directory-workspace.css";

const ASSET_ROOT = "/assets/admin-panel";
const numberFa = new Intl.NumberFormat("fa-IR");
const isDevelopment = Boolean(import.meta.env.DEV);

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
    { label: "همه کاربران", value: numberFa.format(users.length), detail: "حساب‌های ثبت‌شده", icon: "users-active.svg" },
    { label: "کاربران فعال", value: numberFa.format(activeCount), detail: "حساب همگام‌شده و فعال", icon: "users-active.svg" },
    { label: "دعوت‌شده", value: isDevelopment ? numberFa.format(provisioned.length) : "—", detail: isDevelopment ? "داده محلی محیط توسعه" : "در Production از داده محلی استفاده نمی‌شود", icon: "users-review.svg" },
    { label: "کاربران غیرفعال", value: numberFa.format(blockedCount), detail: "دسترسی غیرفعال", icon: "users-blocked.svg" },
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
      <main data-name="Main Content" className="aineh-review-main admin-user-workspace moon-users-friendly">
        <header className="aineh-page-header">
          <div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>کاربران و نقش‌ها</h1><p>کاربران، نقش‌ها و دسترسی‌های سامانه را در یک جا مدیریت کنید.</p></div>
          <div className="admin-users-actions"><button className="admin-users-button" type="button" disabled={loading||failed} onClick={exportUsers}>خروجی کاربران</button><Link className="aineh-action primary moon-users-add" to="/panel/admin/users/new"><span aria-hidden="true">＋</span> تعریف کاربر</Link></div>
        </header>

        <section className="admin-users-kpis" aria-label="شاخص‌های کاربران">{kpis.filter(kpi=>isDevelopment||kpi.label!=="دعوت‌شده").map((kpi) => <article className="admin-users-kpi" key={kpi.label}><img src={`${ASSET_ROOT}/${kpi.icon}`} alt="" /><span>{kpi.label}</span><strong>{loading ? "…" : failed ? "—" : kpi.value}</strong><small>{kpi.detail}</small></article>)}</section>

        <section className="aineh-review-card moon-users-list-card">
          <div className="aineh-review-heading moon-users-table-heading"><div><h2>فهرست کاربران سامانه</h2><p>برای مشاهده یا تغییر دسترسی هر شخص، پرونده او را باز کنید.</p></div><span className="moon-directory-count">{loading||failed?"—":numberFa.format(totalFiltered)} کاربر</span></div>
          <div className="moon-users-filters" aria-label="فیلتر کاربران">
            <label>جست‌وجو<input className="admin-users-control" aria-label="جستجو" placeholder="نام، موبایل یا سازمان" value={query} onChange={(event) => setQuery(event.target.value)} /></label>
            <label>نقش<select className="admin-users-control" aria-label="نقش" value={roleFilter} onChange={(event) => setRoleFilter(event.target.value)}><option value="">همه نقش‌ها</option>{roles.map((role) => <option value={role.code} key={role.roleId}>{adminRoleLabel(role.code, role.name)}</option>)}</select></label>
            <label>وضعیت<select className="admin-users-control" aria-label="وضعیت" value={statusFilter} onChange={(event) => setStatusFilter(event.target.value)}><option value="">همه وضعیت‌ها</option><option value="active">فعال</option>{isDevelopment&&<option value="invited">دعوت‌شده</option>}<option value="inactive">غیرفعال</option></select></label>
            <button type="button" className="admin-users-button" onClick={()=>{setQuery("");setRoleFilter("");setStatusFilter("");}} disabled={!query&&!roleFilter&&!statusFilter}>پاک کردن فیلترها</button>
          </div>
          <div className="aineh-table-wrap moon-directory-table moon-users-table">
            <table aria-label="فهرست کاربران سامانه"><thead><tr>{["کاربر / سازمان","نقش","وضعیت","شماره موبایل","دسترسی","اقدام"].map(label=><th key={label} scope="col">{label}</th>)}</tr></thead><tbody>
            {(loading||failed||totalFiltered===0)&&<tr><td colSpan={6} className="moon-directory-empty" role={failed?"alert":"status"}>{failed?"دریافت کاربران از سرور ناموفق بود.":loading?"در حال دریافت کاربران…":users.length+provisioned.length===0?"هنوز کاربری ثبت نشده است.":"کاربری مطابق فیلترها یافت نشد."}</td></tr>}
            {!loading && !failed && filteredProvisioned.map((record) => <tr key={record.id}><th scope="row"><div className="moon-user-identity"><span className="moon-user-avatar" aria-hidden="true">●</span><span className="admin-user-cell"><strong>{record.displayName}</strong><small>{record.organizationName || "بدون سازمان"}</small></span></div></th><td title={adminRoleLabel(record.roleCode, record.roleName)}>{adminRoleLabel(record.roleCode, record.roleName)}</td><td><span className="admin-status-pill admin-status-review">دعوت‌شده</span></td><td><span dir="ltr">{faDigits(record.mobile)}</span></td><td><span className="admin-access-pill admin-access-limited">در انتظار ورود</span></td><td><span className="admin-user-action">{record.notificationStatus === "queued" ? "اعلان در صف" : "پیامک متصل نیست"}</span></td></tr>)}
            {!loading && !failed && filteredUsers.map((user) => { const membership = primaryMembership(user); const hasAccess = Boolean(user.isSystemAdmin || membership?.isActive); return <tr key={user.userId}><th scope="row"><div className="moon-user-identity"><span className="moon-user-avatar" aria-hidden="true">●</span><span className="admin-user-cell"><strong>{user.displayName || "کاربر بدون نام"}</strong><small>{membership?.organizationName ?? "بدون سازمان"}</small></span></div></th><td title={user.isSystemAdmin ? "مدیر سامانه" : (membership ? adminRoleLabel(membership.roleCode, membership.roleName) : "بدون نقش سازمانی")}>{user.isSystemAdmin ? "مدیر سامانه" : (membership ? adminRoleLabel(membership.roleCode, membership.roleName) : "بدون نقش سازمانی")}</td><td><span className={`admin-status-pill ${user.isActive ? "admin-status-active" : "admin-status-review"}`}>{user.isActive ? "فعال" : "غیرفعال"}</span></td><td><span dir="ltr">{user.mobile ? faDigits(user.mobile) : "—"}</span></td><td><span className={`admin-access-pill ${hasAccess ? "admin-access-full" : "admin-access-limited"}`}>{hasAccess ? "فعال" : "بدون عضویت"}</span></td><td><Link className="admin-user-action" to={`/panel/admin/users/${user.userId}`}>مدیریت دسترسی</Link></td></tr>; })}

            </tbody></table>
          </div>
        </section>
        <aside className="moon-users-help"><span aria-hidden="true">ⓘ</span><div><strong>مدیریت دسترسی‌ها</strong><p>شرکت‌ها مرحله تأیید مدیر سامانه ندارند. برای تعیین مدیر آینه یا سازمان از بخش انتصاب مدیران استفاده کنید.</p></div><a className="aineh-action" href="#manager-appointments">انتصاب مدیران</a></aside>
        <details id="manager-appointments" className="aineh-review-card"><summary>انتصاب و عزل مدیران آینه و سازمان‌ها</summary><PrincipalAppointments embedded/></details>
      </main>
      <AdminSidebar active="users" shared />
    </div>
  );
}

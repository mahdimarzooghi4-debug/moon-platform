import { Link, useLocation } from "react-router-dom";
import { logout } from "../../../auth/oidc";
import "../../../panels/creative-house/index.css";
import "../../../panels/creative-house/project-evaluations/live-review.css";
import "../../../panels/creative-house/workspace.css";
import "../dashboard-live.css";
import "../shared-workspace.css";

const ASSET_ROOT = "/assets/admin-panel";

type AdminSidebarProps = {
  shared?: boolean;
  active:
    | "dashboard"
    | "users"
    | "companies"
    | "startups"
    | "organizations"
    | "projects"
    | "funding"
    | "individual-participations"
    | "revenues"
    | "fund"
    | "reports"
    | "support"
    | "content"
    | "settings";
};

const sidebarItems = [
  { key: "dashboard", label: "داشبورد", to: "/panel/admin", icon: "nav-dashboard.svg" },
  { key: "users", label: "کاربران و دسترسی‌ها", to: "/panel/admin/users", icon: "nav-users.svg" },
  { key: "companies", label: "شرکت‌ها", to: "/panel/admin/companies", icon: "nav-organizations.svg" },
  { key: "startups", label: "استارتاپ‌ها", to: "/panel/admin/startups", icon: "nav-organizations.svg" },
  { key: "organizations", label: "سازمان‌ها", to: "/panel/admin/organizations", icon: "nav-organizations.svg" },
  { key: "projects", label: "پروژه‌ها", to: "/panel/admin/projects", icon: "nav-projects.svg" },
  { key: "funding", label: "تأمین مالی", to: "/panel/admin/funding", icon: "nav-funding.svg" },
  { key: "individual-participations", label: "مشارکت افراد حقیقی", to: "/panel/admin/individual-participations", icon: "nav-participations.svg" },
  { key: "revenues", label: "درآمدها", to: "/panel/admin/revenues", icon: "nav-revenues.svg" },
  { key: "reports", label: "گزارش‌ها", to: "/panel/admin/reports", icon: "nav-reports.svg" },
  { key: "support", label: "درخواست‌های پشتیبانی", to: "/panel/admin/support-requests", icon: null },
  { key: "content", label: "مدیریت محتوا", to: "/panel/admin/content", icon: null },
  { key: "settings", label: "تنظیمات", to: "/panel/admin/settings", icon: "nav-settings.svg" },
] as const;

export function AdminSidebar({ active, shared = false }: AdminSidebarProps) {
  const { pathname } = useLocation();
  const selected = pathname === "/panel/admin/company-applications" ? "companies" : active;
  const handleLogout = () => {
    logout();
  };

  if (shared) return <aside data-name="colored-sidebar" className="aineh-review-sidebar aineh-sidebar admin-shared-sidebar">
    <Link to="/panel/admin" data-name="brand-logo" className="aineh-review-brand"><img src="/assets/creative-house/dashboard/logo.png" alt="سامانه ماه" /></Link>
    <div data-name="panel-identity"><p>مدیر سامانه ماه</p></div>
    <nav aria-label="پنل مدیر ماه">
      {sidebarItems.map(item => <Link key={item.key} to={item.to} aria-current={item.key === selected ? "page" : undefined}>
        <img src={ASSET_ROOT+"/"+(item.icon ?? "nav-projects.svg")} alt="" /><span>{item.label}</span>
      </Link>)}
    </nav>
    <button type="button" data-name="logout-nav" onClick={handleLogout}>خروج از سیستم</button>
  </aside>;

  return (
    <aside
      className="admin-sidebar"
      aria-label="ناوبری پنل ادمین"
      style={{ order: 2, flex: "0 0 224px", direction: "ltr" }}
    >
      <div className="admin-brand">
        <img src={`${ASSET_ROOT}/logo.png`} alt="سامانه ماه" />
      </div>

      <div className="admin-identity" dir="rtl">ادمین سامانه ماه</div>

      <nav className="admin-nav">
        {sidebarItems.map((item) => (
          <Link
            key={item.key}
            to={item.to}
            className={`admin-nav-item${item.key === selected ? " is-active" : ""}`}
            style={{ justifyContent: "flex-end", direction: "ltr" }}
          >
            <span style={{ direction: "rtl", textAlign: "right" }}>{item.label}</span>
            {item.icon ? (
              <img src={`${ASSET_ROOT}/${item.icon}`} alt="" />
            ) : (
              <span className="admin-content-icon" aria-hidden="true">
                <i />
                <i />
              </span>
            )}
          </Link>
        ))}
      </nav>

      <div className="admin-sidebar-spacer" />

      <button
        className="admin-logout"
        type="button"
        aria-label="خروج از سیستم"
        onClick={handleLogout}
        style={{ justifyContent: "center", direction: "rtl" }}
      >
        <span style={{ direction: "rtl", textAlign: "center", width: "auto" }}>خروج از سیستم</span>
      </button>
    </aside>
  );
}

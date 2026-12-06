import { Link } from "react-router-dom";
import { logout } from "../../../auth/oidc";

const SHARED_ASSETS = "/assets/creative-house/dashboard";
const COMPANY_ASSETS = "/assets/company-panel";

type CompanySidebarProps = {
  companyName?: string;
  active: "dashboard" | "projects" | "participations" | "reports" | "certificates" | "account";
};

const sidebarItems = [
  { key: "dashboard", label: "داشبورد", to: "/panel/company", icon: "nav-dashboard.svg" },
  { key: "projects", label: "پروژه‌ها", to: "/panel/company/projects", icon: "nav-projects.svg" },
  { key: "participations", label: "مشارکت‌های شرکت", to: "/panel/company/participations", icon: "nav-participations.svg" },
  { key: "reports", label: "گزارش مالی", to: "/panel/company/reports", icon: "nav-reports.svg" },
  { key: "certificates", label: "گواهی مالیاتی", to: "/panel/company/certificates", icon: "nav-certificate.svg" },
  { key: "account", label: "تنظیمات", to: "/panel/company/account", icon: "nav-settings.svg" },
] as const;

export function CompanySidebar({ active, companyName }: CompanySidebarProps) {
  const handleLogout = () => {
    logout();
  };

  return (
    <aside className="company-sidebar" aria-label="ناوبری پنل شرکت" dir="rtl">
      <div className="company-brand">
        <img src={`${SHARED_ASSETS}/logo.png`} alt="سامانه ماه" />
      </div>

      <div className="company-identity"><strong>{companyName ?? "پنل شرکت‌ها"}</strong><span>پنل شرکت</span></div>

      <nav className="company-nav" dir="rtl">
        {sidebarItems.map((item) => (
          <Link
            key={item.key}
            to={item.to}
            className={`company-nav-item${item.key === active ? " is-active" : ""}`}
            aria-current={item.key === active ? "page" : undefined}
          >
            <img src={`${item.key === "participations" || item.key === "certificates" ? COMPANY_ASSETS : SHARED_ASSETS}/${item.icon}`} alt="" />
            <span>{item.label}</span>
          </Link>
        ))}
      </nav>

      <div className="company-sidebar-spacer" />

      <button
        className="company-logout"
        type="button"
        onClick={handleLogout}
      >
        <img
          src={`${SHARED_ASSETS}/nav-logout.svg`}
          alt=""
        />
        <span>خروج از سیستم</span>
      </button>
    </aside>
  );
}

import { Link } from "react-router-dom";
import { logout } from "../../../auth/oidc";

const ASSET_ROOT = "/assets/company-panel";

type CompanySidebarProps = {
  companyName?: string;
  active: "dashboard" | "projects" | "participations" | "reports" | "certificates" | "account";
};

const sidebarItems = [
  { key: "dashboard", label: "داشبورد", to: "/panel/company", icon: "nav-dashboard.svg" },
  { key: "projects", label: "پروژه‌های اثر اجتماعی", to: "/panel/company/projects", icon: "nav-social-projects.svg" },
  { key: "participations", label: "مشارکت‌های شرکت", to: "/panel/company/participations", icon: "nav-participations.svg" },
  { key: "reports", label: "گزارش مالی و اثر", to: "/panel/company/reports", icon: "nav-reports.svg" },
  { key: "certificates", label: "گواهی ماده ۱۷۲", to: "/panel/company/certificates", icon: "nav-certificate.svg" },
  { key: "account", label: "حساب شرکت", to: "/panel/company/account", icon: "nav-account.svg" },
] as const;

export function CompanySidebar({ active, companyName }: CompanySidebarProps) {
  const handleLogout = () => {
    logout();
  };

  return (
    <aside className="company-sidebar" aria-label="ناوبری پنل شرکت" dir="rtl">
      <div className="company-brand">
        <img src={`${ASSET_ROOT}/logo.png`} alt="سامانه ماه" />
      </div>

      <div className="company-identity">{companyName ?? "حساب شرکت"}</div>

      <nav className="company-nav" dir="rtl">
        {sidebarItems.map((item) => (
          <Link
            key={item.key}
            to={item.to}
            className={`company-nav-item${item.key === active ? " is-active" : ""}`}
          >
            <img src={`${ASSET_ROOT}/${item.icon}`} alt="" />
            <span>{item.label}</span>
          </Link>
        ))}
      </nav>

      <div className="company-sidebar-spacer" />

      <button
        className="company-logout"
        type="button"
        onClick={handleLogout}
        style={{ position: "relative", justifyContent: "center" }}
      >
        <img
          src={`${ASSET_ROOT}/nav-logout.svg`}
          alt=""
          style={{ position: "absolute", right: 12 }}
        />
        <span style={{ flex: "0 0 auto", width: "auto", textAlign: "center" }}>خروج از سیستم</span>
      </button>
    </aside>
  );
}

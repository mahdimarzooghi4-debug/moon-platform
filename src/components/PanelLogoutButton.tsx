import { logout } from "../auth/oidc";
import "./panel-logout-button.css";

export function PanelLogoutButton({ className = "", onLogout = logout }: {
  className?: string;
  onLogout?: () => void;
}) {
  return <button type="button" data-name="logout-nav"
    className={("moon-panel-logout " + className).trim()}
    onClick={onLogout} dir="rtl">خروج از سیستم</button>;
}

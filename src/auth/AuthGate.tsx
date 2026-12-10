import type { ReactNode } from "react";
import { createContext, useEffect, useLayoutEffect, useState } from "react";
import { useLocation } from "react-router-dom";
import MehradConfirmPage from "./MehradConfirmPage";
import {
  getCurrentIdentity,
  panelRolesFromIdentity,
  syncIdentity,
} from "./api";
import {
  type AccountType,
  canAccessPanelPath,
  clearSession,
  completeLogin,
  defaultPanelForRoles,
  getValidSession,
  maintainPanelSession,
  setSessionPanelRoles,
  safePanelReturnTo,
} from "./oidc";

const DEV_PANEL_PREVIEW_KEY = "moon.auth.dev-panel-preview";

// Only the already-admitted Aineh frame survives route revalidation; its outlet stays closed.
export const AinehRouteAdmission = createContext(false);
const isAinehPath = (path: string) => path === "/panel/creative-house" || path.startsWith("/panel/creative-house/");
const isStartupPath = (path: string) => path === "/panel/startup" || path.startsWith("/panel/startup/");
const persistentPanel = (path: string) => isAinehPath(path) ? "aineh" : isStartupPath(path) ? "startup" : null;

function rolesForAccountType(roles: string[], accountType: AccountType) {
  if (accountType === "company") {
    return roles.filter((role) => role === "company");
  }

  if (accountType === "startup") {
    return roles.filter((role) => role === "startup");
  }

  return roles.filter((role) => role !== "company" && role !== "startup");
}

function canUseDevPanelPreview(pathname: string) {
  if (!import.meta.env.DEV) return false;

  const accountType = sessionStorage.getItem(DEV_PANEL_PREVIEW_KEY) as AccountType | null;
  if (accountType === "company") {
    return pathname === "/panel/company" || pathname.startsWith("/panel/company/");
  }
  if (accountType === "startup") {
    return pathname === "/panel/startup" || pathname.startsWith("/panel/startup/");
  }
  if (accountType === "internal") {
    return [
      "/panel/admin",
      "/panel/creative-house",
      "/panel/fund-manager",
      "/panel/emdad",
      "/panel/organization",
    ].some((prefix) => pathname === prefix || pathname.startsWith(`${prefix}/`));
  }
  return false;
}

function LoadingScreen({ failed = false }: { failed?: boolean }) {
  return (
    <main
      dir="rtl"
      className="min-h-screen flex items-center justify-center bg-[#F6F9FB] text-[#4D5A6D]"
      style={{ fontFamily: "'Vazirmatn', sans-serif" }}
    >
      <p>{failed ? "ورود کامل نشد؛ در حال بازگشت..." : "در حال بررسی دسترسی امن..."}</p>
    </main>
  );
}

function CallbackScreen() {
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    let active = true;

    completeLogin(window.location.search)
      .then(async ({ session, pending }) => {
        const identity = await syncIdentity(session);
        if (!active) return;

        if (!identity.isActive) {
          clearSession();
          window.location.replace("/auth?error=forbidden");
          return;
        }
        const panelRoles = panelRolesFromIdentity(identity);
        setSessionPanelRoles(panelRoles);

        // Explicit account linkage does not require or grant panel access.
        if (pending.returnTo === "/mehrad/confirm") {
          window.location.replace("/mehrad/confirm");
          return;
        }

        const accountRoles = rolesForAccountType(panelRoles, pending.accountType);
        const requested = safePanelReturnTo(pending.returnTo);
        const destination =
          requested && canAccessPanelPath(panelRoles, new URL(requested, window.location.origin).pathname)
            ? requested
            : defaultPanelForRoles(accountRoles) ?? defaultPanelForRoles(panelRoles);

        if (!destination) {
          clearSession();
          window.location.replace("/auth?error=no-panel-access");
          return;
        }

        window.location.replace(destination);
      })
      .catch(() => {
        if (!active) return;
        clearSession();
        setFailed(true);
        window.setTimeout(() => window.location.replace("/auth?error=callback"), 800);
      });

    return () => {
      active = false;
    };
  }, []);

  return <LoadingScreen failed={failed} />;
}

function ProtectedPanelGate({ children, pathname }: { children: ReactNode; pathname: string }) {
  const [approvedPath, setApprovedPath] = useState<string | null>(null);
  const [admitted, setAdmitted] = useState(false);
  const persistent = persistentPanel(pathname);

  // Reset before paint, including a fast back/forward navigation to a previously approved path.
  useLayoutEffect(() => { setApprovedPath(null); }, [pathname]);
  useEffect(() => {
    let active = true;
    getValidSession()
      .then((session) => {
        if (!active) return null;
        if (!session) {
          const returnTo = `${window.location.pathname}${window.location.search}`;
          window.location.replace(`/auth?returnTo=${encodeURIComponent(returnTo)}`);
          return null;
        }
        return getCurrentIdentity(session);
      })
      .then((identity) => {
        if (!active || !identity) return;

        const panelRoles = panelRolesFromIdentity(identity);
        setSessionPanelRoles(panelRoles);

        if (!identity.isActive || !canAccessPanelPath(panelRoles, pathname)) {
          window.location.replace("/auth?error=forbidden");
          return;
        }

        setApprovedPath(pathname);
        setAdmitted(true);
      })
      .catch(() => {
        if (!active) return;
        clearSession();
        const returnTo = `${window.location.pathname}${window.location.search}`;
        window.location.replace(`/auth?error=session&returnTo=${encodeURIComponent(returnTo)}`);
      });

    return () => {
      active = false;
    };
  }, [pathname]);

  const allowed = approvedPath === pathname;
  useEffect(() => {
    if (!allowed) return;
    return maintainPanelSession(() => {
      const returnTo = window.location.pathname + window.location.search;
      window.location.replace(`/auth?returnTo=${encodeURIComponent(returnTo)}`);
    });
  }, [allowed]);
  if (persistent && admitted) {
    return <AinehRouteAdmission.Provider value={allowed}>{children}</AinehRouteAdmission.Provider>;
  }
  return allowed ? <>{children}</> : <LoadingScreen />;
}

export function AuthGate({ children }: { children: ReactNode }) {
  const { pathname } = useLocation();

  if (pathname === "/mehrad/confirm") {
    return <MehradConfirmPage />;
  }

  if (pathname === "/auth/callback") {
    return <CallbackScreen />;
  }

  if (!pathname.startsWith("/panel/")) {
    return <>{children}</>;
  }

  if (canUseDevPanelPreview(pathname)) {
    return persistentPanel(pathname) ? <AinehRouteAdmission.Provider value={true}>{children}</AinehRouteAdmission.Provider> : <>{children}</>;
  }

  return <ProtectedPanelGate key={persistentPanel(pathname) ?? pathname} pathname={pathname}>{children}</ProtectedPanelGate>;
}

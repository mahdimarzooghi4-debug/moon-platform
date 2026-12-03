import { useEffect } from "react";
import { BrowserRouter, useLocation } from "react-router-dom";
import { AppProviders } from "./app/AppProviders";
import { AppRouter } from "./app/router";
import { AuthGate } from "./auth/AuthGate";
import "./shared/public-mobile.css";
import "./app/panel-actions.css";
import ManagedPublicContent from "./shared/ManagedPublicContent";
import PublicFooter from "./shared/PublicFooter";
import PublicPageInteractions from "./shared/PublicPageInteractions";
import StartupTeamMemberAddPage from "./features/startup-registration/states/step2/team-member";
import ProjectImpactDocumentsPage from "./project-impact-report/documents";
import HowItWorksInteractions from "./how-it-works/HowItWorksInteractions";
import FaqInteractions from "./faq/FaqInteractions";

const STARTUP_TEAM_MEMBER_PATH = "/register/startup/states/step2/team-member/new";
const PROJECT_IMPACT_DOCUMENTS_PATH = "/projects/impact-report/documents";

export default function App() {
  return <BrowserRouter><AppShell /></BrowserRouter>;
}

function AppShell() {
  const { pathname } = useLocation();

  useEffect(() => {
    const isPublicPage = !pathname.startsWith("/panel/");
    document.body.classList.toggle("mah-public-rtl", isPublicPage);
    document.body.classList.toggle("mah-panel-actions", !isPublicPage);
    return () => document.body.classList.remove("mah-public-rtl", "mah-panel-actions");
  }, [pathname]);

  const isStartupTeamMemberPage = pathname === STARTUP_TEAM_MEMBER_PATH;
  const isProjectImpactDocumentsPage = pathname === PROJECT_IMPACT_DOCUMENTS_PATH;

  const standalonePage = isStartupTeamMemberPage ? (
    <StartupTeamMemberAddPage />
  ) : isProjectImpactDocumentsPage ? (
    <ProjectImpactDocumentsPage />
  ) : null;

  return (
    <AppProviders>
      <AuthGate>
        <ManagedPublicContent />
        <PublicPageInteractions />
        <HowItWorksInteractions />
        <FaqInteractions />
        {standalonePage ?? <AppRouter />}
        <PublicFooter />
      </AuthGate>
    </AppProviders>
  );
}

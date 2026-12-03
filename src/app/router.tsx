import { lazy, Suspense, useLayoutEffect } from "react";
import { Navigate, Route, Routes, useLocation } from "react-router-dom";
import MobilePublicHeader from "../shared/MobilePublicHeader";
import { AdminSidebar } from "../features/admin-panel/components/AdminSidebar";
const OperationalUnavailablePage = lazy(() => import("../features/operational-unavailable"));
const MoonOwnFinancePage = lazy(() => import("../features/admin-panel/own-finance"));
const CompanyRegistrationPage = lazy(() => import("../features/company-registration/LiveRegistration"));
import StartupRegistrationPage from "../features/startup-registration";
import AuthEntryPage from "../page";
import { AinehLayout } from "../panels/creative-house/AinehShell";
import { StartupLayout } from "../features/startup-panel/StartupLayout";

const StartupRegistrationStep2Page = lazy(() => import("../features/startup-registration/states/step2"));
const StartupRegistrationStep3Page = lazy(() => import("../features/startup-registration/states/step3"));
const StartupRegistrationStep4Page = lazy(() => import("../features/startup-registration/states/step4"));
const StartupRegistrationSuccessPage = lazy(() => import("../features/startup-registration/states/success"));
const LandingPage = lazy(() => import("../landing/MahLandingPage"));
const AboutPage = lazy(() => import("../about/MahAbout"));
const ForCompaniesPage = lazy(() => import("../companies/MahForCompanies"));
const ForStartupsPage = lazy(() => import("../startups/MahForStartups"));
const HowItWorksPage = lazy(() => import("../how-it-works/MahHowItWorks"));
const ImpactOverviewPage = lazy(() => import("../impact-overview"));
const ImpactReportsListPage = lazy(() => import("../impact-reports-list"));
const ImpactReportsListLoadingPage = lazy(() => import("../impact-reports-list/states/loading"));
const ImpactReportsListEmptyPage = lazy(() => import("../impact-reports-list/states/empty"));
const ImpactReportsListNoResultsPage = lazy(() => import("../impact-reports-list/states/no-results"));
const ImpactReportsListErrorPage = lazy(() => import("../impact-reports-list/states/error"));
const ProjectImpactReportPage = lazy(() => import("../project-impact-report"));
const ProjectImpactReportFinalPage = lazy(() => import("../project-impact-report/states/final"));
const ProjectImpactReportPendingPage = lazy(() => import("../project-impact-report/states/pending"));
const ProjectImpactReportPrintPage = lazy(() => import("../project-impact-report/print"));
const ParticipationCheckoutPage = lazy(() => import("../participation-checkout"));
const ResidualChoicePage = lazy(() => import("../participation-checkout/ResidualChoice"));
const ParticipationPaymentStatusPage = lazy(() => import("../participation-checkout/PaymentStatus"));
const ParticipationUnavailablePage = lazy(() => import("../participation-checkout/PaymentUnavailable"));
const FaqPage = lazy(() => import("../faq"));
const ContactSupportPage = lazy(() => import("../contact-support"));
const NewsListPage = lazy(() => import("../news-list/LiveNewsList"));
const NewsDetailsPage = lazy(() => import("../news-details/LiveNewsDetails"));
const PrivacyPolicyPage = lazy(() => import("../privacy-policy"));
const TermsPage = lazy(() => import("../terms"));
const Article172GuidePage = lazy(() => import("../article-172-guide"));
const CompanyCertificateUnavailablePage = lazy(() => import("../features/article-172/Unavailable").then(module => ({ default: module.CompanyCertificateUnavailable })));
const SearchResultsPage = lazy(() => import("../search-results"));
const SearchResultsInitialPage = lazy(() => import("../search-results/states/initial"));
const SearchResultsLoadingPage = lazy(() => import("../search-results/states/loading"));
const SearchResultsErrorPage = lazy(() => import("../search-results/states/error"));
const SearchResultsEmptyPage = lazy(() => import("../search-results/states/empty"));
const RegistrationTrackPage = lazy(() => import("../features/startup-registration/TrackingPage"));
const NotFoundPage = lazy(() => import("../not-found"));
const StartupsDirectoryPage = lazy(() => import("../startups-directory"));
const StartupDirectorySampleProfilePage = lazy(() => import("../startups-directory/SampleProfile"));
const StartupPublicProfilePage = lazy(() => import("../startup-public-profile"));
const StartupPublicProfileNoProjectsPage = lazy(() => import("../startup-public-profile/states/no-projects"));
const StartupPublicProfileUnavailablePage = lazy(() => import("../startup-public-profile/states/unavailable"));
const StartupShareSheetPage = lazy(() => import("../startup-share-sheet"));
const ProjectsPage = lazy(() => import("../features/projects/MahProjects"));
const ProjectsLoadingPage = lazy(() => import("../features/projects/states/loading"));
const ProjectsEmptyPage = lazy(() => import("../features/projects/states/empty"));
const ProjectsErrorPage = lazy(() => import("../features/projects/states/error"));
const ProjectDetailsPage = lazy(() => import("../features/projects/PublicProjectDetail"));
const LinkedReportPage = lazy(() => import("../features/projects/PublicLinkedReport"));

const StartupPanelDashboardPage = lazy(() => import("../features/startup-panel"));
const StartupPanelProjectsPage = lazy(() => import("../features/startup-panel/projects"));
const StartupExecutionWorkspacePage = lazy(() => import("../features/startup-panel/execution-workspace"));
const StartupProjectCreatePage = lazy(() => import("../features/startup-panel/project-create"));
const StartupProjectDetailPage = lazy(() => import("../features/startup-panel/project-detail"));
const StartupFinancePage = lazy(() => import("../features/startup-panel/finance"));
const StartupSettingsPage = lazy(() => import("../features/startup-panel/settings"));

const CompanyPanelDashboardPage = lazy(() => import("../features/company-panel"));
const CompanyProjectsPage = CompanyPanelDashboardPage;
const CompanyProjectDetailPage = CompanyPanelDashboardPage;
const CompanyProjectParticipationPage = CompanyPanelDashboardPage;
const CompanyPaymentSuccessPage = CompanyPanelDashboardPage;
const CompanyPaymentReceiptPage = CompanyPanelDashboardPage;
const CompanyParticipationsPage = CompanyPanelDashboardPage;
const CompanyParticipationDetailPage = CompanyPanelDashboardPage;
const CompanyReportsPage = CompanyPanelDashboardPage;
const CompanyReportDetailPage = CompanyPanelDashboardPage;
const CompanyOrganizationAccountPage = CompanyPanelDashboardPage;
const CompanyEditOrganizationInfoPage = CompanyPanelDashboardPage;
const CompanyEditOrganizationRepresentativePage = CompanyPanelDashboardPage;
const CompanyEditTaxAndDocumentsPage = CompanyPanelDashboardPage;

const AdminPanelDashboardPage = lazy(() => import("../features/admin-panel"));
const AdminUsersRolesPage = lazy(() => import("../features/admin-panel/users"));
const AdminAddUserPage = lazy(() => import("../features/admin-panel/users-new"));
const AdminUserDetailPage = lazy(() => import("../features/admin-panel/user-detail"));
const AdminOrganizationsPage = lazy(() => import("../features/admin-panel/organizations"));
const CompanyApplicationsPage = lazy(() => import("../features/admin-panel/company-applications"));
const AdminOrganizationDetailPage = lazy(() => import("../features/admin-panel/organization-detail"));
const AdminProjectsPage = lazy(() => import("../features/admin-panel/projects"));
const AdminProjectDetailPage = AdminProjectsPage;
const AdminRecordsPage = lazy(() => import("../features/admin-panel/reports"));
const AdminSupportPage = lazy(() => import("../features/admin-panel/support-requests"));
const AdminSettingsPage = lazy(() => import("../features/admin-panel/settings"));
const AdminAccessPolicyPage = lazy(() => import("../features/admin-panel/access-policy"));

const CreativeHouseDashboardPage = lazy(() => import("../panels/creative-house"));
const CreativeHouseStartupEvaluationsPage = lazy(() => import("../panels/creative-house/startup-evaluations/LiveStartupEvaluations"));
const CreativeHouseProjectEvaluationsPage = lazy(() => import("../panels/creative-house/project-evaluations"));
const CreativeHouseProjectEvaluationDetailPage = CreativeHouseProjectEvaluationsPage;
const AinehMilestoneWorkspacePage = lazy(() => import("../panels/creative-house/ProjectWorkspaces").then(m=>({default:m.AinehMilestoneWorkspace})));
const AinehReportsWorkspacePage = lazy(() => import("../panels/creative-house/ProjectWorkspaces").then(m=>({default:m.AinehReportsWorkspace})));
const AinehHistoryWorkspacePage = lazy(() => import("../panels/creative-house/ProjectWorkspaces").then(m=>({default:m.AinehHistoryWorkspace})));
const CreativeHouseSettingsPage = lazy(() => import("../panels/creative-house/settings"));
const AinehDelegationPage = lazy(() => import("../panels/creative-house/delegation"));


const OrganizationPanelPage = lazy(() => import("../panels/organization"));


type AdminNavKey = "dashboard" | "users" | "companies" | "startups" | "organizations" | "projects" | "funding" | "revenues" | "fund" | "reports" | "support" | "settings";

function getAdminNavKey(pathname: string): AdminNavKey {
  if (pathname === "/panel/admin") return "dashboard";
  if (pathname.startsWith("/panel/admin/users") || pathname === "/panel/admin/roles") return "users";
  if (pathname.startsWith("/panel/admin/organizations") || pathname === "/panel/admin/company-applications") return "organizations";
  if (pathname.startsWith("/panel/admin/projects")) return "projects";
  if (pathname.startsWith("/panel/admin/funding")) return "funding";
  if (pathname.startsWith("/panel/admin/revenues")) return "revenues";
  if (pathname.startsWith("/panel/admin/fund")) return "fund";
  if (pathname.startsWith("/panel/admin/reports")) return "reports";
  if (pathname.startsWith("/panel/admin/support-requests")) return "support";
  return "settings";
}

function getAdminPageTitle(pathname: string) {
  if (pathname === "/panel/admin") return "داشبورد مدیریت سامانه ماه";
  if (pathname.startsWith("/panel/admin/users") || pathname === "/panel/admin/roles") return "کاربران و نقش‌ها";
  if (pathname.startsWith("/panel/admin/organizations") || pathname === "/panel/admin/company-applications") return "سازمان‌ها و شرکت‌ها";
  if (pathname.startsWith("/panel/admin/projects")) return "پروژه‌ها";
  if (pathname.startsWith("/panel/admin/funding")) return "تأمین مالی";
  if (pathname.startsWith("/panel/admin/revenues") || pathname.startsWith("/panel/admin/fund")) return "درآمدها";
  if (pathname.startsWith("/panel/admin/reports")) return "گزارش‌ها";
  if (pathname.startsWith("/panel/admin/support-requests")) return "درخواست‌های پشتیبانی";
  return "تنظیمات";
}

function RouteLoadingFallback() {
  const { pathname } = useLocation();
  if (pathname.startsWith("/panel/admin")) {
    return (
      <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace" aria-busy="true">
        <main className="aineh-review-main admin-support-main" aria-label="در حال بارگذاری بخش">
          <header className="aineh-page-header">
            <div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>{getAdminPageTitle(pathname)}</h1><p>در حال بازشدن بخش؛ لطفاً لحظه‌ای صبر کنید.</p></div>
          </header>
          <section className="aineh-review-card admin-support-list flex flex-col justify-center gap-5" aria-hidden="true">
            <div className="h-5 w-1/3 rounded bg-[#eef2f6]" />
            <div className="h-12 w-full rounded-lg bg-[#f6f9fc]" />
            <div className="h-12 w-full rounded-lg bg-[#f6f9fc]" />
            <div className="h-12 w-full rounded-lg bg-[#f6f9fc]" />
          </section>
        </main>
        <AdminSidebar active={getAdminNavKey(pathname)} shared />
      </div>
    );
  }
  return (
    <main dir="rtl" aria-live="polite" aria-busy="true" className="min-h-screen flex items-center justify-center bg-[#f5f8fb] text-[#60758a]" style={{ fontFamily: "'Vazirmatn', sans-serif" }}>
      در حال بارگذاری صفحه…
    </main>
  );
}

function lazyElement(Page: React.LazyExoticComponent<React.ComponentType>) {
  return (
    <Suspense fallback={<RouteLoadingFallback />}>
      <Page />
    </Suspense>
  );
}

function RoutedMobilePublicHeader() {
  const { pathname } = useLocation();
  // Layout marker only; never changes payment routing or status semantics.
  useLayoutEffect(() => {
    const path = pathname.replace(/\/+$/, "") || "/";
    const state = /^\/participation\/checkout\/(funded|loading|redirecting|payment-error|unavailable)$/.test(path)
      || /^\/projects\/[^/]+\/participate\/(funded|loading|redirecting|payment-error|unavailable)$/.test(path)
      || /^\/payment\/result\/(success|failed|pending|canceled|errors)$/.test(path);
    const kind = state ? "state" : path === "/participation/modal" ? "modal" : path === "/payment/result/receipt" ? "receipt" : null;
    if (kind) document.body.dataset.mahTransactionLayout = kind;
    else delete document.body.dataset.mahTransactionLayout;
    return () => { delete document.body.dataset.mahTransactionLayout; };
  }, [pathname]);
  return <MobilePublicHeader pathname={pathname} />;
}

export function AppRouter() {
  return (
    <>
      <RoutedMobilePublicHeader />
      <Routes>
        <Route path="/" element={lazyElement(LandingPage)} />
        <Route path="/about" element={lazyElement(AboutPage)} />
        <Route path="/companies" element={lazyElement(ForCompaniesPage)} />
        <Route path="/for-companies" element={lazyElement(ForCompaniesPage)} />
        <Route path="/startups" element={lazyElement(ForStartupsPage)} />
        <Route path="/for-startups" element={lazyElement(ForStartupsPage)} />
        <Route path="/startups-directory" element={lazyElement(StartupsDirectoryPage)} />
        <Route path="/startups-directory/:sampleId" element={lazyElement(StartupDirectorySampleProfilePage)} />
        <Route path="/startups/directory" element={lazyElement(StartupsDirectoryPage)} />
        <Route path="/startups/profile/states/no-projects" element={lazyElement(StartupPublicProfileNoProjectsPage)} />
        <Route path="/startups/profile/states/unavailable" element={lazyElement(StartupPublicProfileUnavailablePage)} />
        <Route path="/startups/profile/share" element={lazyElement(StartupShareSheetPage)} />
        <Route path="/startups/:startupId" element={lazyElement(StartupPublicProfilePage)} />
        <Route path="/how-it-works" element={lazyElement(HowItWorksPage)} />
        <Route path="/impact" element={lazyElement(ImpactOverviewPage)} />
        <Route path="/impact-overview" element={lazyElement(ImpactOverviewPage)} />
        <Route path="/impact-reports/states/loading" element={lazyElement(ImpactReportsListLoadingPage)} />
        <Route path="/impact-reports/states/empty" element={lazyElement(ImpactReportsListEmptyPage)} />
        <Route path="/impact-reports/states/no-results" element={lazyElement(ImpactReportsListNoResultsPage)} />
        <Route path="/impact-reports/states/error" element={lazyElement(ImpactReportsListErrorPage)} />
        <Route path="/impact-reports" element={lazyElement(ImpactReportsListPage)} />
        <Route path="/projects/impact-report/states/final" element={lazyElement(ProjectImpactReportFinalPage)} />
        <Route path="/projects/impact-report/states/pending" element={lazyElement(ProjectImpactReportPendingPage)} />
        <Route path="/projects/impact-report/print" element={lazyElement(ProjectImpactReportPrintPage)} />
        <Route path="/projects/:projectId/impact-report" element={lazyElement(ProjectImpactReportPage)} />
        <Route path="/participation/checkout" element={lazyElement(ParticipationCheckoutPage)} />
        <Route path="/projects/:projectId/participate" element={lazyElement(ParticipationCheckoutPage)} />
        <Route path="/participation/checkout/funded" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/projects/:projectId/participate/funded" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/participation/checkout/loading" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/projects/:projectId/participate/loading" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/participation/checkout/redirecting" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/projects/:projectId/participate/redirecting" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/participation/checkout/payment-error" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/projects/:projectId/participate/payment-error" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/participation/checkout/unavailable" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/projects/:projectId/participate/unavailable" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/participation/track/*" element={<Navigate to="/contact" replace />} />
        <Route path="/participation/modal" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/projects/:projectId/residual-choice" element={lazyElement(ResidualChoicePage)} />
        <Route path="/projects/:projectId/payment-status/:reservationId" element={lazyElement(ParticipationPaymentStatusPage)} />
        <Route path="/payment/result/success" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/payment/result/failed" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/payment/result/pending" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/payment/result/canceled" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/payment/result/errors" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/payment/result/receipt" element={lazyElement(ParticipationUnavailablePage)} />
        <Route path="/faq" element={lazyElement(FaqPage)} />
        <Route path="/contact" element={lazyElement(ContactSupportPage)} />
        <Route path="/contact-support" element={lazyElement(ContactSupportPage)} />
        <Route path="/news" element={lazyElement(NewsListPage)} />
        <Route path="/news/:newsId" element={lazyElement(NewsDetailsPage)} />
        <Route path="/privacy-policy" element={lazyElement(PrivacyPolicyPage)} />
        <Route path="/terms" element={lazyElement(TermsPage)} />
        <Route path="/article-172-guide" element={lazyElement(Article172GuidePage)} />
        <Route path="/search/states/initial" element={lazyElement(SearchResultsInitialPage)} />
        <Route path="/search/states/loading" element={lazyElement(SearchResultsLoadingPage)} />
        <Route path="/search/states/error" element={lazyElement(SearchResultsErrorPage)} />
        <Route path="/search/states/empty" element={lazyElement(SearchResultsEmptyPage)} />
        <Route path="/search" element={lazyElement(SearchResultsPage)} />
        <Route path="/404" element={lazyElement(NotFoundPage)} />
        <Route path="/registration/track" element={lazyElement(RegistrationTrackPage)} />
        <Route path="/registration/track/states/approved" element={lazyElement(RegistrationTrackPage)} />
        <Route path="/registration/track/states/not-found" element={lazyElement(RegistrationTrackPage)} />
        <Route path="/registration/track/states/error" element={lazyElement(RegistrationTrackPage)} />
        <Route path="/registration/track/states/needs-edit" element={lazyElement(RegistrationTrackPage)} />
        <Route path="/registration/track/states/rejected" element={lazyElement(RegistrationTrackPage)} />

        <Route path="/auth" element={<AuthEntryPage />} />
        <Route path="/register/company/states/step2" element={<Navigate to="/register/company" replace />} />
        <Route path="/register/company/states/step3" element={<Navigate to="/register/company" replace />} />
        <Route path="/register/company/states/step4" element={<Navigate to="/register/company" replace />} />
        <Route path="/register/company/states/success" element={lazyElement(CompanyRegistrationPage)} />
        <Route path="/register/company/status" element={lazyElement(RegistrationTrackPage)} />
        <Route path="/register/company" element={lazyElement(CompanyRegistrationPage)} />
        <Route path="/register/startup/states/step2" element={lazyElement(StartupRegistrationStep2Page)} />
        <Route path="/register/startup/states/step3" element={lazyElement(StartupRegistrationStep3Page)} />
        <Route path="/register/startup/states/step4" element={lazyElement(StartupRegistrationStep4Page)} />
        <Route path="/register/startup/states/success" element={lazyElement(StartupRegistrationSuccessPage)} />
        <Route path="/register/startup" element={<StartupRegistrationPage />} />

        <Route element={<StartupLayout />}>
        <Route path="/panel/startup" element={lazyElement(StartupPanelDashboardPage)} />
        <Route path="/panel/startup/projects" element={lazyElement(StartupPanelProjectsPage)} />
        <Route path="/panel/startup/projects/new" element={lazyElement(StartupProjectCreatePage)} />
        <Route path="/panel/startup/projects/new/step-2" element={lazyElement(StartupProjectCreatePage)} />
        <Route path="/panel/startup/projects/new/step-3" element={lazyElement(StartupProjectCreatePage)} />
        <Route path="/panel/startup/projects/new/step-4" element={lazyElement(StartupProjectCreatePage)} />
        <Route path="/panel/startup/projects/submitted" element={<Navigate to="/panel/startup/projects" replace />} />
        <Route path="/panel/startup/stages" element={lazyElement(StartupExecutionWorkspacePage)} />
        <Route path="/panel/startup/reports/:reportId" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/startup/reports" element={lazyElement(StartupExecutionWorkspacePage)} />
        <Route path="/panel/startup/profile/edit/impact-documents" element={<Navigate to="/panel/startup/settings" replace />} />
        <Route path="/panel/startup/profile/edit/product-team" element={<Navigate to="/panel/startup/settings" replace />} />
        <Route path="/panel/startup/profile/edit" element={<Navigate to="/panel/startup/settings" replace />} />
        <Route path="/panel/startup/profile" element={<Navigate to="/panel/startup/settings" replace />} />
        <Route path="/panel/startup/financing-fee" element={lazyElement(StartupFinancePage)} />
        <Route path="/panel/startup/settings" element={lazyElement(StartupSettingsPage)} />
        <Route path="/panel/startup/projects/:projectId/stages/:stageId/report/fund-released" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/startup/projects/:projectId/stages/:stageId/report/evaluation/approved" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/startup/projects/:projectId/stages/:stageId/report/submitted" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/startup/projects/:projectId/stages/:stageId/report" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/startup/projects/:projectId/stages/:stageId/in-progress" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/startup/projects/:projectId/stages/:stageId" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/startup/projects/:projectId/stages" element={lazyElement(StartupExecutionWorkspacePage)} />
        <Route path="/panel/startup/projects/:projectId" element={lazyElement(StartupProjectDetailPage)} />
        </Route>

        <Route path="/panel/company" element={lazyElement(CompanyPanelDashboardPage)} />
        <Route path="/panel/company/projects" element={lazyElement(CompanyProjectsPage)} />
        <Route path="/panel/company/projects/:projectId" element={lazyElement(CompanyProjectDetailPage)} />
        <Route path="/panel/company/projects/:projectId/participate" element={lazyElement(CompanyProjectParticipationPage)} />
        <Route path="/panel/company/projects/:projectId/participate/success" element={lazyElement(CompanyPaymentSuccessPage)} />
        <Route path="/panel/company/projects/:projectId/participate/success/receipt" element={lazyElement(CompanyPaymentReceiptPage)} />
        <Route path="/panel/company/participations" element={lazyElement(CompanyParticipationsPage)} />
        <Route path="/panel/company/participations/:participationId" element={lazyElement(CompanyParticipationDetailPage)} />
        <Route path="/panel/company/reports" element={lazyElement(CompanyReportsPage)} />
        <Route path="/panel/company/reports/:reportId" element={lazyElement(CompanyReportDetailPage)} />
        <Route path="/panel/company/certificates" element={lazyElement(CompanyCertificateUnavailablePage)} />
        <Route path="/panel/company/certificates/:certificateId/issued" element={lazyElement(CompanyCertificateUnavailablePage)} />
        <Route path="/panel/company/certificates/:certificateId" element={lazyElement(CompanyCertificateUnavailablePage)} />
        <Route path="/panel/company/account" element={lazyElement(CompanyOrganizationAccountPage)} />
        <Route path="/panel/company/account/edit/organization" element={lazyElement(CompanyEditOrganizationInfoPage)} />
        <Route path="/panel/company/account/edit/representative" element={lazyElement(CompanyEditOrganizationRepresentativePage)} />
        <Route path="/panel/company/account/edit/tax-documents" element={lazyElement(CompanyEditTaxAndDocumentsPage)} />

        <Route path="/panel/admin" element={lazyElement(AdminPanelDashboardPage)} />
        <Route path="/panel/admin/users/new" element={lazyElement(AdminAddUserPage)} />
        <Route path="/panel/admin/roles" element={<Navigate to="/panel/admin/users" replace />} />
        <Route path="/panel/admin/users/:userId" element={lazyElement(AdminUserDetailPage)} />
        <Route path="/panel/admin/users" element={lazyElement(AdminUsersRolesPage)} />
        <Route path="/panel/admin/organizations/:organizationId" element={lazyElement(AdminOrganizationDetailPage)} />
        <Route path="/panel/admin/companies" element={lazyElement(AdminOrganizationsPage)} />
        <Route path="/panel/admin/startups" element={lazyElement(AdminOrganizationsPage)} />
        <Route path="/panel/admin/organizations" element={lazyElement(AdminOrganizationsPage)} />
        <Route path="/panel/admin/company-applications" element={lazyElement(CompanyApplicationsPage)} />
        <Route path="/panel/admin/projects/:projectId" element={lazyElement(AdminProjectDetailPage)} />
        <Route path="/panel/admin/projects" element={lazyElement(AdminProjectsPage)} />
        <Route path="/panel/admin/funding/:projectId" element={lazyElement(AdminProjectsPage)} />
        <Route path="/panel/admin/funding" element={lazyElement(AdminProjectsPage)} />
        <Route path="/panel/admin/revenues/:entryId" element={lazyElement(MoonOwnFinancePage)} />
        <Route path="/panel/admin/revenues" element={lazyElement(MoonOwnFinancePage)} />
        <Route path="/panel/admin/fund/:entryId" element={lazyElement(MoonOwnFinancePage)} />
        <Route path="/panel/admin/fund" element={lazyElement(MoonOwnFinancePage)} />
        <Route path="/panel/admin/individual-participations" element={<Navigate to="/panel/admin/funding" replace />} />
        <Route path="/panel/admin/reports/:reportId" element={lazyElement(AdminRecordsPage)} />
        <Route path="/panel/admin/reports" element={lazyElement(AdminRecordsPage)} />
        <Route path="/panel/admin/support-requests" element={lazyElement(AdminSupportPage)} />
        <Route path="/panel/admin/content" element={<Navigate to="/panel/admin/settings" replace />} />
        <Route path="/panel/admin/settings/access-policy" element={lazyElement(AdminAccessPolicyPage)} />
        <Route path="/panel/admin/settings/principal-appointments" element={<Navigate to="/panel/admin/users#manager-appointments" replace />} />
        <Route path="/panel/admin/settings" element={lazyElement(AdminSettingsPage)} />

        <Route path="/panel/creative-house" element={<AinehLayout />}>
          <Route index element={lazyElement(CreativeHouseDashboardPage)} />
          <Route path="startup-evaluations" element={lazyElement(CreativeHouseStartupEvaluationsPage)} />
          <Route path="startup-evaluations/detail" element={<Navigate to="/panel/creative-house/startup-evaluations" replace />} />
          <Route path="project-evaluations" element={lazyElement(CreativeHouseProjectEvaluationsPage)} />
          <Route path="project-evaluations/detail" element={lazyElement(CreativeHouseProjectEvaluationDetailPage)} />
          <Route path="project-evaluations/:projectId" element={lazyElement(CreativeHouseProjectEvaluationDetailPage)} />
          <Route path="milestone-evaluations" element={lazyElement(AinehMilestoneWorkspacePage)} />
          <Route path="milestone-evaluations/detail" element={lazyElement(OperationalUnavailablePage)} />
          <Route path="reports" element={lazyElement(AinehReportsWorkspacePage)} />
          <Route path="evaluation-history" element={lazyElement(AinehHistoryWorkspacePage)} />
          <Route path="settings" element={lazyElement(CreativeHouseSettingsPage)} />
          <Route path="delegation" element={lazyElement(AinehDelegationPage)} />
          <Route path="reports/detail" element={lazyElement(OperationalUnavailablePage)} />
        </Route>

        <Route path="/panel/fund-manager" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/fund-manager/*" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/fund-manager/resources" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/fund-manager/resources/detail" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/fund-manager/investments" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/fund-manager/investments/detail" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/fund-manager/profit-returns" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/fund-manager/profit-returns/detail" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/fund-manager/cycle-returns" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/fund-manager/cycle-returns/detail" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/fund-manager/profit-split" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/fund-manager/profit-split/detail" element={lazyElement(OperationalUnavailablePage)} />
        <Route path="/panel/fund-manager/reports" element={lazyElement(OperationalUnavailablePage)} />

        <Route path="/panel/organization" element={lazyElement(OrganizationPanelPage)} />
        <Route path="/panel/organization/:section" element={lazyElement(OrganizationPanelPage)} />
        <Route path="/panel/emdad/fund-payments" element={<Navigate to="/panel/organization/retired-fund" replace />} />
        <Route path="/panel/emdad/*" element={<Navigate to="/panel/organization/unavailable" replace />} />
        <Route path="/panel/emdad" element={<Navigate to="/panel/organization" replace />} />
        <Route path="/panel/emdad/release-requests" element={<Navigate to="/panel/organization/payouts" replace />} />
        <Route path="/panel/emdad/release-requests/detail" element={<Navigate to="/panel/organization/payouts" replace />} />
        <Route path="/panel/emdad/release-requests/success" element={<Navigate to="/panel/organization/payouts" replace />} />
        <Route path="/panel/emdad/article172-approvals" element={<Navigate to="/panel/organization/certificates" replace />} />
        <Route path="/panel/emdad/article172-approvals/detail" element={<Navigate to="/panel/organization/certificates" replace />} />
        <Route path="/panel/emdad/article172-approvals/success" element={<Navigate to="/panel/organization/certificates" replace />} />
        <Route path="/panel/emdad/payment-history" element={<Navigate to="/panel/organization/transactions" replace />} />
        <Route path="/panel/emdad/payment-history/detail" element={<Navigate to="/panel/organization/transactions" replace />} />
        <Route path="/panel/emdad/financial-reports" element={<Navigate to="/panel/organization/reports" replace />} />
        <Route path="/panel/emdad/fund-synergy" element={<Navigate to="/panel/organization/retired-fund" replace />} />
        <Route path="/panel/emdad/fund-synergy/allocation" element={<Navigate to="/panel/organization/retired-fund" replace />} />
        <Route path="/panel/emdad/fund-synergy/success" element={<Navigate to="/panel/organization/retired-fund" replace />} />
        <Route path="/panel/emdad/fund-synergy/history" element={<Navigate to="/panel/organization/retired-fund" replace />} />
        <Route path="/panel/emdad/fund-returns" element={<Navigate to="/panel/organization/retired-fund" replace />} />


        <Route path="/projects" element={lazyElement(ProjectsPage)} />
        <Route path="/projects/states/loading" element={lazyElement(ProjectsLoadingPage)} />
        <Route path="/projects/states/empty" element={lazyElement(ProjectsEmptyPage)} />
        <Route path="/projects/states/error" element={lazyElement(ProjectsErrorPage)} />
        <Route path="/projects/variants/rural-women" element={lazyElement(ProjectsPage)} />
        <Route path="/r/:code" element={lazyElement(LinkedReportPage)} />
        <Route path="/projects/:projectId" element={lazyElement(ProjectDetailsPage)} />
        <Route path="*" element={lazyElement(NotFoundPage)} />
      </Routes>
    </>
  );
}

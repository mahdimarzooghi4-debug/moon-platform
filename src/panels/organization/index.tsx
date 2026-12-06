import { useEffect, useRef, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { getValidSession } from "../../auth/oidc";
import {PanelLogoutButton} from "../../components/PanelLogoutButton";
import { sections, organizationSection, sectionTitle } from "./route-model";
import { OrganizationBankForm } from "../../components/OrganizationBankForm";
import { OrganizationTaxCertificates } from "../../features/article-172/TaxCertificates";
import { OrganizationReceipts } from "../../components/OrganizationReceipts";
import { OrganizationProjectActivity } from "../../components/OrganizationProjectActivity";
import { OrganizationProfile, TaxCertificateIssuerSetting } from "../../components/OrganizationSettings";
import { OfficialAccountStatus } from "../../components/OfficialAccountStatus";
import { PrincipalAcceptance } from "../../components/PrincipalAcceptance";
import { InternalUserRequests } from "../../components/InternalUserRequests";
import { PanelDelegation } from "../../components/PanelDelegation";
import "../creative-house/index.css";
import "../creative-house/project-evaluations/live-review.css";
import "../creative-house/workspace.css";
import "./index.css";

type Context = { organizationId: string; name: string };
type OrganizationProject = {
  projectId: string;
  title: string;
  status: string;
  versionNumber: number;
  createdAtUtc: string;
  approvedAtUtc: string | null;
  publishedAtUtc: string | null;
};
type ProjectFinanceEntry = {
  occurredAtUtc: string;
  amountMinor: number;
  currency: string;
  kind: "receipt" | "stage_release";
  status: "posted" | "reversed";
  stageNumber: number | null;
  contributorType: "individual" | "company" | "unknown" | null;
};
type OrganizationProjectDetails = {
  project: OrganizationProject;
  financeEntries: ProjectFinanceEntry[];
  description: string;
  startupName: string;
  fundingTargetMinor: number | null;
  fundingCurrency: string | null;
  receivedMinor: number | null;
  paidMinor: number | null;
  hasCoverImage: boolean;
  financeAvailable: boolean;
  canRecordReceipt?: boolean;
};
type ReleaseRequest = {
  reportId: string;
  projectId: string;
  requestedAtUtc: string | null;
  canRecordPayment?: boolean;
  projectTitle: string;
  stageNumber: number;
  stageTitle: string;
  performanceSummary: string;
  approvedAtUtc: string;
  stageLimitMinor: number | null;
  currency: string | null;
};
type OrganizationTransaction = {
  occurredAtUtc: string;
  projectTitle: string;
  amountMinor: number;
  currency: string;
  kind: "receipt" | "ledger_release";
  status: "posted" | "reversed";
  stageNumber: number | null;
  contributorType: "individual" | "company" | "unknown" | null;
};

const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const root = "/panel/organization";
const iconRoot = "/assets/creative-house/dashboard";
const icons: Record<string, string> = {
  "": iconRoot + "/nav-dashboard.svg",
  projects: iconRoot + "/nav-projects.svg",
  "release-requests": iconRoot + "/nav-milestones.svg",
  transactions: iconRoot + "/nav-history.svg",
  certificates: "/assets/company-panel/nav-certificate.svg",
  reports: iconRoot + "/nav-reports.svg",
  settings: iconRoot + "/nav-settings.svg",
};
const sectionDescriptions: Record<string, string> = {
  projects: "پروژه‌های مرتبط با سازمان را ببینید؛ پرداخت‌های هر پروژه در جزئیات همان پروژه قرار می‌گیرد.",
  "release-requests": "درخواست آزادسازی فقط برای پروژه‌هایی در دسترس است که خانه خلاق تأیید کرده باشد.",
  transactions: "دریافت‌های مشارکت و پرداخت‌های ثبت‌شده به استارتاپ را در یک فهرست ببینید.",
  certificates: "درخواست‌های شرکت‌ها را بررسی کنید؛ کمیتهٔ امداد گواهی را در سامانهٔ ماه صادر می‌کند.",
  reports: "گزارش‌های مربوط به پروژه‌ها و گردش مالی سازمان را ببینید.",
  settings: "اطلاعات سازمان و دسترسی‌های آن را مدیریت کنید.",
};

const sectionNotes: Record<string, string> = {
  projects: "پروژه‌های تأییدشدهٔ منتسب به این سازمان در این بخش نمایش داده می‌شوند.",
  "release-requests": "گزارش عملکرد هر مرحله پس از تأیید خانه خلاق در این فهرست قرار می‌گیرد. مبلغ نهایی تابع توافق مالی مصوب است و این صفحه انتقال بانکی انجام نمی‌دهد.",
  transactions: "دریافت‌های مشارکت و پرداخت‌های ثبت‌شده به استارتاپ را از دفتر مالی ماه ببینید.",
  certificates: "شرکت از پنل خود درخواست می‌دهد؛ کاربر امداد شمارهٔ نامهٔ بیرونی را وارد می‌کند و گواهی را در سامانهٔ ماه صادر می‌کند.",
  reports: "گزارش‌ها تا اتصال داده‌های معتبر مالی و پروژه‌ای در دسترس نیستند.",
};

export default function OrganizationPanel() {
  const { section } = useParams();
  const mode = organizationSection(section);
  const [contexts, setContexts] = useState<Context[] | null>(null);
  const [selected, setSelected] = useState("");
  const [error, setError] = useState("");
  const [revision, setRevision] = useState(0);
  const [financeRevision, setFinanceRevision] = useState(0);
  const [financeNotice, setFinanceNotice] = useState("");
  const refreshFinance = (notice: string) => {
    setFinanceNotice(notice);
    setFinanceRevision(value => value + 1);
  };
  const [projects, setProjects] = useState<OrganizationProject[] | null>(null);
  const [projectsError, setProjectsError] = useState("");
  const [releaseRequests, setReleaseRequests] = useState<ReleaseRequest[] | null>(null);
  const [releaseRequestsError, setReleaseRequestsError] = useState("");
  const [transactions, setTransactions] = useState<OrganizationTransaction[] | null>(null);
  const [transactionsError, setTransactionsError] = useState("");
  const [reportFilters, setReportFilters] = useState({ project: "", from: "", to: "", kind: "", status: "" });
  const detailRef = useRef<HTMLElement>(null);
  const [selectedProjectId, setSelectedProjectId] = useState("");
  const [projectDetail, setProjectDetail] = useState<OrganizationProjectDetails | null>(null);
  const [projectCoverUrl, setProjectCoverUrl] = useState("");
  const [projectDetailError, setProjectDetailError] = useState("");
  const [projectDetailLoading, setProjectDetailLoading] = useState(false);

  const current = contexts?.find((item) => item.organizationId === selected);
  const dashboard = mode === "";
  useEffect(() => { setFinanceNotice(""); }, [mode, selectedProjectId, current?.organizationId]);

  useEffect(() => {
    const controller = new AbortController();
    setContexts(null);
    setSelected("");
    setError("");

    (async () => {
      const session = await getValidSession();
      if (!session) throw new Error("missing_session");
      const response = await fetch(`${base}/api/v1/organization-panel/contexts`, {
        headers: { Authorization: `Bearer ${session.accessToken}` },
        cache: "no-store",
        signal: controller.signal,
      });
      if (!response.ok) throw new Error(response.status === 403 ? "forbidden" : "unavailable");
      const rows = (await response.json()) as Context[];
      if (!controller.signal.aborted) {
        setContexts(rows);
        if (rows.length === 1) setSelected(rows[0].organizationId);
      }
    })()
      .catch((cause: unknown) => {
        if (!controller.signal.aborted) {
          const reason = cause instanceof Error ? cause.message : "unavailable";
          setError(reason === "forbidden" ? "عضویت فعال و مجاز سازمانی تأیید نشد." : "دریافت اطلاعات سازمان انجام نشد.");
        }
      });

    return () => controller.abort();
  }, [revision]);

  useEffect(() => {
    setProjects(null);
    setProjectsError("");
    setSelectedProjectId("");
    if (mode !== "projects" || !current) return;

    const controller = new AbortController();
    (async () => {
      const session = await getValidSession();
      if (!session) throw new Error("missing_session");
      const organizationId = encodeURIComponent(current.organizationId);
      const response = await fetch(`${base}/api/v1/organization-panel/${organizationId}/workspace/projects`, {
        headers: { Authorization: `Bearer ${session.accessToken}` },
        cache: "no-store",
        signal: controller.signal,
      });
      if (!response.ok) throw new Error("projects_unavailable");
      const rows = (await response.json()) as OrganizationProject[];
      if (!controller.signal.aborted) setProjects(rows);
    })()
      .catch(() => {
        if (!controller.signal.aborted) setProjectsError("دریافت پروژه‌های مجاز سازمان انجام نشد.");
      });
    return () => controller.abort();
  }, [current?.organizationId, mode, revision]);

  useEffect(() => {
    setTransactions(null);
    setTransactionsError("");
    if ((mode !== "transactions" && mode !== "reports") || !current) return;

    const controller = new AbortController();
    (async () => {
      const session = await getValidSession();
      if (!session) throw new Error("missing_session");
      const organizationId = encodeURIComponent(current.organizationId);
      const response = await fetch(`${base}/api/v1/organization-panel/${organizationId}/workspace/transactions`, {
        headers: { Authorization: `Bearer ${session.accessToken}` },
        cache: "no-store",
        signal: controller.signal,
      });
      if (!response.ok) throw new Error(response.status === 403 ? "transactions_forbidden" : "transactions_unavailable");
      const rows = (await response.json()) as OrganizationTransaction[];
      if (!controller.signal.aborted) setTransactions(rows);
    })()
      .catch((cause: unknown) => {
        if (!controller.signal.aborted) setTransactionsError(cause instanceof Error && cause.message === "transactions_forbidden" ? "دسترسی به سوابق دفتر مالی تأیید نشد." : "دریافت سوابق دفتر مالی انجام نشد.");
      });
    return () => controller.abort();
  }, [current?.organizationId, mode, revision]);

  useEffect(() => {
    setReleaseRequests(null);
    setReleaseRequestsError("");
    if (mode !== "release-requests" || !current) return;

    const controller = new AbortController();
    (async () => {
      const session = await getValidSession();
      if (!session) throw new Error("missing_session");
      const organizationId = encodeURIComponent(current.organizationId);
      const response = await fetch(`${base}/api/v1/organization-panel/${organizationId}/workspace/release-requests`, {
        headers: { Authorization: `Bearer ${session.accessToken}` },
        cache: "no-store",
        signal: controller.signal,
      });
      if (!response.ok) throw new Error("release_requests_unavailable");
      const rows = (await response.json()) as ReleaseRequest[];
      if (!controller.signal.aborted) setReleaseRequests(rows);
    })()
      .catch(() => {
        if (!controller.signal.aborted) setReleaseRequestsError("دریافت درخواست‌های واجد بررسی انجام نشد.");
      });
    return () => controller.abort();
  }, [current?.organizationId, mode, revision, financeRevision]);

  useEffect(() => {
    setProjectDetail(null);
    setProjectDetailError("");
    if (mode !== "projects" || !current || !selectedProjectId) {
      setProjectDetailLoading(false);
      return;
    }

    const controller = new AbortController();
    setProjectDetailLoading(true);
    (async () => {
      const session = await getValidSession();
      if (!session) throw new Error("missing_session");
      const organizationId = encodeURIComponent(current.organizationId);
      const projectId = encodeURIComponent(selectedProjectId);
      const response = await fetch(`${base}/api/v1/organization-panel/${organizationId}/workspace/projects/${projectId}`, {
        headers: { Authorization: `Bearer ${session.accessToken}` },
        cache: "no-store",
        signal: controller.signal,
      });
      if (!response.ok) throw new Error("project_unavailable");
      const project = (await response.json()) as OrganizationProjectDetails;
      if (!controller.signal.aborted) setProjectDetail(project);
    })()
      .catch(() => {
        if (!controller.signal.aborted) setProjectDetailError("جزئیات پروژه دریافت نشد.");
      })
      .finally(() => {
        if (!controller.signal.aborted) setProjectDetailLoading(false);
      });
    return () => controller.abort();
  }, [current?.organizationId, mode, selectedProjectId, revision, financeRevision]);

  useEffect(() => {
    setProjectCoverUrl("");
    if (!current || !projectDetail?.hasCoverImage || projectDetail.project.projectId !== selectedProjectId || mode !== "projects")
      return;
    const controller = new AbortController();
    const path = `/api/v1/organization-panel/${current.organizationId}/workspace/projects/${selectedProjectId}/cover`;
    let objectUrl = "";
    void (async () => {
      const session = await getValidSession();
      if (!session) return;
      const response = await fetch(base + path, {
        cache: "no-store",
        signal: controller.signal,
        headers: { Authorization: `Bearer ${session.accessToken}` },
      });
      if (!response.ok) return;
      const blob = await response.blob();
      if (controller.signal.aborted) return;
      objectUrl = URL.createObjectURL(blob);
      setProjectCoverUrl(objectUrl);
    })().catch(() => {});
    return () => {
      controller.abort();
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
  }, [current?.organizationId, mode, projectDetail, selectedProjectId]);

  useEffect(() => {
    if (selectedProjectId && projectDetail)
      detailRef.current?.scrollIntoView({ block: "nearest" });
  }, [selectedProjectId, projectDetail]);

  const projectStatus = (status: string) => status === "published" ? "منتشرشده" : status === "approved" ? "تأییدشده" : "در حال بررسی";
  const formatDate = (value: string) => new Date(value).toLocaleDateString("fa-IR");
  const formatMoney = (amountMinor: number, currency: string) => {
    try {
      const fractionDigits = new Intl.NumberFormat("en-US", { style: "currency", currency }).resolvedOptions().maximumFractionDigits;
      return new Intl.NumberFormat("fa-IR", { style: "currency", currency, maximumFractionDigits: fractionDigits })
        .format(amountMinor / (10 ** fractionDigits));
    } catch {
      return `${new Intl.NumberFormat("fa-IR").format(amountMinor)} ${currency}`;
    }
  };

  const funding = projectDetail?.fundingCurrency && projectDetail.fundingTargetMinor != null
    && projectDetail.fundingTargetMinor > 0 ? {
      target: projectDetail.fundingTargetMinor,
      currency: projectDetail.fundingCurrency,
      received: projectDetail.receivedMinor,
      paid: projectDetail.paidMinor,
    } : null;
  const fundingPercent = funding?.received == null ? null : 100 * funding.received / funding.target;
  const percentFormat = new Intl.NumberFormat("fa-IR", { style: "percent", maximumFractionDigits: 1 });

  const reportRows = (transactions ?? []).filter((row) => {
    const day = row.occurredAtUtc.slice(0, 10);
    return (!reportFilters.project || row.projectTitle === reportFilters.project)
      && (!reportFilters.from || day >= reportFilters.from)
      && (!reportFilters.to || day <= reportFilters.to)
      && (!reportFilters.kind || row.kind === reportFilters.kind)
      && (!reportFilters.status || row.status === reportFilters.status);
  });

  const downloadReport = () => {
    const rows = [
      ["تاریخ", "پروژه", "طرف", "نوع رویداد", "مبلغ", "وضعیت"],
      ...reportRows.map((row) => [
        formatDate(row.occurredAtUtc),
        row.projectTitle,
        row.kind === "ledger_release" ? "استارتاپ" : row.contributorType === "company" ? "شرکت"
          : row.contributorType === "individual" ? "حقیقی" : "نامشخص — سابقهٔ قدیمی",
        row.kind === "receipt" ? "دریافت مشارکت" : row.stageNumber
          ? `پرداخت به استارتاپ — مرحلهٔ ${new Intl.NumberFormat("fa-IR").format(row.stageNumber)}`
          : "پرداخت به استارتاپ — آزادسازی داخلی",
        formatMoney(row.amountMinor, row.currency),
        row.status === "reversed" ? "برگشت‌خورده" : "ثبت‌شده",
      ]),
    ];
    const csv = "\uFEFF" + rows.map((row) => row.map((cell) => `"${cell.replaceAll('"', '""')}"`).join(",")).join("\r\n");
    const url = URL.createObjectURL(new Blob([csv], { type: "text/csv;charset=utf-8" }));
    const anchor = document.createElement("a");
    anchor.href = url;
    anchor.download = "گزارش-مالی-سازمان.csv";
    anchor.click();
    URL.revokeObjectURL(url);
  };

  return (
    <div className="moon-organization-shell creative-house-dashboard aineh-live-review aineh-workspace" dir="rtl">
      <aside className="moon-organization-sidebar aineh-review-sidebar aineh-sidebar" data-name="colored-sidebar">
        <Link to={root} className="moon-organization-brand aineh-review-brand" data-name="brand-logo" aria-label="داشبورد سامانه ماه">
          <img src="/assets/emdad/dashboard/logo.png" alt="سامانه ماه" />
        </Link>
        <div className="moon-organization-identity" data-name="panel-identity">
          <strong>پنل سازمان</strong>
          {current && <span>{current.name}</span>}
        </div>
        <nav className="moon-organization-nav" aria-label="منوی سازمان">
          {sections.map(([id, label]) => (
            <Link key={id} to={id ? `${root}/${id}` : root} aria-current={mode === id ? "page" : undefined}>
              <img src={icons[id]} alt="" /><span>{label}</span>
            </Link>
          ))}
        </nav>
        <PanelLogoutButton />
      </aside>

      <main className="moon-organization-main aineh-review-main" data-name="Main Content">
        <header className="aineh-page-header">
          <div>
            <p className="aineh-eyebrow">{current?.name ?? "پنل سازمان"}</p>
            <h1>{sectionTitle(mode)}</h1>
          </div>
          <div className="aineh-header-actions">
            <button type="button" onClick={() => setRevision((value) => value + 1)} disabled={contexts === null}>
              به‌روزرسانی
            </button>
          </div>
        </header>

        {error ? (
          <section className="moon-organization-card" role="alert">
            <p>{error}</p>
            <button type="button" onClick={() => setRevision((value) => value + 1)}>تلاش دوباره</button>
          </section>
        ) : contexts === null ? (
          <p className="moon-organization-status" role="status">در حال بررسی دسترسی سازمانی…</p>
        ) : contexts.length === 0 ? (
          <section className="moon-organization-card" role="status">سازمان مجاز یافت نشد.</section>
        ) : (
          <>
            {contexts.length > 1 && (
              <label className="moon-organization-picker">
                <span>سازمان فعال</span>
                <select value={selected} onChange={(event) => setSelected(event.target.value)}>
                  <option value="">انتخاب سازمان</option>
                  {contexts.map((item) => <option key={item.organizationId} value={item.organizationId}>{item.name}</option>)}
                </select>
              </label>
            )}

            {current ? (
              <>
                {mode !== "settings" && (
                  <section className="moon-organization-card moon-organization-context">
                    <div>
                      <span className="moon-organization-eyebrow">سازمان فعال</span>
                      <h2>{current.name}</h2>
                    </div>
                    <span className="moon-organization-badge">عضویت فعال</span>
                  </section>
                )}

                {dashboard ? (
                  <>
                    <section className="moon-organization-section-heading">
                      <h2>دسترسی‌های سازمان</h2>
                      <p>برای مشاهده هر بخش، آن را انتخاب کنید.</p>
                    </section>
                    <section className="moon-organization-grid" aria-label="بخش‌های پنل سازمان">
                      {sections.filter(([id]) => id !== "").map(([id, label]) => (
                        <Link key={id} className="aineh-operation-tile" to={`${root}/${id}`}>
                          <span className="aineh-operation-icon">
                            <img className="aineh-inline-icon" src={icons[id]} alt="" />
                          </span>
                          <span className="aineh-operation-copy">
                            <strong>{label}</strong>
                            <small>{sectionDescriptions[id]}</small>
                          </span>
                          <span className="aineh-operation-arrow" aria-hidden="true">←</span>
                        </Link>
                      ))}
                    </section>
                    <p className="moon-organization-footnote">عضویت فعال به‌تنهایی دسترسی ثبت شمارهٔ نامهٔ بیرونی یا عملیات مالی را فعال نمی‌کند.</p>
                  </>
                ) : mode === "settings" ? (
                  <div className="moon-organization-settings-layout" key={current.organizationId}>
                    <section className="moon-organization-card moon-organization-settings-overview"><div><span className="moon-organization-eyebrow">حساب سازمانی</span><h2>{current.name}</h2><p>عضویت سازمانی تأیید شده است؛ اختیار مدیریتی و مالی جداگانه بررسی می‌شود.</p></div><p>حکم مدیر اصلی از پنل مدیر ماه صادر می‌شود و پذیرش آن با ورود پیامکی حساب منصوب‌شده انجام می‌گیرد.</p></section>
                    <section className="moon-organization-settings-group" aria-labelledby="organization-settings-heading">
                      <h2 id="organization-settings-heading">مشخصات و حساب سازمان</h2>
                      <div className="moon-organization-settings-grid moon-organization-settings-grid-profile">
                        <OrganizationProfile organizationId={current.organizationId} name={current.name}
                          onSaved={name => setContexts(rows => rows?.map(row =>
                            row.organizationId === current.organizationId ? { ...row, name } : row) ?? null)} />
                        <OfficialAccountStatus organizationId={current.organizationId} />
                        <TaxCertificateIssuerSetting organizationId={current.organizationId} />
                      </div>
                    </section>
                    <section className="moon-organization-settings-group" aria-labelledby="organization-access-heading">
                      <h2 id="organization-access-heading">مدیریت و دسترسی‌ها</h2>
                      <div className="moon-organization-settings-grid">
                        <PrincipalAcceptance panel="organization" organizationId={current.organizationId} />
                        <PanelDelegation panel="organization" organizationId={current.organizationId} />
                        <InternalUserRequests panel="organization" organizationId={current.organizationId} />
                      </div>
                    </section>
                  </div>
                ) : (
                  <section className="moon-organization-card moon-organization-section-card">
                    <div className="moon-organization-section-heading">
                      <h2>{sectionTitle(mode)}</h2>
                      <p>{sectionDescriptions[mode] ?? "اطلاعات این بخش را مشاهده کنید."}</p>
                    </div>
                    {mode === "release-requests" ? (
                      <>
                        {financeNotice && <p role="status">{financeNotice}</p>}
                        <div className="moon-organization-table-wrap">
                          <table className="moon-organization-table moon-organization-release-table">
                            <thead><tr>
                              <th scope="col">پروژه</th><th scope="col">مرحله</th><th scope="col">گزارش کار</th>
                              <th scope="col">تأیید آینه</th><th scope="col">درخواست آزادسازی آینه</th>
                              <th scope="col">سقف مرحله</th><th scope="col">پرداخت</th>
                            </tr></thead>
                            <tbody>
                              {(releaseRequestsError || !releaseRequests?.length) && (
                                <tr><td colSpan={7}>
                                  <span role={releaseRequestsError ? "alert" : "status"}>
                                    {releaseRequestsError || (releaseRequests === null
                                      ? "در حال دریافت گزارش‌های تأییدشده…"
                                      : "گزارش مرحله‌ای تأییدشده‌ای برای بررسی آزادسازی وجود ندارد.")}
                                  </span>
                                </td></tr>
                              )}
                              {releaseRequests?.map((request) => (
                                <tr key={`${request.projectId}/${request.reportId}`}>
                                  <td>{request.projectTitle}</td>
                                  <td>مرحلهٔ {new Intl.NumberFormat("fa-IR").format(request.stageNumber)}{request.stageTitle && ` · ${request.stageTitle}`}</td>
                                  <td className="moon-organization-release-summary">
                                    <details><summary>مشاهدهٔ گزارش</summary><p>{request.performanceSummary}</p></details>
                                  </td>
                                  <td><span className="moon-organization-finance-posted">تأییدشده</span> <time dateTime={request.approvedAtUtc}>{formatDate(request.approvedAtUtc)}</time></td>
                                  <td>{request.requestedAtUtc ? (
                                    <>
                                      <span className="moon-organization-finance-posted">ثبت‌شده</span>{" "}
                                      <time dateTime={request.requestedAtUtc}>{formatDate(request.requestedAtUtc)}</time>
                                    </>
                                  ) : "درخواستی ثبت نشده"}</td>
                                  <td>{request.stageLimitMinor !== null && request.currency ? formatMoney(request.stageLimitMinor, request.currency) : "—"}</td>
                                  <td>{request.canRecordPayment ? <OrganizationBankForm
                                    organizationId={current.organizationId} projectId={request.projectId} reportId={request.reportId}
                                    onSaved={() => refreshFinance("پرداخت آزادسازی در سوابق پروژه ثبت شد.")} /> : "—"}</td>
                                </tr>
                              ))}
                            </tbody>
                          </table>
                        </div>
                      </>
                    ) : mode === "transactions" ? (
                      <>
                        <p className="moon-organization-finance-note">این فهرست دریافت مشارکت‌های ثبت‌شده و پرداخت به استارتاپ از مسیر آزادسازی داخلی را نشان می‌دهد. آزادسازی در گردش مالی ماه رویداد پرداخت است؛ مدرک انتقال بانکی فقط در صورت ثبت جداگانه نمایش داده می‌شود.</p>
                        <div className="moon-organization-table-wrap">
                            <table aria-label="سوابق دریافت و پرداخت" className="moon-organization-table moon-organization-transaction-table">
                              <thead><tr><th scope="col">تاریخ</th><th scope="col">پروژه</th><th scope="col">مشارکت‌کننده / طرف پرداخت</th><th scope="col">نوع ثبت</th><th scope="col">مبلغ</th><th scope="col">وضعیت</th></tr></thead>
                              <tbody>{(transactionsError || !transactions?.length) && <tr><td colSpan={6}><div className="moon-organization-table-state"><span role={transactionsError?"alert":"status"}>{transactionsError || (transactions===null?"در حال دریافت سوابق مالی…":"برای پروژه‌های این سازمان سابقه‌ای در دفتر مالی ماه ثبت نشده است.")}</span>{transactionsError&&<button type="button" onClick={()=>setRevision(value=>value+1)}>تلاش مجدد</button>}</div></td></tr>}
                              {(!transactionsError ? transactions ?? [] : []).map((transaction, index) => {
                                const kind = transaction.kind === "receipt" ? "دریافت مشارکت" : transaction.stageNumber
                                  ? `پرداخت به استارتاپ — مرحلهٔ ${new Intl.NumberFormat("fa-IR").format(transaction.stageNumber)}`
                                  : "پرداخت به استارتاپ — آزادسازی داخلی";
                                const counterparty = transaction.kind === "ledger_release" ? "استارتاپ" : transaction.contributorType === "company"
                                  ? "شرکت" : transaction.contributorType === "individual" ? "حقیقی" : "نامشخص — سابقهٔ قدیمی";
                                const status = transaction.status === "reversed" ? "برگشت‌خورده" : "ثبت‌شده";
                                return <tr key={`${transaction.occurredAtUtc}-${transaction.projectTitle}-${transaction.kind}-${index}`}>
                                  <td>{formatDate(transaction.occurredAtUtc)}</td>
                                  <td>{transaction.projectTitle}</td>
                                  <td>{counterparty}</td>
                                  <td>{kind}</td>
                                  <td>{formatMoney(transaction.amountMinor, transaction.currency)}</td>
                                  <td><span className={transaction.status === "reversed" ? "moon-organization-finance-reversed" : "moon-organization-finance-posted"}>{status}</span></td>
                                </tr>;
                              })}</tbody>
                            </table>
                          </div>
                      </>
                    ) : mode === "projects" ? (
                      <>
                        <div className="moon-organization-table-wrap">
                          <table className="moon-organization-table">
                            <thead><tr><th scope="col">نام پروژه</th><th scope="col">وضعیت</th><th scope="col">تاریخ ثبت</th><th scope="col">جزئیات</th></tr></thead>
                            <tbody>
                              {(projectsError || !projects?.length) && (
                                <tr><td colSpan={4}>
                                  <span role={projectsError ? "alert" : "status"}>
                                    {projectsError || (projects === null
                                      ? "در حال دریافت پروژه‌های سازمان…"
                                      : "پروژهٔ تأییدشده‌ای به این سازمان منتسب نشده است.")}
                                  </span>
                                </td></tr>
                              )}
                              {projects?.map((project) => (
                                <tr key={project.projectId}>
                                  <td>{project.title}</td>
                                  <td><span className="moon-organization-project-status">{projectStatus(project.status)}</span></td>
                                  <td>{formatDate(project.createdAtUtc)}</td>
                                  <td><button className="moon-organization-project-open" type="button" aria-expanded={selectedProjectId === project.projectId} onClick={() => setSelectedProjectId(selectedProjectId === project.projectId ? "" : project.projectId)}>مشاهدهٔ پروژه</button></td>
                                </tr>
                              ))}
                            </tbody>
                          </table>
                        </div>
                        {selectedProjectId && (
                          <section ref={detailRef} className="moon-organization-project-detail" aria-label="جزئیات پروژه">
                            {projectDetailLoading ? <p role="status">در حال دریافت جزئیات پروژه…</p> : projectDetailError ? <p role="alert">{projectDetailError}</p> : projectDetail && <>
                              <div className="moon-organization-project-heading">
                                <div><span className="moon-organization-eyebrow">جزئیات پروژه</span><h3>{projectDetail.project.title}</h3></div>
                                <div className="moon-organization-project-heading-actions"><span className="moon-organization-project-status">{projectStatus(projectDetail.project.status)}</span><button type="button" onClick={() => setSelectedProjectId("")}>بستن جزئیات</button></div>
                              </div>
                              <div className="moon-organization-project-overview">
                                {projectCoverUrl && <img src={projectCoverUrl} alt={projectDetail.project.title} />}
                                <div>
                                  <div className="moon-organization-setting-row"><span>استارتاپ مجری</span><strong>{projectDetail.startupName}</strong></div>
                                  <p>{projectDetail.description}</p>
                                </div>
                              </div>
                              <section className="moon-organization-project-payments">
                                <h4>وضعیت تأمین مالی</h4>
                                {funding ? (
                                  <>
                                    <dl className="moon-organization-funding">
                                      <div><dt>هدف تأمین مالی</dt><dd>{formatMoney(funding.target, funding.currency)}</dd></div>
                                      <div><dt>دریافتی تأییدشده</dt><dd>{funding.received == null ? "در دسترس نیست" : formatMoney(funding.received, funding.currency)}</dd></div>
                                      <div><dt>مانده تا هدف</dt><dd>{funding.received == null ? "در دسترس نیست" : formatMoney(Math.max(0, funding.target - funding.received), funding.currency)}</dd></div>
                                      <div><dt>پرداخت ثبت‌شده به استارتاپ</dt><dd>{funding.paid == null ? "در دسترس نیست" : formatMoney(funding.paid, funding.currency)}</dd></div>
                                    </dl>
                                    {fundingPercent !== null && (
                                      <label className="moon-organization-funding-progress">
                                        <span>پیشرفت تأمین مالی {percentFormat.format(fundingPercent / 100)}</span>
                                        <progress value={Math.min(100, fundingPercent)} max={100} />
                                      </label>
                                    )}
                                  </>
                                ) : <p>هدف تأمین مالی برای این پروژه ثبت نشده است.</p>}
                              </section>
                              <section className="moon-organization-project-payments">
                                <h4>پرداخت‌های پروژه</h4>
                                {financeNotice && <p role="status">{financeNotice}</p>}
                                {projectDetail.canRecordReceipt && <OrganizationBankForm key={selectedProjectId}
                                  organizationId={current.organizationId} projectId={selectedProjectId}
                                  onSaved={() => refreshFinance("دریافت مشارکت در سوابق پروژه ثبت شد.")} />}
                                {projectDetail.financeAvailable === false ? <p role="status">سوابق مالی در دسترس نیست.</p> : projectDetail.financeEntries.length === 0 ? <p className="moon-organization-finance-empty">سابقهٔ مالی ثبت‌شده‌ای برای این پروژه وجود ندارد.</p> : (
                                  <div className="moon-organization-table-wrap">
                                    <table className="moon-organization-table moon-organization-finance-table">
                                      <thead><tr><th scope="col">نوع</th><th scope="col">مشارکت‌کننده / طرف پرداخت</th><th scope="col">تاریخ</th><th scope="col">مبلغ</th><th scope="col">وضعیت</th></tr></thead>
                                      <tbody>{projectDetail.financeEntries.map((entry, index) => {
                                        const label = entry.kind === "receipt" ? "دریافت مشارکت" : entry.stageNumber ? `پرداخت به استارتاپ — مرحلهٔ ${new Intl.NumberFormat("fa-IR").format(entry.stageNumber)}` : "پرداخت به استارتاپ — آزادسازی داخلی";
                                        const counterparty = entry.kind === "stage_release" ? "استارتاپ" : entry.contributorType === "company"
                                          ? "شرکت" : entry.contributorType === "individual" ? "حقیقی" : "نامشخص — سابقهٔ قدیمی";
                                        const status = entry.status === "reversed" ? "برگشت‌شده" : entry.kind === "receipt" ? "تطبیق‌شده در دفتر مالی" : "پرداخت ثبت‌شده";
                                        return <tr key={`${entry.occurredAtUtc}-${entry.kind}-${index}`}>
                                          <td>{label}</td>
                                          <td>{counterparty}</td>
                                          <td>{formatDate(entry.occurredAtUtc)}</td>
                                          <td>{formatMoney(entry.amountMinor, entry.currency)}</td>
                                          <td><span className={entry.status === "reversed" ? "moon-organization-finance-reversed" : "moon-organization-finance-posted"}>{status}</span></td>
                                        </tr>;
                                      })}</tbody>
                                    </table>
                                  </div>
                                )}
                              </section>
                            </>}
                          </section>
                        )}
                      </>
                    ) : mode === "certificates" ? (
                      <OrganizationTaxCertificates key={`${current.organizationId}:${revision}`} organizationId={current.organizationId} />
                    ) : mode === "reports" ? (
                      <>
                        <p className="moon-organization-finance-note">گزارش از ردیف‌های واقعی دفتر مالی ماه تهیه می‌شود. فقط رویدادهای ثبت‌شده و برگشت‌خورده نمایش داده می‌شوند؛ این صفحه مانده یا جمع کل محاسبه نمی‌کند.</p>
                        {transactionsError ? <p className="moon-organization-unavailable" role="alert">{transactionsError}</p> : transactions === null ? (
                          <p className="moon-organization-status" role="status">در حال دریافت داده‌های دفتر مالی…</p>
                        ) : (
                          <>
                            <div className="moon-organization-report-filters">
                              <label>پروژه<select value={reportFilters.project} onChange={(event) => setReportFilters((value) => ({ ...value, project: event.target.value }))}>
                                <option value="">همهٔ پروژه‌ها</option>
                                {[...new Set(transactions.map((row) => row.projectTitle))].sort((a, b) => a.localeCompare(b, "fa")).map((title) => <option key={title} value={title}>{title}</option>)}
                              </select></label>
                              <label>از تاریخ<input type="date" value={reportFilters.from} onChange={(event) => setReportFilters((value) => ({ ...value, from: event.target.value }))} /></label>
                              <label>تا تاریخ<input type="date" value={reportFilters.to} onChange={(event) => setReportFilters((value) => ({ ...value, to: event.target.value }))} /></label>
                              <label>نوع رویداد<select value={reportFilters.kind} onChange={(event) => setReportFilters((value) => ({ ...value, kind: event.target.value }))}>
                                <option value="">همهٔ رویدادها</option><option value="receipt">دریافت مشارکت</option><option value="ledger_release">پرداخت به استارتاپ</option>
                              </select></label>
                              <label>وضعیت<select value={reportFilters.status} onChange={(event) => setReportFilters((value) => ({ ...value, status: event.target.value }))}>
                                <option value="">همهٔ وضعیت‌ها</option><option value="posted">ثبت‌شده</option><option value="reversed">برگشت‌خورده</option>
                              </select></label>
                              <button type="button" onClick={downloadReport} disabled={reportRows.length === 0}>دریافت خروجی CSV</button>
                            </div>
                            {reportRows.length === 0 ? <p className="moon-organization-empty" role="status">{transactions.length === 0 ? "برای پروژه‌های این سازمان سابقه‌ای در دفتر مالی ماه وجود ندارد." : "با این فیلترها رکوردی پیدا نشد."}</p> : (
                              <div className="moon-organization-table-wrap">
                                <table className="moon-organization-table">
                                  <thead><tr><th scope="col">تاریخ</th><th scope="col">پروژه</th><th scope="col">طرف</th><th scope="col">نوع رویداد</th><th scope="col">مبلغ</th><th scope="col">وضعیت</th></tr></thead>
                                  <tbody>{reportRows.map((row, index) => {
                                    const counterparty = row.kind === "ledger_release" ? "استارتاپ" : row.contributorType === "company"
                                      ? "شرکت" : row.contributorType === "individual" ? "حقیقی" : "نامشخص — سابقهٔ قدیمی";
                                    const kind = row.kind === "receipt" ? "دریافت مشارکت" : row.stageNumber
                                      ? `پرداخت به استارتاپ — مرحلهٔ ${new Intl.NumberFormat("fa-IR").format(row.stageNumber)}`
                                      : "پرداخت به استارتاپ — آزادسازی داخلی";
                                    return <tr key={`${row.occurredAtUtc}-${row.projectTitle}-${row.kind}-${index}`}>
                                      <td>{formatDate(row.occurredAtUtc)}</td><td>{row.projectTitle}</td><td>{counterparty}</td><td>{kind}</td>
                                      <td>{formatMoney(row.amountMinor, row.currency)}</td>
                                      <td><span className={row.status === "reversed" ? "moon-organization-finance-reversed" : "moon-organization-finance-posted"}>{row.status === "reversed" ? "برگشت‌خورده" : "ثبت‌شده"}</span></td>
                                    </tr>;
                                  })}</tbody>
                                </table>
                              </div>
                            )}
                          </>
                        )}
                      </>
                    ) : <p className="moon-organization-unavailable" role="status">{sectionNotes[mode] ?? "اطلاعات این بخش در دسترس نیست."}</p>}
                    {mode === "transactions" && (
                      <section className="moon-organization-finance-sections">
                        <OrganizationReceipts key={current.organizationId} organizationId={current.organizationId} />
                      </section>
                    )}
                    {mode === "projects" && selectedProjectId && projectDetail && (
                      <details className="moon-organization-project-payments">
                        <summary>ثبت پرداخت انجام‌شده</summary>
                        <OrganizationProjectActivity key={selectedProjectId} organizationId={current.organizationId} section="projects" projectId={selectedProjectId} />
                      </details>
                    )}
                    <Link className="moon-organization-back" to={root}>بازگشت به داشبورد</Link>
                  </section>
                )}
              </>
            ) : (
              <section className="moon-organization-card" role="status">برای مشاهده بخش‌ها، سازمان موردنظر را انتخاب کنید.</section>
            )}
          </>
        )}
      </main>
    </div>
  );
}

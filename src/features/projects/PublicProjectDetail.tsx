import { useEffect, useState } from "react";
import { useLocation, useParams } from "react-router-dom";
import PublicSiteHeader from "../../shared/PublicSiteHeader";
import { fetchPublicProject, fetchApprovedReports, publicCoverUrl, toPersianDigits, type PublicProject, type PublicApprovedReport } from "./public-api";
import { FundingView } from "./PublicProjectCatalog";
import { ContributionStatus } from "../../participation-checkout/ContributionStatus";
import ProjectContributionForm from "../project-details/ProjectContributionForm";
import "./public-detail-redesign.css";

export default function PublicProjectDetail() {
  const { projectId } = useParams();
  const { hash } = useLocation();
  const [item, setItem] = useState<PublicProject | null | undefined>(undefined);
  const [failed, setFailed] = useState(false);
  const [unavailableCoverId, setUnavailableCoverId] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    setItem(undefined);
    setFailed(false);
    if (!projectId) {
      setItem(null);
      return;
    }
    fetchPublicProject(projectId, controller.signal)
      .then(setItem)
      .catch(() => {
        if (!controller.signal.aborted) setFailed(true);
      });
    return () => controller.abort();
  }, [projectId]);

  useEffect(() => {
    if (item && hash === "#project-contribution") {
      document.getElementById("project-contribution")?.scrollIntoView({ block: "start" });
    }
  }, [item, hash]);

  return (
    <div className="main-container mah-live-project-detail" dir="rtl">
      <PublicSiteHeader />
      <main className="mah-project-detail-page mah-project-detail-redesign">
        <nav className="mah-project-breadcrumb" aria-label="مسیر صفحه">
          <a href="/">صفحه اصلی</a>
          <span aria-hidden="true">/</span>
          <a href="/projects">پروژه‌ها</a>
          {item && <><span aria-hidden="true">/</span><span>{toPersianDigits(item.title)}</span></>}
        </nav>

        {item ? (
          <>
            <section className="mah-project-detail-hero" aria-label="مشخصات پروژه">
              <div className="mah-project-detail-cover" aria-label={"تصویر پروژه " + item.title}>
                {item.hasCoverImage && unavailableCoverId !== item.projectId ? (
                  <img
                    className="mah-project-detail-cover-image"
                    src={publicCoverUrl(item.projectId)}
                    loading="eager"
                    decoding="async"
                    alt={"تصویر پروژه " + toPersianDigits(item.title)}
                    onError={() => setUnavailableCoverId(item.projectId)}
                  />
                ) : (
                  <div className="mah-project-detail-cover-empty">
                    <span>{item.hasCoverImage ? "تصویر قابل نمایش نیست" : "تصویر پروژه ثبت نشده است"}</span>
                  </div>
                )}
                {item.receivingOrganization && <span className="mah-project-image-recipient" aria-label="سازمان دریافت‌کننده">{toPersianDigits(item.receivingOrganization)}</span>}
              </div>

              <article className="mah-project-detail-summary">
                <div className="mah-project-detail-title-row">
                  <span className={"mah-project-status" + (item.isClosed ? " is-closed" : "")}>{item.isClosed ? "خاتمه‌یافته" : "فعال"}</span>
                  <span className="mah-project-detail-kicker">پروژهٔ اثر اجتماعی</span>
                </div>
                <h1>{toPersianDigits(item.title)}</h1>
                <dl className="mah-project-detail-facts">
                  <div><dt>منطقهٔ اجرا</dt><dd>{item.region ? toPersianDigits(item.region) : "مشخص نشده"}</dd></div>
                  <div><dt>حوزهٔ اثر</dt><dd>{item.impactArea ? toPersianDigits(item.impactArea) : "ثبت نشده"}</dd></div>
                  <div><dt>استارتاپ مجری</dt><dd>{toPersianDigits(item.startup)}</dd></div>
                  <div><dt>جامعهٔ هدف</dt><dd>{item.targetGroup ? toPersianDigits(item.targetGroup) : "در اطلاعات منتشرشده ثبت نشده"}</dd></div>
                </dl>
                {!item.isClosed && <a className="mah-project-jump-link" href="#project-contribution">مشاهده شرایط مشارکت <span aria-hidden="true">↓</span></a>}
              </article>
            </section>

            <section className="mah-project-content-grid" aria-label="توضیحات و مشارکت پروژه">
              <aside className="mah-project-contribution-panel">
                <section id="project-contribution" className="mah-project-detail-contribution" aria-labelledby="project-contribution-title">
                  <h2 id="project-contribution-title">{item.isClosed ? "وضعیت مشارکت" : "مشارکت در پروژه"}</h2>
                  <FundingView project={item} showRemaining />
                  {item.isClosed ? (
                    <p className="mah-project-detail-payment-note">مشارکت جدید در این پروژه پذیرفته نمی‌شود.</p>
                  ) : (
                    <>
                      <p className="mah-project-detail-payment-note">
                        درگاه بانکی هنوز متصل نیست؛ این مرحله مبلغی از شما دریافت یا به‌عنوان پرداخت ثبت نمی‌کند.
                      </p>
                      {item.receivingOrganization ? (
                        <ProjectContributionForm />
                      ) : (
                        <p role="status">مشارکت پس از تعیین سازمان مقصد پروژه فعال می‌شود.</p>
                      )}
                    </>
                  )}
                </section>
              </aside>

              <div className="mah-project-reading-column">
                <section className="mah-project-impact-metrics" aria-labelledby="mah-project-impact-metrics-title">
                  <div className="mah-project-section-heading">
                    <span>اثر اجتماعی پروژه</span>
                    <h2 id="mah-project-impact-metrics-title">شاخص‌های اثر پروژه</h2>
                  </div>
                  {item.metrics?.length ? (
                    <dl>{item.metrics.map((metric, index) => (
                      <div key={metric.label + index}><dt>{toPersianDigits(metric.label)}</dt><dd>{toPersianDigits(metric.value)}</dd></div>
                    ))}</dl>
                  ) : <p className="mah-project-section-note">شاخص‌های اثر در اطلاعات منتشرشده ثبت نشده‌اند.</p>}
                </section>
                <article className="mah-project-story">
                  <div className="mah-project-section-heading">
                    <span>معرفی پروژه</span>
                    <h2>دربارهٔ پروژه</h2>
                  </div>
                  {item.description ? (
                    <p>{toPersianDigits(item.description)}</p>
                  ) : (
                    <p>توضیحات این پروژه در اطلاعات منتشرشده ثبت نشده است.</p>
                  )}
                </article>
                {item.isClosed && <PublishedStoppage key={item.projectId} projectId={item.projectId} />}
                <div className="mah-project-report-section">
                  <PublishedReports key={item.projectId} projectId={item.projectId} />
                  <a className="mah-project-all-reports" href="/impact-reports">مشاهده همهٔ گزارش‌های اثر <span aria-hidden="true">←</span></a>
                </div>
                {!item.isClosed && <ContributionStatus key={item.projectId} projectId={item.projectId} />}
              </div>
            </section>
          </>
        ) : (
          <p role={failed ? "alert" : "status"}>
            {failed ? "دریافت اطلاعات پروژه انجام نشد." : item === null ? "پروژهٔ موردنظر منتشر نشده یا در دسترس نیست." : "در حال دریافت پروژه…"}
          </p>
        )}
      </main>
    </div>
  );
}

function PublishedReports({ projectId }: { projectId: string }) {
  const [reports, setReports] = useState<PublicApprovedReport[] | undefined>(undefined);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    setReports(undefined);
    setFailed(false);
    fetchApprovedReports(projectId, controller.signal)
      .then(setReports)
      .catch(() => {
        if (!controller.signal.aborted) setFailed(true);
      });
    return () => controller.abort();
  }, [projectId]);

  return (
    <section className="mah-project-published-reports" aria-labelledby="mah-project-reports-title">
      <header className="mah-project-reports-heading">
        <span>گزارش اثر اجتماعی</span>
        <h2 id="mah-project-reports-title">گزارش‌های منتشرشدهٔ پروژه</h2>
        <p>گزارش‌های مصوب، پس از بررسی و انتشار رسمی در این بخش نمایش داده می‌شوند.</p>
      </header>
      {failed ? (
        <div className="mah-project-reports-state" role="alert"><ReportIcon /><div><strong>گزارش‌ها در دسترس نیستند</strong><p>دریافت گزارش‌های منتشرشده در حال حاضر ممکن نیست.</p></div></div>
      ) : reports === undefined ? (
        <p className="mah-project-reports-state" role="status">در حال دریافت گزارش‌ها…</p>
      ) : reports.length === 0 ? (
        <div className="mah-project-reports-empty" role="status">
          <ReportIcon /><div><strong>هنوز گزارشی برای انتشار تأیید نشده است.</strong>
          <p>نتایج اثر اجتماعی پس از ثبت گزارش و تأیید خانهٔ خلاق در همین صفحه نمایش داده می‌شود.</p></div>
        </div>
      ) : (
        <div className="mah-project-reports-list">
          {reports.map((report) => (
            <article key={report.reportId} className="mah-project-report-card">
              <div className="mah-project-report-heading">
                <h3>{report.stage === null ? "گزارش جامع نهایی" : "گزارش مرحلهٔ " + report.stage.toLocaleString("fa-IR")}</h3>
                <time dateTime={report.publishedAtUtc}>{new Date(report.publishedAtUtc).toLocaleDateString("fa-IR")}</time>
              </div>
              <p>{toPersianDigits(report.text)}</p>
            </article>
          ))}
        </div>
      )}
    </section>
  );
}
function ReportIcon() {
  return <svg className="mah-project-report-icon" width="36" height="36" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M6 3h8l4 4v14H6z"/><path d="M14 3v5h4M9 12h6M9 16h6"/></svg>;
}
function PublishedStoppage({ projectId }: { projectId: string }) {
  const [notice, setNotice] = useState<{ text: string; publishedAtUtc: string }>();
  useEffect(() => {
    const controller = new AbortController();
    const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
    void fetch(`${base}/api/v1/public/projects/${encodeURIComponent(projectId)}/stoppage-notice`, {
      cache: "no-store",
      signal: controller.signal,
      headers: { Accept: "application/json" },
    }).then(async response => {
      if (!response.ok) return;
      const data = await response.json();
      if (!controller.signal.aborted && typeof data?.text === "string" && typeof data.publishedAtUtc === "string")
        setNotice(data);
    }).catch(() => { /* The rest of the project page remains available. */ });
    return () => controller.abort();
  }, [projectId]);

  if (!notice) return null;
  return <section className="mah-project-stoppage" aria-labelledby="mah-project-stoppage-title">
    <h2 id="mah-project-stoppage-title">اعلام توقف پروژه</h2>
    <time dateTime={notice.publishedAtUtc}>{new Date(notice.publishedAtUtc).toLocaleDateString("fa-IR")}</time>
    <p style={{ whiteSpace: "pre-wrap", overflowWrap: "anywhere" }}>{toPersianDigits(notice.text)}</p>
    <a href={`/projects/${encodeURIComponent(projectId)}/residual-choice`}>تعیین تکلیف مانده مشارکت</a>
  </section>;
}

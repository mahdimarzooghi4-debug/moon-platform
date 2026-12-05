import { useEffect, useState } from "react";
import { useLocation, useParams } from "react-router-dom";
import PublicSiteHeader from "../../shared/PublicSiteHeader";
import { fetchPublicProject, fetchApprovedReports, publicCoverUrl, type PublicProject, type PublicApprovedReport } from "./public-api";
import { FundingView } from "./PublicProjectCatalog";
import { ContributionStatus } from "../../participation-checkout/ContributionStatus";
import ProjectContributionForm from "../project-details/ProjectContributionForm";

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
      <main className="mah-project-detail-page">
        <nav className="mah-project-breadcrumb" aria-label="مسیر صفحه">
          <a href="/">صفحه اصلی</a>
          <span aria-hidden="true">/</span>
          <a href="/projects">پروژه‌ها</a>
          {item && <><span aria-hidden="true">/</span><span>{item.title}</span></>}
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
                    alt={"تصویر پروژه " + item.title}
                    onError={() => setUnavailableCoverId(item.projectId)}
                  />
                ) : (
                  <div className="mah-project-detail-cover-empty">
                    <span>{item.hasCoverImage ? "تصویر قابل نمایش نیست" : "تصویر پروژه ثبت نشده است"}</span>
                  </div>
                )}
                <span className="mah-project-detail-cover-label">تصویر پروژه</span>
              </div>

              <article className="mah-project-detail-summary">
                <div className="mah-project-detail-title-row">
                  <span className="mah-project-status">{item.isClosed ? "خاتمه‌یافته" : "فعال"}</span>
                  <span className="mah-project-detail-kicker">پروژهٔ اثر اجتماعی</span>
                </div>
                <h1>{item.title}</h1>
                <div className="mah-project-detail-recipient"><span>این پروژه برای سازمان</span><strong>{item.receivingOrganization ?? "هنوز سازمان مقصد آن تعیین نشده"}</strong></div>
                {!item.isClosed && (
                  <div className="mah-project-detail-top-contribution">
                    {item.receivingOrganization ? (
                      <a className="mah-public-project-primary" href="#project-contribution">انتخاب مبلغ مشارکت</a>
                    ) : (
                      <span role="status">مشارکت پس از تعیین سازمان مقصد فعال می‌شود.</span>
                    )}
                    <small>درگاه بانکی هنوز متصل نیست؛ انتخاب مبلغ به‌معنای ثبت پرداخت نیست.</small>
                  </div>
                )}
                <dl className="mah-project-detail-facts">
                  <div><dt>منطقهٔ اجرا</dt><dd>{item.region ?? "مشخص نشده"}</dd></div>
                  <div><dt>حوزهٔ اثر</dt><dd>{item.impactArea ?? "ثبت نشده"}</dd></div>
                  <div><dt>استارتاپ مجری</dt><dd>{item.startup}</dd></div>
                  <div><dt>جامعهٔ هدف</dt><dd>{item.targetGroup ?? "در اطلاعات منتشرشده ثبت نشده"}</dd></div>
                  
                </dl>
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

              <article className="mah-project-story">
                <h2>دربارهٔ پروژه</h2>
                {item.description ? (
                  <p>{item.description}</p>
                ) : (
                  <p>توضیحات این پروژه در اطلاعات منتشرشده ثبت نشده است.</p>
                )}
                {item.metrics?.length ? (
                  <section className="mah-project-impact-metrics" aria-labelledby="mah-project-impact-metrics-title">
                    <h3 id="mah-project-impact-metrics-title">شاخص‌های اثر پروژه</h3>
                    <dl>{item.metrics.slice(0, 4).map((metric, index) => (
                      <div key={metric.label + index}><dt>{metric.label}</dt><dd>{metric.value}</dd></div>
                    ))}</dl>
                  </section>
                ) : null}
              </article>
            </section>

            {item.isClosed && <PublishedStoppage key={item.projectId} projectId={item.projectId} />}
            <PublishedReports key={item.projectId} projectId={item.projectId} />
            <a className="mah-project-all-reports" href="/impact-reports">مشاهده همهٔ گزارش‌های اثر</a>
            {!item.isClosed && <ContributionStatus key={item.projectId} projectId={item.projectId} />}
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
        <p className="mah-project-reports-state" role="alert">دریافت گزارش‌های منتشرشده در حال حاضر ممکن نیست.</p>
      ) : reports === undefined ? (
        <p className="mah-project-reports-state" role="status">در حال دریافت گزارش‌ها…</p>
      ) : reports.length === 0 ? (
        <div className="mah-project-reports-empty" role="status">
          <strong>هنوز گزارشی برای انتشار تأیید نشده است.</strong>
          <span>نتایج اثر اجتماعی پس از ثبت گزارش و تأیید خانهٔ خلاق در همین صفحه نمایش داده می‌شود.</span>
        </div>
      ) : (
        <div className="mah-project-reports-list">
          {reports.map((report) => (
            <article key={report.reportId} className="mah-project-report-card">
              <div className="mah-project-report-heading">
                <h3>{report.stage === null ? "گزارش جامع نهایی" : "گزارش مرحلهٔ " + report.stage.toLocaleString("fa-IR")}</h3>
                <time dateTime={report.publishedAtUtc}>{new Date(report.publishedAtUtc).toLocaleDateString("fa-IR")}</time>
              </div>
              <p>{report.text}</p>
            </article>
          ))}
        </div>
      )}
    </section>
  );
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
    <p style={{ whiteSpace: "pre-wrap", overflowWrap: "anywhere" }}>{notice.text}</p>
    <a href={`/projects/${encodeURIComponent(projectId)}/residual-choice`}>تعیین تکلیف مانده مشارکت</a>
  </section>;
}

import { useEffect, useState } from "react";
import { useParams } from "react-router-dom";
import PublicSiteHeader from "../../shared/PublicSiteHeader";
import { fetchPublicProject, fetchApprovedReports, publicCoverUrl, type PublicProject, type PublicApprovedReport } from "./public-api";
import { FundingView } from "./PublicProjectCatalog";
import { ContributionStatus } from "../../participation-checkout/ContributionStatus";
import ProjectContributionForm from "../project-details/ProjectContributionForm";

export default function PublicProjectDetail() {
  const { projectId } = useParams();
  const [item, setItem] = useState<PublicProject | null | undefined>(undefined);
  const [failed, setFailed] = useState(false);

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

  const participationHref = "#project-contribution";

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
            <section className="mah-project-detail-hero">
              <div className="mah-project-detail-cover" aria-label={`حوزه اثر ${item.impactArea ?? "پروژه اجتماعی"}`}>
                {item.hasCoverImage && (
                  <img
                    className="mah-project-detail-cover-image"
                    src={publicCoverUrl(item.projectId)}
                    decoding="async"
                    alt={`تصویر پروژه ${item.title}`}
                  />
                )}
                <span>{item.impactArea ?? "پروژه اثر اجتماعی"}</span>
              </div>

              <article className="mah-project-detail-summary mah-public-project-card">
                <div className="mah-project-detail-title-row">
                  <span className="mah-project-status">{item.isClosed ? "خاتمه‌یافته" : "پروژه منتشرشده"}</span>
                  <span className="mah-project-detail-kicker">پروژه اثر اجتماعی</span>
                </div>
                <h1>{item.title}</h1>
                <div className="mah-project-detail-organization-callout" aria-label="سازمان و مسیر مشارکت">
                  <div><span>سازمان مقصد این پروژه</span><strong>{item.receivingOrganization ?? "هنوز برای این پروژه تعیین نشده"}</strong></div>
                  {!item.isClosed && item.receivingOrganization ? (
                    <a className="mah-public-project-primary mah-project-detail-contribute" href={participationHref}>انتخاب مبلغ و ادامه مشارکت</a>
                  ) : (
                    <span className="mah-public-project-primary is-disabled" aria-disabled="true">{item.isClosed ? "پروژه خاتمه یافته است" : "مشارکت پس از تعیین سازمان مقصد"}</span>
                  )}
                </div>
                {item.description && <p>{item.description}</p>}

                <dl>
                  <div><dt>حوزه اثر</dt><dd>{item.impactArea ?? "ثبت نشده"}</dd></div>
                  <div><dt>منطقه اجرا</dt><dd>{item.region ?? "مشخص نشده"}</dd></div>
                  <div><dt>جامعه هدف</dt><dd>{item.targetGroup ?? "در اطلاعات منتشرشده ثبت نشده"}</dd></div>
                  <div><dt>استارتاپ مجری</dt><dd>{item.startup}</dd></div>
                  <div className="mah-project-recipient">
                    <dt>سازمان دریافت‌کننده منابع این پروژه</dt>
                    <dd>{item.receivingOrganization ?? "هنوز برای این پروژه تعیین نشده"}</dd>
                  </div>
                </dl>

                <FundingView project={item} />

                {!item.isClosed ? (
                  <section id="project-contribution" className="mah-project-detail-contribution" aria-label="مشارکت در پروژه">
                    <div>
                      <strong>مشارکت در پروژه</strong>
                      <span>نوع و مبلغ مشارکت را همین‌جا انتخاب کنید.</span>
                    </div>
                    <p className="mah-project-detail-payment-note">
                      درگاه بانکی هنوز متصل نیست؛ این مرحله مبلغی از شما دریافت یا به‌عنوان پرداخت ثبت نمی‌کند.
                    </p>
                    {item.receivingOrganization ? (
                      <ProjectContributionForm />
                    ) : (
                      <p role="status">مشارکت پس از تعیین سازمان مقصد پروژه فعال می‌شود.</p>
                    )}
                  </section>
                ) : null}
              </article>
            </section>

            <section className="mah-project-detail-organization" aria-labelledby="project-organization-heading">
              <h2 id="project-organization-heading">سازمان مقصد این پروژه</h2>
              <p>مشارکت‌های این پروژه به حساب سازمان معرفی‌شده برای آن اختصاص داده می‌شود.</p>
              <strong>{item.receivingOrganization ?? "سازمان دریافت‌کننده هنوز تعیین نشده است."}</strong>
              <span>استارتاپ مجری: {item.startup}</span>
            </section>
            {item.isClosed && <PublishedStoppage key={item.projectId} projectId={item.projectId} />}
            <PublishedReports key={item.projectId} projectId={item.projectId} />
            <a href="/impact-reports">مشاهده گزارش‌های منتشرشدهٔ اثر</a>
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

function PublishedReports({projectId}:{projectId:string}){
 const [reports,setReports]=useState<PublicApprovedReport[]|undefined>(undefined),[failed,setFailed]=useState(false);
 useEffect(()=>{const c=new AbortController();setReports(undefined);setFailed(false);fetchApprovedReports(projectId,c.signal).then(setReports).catch(()=>{if(!c.signal.aborted)setFailed(true)});return()=>c.abort()},[projectId]);
 return <section aria-label="گزارش‌های مصوب پروژه"><h2>گزارش‌های منتشرشده پروژه</h2>{failed?<p role="alert">دریافت گزارش‌های منتشرشده در حال حاضر ممکن نیست.</p>:reports===undefined?<p role="status">در حال دریافت گزارش‌ها…</p>:reports.length===0?<p>هنوز گزارش مصوبی منتشر نشده است.</p>:reports.map(report=><article key={report.reportId} id={"report-"+report.reportId}><h3>{report.stage===null?"گزارش جامع نهایی":"گزارش مرحله "+report.stage.toLocaleString("fa-IR")}</h3><time dateTime={report.publishedAtUtc}>{new Date(report.publishedAtUtc).toLocaleDateString("fa-IR")}</time><p style={{whiteSpace:"pre-wrap",overflowWrap:"anywhere"}}>{report.text}</p></article>)}</section>;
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
  return <section aria-label="اعلام توقف پروژه">
    <h2>اعلام توقف پروژه</h2>
    <time dateTime={notice.publishedAtUtc}>{new Date(notice.publishedAtUtc).toLocaleDateString("fa-IR")}</time>
    <p style={{ whiteSpace: "pre-wrap", overflowWrap: "anywhere" }}>{notice.text}</p>
    <a href={`/projects/${encodeURIComponent(projectId)}/residual-choice`}>تعیین تکلیف مانده مشارکت</a>
  </section>;
}

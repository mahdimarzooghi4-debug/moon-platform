import { useEffect, useState } from "react";
import { useLocation, useParams } from "react-router-dom";
import PublicSiteHeader from "../../shared/PublicSiteHeader";
import { fetchPublicProject, type PublicProject } from "./public-api";
import { FundingView } from "./PublicProjectCatalog";
import ProjectContributionForm from "../project-details/ProjectContributionForm";

export default function PublicProjectDetail() {
  const { projectId } = useParams();
  const location = useLocation();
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

  useEffect(() => {
    if (item && location.hash === "#mah-project-contribution") {
      document.getElementById("mah-project-contribution")?.scrollIntoView({ behavior: "smooth", block: "center" });
    }
  }, [item, location.hash]);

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
              <div className={`mah-project-detail-cover${item.coverImageUrl ? " has-image" : ""}`} aria-label={`حوزه اثر ${item.impactArea ?? "پروژه اجتماعی"}`}>
                {item.coverImageUrl ? <img src={item.coverImageUrl} alt={`تصویر پروژه ${item.title}`} decoding="async" fetchPriority="high" /> : null}
                <span>{item.coverImageUrl ? "تصویر پروژه" : item.impactArea ?? "پروژه اثر اجتماعی"}</span>
              </div>

              <article className="mah-project-detail-summary mah-public-project-card">
                <div className="mah-project-detail-title-row">
                  <span className="mah-project-status">{item.isClosed ? "خاتمه‌یافته" : "پروژه منتشرشده"}</span>
                  <span className="mah-project-detail-kicker">پروژه اثر اجتماعی</span>
                </div>
                <h1>{item.title}</h1>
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

                <div id="mah-project-contribution" className="mah-project-detail-contribution">
                  <div>
                    <strong>حمایت از این پروژه</strong>
                    <span>مبلغ دلخواهتان را انتخاب کنید.</span>
                  </div>
                  {!item.isClosed && item.receivingOrganization ? (
                    <ProjectContributionForm />
                  ) : (
                    <span className="mah-public-project-primary is-disabled" aria-disabled="true">
                      {item.isClosed ? "پروژه خاتمه یافته است" : "مشارکت پس از تعیین سازمان مقصد"}
                    </span>
                  )}
                  <p className="mah-project-detail-payment-note">
                    پرداخت فقط پس از اتصال درگاه بانکی انجام می‌شود؛ تا آن زمان هیچ مبلغی از شما دریافت یا ثبت نخواهد شد.
                  </p>
                </div>
              </article>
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

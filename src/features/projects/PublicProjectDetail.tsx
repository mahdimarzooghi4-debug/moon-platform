import {useEffect,useState} from "react";
import {useParams} from "react-router-dom";
import PublicSiteHeader from "../../shared/PublicSiteHeader";
import {fetchPublicProject,fetchApprovedReports,publicCoverUrl,type PublicProject,type PublicApprovedReport} from "./public-api";
import {FundingView} from "./PublicProjectCatalog";
import {ContributionStatus} from "../../participation-checkout/ContributionStatus";
export default function PublicProjectDetail(){const {projectId}=useParams();const [item,setItem]=useState<PublicProject|null|undefined>(undefined),[failed,setFailed]=useState(false);
 useEffect(()=>{const c=new AbortController();setItem(undefined);setFailed(false);if(!projectId){setItem(null);return}fetchPublicProject(projectId,c.signal).then(setItem).catch(()=>{if(!c.signal.aborted)setFailed(true)});return()=>c.abort()},[projectId]);
 return <div className="main-container mah-live-project-detail" dir="rtl"><PublicSiteHeader/><section className="mah-public-project-results"><nav><a href="/">صفحه اصلی</a> / <a href="/projects">پروژه‌ها</a>{item?" / "+item.title:""}</nav>{item?<article className="mah-public-project-card">{item.hasCoverImage&&<img className="mah-public-project-cover mah-public-project-cover-detail" src={publicCoverUrl(item.projectId)} decoding="async" alt={"تصویر پروژه "+item.title}/>}<h1>{item.title}</h1><p>استارتاپ: {item.startup}</p><p>وضعیت: {item.isClosed?"خاتمه‌یافته":"فعال"}</p>{item.impactArea&&<p>حوزه اثر: {item.impactArea}</p>}{item.region&&<p>منطقه اجرا: {item.region}</p>}{item.targetGroup&&<p>جامعه هدف: {item.targetGroup}</p>}<p className="mah-project-description">{item.description}</p><FundingView project={item}/>{item.isClosed && <PublishedStoppage key={item.projectId} projectId={item.projectId} />}<PublishedReports key={item.projectId} projectId={item.projectId}/><a href="/impact-reports">مشاهده گزارش‌های منتشرشده اثر</a>{!item.isClosed&&<ContributionStatus key={item.projectId} projectId={item.projectId}/>} {!item.isClosed&&<p><a href={"/projects/"+item.projectId+"/participate"}>مشارکت حقیقی بدون حساب کاربری</a></p>}{!item.isClosed&&<a className="mah-public-project-primary" href="/auth">ورود شرکت‌ها</a>}</article>:<p role={failed?"alert":"status"}>{failed?"دریافت اطلاعات پروژه انجام نشد.":item===null?"پروژه موردنظر منتشر نشده یا در دسترس نیست.":"در حال دریافت پروژه…"}</p>}</section></div>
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

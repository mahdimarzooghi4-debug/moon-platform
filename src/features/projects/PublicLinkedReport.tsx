import {useEffect,useState} from "react";
import {useParams} from "react-router-dom";
import PublicSiteHeader from "../../shared/PublicSiteHeader";
import {fetchLinkedReport,type PublicLinkedReport} from "./public-api";
export default function PublicLinkedReportPage(){
 const {code}=useParams();const [item,setItem]=useState<PublicLinkedReport|null|undefined>(undefined),[failed,setFailed]=useState(false);
 useEffect(()=>{const c=new AbortController();setItem(undefined);setFailed(false);if(!code){setItem(null);return}fetchLinkedReport(code,c.signal).then(value=>{if(!c.signal.aborted)setItem(value)}).catch(()=>{if(!c.signal.aborted)setFailed(true)});return()=>c.abort()},[code]);
 return <div className="main-container mah-live-project-detail" dir="rtl"><PublicSiteHeader/><section className="mah-public-project-results">{item?<article className="mah-public-project-card"><h1>{item.projectTitle}</h1><h2>{item.report.stage===null?"گزارش جامع نهایی":"گزارش مرحله "+item.report.stage.toLocaleString("fa-IR")}</h2><time dateTime={item.report.publishedAtUtc}>{new Date(item.report.publishedAtUtc).toLocaleDateString("fa-IR")}</time><p style={{whiteSpace:"pre-wrap",overflowWrap:"anywhere"}}>{item.report.text}</p><a href={"/projects/"+encodeURIComponent(item.projectId)}>مشاهده پروژه</a></article>:<p role={failed?"alert":"status"}>{failed?"دریافت گزارش در حال حاضر ممکن نیست.":item===null?"گزارش موردنظر منتشر نشده یا در دسترس نیست.":"در حال دریافت گزارش…"}</p>}</section></div>;
}

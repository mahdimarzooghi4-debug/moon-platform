import {useParams} from "react-router-dom";
import PublicSiteHeader from "../shared/PublicSiteHeader";
import {ContributionStatus} from "./ContributionStatus";

export default function IndividualCheckout(){
 const {projectId}=useParams();
 return <div className="main-container mah-live-project-detail mah-individual-checkout" dir="rtl"><PublicSiteHeader/>
 <section className="mah-public-project-results"><article className="mah-public-project-card">
 <h1>مشارکت اشخاص حقیقی</h1>
 <p>برای مشارکت، پنل جداگانه‌ای لازم نیست. شماره موبایل برای ورود و اطلاع‌رسانی گزارش پروژه استفاده می‌شود.</p>
 {projectId?<ContributionStatus key={projectId} projectId={projectId}/>:<p>ابتدا یک پروژه منتشرشده را انتخاب کنید.</p>}
 <p><a href={projectId?"/projects/"+encodeURIComponent(projectId):"/projects"}>بازگشت به پروژه‌ها</a></p>
 </article></section></div>
}

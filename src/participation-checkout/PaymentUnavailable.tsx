import {useParams} from "react-router-dom";
import PublicSiteHeader from "../shared/PublicSiteHeader";
export default function PaymentUnavailable(){
 const {projectId}=useParams();
 return <div className="main-container mah-live-project-detail" dir="rtl"><PublicSiteHeader/>
 <section className="mah-public-project-results"><article className="mah-public-project-card">
 <h1>وضعیت پرداخت تأیید نشده است</h1><p role="status">این صفحه رسید، نتیجه پرداخت یا انتقال به درگاه بانکی صادر نمی‌کند.</p>
 <p>اگر مبلغی از حساب شما کسر شده است، قبل از تلاش مجدد وضعیت تراکنش را از طریق مسیر معتبر پیگیری کنید.</p>
 <a href={projectId?"/projects/"+encodeURIComponent(projectId):"/projects"}>بازگشت به پروژه‌ها</a>
 </article></section></div>
}

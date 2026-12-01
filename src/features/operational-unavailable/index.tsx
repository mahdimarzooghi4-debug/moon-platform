import {Link,useLocation} from "react-router-dom";
import {logout} from "../../auth/oidc";
import {AdminSidebar} from "../admin-panel/components/AdminSidebar";
import {StartupSidebar} from "../startup-panel/components/StartupSidebar";
import {operationalArea} from "./model";
import "../admin-panel/index.css";
import "../admin-panel/users-flow.css";
import "../startup-panel/index.css";
import "../../panels/creative-house/index.css";
import "../../panels/creative-house/project-evaluations/live-review.css";
import "./index.css";

const details={
 "admin-funding":["تأمین مالی","پایش دریافت‌های مستقیم سازمان و پرداخت‌های مستند پس از تکمیل قرارداد مالی فعال می‌شود. مدیریت ماه دریافت‌کننده یا پرداخت‌کننده منابع پروژه نیست."],
 "admin-revenues":["درآمدهای ماه","سه منبع مصوب: دریافتی از کمیته امداد، دریافتی از استارتاپ‌ها و درآمد دریافتی ماه از صندوق. سهم استارتاپ بین ۲ تا ۴ درصد و خارج از سامانه پیش از ثبت پروژه تعیین می‌شود؛ تنها دریافتی واقعی پس از پرداخت سازمان به استارتاپ ثبت خواهد شد. قرارداد ثبت و تطبیق هنوز تکمیل نشده است؛ هیچ نرخ پلکانی، سهم ثابت صندوق یا درآمد فرضی نمایش داده نمی‌شود."],
 "admin-fund":["صندوق","سرمایه صرفاً از ماه تأمین می‌شود. سرمایه‌گذاری داخل یا خارج ماه و اجرای آن خارج از سامانه است. سرمایه، سرمایه‌گذاری، بازگشت اصل سرمایه و درآمد واقعی باید جدا ثبت شوند. قرارداد ثبت و شواهد هنوز تکمیل نشده است. مشارکت در پروژه فقط از مسیر عادی شرکت است؛ نه از این بخش."],
 "admin-individual-participations":["مشارکت افراد حقیقی","سوابق معتبر مشارکت فقط از دریافت تأییدشده و منتسب به پروژه و سازمان، با هویت مجاز مشارکت‌کننده استخراج می‌شود. داده مرورگر، کد پیگیری محلی و وضعیت نمایشی سند تراکنش نیستند. خروجی مالی و اطلاعات تماس تا تکمیل منبع معتبر فعال نیست."],
 "admin-reports":["گزارش‌های مدیریتی","تا تأیید منابع و دامنه داده، آمار مالی، اجرایی و اثر اجتماعی یا خروجی گزارش تولید نمی‌شود."],
 "startup-fee":["درآمد دریافتی از استارتاپ","سهم اختصاصی بین ۲ تا ۴ درصد خارج از سامانه پیش از ثبت پروژه تعیین می‌شود. پرداخت پس از تأمین مالی و پرداخت واقعی سازمان به استارتاپ، خارج از سامانه انجام می‌شود. مبنا و زمان‌بندی اقساط تعریف نشده‌اند. هیچ بدهی یا پرداختی از فرمول نمایشی ثبت نمی‌شود."],
 "startup-reports":["گزارش‌ها و مستندات","ثبت و نمایش گزارش واقعی نیازمند اتصال به مرحله و نسخه مصوب، شواهد و بررسی آینه است."],
 "startup-stages":["مراحل اجرایی پروژه","طرح مصوب، تأمین کامل منابع و مجوز صریح آینه با تاریخ رسمی شروع ضروری است. این صفحه هیچ مرحله، گزارش یا پرداختی را تأیید نمی‌کند."],
 "aineh-stages":["ارزیابی مراحل پروژه","تأیید حسن انجام کار تنها پس از تکمیل کامل تعهدات مصوب مرحله و بررسی شواهد واقعی مجاز است. تصمیم و پرداخت مستقل‌اند."],
 "aineh-history":["سوابق ارزیابی","فقط سوابق معتبر و قابل ممیزی از تصمیم‌های واقعی قابل نمایش هستند."],
 "aineh-reports":["گزارش مراحل","گزارش باید به نسخه و مرحله مصوب متصل باشد. انتشار پس از تأیید آینه و اطلاع‌رسانی فقط به مشارکت‌کنندگان واقعی انجام می‌شود."],
 "retired-fund":["مسیر قدیمی صندوق","پنل مستقل صندوق بازنشسته شده است. ثبت سرمایه‌گذاری‌ها در مدیریت ماه خواهد بود؛ مشارکت صندوق در پروژه تابع مسیر عادی شرکت است. این تغییر هیچ نقش جدید یا دسترسی مدیریت ماه اعطا نمی‌کند."],
 unknown:["مسیر ناموجود","عملیات معتبر برای این مسیر فعال نیست."]
} as const;
export default function OperationalUnavailablePage(){
 const {pathname}=useLocation();const area=operationalArea(pathname);
 const [title,description]=details[area];
 const card=<section className="moon-operation-card"><h1>{title}</h1><p role="status">اطلاعات و عملیات معتبر: ناموجود</p><p>{description}</p><p>ناموجود به معنی صفر، تأیید، پرداخت یا مجوز نیست.</p></section>;
 if(area.startsWith("admin-")){
 const active=area==="admin-funding"?"funding":area==="admin-revenues"?"revenues":area==="admin-fund"?"fund":pathname.endsWith("/individual-participations")?"individual-participations":"reports";
 return <div className="admin-panel-shell"><main dir="rtl" className="admin-users-main">{card}<Link to="/panel/admin">بازگشت به داشبورد</Link></main><AdminSidebar active={active}/></div>;
 }
 if(area.startsWith("startup-")){
 const active=area==="startup-fee"?"financing":area==="startup-reports"?"reports":"stages";
 return <div className="startup-panel-page"><StartupSidebar active={active}/><main dir="rtl" className="startup-dashboard-content">{card}<Link to="/panel/startup/projects">بازگشت به پروژه‌ها</Link></main></div>;
 }
 if(area.startsWith("aineh-")){
 const root="/panel/creative-house";
 return <div className="creative-house-dashboard aineh-live-review" dir="rtl"><main data-name="Main Content" className="aineh-review-main">{card}<Link to={root}>بازگشت به داشبورد</Link></main><aside data-name="colored-sidebar" className="aineh-review-sidebar"><Link to={root} data-name="brand-logo" className="aineh-review-brand"><img src="/assets/creative-house/dashboard/logo.png" alt="سامانه ماه"/></Link><strong>خانه خلاق و نوآوری آینه</strong><nav>{[["","داشبورد"],["/startup-evaluations","ارزیابی استارتاپ‌ها"],["/project-evaluations","ارزیابی پروژه‌ها"],["/milestone-evaluations","ارزیابی مراحل پروژه"],["/reports","گزارش‌ها"],["/evaluation-history","سوابق ارزیابی"],["/settings","تنظیمات"]].map(([path,label])=><Link key={path} to={root+path}>{label}</Link>)}</nav><button type="button" onClick={logout}>خروج از سیستم</button></aside></div>;
 }
 return <main dir="rtl" className="moon-operation-retired">{card}<button type="button" onClick={logout}>خروج از سیستم</button></main>;
}

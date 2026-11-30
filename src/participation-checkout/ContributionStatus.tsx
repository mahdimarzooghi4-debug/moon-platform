import {useEffect,useState} from "react";
import {fetchContributionOptions,formatMoney,type PublicContributionOptions} from "../features/projects/public-api";
const states:Record<string,string>={
 funding_closed:"مهلت یا چرخه جذب منابع پایان یافته است.",
 financial_history_unverified:"سابقه مالی برای تعیین ظرفیت قابل پرداخت تأیید نشده است.",
 observed_excess_requires_review:"دریافت مازاد نیازمند بررسی سازمان است.",
 official_account_unverified:"تأیید معتبر حساب رسمی سازمان در دسترس نیست.",
 recorded_capacity_insufficient:"مانده ثبت‌شده کمتر از حداقل مشارکت است.",
 payment_source_unavailable:"منبع معتبر پرداخت هنوز فعال نیست."
};
export function ContributionStatus({projectId}:{projectId:string}){
 const [data,setData]=useState<PublicContributionOptions|null|undefined>(),[error,setError]=useState(false),[retry,setRetry]=useState(0);
 useEffect(()=>{const c=new AbortController();setData(undefined);setError(false);
  fetchContributionOptions(projectId,c.signal).then(v=>{if(!c.signal.aborted)setData(v)}).catch(()=>{if(!c.signal.aborted)setError(true)});
  return()=>c.abort();
 },[projectId,retry]);
 return <section aria-label="وضعیت مشارکت" className="mah-contribution-status"><h2>وضعیت مشارکت مالی</h2>{error?<p role="alert">دریافت وضعیت مشارکت انجام نشد.</p>:data===undefined?<p role="status">در حال بررسی وضعیت…</p>:data===null?<p>پروژه منتشرشده یافت نشد.</p>:<>
 <p role="status">{states[data.status]??"امکان پرداخت تأیید نشده است."}</p>
 <p>هدف مصوب: {formatMoney(data.targetRial,"IRR")}</p>
 <p>مانده بر اساس سوابق ثبت‌شده: {formatMoney(data.recordedRemainingRial,"IRR")}</p>
 <p>حداقل مبلغ: {formatMoney(data.minimumRial,"IRR")}؛ گام مبلغ: {formatMoney(data.incrementRial,"IRR")}</p>
 <p>مانده ثبت‌شده صرفاً اطلاعات داخلی ثبت‌شده است و ظرفیت قطعی بانکی یا مجوز پرداخت محسوب نمی‌شود.</p>
 </>}<button type="button" onClick={()=>setRetry(x=>x+1)}>بررسی مجدد</button></section>
}

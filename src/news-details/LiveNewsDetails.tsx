import {useEffect,useState} from "react";
import {listPublicNewsGallery,publicNewsGalleryImageUrl} from "../features/admin-panel/management-api";
import {useParams} from "react-router-dom";
import {NewsFrame,NewsImage,NewsStatus,usePublishedNews,faDate} from "../news-list/live-news";
function NewsGallery({id,item}:{id:string;item:Parameters<typeof NewsImage>[0]["item"]}){
 const [slots,setSlots]=useState<number[]>([]);
 useEffect(()=>{const controller=new AbortController();setSlots([]);void listPublicNewsGallery(id,controller.signal).then(images=>{if(!controller.signal.aborted)setSlots(images.map(x=>x.slot));}).catch(()=>undefined);return()=>controller.abort();},[id]);
 return <section className="mah-live-news-gallery" aria-label="تصاویر خبر">
  <NewsImage item={item}/>
  {slots.map(slot=><div className="mah-live-news-image" key={slot}><img src={publicNewsGalleryImageUrl(id,slot)} loading="lazy" alt={"تصویر "+slot.toLocaleString("fa-IR")+" خبر"} onError={e=>{e.currentTarget.parentElement?.setAttribute("hidden","");}}/></div>)}
 </section>;
}
export default function LiveNewsDetails(){
 const {newsId}=useParams();const {items,failed}=usePublishedNews();const item=items?.find(x=>x.id===newsId);const [message,setMessage]=useState("");
 async function share(){try{if(navigator.share){await navigator.share({title:item?.title,url:window.location.href});return}await navigator.clipboard.writeText(window.location.href);setMessage("لینک خبر کپی شد.")}catch{setMessage("اشتراک‌گذاری انجام نشد.")}}
 return <NewsFrame><section className="mah-live-news-wrap"><nav aria-label="مسیر صفحه"><a href="/">صفحه اصلی</a> / <a href="/news">اخبار</a>{item?" / "+item.title:""}</nav>{item?<article className="mah-live-news-article"><h1>{item.title}</h1><p>{item.summary}</p><small>آخرین به‌روزرسانی: {faDate.format(new Date(item.updatedAtUtc))}</small><div className="mah-live-news-actions"><button type="button" onClick={share}>اشتراک‌گذاری</button><a href="/contact">گزارش مشکل</a></div><p role="status">{message}</p><NewsGallery key={item.id} id={item.id} item={item}/>{item.body?.trim() && <section className="mah-live-news-body" aria-label="شرح خبر">{item.body}</section>}</article>:<NewsStatus failed={failed} loading={items===null} empty="خبر موردنظر منتشر نشده یا در دسترس نیست."/>}</section><section className="mah-live-news-cta"><h2>آخرین اخبار اثر اجتماعی را دنبال کنید</h2><a href="/news" className="mah-live-news-primary">مشاهده همه اخبار</a></section></NewsFrame>
}

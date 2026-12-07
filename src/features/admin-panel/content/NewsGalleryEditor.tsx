import {useEffect,useState} from "react";
import {listAdminNewsGallery,loadAdminNewsGalleryImage,saveAdminNewsGalleryImage,deleteAdminNewsGalleryImage,type NewsGalleryEntry} from "../management-api";

function GallerySlot({id,slot,entry,disabled,onChange}:{id:string;slot:number;entry?:NewsGalleryEntry;disabled:boolean;onChange:()=>void}){
 const [file,setFile]=useState<File|null>(null),[url,setUrl]=useState(""),[busy,setBusy]=useState(false),[error,setError]=useState("");
 useEffect(()=>{
  let active=true;let objectUrl="";
  setUrl("");
  const setBlob=(blob:Blob|null)=>{if(active&&blob){objectUrl=URL.createObjectURL(blob);setUrl(objectUrl);}};
  if(file)setBlob(file);
  else if(entry)void loadAdminNewsGalleryImage(id,slot).then(setBlob).catch(()=>{if(active)setError("دریافت تصویر انجام نشد.");});
  return()=>{active=false;if(objectUrl)URL.revokeObjectURL(objectUrl);};
 },[id,slot,entry,file]);
 async function mutate(remove:boolean){
  if(busy||disabled||(!remove&&!file))return;
  if(file&&!remove&&(!["image/jpeg","image/png","image/webp"].includes(file.type)||file.size>8*1024*1024||file.size===0)){setError("تصویر JPEG، PNG یا WebP تا ۸ مگابایت انتخاب کنید.");return;}
  setBusy(true);setError("");
  try{
   if(remove)await deleteAdminNewsGalleryImage(id,slot);
   else if(file)await saveAdminNewsGalleryImage(id,slot,file);
   setFile(null);onChange();
  }catch{setError("عملیات تصویر در سرور تأیید نشد.");}finally{setBusy(false);}
 }
 const label="تصویر "+slot.toLocaleString("fa-IR");
 return <div className="admin-news-gallery-slot"><strong>{label}</strong>
  <div className="admin-news-gallery-preview">{url?<img src={url} alt={label}/>:<span>بدون تصویر</span>}</div>
  <input aria-label={label} type="file" accept="image/jpeg,image/png,image/webp" disabled={busy||disabled} onChange={e=>setFile(e.target.files?.[0]??null)}/>
  <div><button type="button" disabled={!file||busy||disabled} onClick={()=>void mutate(false)}>ذخیره تصویر</button>
  <button type="button" disabled={!entry||busy||disabled} onClick={()=>void mutate(true)}>حذف تصویر</button></div>
  {error&&<p role="alert">{error}</p>}
 </div>;
}
export default function NewsGalleryEditor({id,disabled}:{id:string;disabled:boolean}){
 const [entries,setEntries]=useState<NewsGalleryEntry[]|null>(null),[error,setError]=useState(""),[revision,setRevision]=useState(0);
 useEffect(()=>{let active=true;setError("");void listAdminNewsGallery(id).then(items=>{if(active)setEntries(items);}).catch(()=>{if(active){setEntries(null);setError("گالری خبر از سرور دریافت نشد.");}});return()=>{active=false;};},[id,revision]);
 return <section className="admin-news-gallery" aria-label="تصاویر تکمیلی خبر"><h3>تصاویر تکمیلی خبر</h3><p>تا پنج تصویر علاوه بر عکس اصلی. هر تصویر جداگانه ذخیره می‌شود؛ ترتیب نمایش براساس شماره تصویر است.</p>
 {error?<><p role="alert">{error}</p><button type="button" onClick={()=>setRevision(n=>n+1)}>بارگذاری مجدد</button></>:entries===null?<p role="status">در حال دریافت تصاویر…</p>:<div className="admin-news-gallery-grid">{[2,3,4,5,6].map(slot=><GallerySlot key={slot} id={id} slot={slot} entry={entries.find(x=>x.slot===slot)} disabled={disabled} onChange={()=>setRevision(n=>n+1)}/>)}</div>}
 </section>;
}

import {useEffect,useState} from "react";
import {fetchPublicProjects,formatMoney,numberFa,publicCoverUrl,toPersianDigits,type PublicProject} from "./public-api";
import "./public-catalog.css";
type Filters={search:string;impactArea:string;targetGroup:string;region:string;status:string;progress:string;sort:string};
const empty:Filters={search:"",impactArea:"",targetGroup:"",region:"",status:"",progress:"",sort:"new"};
const statusLabel=(p:PublicProject)=>p.isClosed?"خاتمه‌یافته":"فعال";
const normalize=(s:string)=>s.trim().replace(/ي/g,"ی").replace(/ك/g,"ک").toLocaleLowerCase("fa");
function useCatalog(){const [items,setItems]=useState<PublicProject[]|null>(null),[failed,setFailed]=useState(false);useEffect(()=>{const controller=new AbortController();fetchPublicProjects(controller.signal).then(setItems).catch(()=>{if(!controller.signal.aborted)setFailed(true)});return()=>controller.abort()},[]);return{items,failed}}
export function FundingView({project:p,showRemaining=false}:{project:PublicProject;showRemaining?:boolean}) {
 const progress=p.fundingPercent===null?null:Math.max(0,Math.min(100,p.fundingPercent));
 const validAmount=(value:string|null)=>value!==null&&/^\d+$/.test(value);
 let remaining:string|null=null;
 if(p.fundingCurrency&&validAmount(p.targetMinor)&&validAmount(p.raisedMinor)) {
  const target=BigInt(p.targetMinor!);
  const raised=BigInt(p.raisedMinor!);
  remaining=(target>raised?target-raised:0n).toString();
 }
 return <div className="mah-public-project-funding">
  <div className={"mah-funding-amounts"+(showRemaining?" is-detail":"")}>
   {showRemaining?<>
    <span><small>هدف</small><strong>{formatMoney(p.targetMinor,p.fundingCurrency)}</strong></span>
    <span><small>تأمین‌شده</small><strong>{formatMoney(p.raisedMinor,p.fundingCurrency)}</strong></span>
    <span><small>مانده تا هدف</small><strong>{remaining===null?"ثبت نشده":formatMoney(remaining,p.fundingCurrency)}</strong></span>
   </>:<>
    <span>هدف: {formatMoney(p.targetMinor,p.fundingCurrency)}</span>
    <strong>تأمین‌شده: {formatMoney(p.raisedMinor,p.fundingCurrency)}</strong>
   </>}
  </div>
  <div className={"mah-funding-progress-track"+(progress===null?" is-unknown":"")} role={progress===null?"img":"meter"} aria-label={progress===null?"پیشرفت مالی هنوز ثبت نشده":"پیشرفت تأمین مالی"} aria-valuemin={progress===null?undefined:0} aria-valuemax={progress===null?undefined:100} aria-valuenow={progress===null?undefined:progress}>
   {progress===null?null:<span aria-hidden="true" style={{width:progress+"%"}}/>}
  </div>
  <small>{progress===null?"پیشرفت مالی ثبت نشده است":numberFa.format(progress)+"٪ تأمین‌شده"}</small>
 </div>;
}
function ProjectCardDescription({description}:{description:string}) {
 // The existing public description may be a labeled problem/solution pair.
 // Preserve unstructured legacy descriptions without inventing either field.
 const text=description.trim();
 const pair=text.match(/^مسئله\s*[:：]\s*([\s\S]*?)\s+راهکار\s*[:：]\s*([\s\S]*)$/u);
 return <div className="mah-project-card-description">{pair
  ? <><p className="mah-project-card-problem"><strong>مسئله: </strong>{toPersianDigits(pair[1].trim())}</p><p className="mah-project-card-solution"><strong>راهکار: </strong>{toPersianDigits(pair[2].trim())}</p></>
  : <p>{toPersianDigits(text)}</p>}</div>;
}
export function PublicProjectCard({project:p,detailHref,highlight=false}:{project:PublicProject;detailHref?:string;highlight?:boolean}){
 const href=detailHref??"/projects/"+encodeURIComponent(p.projectId);
 const [unavailableCoverId,setUnavailableCoverId]=useState<string|null>(null);
 const facts: Array<[string,string]>=p.metrics?.length
  ? p.metrics.slice(0,4).map((metric):[string,string]=>[metric.label,metric.value])
  : [
   ["استارتاپ مجری",p.startup],
   ...(p.targetGroup?[["جامعه هدف",p.targetGroup]]:[]),
  ];
 return <article className="mah-public-project-card mah-project-list-card" dir="rtl">
  <a className="mah-project-card-image-link" href={href} aria-label={"مشاهده پروژه "+toPersianDigits(p.title)}>
   {p.hasCoverImage&&unavailableCoverId!==p.projectId?<img className="mah-public-project-cover" src={publicCoverUrl(p.projectId)} loading="lazy" decoding="async" alt={"تصویر پروژه "+toPersianDigits(p.title)} onError={()=>setUnavailableCoverId(p.projectId)}/>:<div className={"mah-public-project-cover mah-project-card-placeholder"+(p.hasCoverImage?" is-unavailable":"")} aria-hidden="true"><span>{p.hasCoverImage?"تصویر قابل نمایش نیست":"ماه"}</span><small>پروژه اثر اجتماعی</small></div>}
   {p.receivingOrganization&&<span className="mah-project-image-recipient" title={toPersianDigits(p.receivingOrganization)}>{toPersianDigits(p.receivingOrganization)}</span>}
  </a>
  <div className="mah-project-card-heading">
   <div className="mah-public-project-meta">
    <span className="mah-project-impact-area">{p.impactArea?toPersianDigits(p.impactArea):"پروژه اثر اجتماعی"}</span>
    {p.region&&<span className="mah-project-region">{toPersianDigits(p.region)}</span>}
    <span className={"mah-project-card-status"+(p.isClosed?" is-closed":"")}>{statusLabel(p)}</span>
   </div>
   <h2>{toPersianDigits(p.title)}</h2>
   {p.description?.trim()&&<ProjectCardDescription description={p.description}/>} 
  </div>
  {facts.length>0&&<dl className="mah-project-card-facts">{facts.map(([label,value],index)=><div key={index}><dt>{toPersianDigits(label)}</dt><dd>{toPersianDigits(value)}</dd></div>)}</dl>}
  <FundingView project={p}/>
  <a href={href} className="mah-public-project-primary">{p.isClosed||!p.receivingOrganization?"مشاهده جزئیات پروژه":highlight?"مشاهده و مشارکت":"مشاهده پروژه و انتخاب مبلغ"}</a>
 </article>
}
function CatalogStatus({failed,items}:{failed:boolean;items:PublicProject[]|null}){return <p className="mah-public-project-status" role={failed?"alert":"status"}>{failed?"دریافت پروژه‌ها از سرور انجام نشد.":items?"هنوز پروژه‌ای برای نمایش منتشر نشده است.":"در حال دریافت پروژه‌ها…"}</p>}
export function PublicProjectHighlights(){const {items,failed}=useCatalog();const visible=items?.filter(x=>!x.isClosed).slice(0,3);return <div className={"mah-public-project-grid mah-public-project-highlights"+(visible&&visible.length<3?" is-sparse":"")}>{visible?.length?visible.map(p=><PublicProjectCard key={p.projectId} project={p} highlight/>):<CatalogStatus failed={failed} items={items}/>}</div>}
export function PublicProjectResults(){
 const {items,failed}=useCatalog();const [draft,setDraft]=useState<Filters>(empty),[applied,setApplied]=useState<Filters>(empty),[page,setPage]=useState(1);
 const update=(key:keyof Filters,value:string)=>setDraft(x=>({...x,[key]:value}));
 const clear=()=>{setDraft(empty);setApplied(empty);setPage(1)};
 const remove=(key:keyof Filters)=>{setDraft(x=>({...x,[key]:empty[key]}));setApplied(x=>({...x,[key]:empty[key]}));setPage(1)};
 const options=(key:"impactArea"|"targetGroup"|"region")=>[...new Set((items??[]).flatMap(p=>p[key]?[p[key]!]:[]))].sort((a,b)=>a.localeCompare(b,"fa"));
 const filtered=(items??[]).filter(p=>(!applied.search||normalize(p.title+" "+p.startup+" "+(p.receivingOrganization??"")).includes(normalize(applied.search)))&&(!applied.impactArea||p.impactArea===applied.impactArea)&&(!applied.targetGroup||p.targetGroup===applied.targetGroup)&&(!applied.region||p.region===applied.region)&&(!applied.status||statusLabel(p)===applied.status)&&(!applied.progress||(p.fundingPercent!==null&&(applied.progress==="کمتر از ۵۰٪"?p.fundingPercent<50:applied.progress==="۵۰٪ تا ۷۵٪"?p.fundingPercent>=50&&p.fundingPercent<=75:p.fundingPercent>75))));
 filtered.sort((a,b)=>{if(applied.sort==="high"||applied.sort==="low"){if(a.fundingPercent===null)return b.fundingPercent===null?0:1;if(b.fundingPercent===null)return -1;return applied.sort==="high"?b.fundingPercent-a.fundingPercent:a.fundingPercent-b.fundingPercent}return applied.sort==="old"?a.publishedAtUtc.localeCompare(b.publishedAtUtc):b.publishedAtUtc.localeCompare(a.publishedAtUtc)});
 const size=6,count=filtered.length,pages=Math.max(1,Math.ceil(count/size)),current=Math.min(page,pages),offset=(current-1)*size,visible=filtered.slice(offset,offset+size);
 const select=(key:keyof Filters,label:string,choices:[string,string][]) => <label key={key}>{label}<select value={draft[key]} onChange={e=>update(key,e.target.value)}><option value="">همه</option>{choices.map(([v,l])=><option key={v} value={v}>{l}</option>)}</select></label>;
 const same=(a:string[])=>a.map(v=>[v,v] as [string,string]);
 return <section className="mah-public-project-results" dir="rtl" id="projects-grid"><header className="mah-public-project-heading"><h1>یک پروژه را انتخاب کن</h1><p>اثر اجتماعی هر پروژه از قبل مشخص، تأییدشده و قابل‌اندازه‌گیری است</p></header><form className="mah-public-project-filters" onSubmit={e=>{e.preventDefault();setApplied({...draft});setPage(1)}}><label className="mah-project-search">جست‌وجوی پروژه، سازمان یا استارتاپ<input type="search" value={draft.search} onChange={e=>update("search",e.target.value)}/></label>
 {select("impactArea","حوزه اثر",same(options("impactArea")))}{select("targetGroup","جامعه هدف",same(options("targetGroup")))}{select("region","منطقه اجرا",same(options("region")))}{select("status","وضعیت پروژه",same(["فعال","خاتمه‌یافته"]))}{select("progress","پیشرفت تأمین مالی",same(["کمتر از ۵۰٪","۵۰٪ تا ۷۵٪","بیش از ۷۵٪"]))}{select("sort","مرتب‌سازی",[["new","جدیدترین"],["old","قدیمی‌ترین"],["high","بیشترین درصد تأمین مالی"],["low","کمترین درصد تأمین مالی"]])}
 <div className="mah-project-filter-actions"><button className="mah-public-project-primary" type="submit">اعمال فیلتر</button><button type="button" onClick={clear}>پاک کردن فیلترها</button></div></form>
 <div className="mah-public-project-chips">{(Object.keys(applied) as (keyof Filters)[]).filter(k=>k!=="sort"&&applied[k]).map(k=><button key={k} type="button" onClick={()=>remove(k)}>{applied[k]} ×</button>)}</div>
 {items?.length?count?<div className={"mah-public-project-grid mah-public-project-directory"+(visible.length<3?" is-sparse":"")}>{visible.map(p=><PublicProjectCard key={p.projectId} project={p}/>)}</div>:<p role="status">پروژه‌ای مطابق فیلترها پیدا نشد.</p>:<CatalogStatus failed={failed} items={items}/>}
 {items!==null&&<div className="mah-public-project-pagination"><span role="status">{count?"نمایش "+numberFa.format(offset+1)+" تا "+numberFa.format(offset+visible.length)+" از "+numberFa.format(count)+" پروژه":"۰ پروژه"}</span><nav dir="ltr" aria-label="صفحات پروژه‌ها"><button type="button" disabled={current===1} onClick={()=>setPage(current-1)}>قبلی</button>{Array.from({length:pages},(_,i)=>i+1).filter(n=>n===1||n===pages||Math.abs(n-current)<=2).map(n=><button type="button" key={n} aria-current={n===current?"page":undefined} onClick={()=>setPage(n)}>{numberFa.format(n)}</button>)}<button type="button" disabled={current===pages} onClick={()=>setPage(current+1)}>بعدی</button></nav></div>}</section>
}

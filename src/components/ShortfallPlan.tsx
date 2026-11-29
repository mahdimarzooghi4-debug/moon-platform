import { useEffect, useState, type FormEvent } from "react";
import { getValidSession } from "../auth/oidc";

type Field = { label: string; value: string | null };
type Section = { title: string; fields: Field[]; rows: { number: number; fields: Field[] }[] };
type View = { projectId: string; closureAuditId: string; revision: number; status: string; budgetRial: string;
  title: string; description: string; plan: { versionId: string; planDigest: string; sections: Section[] };
  rejectionReason?: string; canSubmit: boolean; canReview: boolean };
const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const names: Record<string,string> = { NOT_SUBMITTED:"ثبت نشده", SUBMITTED:"در انتظار آینه", REJECTED:"نیازمند اصلاح", APPROVED:"تأیید شده" };
const budgetLabel = "بودجه کل پروژه (تومان)";
const stepBySection = ["1","2","3","3","3","4"];
const integer = (value:string) => /^\d+$/.test(value);
function exactToman(rial:string) { return integer(rial) && BigInt(rial)%10n===0n ? (BigInt(rial)/10n).toString() : null; }

export function ShortfallPlan({projectId,panel,onComplete}:{projectId:string;panel:"startup"|"aineh";onComplete:()=>void}) {
  const path=panel==="startup" ? `/api/v1/startup-panel/projects/${encodeURIComponent(projectId)}/shortfall-plan`
    : `/api/v1/creative-house/project-followup/${encodeURIComponent(projectId)}/shortfall-plan`;
  const [view,setView]=useState<View>();
  const [sections,setSections]=useState<Section[]>([]);
  const [title,setTitle]=useState("");
  const [description,setDescription]=useState("");
  const [decision,setDecision]=useState("approve");
  const [reason,setReason]=useState("");
  const [confirmed,setConfirmed]=useState(false);
  const [busy,setBusy]=useState(false);
  const [message,setMessage]=useState("");
  useEffect(()=>{
    const controller=new AbortController();
    setView(undefined);setConfirmed(false);
    void (async()=>{
      const session=await getValidSession();if(!session)throw Error("access");
      const response=await fetch(base+path,{cache:"no-store",signal:controller.signal,headers:{Authorization:`Bearer ${session.accessToken}`}});
      if(!response.ok)throw Error("read");
      const data=await response.json() as View;
      if(data.projectId!==projectId||data.plan.sections.length!==6)throw Error("read");
      if(controller.signal.aborted)return;
      setView(data);setTitle(data.title);setDescription(data.description);
      setSections(data.plan.sections.map(section=>({...section,fields:section.fields.map(f=>f.label===budgetLabel&&data.canSubmit
        ? {...f,value:exactToman(data.budgetRial)} : f)})));
    })().catch(()=>{if(!controller.signal.aborted)setMessage("دریافت طرح اصلاحی یا اختیار دسترسی تأیید نشد.");});
    return ()=>controller.abort();
  },[path,projectId]);
  const change=(i:number,row:number|null,j:number,value:string)=>setSections(old=>old.map((section,index)=>index!==i?section:
    row===null?{...section,fields:section.fields.map((f,k)=>k===j?{...f,value}:f)}:
    {...section,rows:section.rows.map((r,k)=>k===row?{...r,fields:r.fields.map((f,n)=>n===j?{...f,value}:f)}:r)}));
  const resize=(i:number,remove?:number)=>setSections(old=>old.map((section,index)=>{
    if(index!==i)return section;
    const rows=remove===undefined?[...section.rows,{number:section.rows.length+1,fields:section.rows[0].fields.map(f=>({...f,value:""}))}]
      :section.rows.filter((_,k)=>k!==remove);
    return {...section,rows:rows.map((r,k)=>({...r,number:k+1}))};
  }));
  async function submit(event:FormEvent<HTMLFormElement>){
    event.preventDefault();if(!view||busy||!confirmed)return;
    setBusy(true);setMessage("");
    try{
      const session=await getValidSession();if(!session)throw Error("access");
      const common={closureAuditId:view.closureAuditId,expectedRevision:view.revision,commandId:crypto.randomUUID()};
      let payload:object;
      if(view.canSubmit){
        if(exactToman(view.budgetRial)===null)throw Error("budget");
        const steps:Record<string,Record<string,string[]>>={"1":{},"2":{},"3":{},"4":{}};
        sections.forEach((section,i)=>{
          const step=steps[stepBySection[i]];
          section.fields.forEach(f=>{step[f.label]=[f.value??""];});
          section.rows.forEach(row=>row.fields.forEach(f=>{(step[f.label]??=[]).push(f.value??"");}));
        });
        steps["3"][budgetLabel]=[exactToman(view.budgetRial)!];
        payload={...common,title,description,proposalData:{planSchemaVersion:1,steps}};
      }else if(view.canReview){
        payload={...common,versionId:view.plan.versionId,planDigest:view.plan.planDigest,approve:decision==="approve",reason:decision==="reject"?reason.trim():null};
      }else return;
      const response=await fetch(base+path+(view.canReview?"/review":""),{method:"POST",cache:"no-store",
        headers:{Authorization:`Bearer ${session.accessToken}`,"Content-Type":"application/json"},body:JSON.stringify(payload)});
      if(!response.ok)throw Error("failed");
      onComplete();
    }catch(error){setMessage(error instanceof Error&&error.message==="budget"?"بودجه ریالی با ساختار فعلی طرح تومانی قابل ثبت نیست؛ نیازمند بررسی است.":"ثبت انجام نشد؛ وضعیت و نسخه طرح را دوباره بررسی کنید.");}
    finally{setBusy(false);}
  }
  if(!view)return <p role="status">{message||"در حال دریافت طرح اصلاحی…"}</p>;
  const edit=view.canSubmit;
  return <section><h3>اصلاح طرح پس از کسری منابع</h3><p>{names[view.status]??"نیازمند بررسی"} · بودجه قطعی (ریال): <bdi>{view.budgetRial}</bdi></p>
    {view.rejectionReason&&<p>دلیل رد: {view.rejectionReason}</p>}
    <form onSubmit={submit}>
      {edit?<><label>عنوان<input required maxLength={200} value={title} onChange={e=>setTitle(e.target.value)}/></label>
        <label>شرح طرح<textarea required maxLength={8000} value={description} onChange={e=>setDescription(e.target.value)}/></label></>:<><h4>{title}</h4><p>{description}</p></>}
      {sections.map((section,i)=><fieldset key={i}><legend>{section.title}</legend>
        {section.fields.map((f,j)=><label key={j}>{f.label}
          {edit?<input value={f.value??""} readOnly={f.label===budgetLabel} onChange={e=>change(i,null,j,e.target.value)}/>:<span> · {f.value??"ثبت نشده"}</span>}</label>)}
        {section.rows.map((row,k)=><fieldset key={k}><legend>ردیف {row.number}</legend>
          {row.fields.map((f,j)=><label key={j}>{f.label}
            {edit?<input value={f.value??""} onChange={e=>change(i,k,j,e.target.value)}/>:<span> · {f.value??"ثبت نشده"}</span>}</label>)}
          {edit&&section.rows.length>1&&<button type="button" onClick={()=>resize(i,k)}>حذف ردیف</button>}
        </fieldset>)}
        {edit&&section.rows.length>0&&<button type="button" onClick={()=>resize(i)}>افزودن ردیف</button>}
      </fieldset>)}
      {view.canReview&&<><label>نتیجه<select value={decision} onChange={e=>{setDecision(e.target.value);setConfirmed(false);}}><option value="approve">تأیید طرح</option><option value="reject">رد طرح</option></select></label>
      {decision==="reject"&&<label>دلیل رد<textarea required maxLength={4000} value={reason} onChange={e=>setReason(e.target.value)}/></label>}</>}
      {(edit||view.canReview)&&<><label><input type="checkbox" required checked={confirmed} onChange={e=>setConfirmed(e.target.checked)}/> تمام اطلاعات و تعهدات طرح را بررسی کردم.</label>
        <button type="submit" disabled={busy||!confirmed||(edit&&exactToman(view.budgetRial)===null)}>{busy?"در حال ثبت…":edit?"ارسال طرح اصلاحی":"ثبت تصمیم آینه"}</button></>}
      {message&&<p role="alert">{message}</p>}
    </form></section>;
}

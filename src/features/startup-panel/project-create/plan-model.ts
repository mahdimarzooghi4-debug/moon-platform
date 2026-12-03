import type {ProjectDraftInput,ProjectVersion} from "../projects/api";
export type Steps=Record<string,Record<string,string[]>>;
export const phaseFields=["عنوان فاز","تاریخ شروع","تاریخ پایان","خروجی قابل تحویل فاز","شاخص فاز","هدف و واحد شاخص فاز","روش سنجش فاز","شواهد و مستندات موردنیاز فاز","بودجه فاز (تومان)","پرداخت فاز (تومان)","زمان و شرایط پرداخت فاز"] as const;
export const phaseLabels: Record<string, string> = {
  "عنوان فاز": "عنوان",
  "تاریخ شروع": "روز شروع از آغاز پروژه",
  "تاریخ پایان": "روز پایان از آغاز پروژه",
  "خروجی قابل تحویل فاز": "خروجی قابل تحویل",
  "شاخص فاز": "شاخص",
  "هدف و واحد شاخص فاز": "هدف و واحد شاخص",
  "روش سنجش فاز": "روش سنجش",
  "شواهد و مستندات موردنیاز فاز": "شواهد و مستندات موردنیاز",
  "بودجه فاز (تومان)": "بودجه (تومان)",
  "پرداخت فاز (تومان)": "مبلغ پرداخت (تومان)",
  "زمان و شرایط پرداخت فاز": "زمان و شرایط پرداخت",
};
export const kpiFields=["عنوان شاخص","مقدار هدف","واحد سنجش","روش سنجش"] as const;
export const costFields=["شرح هزینه","مرحله مرتبط","مبلغ (تومان)"] as const;
export const basicFields=["عنوان پروژه","حوزه اثر اجتماعی","موقعیت / منطقه اجرا","جامعه هدف","مسئله مشخص"] as const;
export function readSteps(version:ProjectVersion):Steps {
 const data=version.proposalData;
 if(!data || (data.planSchemaVersion!==1&&data.planSchemaVersion!==2)||!data.steps||typeof data.steps!=="object"||Array.isArray(data.steps))throw Error("unsupported_plan");
 const result:Steps={};
 for(const [step,group] of Object.entries(data.steps)){
  if(!group||typeof group!=="object"||Array.isArray(group))throw Error("unsupported_plan");
  result[step]=Object.fromEntries(Object.entries(group).map(([field,values])=>{
   if(!Array.isArray(values)||values.some(v=>typeof v!=="string"))throw Error("unsupported_plan");
   return [field,[...values]];
  }));
 }
 return result;
}
export function cell(steps:Steps,step:number,field:string,index=0){return steps[String(step)]?.[field]?.[index]??"";}
export function setCell(steps:Steps,step:number,field:string,index:number,value:string):Steps{
 const key=String(step),group=steps[key]??{},values=[...(group[field]??[])];
 while(values.length<=index)values.push("");
 values[index]=value;
 return {...steps,[key]:{...group,[field]:values}};
}
export function rowCount(steps:Steps,step:number,fields:readonly string[]){
 return Math.max(1,...fields.map(field=>steps[String(step)]?.[field]?.length??0));
}
export function resizeRows(steps:Steps,step:number,fields:readonly string[],remove?:number):Steps{
 const count=rowCount(steps,step,fields);
 const group={...steps[String(step)]};
 if(remove!==undefined&&(!Number.isInteger(remove)||remove<0||remove>=count||count===1))return steps;
 for(const field of fields){
  const values=Array.from({length:count},(_,i)=>cell(steps,step,field,i));
  if(remove===undefined)values.push("");else values.splice(remove,1);
  group[field]=values;
 }
 return {...steps,[String(step)]:group};
}
export function tomanToRial(value:string):number|null{
 const digits=value.replace(/[۰-۹٠-٩]/g,d=>String("۰۱۲۳۴۵۶۷۸۹".includes(d)?"۰۱۲۳۴۵۶۷۸۹".indexOf(d):"٠١٢٣٤٥٦٧٨٩".indexOf(d))).replace(/[,٬\s]/g,"");
 if(!/^\d+$/.test(digits))return null;
 const n=Number(digits)*10;
 return Number.isSafeInteger(n)&&n>=0?n:null;
}
export function makeInput(steps:Steps):ProjectDraftInput{
 const problem=cell(steps,1,"مسئله مشخص").trim(),solution=cell(steps,2,"راهکار اجرایی").trim();
 const target=tomanToRial(cell(steps,3,"بودجه کل پروژه (تومان)"));
 return {title:cell(steps,1,"عنوان پروژه").trim(),description:[problem&&"مسئله: "+problem,solution&&"راهکار: "+solution].filter(Boolean).join("\n\n"),fundingTargetMinor:target&&target>0?target:null,fundingTargetCurrency:target&&target>0?"IRR":null,proposalData:{planSchemaVersion:2,steps}};
}
type FormIssue = { step: number; field: string; row: number; message: string };

export function formIssues(steps: Steps, submit: boolean): FormIssue[] {
 const issues: FormIssue[] = [];
 const issue = (step: number, field: string, message: string, row = 0) => { issues.push({ step, field, row, message }); };
 const input = makeInput(steps);
 const budgetField = "بودجه کل پروژه (تومان)";
 if (!input.title || input.title.length > 200)
  issue(1, "عنوان پروژه", "عنوان پروژه را وارد کنید (حداکثر ۲۰۰ نویسه).");
 if ((!submit && !input.description) || input.description.length > 8000)
  issue(1, "مسئله مشخص", "شرح مسئله یا راهکار را وارد کنید (حداکثر ۸۰۰۰ نویسه برای شرح کامل).");
 if (!submit) {
  if (cell(steps, 3, budgetField).trim() && input.fundingTargetMinor === null)
   issue(3, budgetField, "بودجه کل باید عدد صحیح مثبت و در محدوده مجاز باشد.");
  return issues;
 }
 for (const field of ["مسئله مشخص", "جامعه هدف"]) {
  if (!cell(steps, 1, field).trim()) issue(1, field, `«${field}» را تکمیل کنید.`);
 }
 if (!cell(steps, 2, "راهکار اجرایی").trim())
  issue(2, "راهکار اجرایی", "راهکار اجرایی را تکمیل کنید.");
 for (let row = 0; row < rowCount(steps, 2, phaseFields); row++) {
  for (const field of phaseFields) {
   const value = cell(steps, 2, field, row);
   const name = `مرحله ${(row + 1).toLocaleString("fa-IR-u-nu-arabext")}، ${phaseLabels[field]}`;
   if (!value.trim()) issue(2, field, `«${name}» را تکمیل کنید.`, row);
   else if (field.includes("تومان") && tomanToRial(value) === null)
    issue(2, field, `مبلغ «${name}» باید عدد صحیح و در محدوده مجاز باشد.`, row);
  }
 }
 if (input.fundingTargetMinor === null)
  issue(3, budgetField, "بودجه کل را به صورت عدد صحیح مثبت وارد کنید.");
 const advanceField = "شرایط پیش‌پرداخت پروژه";
 if (!cell(steps, 3, advanceField).trim())
  issue(3, advanceField, "شرایط پیش‌پرداخت را بنویسید. اگر پیش‌پرداخت ندارید، بنویسید «بدون پیش‌پرداخت».");
 return issues;
}

export function submissionError(steps: Steps) {
 return formIssues(steps, true)[0]?.message ?? null;
}

export function publicPreview(steps:Steps){
 const input=makeInput(steps);
 return {title:input.title,description:input.description,impactArea:cell(steps,1,"حوزه اثر اجتماعی").trim(),region:cell(steps,1,"موقعیت / منطقه اجرا").trim(),targetGroup:cell(steps,1,"جامعه هدف").trim(),targetMinor:input.fundingTargetMinor,currency:input.fundingTargetCurrency};
}

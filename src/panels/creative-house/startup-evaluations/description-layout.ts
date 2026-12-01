// Display-only interpretation of the existing labelled multiline registration description.
// Unknown/legacy text remains visible. Repeated labels are not discarded.
const sections = [
  { title:"مشخصات استارتاپ", labels:["نام انگلیسی","شعار کوتاه","سال شروع فعالیت","وضعیت حقوقی","مرحله رشد","حوزه فعالیت","سمت نماینده","استان","شهر","شبکه اجتماعی","وب‌سایت"] },
  { title:"وضعیت کسب‌وکار", labels:["مشتریان هدف","وضعیت فعلی محصول","مدل درآمدی","محدوده جغرافیایی"] },
  { title:"مسئله و اثرگذاری اجتماعی", labels:["مسئله اصلی","حوزه اثر اجتماعی","تجربه قبلی طرح‌های اثرگذار"] },
];
type Field={label:string;value:string;wide:boolean};
export function splitStartupDescription(description:string|null|undefined){
  const groups=sections.map(section=>({title:section.title,fields:[] as Field[]}));
  const narrative:string[]=[];
  let current:Field|undefined;
  for(const line of (description??"").split(/\r?\n/)){
    const match=/^([^:：]+)[:：][ \t]*(.*)$/.exec(line);
    const label=match?.[1].trim();
    const groupIndex=label===undefined?-1:sections.findIndex(section=>section.labels.includes(label));
    if(match&&label&&groupIndex>=0){
      current={label,value:match[2],wide:label==="مسئله اصلی"||label==="تجربه قبلی طرح‌های اثرگذار"||label==="مدل درآمدی"};
      groups[groupIndex].fields.push(current);
    }else if(current){
      current.value+="\n"+line;
    }else narrative.push(line);
  }
  return {narrative:narrative.join("\n").trim(),groups:groups.filter(group=>group.fields.length>0)};
}

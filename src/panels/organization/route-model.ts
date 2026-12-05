export const sections = [
  ["", "داشبورد"],
  ["projects", "پروژه‌ها"],
  ["release-requests", "درخواست آزادسازی"],
  ["transactions", "سوابق دریافت و پرداخت"],
  ["certificates", "گواهی مالیاتی"],
  ["reports", "گزارش‌ها"],
  ["settings", "تنظیمات"],
] as const;

export function organizationSection(value:string|undefined){
 const requested=value??"";
 const key=requested==="payouts"?"release-requests"
   :requested==="receipts"?"transactions"
   :requested==="profile"||requested==="access"?"settings"
   :requested;
 return sections.some(([id])=>id===key)?key:key==="retired-fund"?"retired-fund":"unavailable";
}
export function sectionTitle(key:string){
 return sections.find(([id])=>id===key)?.[1]??(key==="retired-fund"?"مسیر قدیمی صندوق":"مسیر ناموجود");
}

export const sections=[
 ["","داشبورد"],
 ["projects","پروژه‌های منتسب"],
 ["receipts","دریافت‌های مالی"],
 ["payouts","پرداخت به استارتاپ‌ها"],
 ["transactions","سوابق دریافت و پرداخت"],
 ["certificates","گواهی‌های رسمی"],
 ["reports","گزارش‌ها"],
 ["stopped","پروژه‌های متوقف‌شده"],
 ["profile","هویت سازمان"],
 ["access","اختیارات کاربران"],
] as const;
export function organizationSection(value:string|undefined){
 const key=value??"";
 return sections.some(([id])=>id===key)?key:key==="retired-fund"?"retired-fund":"unavailable";
}
export function sectionTitle(key:string){
 return sections.find(([id])=>id===key)?.[1]??(key==="retired-fund"?"مسیر قدیمی صندوق":"مسیر ناموجود");
}

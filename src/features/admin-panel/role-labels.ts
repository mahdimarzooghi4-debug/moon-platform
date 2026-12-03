export const adminRoleOptions = [
  ["system_admin", "مدیر ماه"],
  ["creative_house_manager", "مدیر خانه خلاق"],
  ["organization_manager", "مدیر سازمان"],
  ["company", "نماینده شرکت"],
  ["startup", "نماینده استارتاپ"],
  ["moon_internal_user", "کاربر داخلی ماه"],
  ["creative_house_user", "کاربر داخلی خانه خلاق"],
  ["organization_user", "کاربر داخلی سازمان"],
] as const;

export function adminRoleLabel(code: string, name: string): string {
  switch (code) {
    case "product_owner":
    case "evaluator":
      return "دسترسی قبلی خانه خلاق";
    case "supervisor":
      return "دسترسی پنل سازمان";
    default:
      return adminRoleOptions.find(([roleCode]) => roleCode === code)?.[1] ?? name;
  }
}

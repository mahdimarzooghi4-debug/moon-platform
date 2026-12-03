export function adminRoleLabel(code: string, name: string): string {
  switch (code) {
    case "product_owner":
    case "evaluator":
      return "دسترسی قبلی خانه خلاق";
    case "supervisor":
      return "دسترسی پنل سازمان";
    default:
      return name;
  }
}

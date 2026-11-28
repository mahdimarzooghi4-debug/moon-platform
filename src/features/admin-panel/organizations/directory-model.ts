import type { AdminOrganization } from "../api";
export type DirectoryKind = "companies" | "startups" | "organizations";
export const directoryLabels: Record<DirectoryKind,string> = {
  companies: "شرکت‌ها", startups: "استارتاپ‌ها", organizations: "سازمان‌ها",
};
export function directoryKind(type: string): DirectoryKind | null {
  if (type === "company") return "companies";
  if (type === "startup") return "startups";
  if (type === "supervisor" || type === "emdad") return "organizations";
  return null;
}
export function statusLabel(status: string): string {
  switch (status) {
    case "active": return "فعال";
    case "inactive": return "غیرفعال";
    case "pending_activation": return "در انتظار فعال‌سازی";
    default: return status;
  }
}
export function filterDirectory(items: AdminOrganization[], kind: DirectoryKind, query: string, status: string) {
  const term = query.trim().toLocaleLowerCase("fa");
  return items.filter(item => directoryKind(item.type) === kind
    && (!status || item.status === status)
    && (!term || item.name.toLocaleLowerCase("fa").includes(term) || item.organizationId.toLowerCase().includes(term)));
}

import type { CurrentIdentity } from "../../../auth/api";
import type { StartupProject } from "./api";

export function requireStartupContext(identity: CurrentIdentity) {
  const eligible = identity.memberships.filter(m => m.organizationType === "startup" && m.roleCode === "startup");
  if (!identity.isActive || eligible.length !== 1) throw new Error("startup_context_missing_or_ambiguous");
  return eligible[0];
}
export function requireOwnedProjects(items: StartupProject[], organizationId: string) {
  if (items.some(p => p.organizationId !== organizationId)) throw new Error("unexpected_project_scope");
  return items;
}
export function filterProjects(items: StartupProject[], query: string, status: string) {
  const term = query.trim().toLocaleLowerCase("fa");
  return items.filter(p => {
    const version=p.versions.find(v => v.versionNumber === p.currentVersionNumber);
    return (!status || p.status === status) && (!term || Boolean(version?.title.toLocaleLowerCase("fa").includes(term)) || p.projectId.toLowerCase().includes(term));
  });
}
export function storedFundingTarget(minor: number | null | undefined, currency: string | null | undefined) {
  if (minor == null || !Number.isSafeInteger(minor) || minor <= 0 || !currency) return "ناموجود";
  const fa=new Intl.NumberFormat("fa-IR");
  // Existing startup form persists IRR by multiplying entered toman by ten.
  if (currency === "IRR") return fa.format(minor) + " ریال";
  return fa.format(minor) + " " + currency + " (واحد ثبت‌شده)";
}
export function proposalValues(value: unknown, step: number, field: string): string[] {
  if (!value || typeof value !== "object" || Array.isArray(value)) return [];
  const steps=(value as {steps?:unknown}).steps;
  if (!steps || typeof steps !== "object" || Array.isArray(steps)) return [];
  const group=(steps as Record<string,unknown>)[String(step)];
  if (!group || typeof group !== "object" || Array.isArray(group)) return [];
  const data=(group as Record<string,unknown>)[field];
  if (!Array.isArray(data)) return [];
  return data.map(item=>typeof item==="string"?item:"");
}

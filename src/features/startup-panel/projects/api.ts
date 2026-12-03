import { getCurrentIdentity } from "../../../auth/api";
import { getValidSession } from "../../../auth/oidc";
import { apiRequest } from "../../../lib/api/client";
import { requireStartupContext } from "./read-model";

export type ProjectProposalData = Record<string, unknown>;

export type ProjectVersion = {
  versionId: string;
  versionNumber: number;
  title: string;
  description: string;
  proposalData?: ProjectProposalData | null;
  fundingTargetMinor?: number | null;
  fundingTargetCurrency?: string | null;
  coverImageDigest?: string | null;
  privateDocumentDigest?: string | null;
  isLocked: boolean;
  createdAtUtc: string;
};

export type StartupProject = {
  projectId: string;
  organizationId: string;
  status: "draft" | "submitted" | "approved" | "rejected" | "published" | string;
  currentVersionNumber: number;
  createdAtUtc: string;
  submittedAtUtc?: string | null;
  versions: ProjectVersion[];
};

export type ProjectCoverChange = { contentType: string; dataBase64: string } | { remove: true };

export type ProjectDraftInput = {
  cover?: ProjectCoverChange;
  privateDocument?: { dataBase64: string } | { remove: true };
  title: string;
  description: string;
  fundingTargetMinor: number | null;
  fundingTargetCurrency: "IRR" | null;
  proposalData: ProjectProposalData;
};

export async function getStartupOrganizationId() {
  const session = await getValidSession();
  if (!session) throw new Error("missing_session");

  const identity = await getCurrentIdentity(session);
  const membership = requireStartupContext(identity);
  return { organizationId: membership.organizationId, organizationName: membership.organizationName, accessToken: session.accessToken };
}

export function listStartupProjects(organizationId: string, accessToken: string) {
  return apiRequest<StartupProject[]>(`/api/v1/projects/organization/${encodeURIComponent(organizationId)}`, {
    accessToken, cache: "no-store",
  });
}

export function getStartupProject(projectId: string, accessToken: string) {
  return apiRequest<StartupProject>(`/api/v1/projects/${encodeURIComponent(projectId)}`, { accessToken, cache: "no-store" });
}

export function createStartupProject(organizationId: string, input: ProjectDraftInput, accessToken: string) {
  return apiRequest<StartupProject>("/api/v1/projects", {
    method: "POST",
    accessToken,
    timeoutMs: 60_000,
    body: { organizationId, ...input },
  });
}

export function saveStartupProjectVersion(projectId: string, input: ProjectDraftInput, accessToken: string, expectedVersionId: string) {
  return apiRequest<StartupProject>(`/api/v1/projects/${encodeURIComponent(projectId)}/versions`, {
    method: "POST",
    accessToken,
    timeoutMs: 60_000,
    body: { ...input, expectedVersionId },
  });
}

export function submitStartupProject(projectId: string, expectedVersionId: string, accessToken: string) {
  return apiRequest<StartupProject>(`/api/v1/projects/${encodeURIComponent(projectId)}/submit`, {
    method: "POST",
    accessToken,
    body: { expectedVersionId },
  });
}

export function currentProjectVersion(project: StartupProject) {
  const current = project.versions.find((version) => version.versionNumber === project.currentVersionNumber);
  return current ?? null;
}

export function formatProjectStatus(status: StartupProject["status"]) {
  const labels: Record<string, string> = {
    draft: "پیش‌نویس",
    submitted: "در انتظار ارزیابی",
    approved: "تأییدشده",
    rejected: "رد شده",
    published: "منتشرشده",
    started: "در حال اجرا",
    stopped: "متوقف‌شده",
    operationally_closed: "پایان اجرا",
  };
  return labels[status] ?? "وضعیت ناشناخته";
}

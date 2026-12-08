import { getValidSession } from "../../auth/oidc";

const env = import.meta.env as Record<string, string | undefined>;
const apiBaseUrl = (env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");

export type AdminOrganizationProfile = {
  organizationId: string;
  name: string;
  manager: string;
  mobile: string;
  activityArea: string;
  updatedAtUtc: string;
};

export type AdminManagedProject = {
  id: string;
  name: string;
  province: string;
  track: string;
  fundingPercent: number;
  fundingTarget: string;
  status: "فعال" | "متوقف" | "در انتظار گزارش";
  stage: string;
  updatedAtUtc: string;
};

export type AdminManagedNews = {
  id: string;
  title: string;
  summary: string;
  body?: string | null;
  status: "published" | "draft";
  updatedAtUtc: string;
};

export type AdminNewsImageMeta = {
  newsId: string;
  fileName: string;
  contentType: string;
  size: number;
  updatedAtUtc: string;
};

export type AdminHeroVideoMeta = {
  fileName: string;
  contentType: string;
  size: number;
  updatedAtUtc: string;
};

export type AdminTrustedCompany = {
  id: number;
  name: string;
  sortOrder: number;
  isPublished: boolean;
  hasLogo: boolean;
  updatedAtUtc: string;
};

export type PublicTrustedCompany = Pick<AdminTrustedCompany, "id" | "name" | "sortOrder" | "hasLogo">;

async function authorizedRequest<T>(path: string, init?: RequestInit): Promise<T> {
  const session = await getValidSession();
  if (!session) throw new Error("missing_session");

  const isFormData = init?.body instanceof FormData;
  const response = await fetch(`${apiBaseUrl}${path}`, {
    ...init,
    headers: {
      Accept: "application/json",
      Authorization: `Bearer ${session.accessToken}`,
      ...(!isFormData && init?.body ? { "Content-Type": "application/json" } : {}),
      ...(init?.headers ?? {}),
    },
  });

  if (!response.ok) {
    let message = `admin_management_api_${response.status}`;
    try {
      const body = (await response.json()) as { code?: string; message?: string };
      message = body.code ?? body.message ?? message;
    } catch {
      // Keep stable fallback message.
    }
    throw new Error(message);
  }

  if (response.status === 204) return null as T;
  return (await response.json()) as T;
}

async function authorizedBlobRequest(path: string): Promise<Blob | null> {
  const session = await getValidSession();
  if (!session) throw new Error("missing_session");

  const response = await fetch(`${apiBaseUrl}${path}`, {
    headers: {
      Accept: "image/*",
      Authorization: `Bearer ${session.accessToken}`,
    },
  });
  if (response.status === 404 || response.status === 204) return null;
  if (!response.ok) throw new Error(`admin_management_blob_${response.status}`);
  return response.blob();
}

export function listAdminOrganizationProfiles() {
  return authorizedRequest<AdminOrganizationProfile[]>("/api/v1/admin/management/organization-profiles");
}

export function getAdminOrganizationProfile(organizationId: string) {
  return authorizedRequest<AdminOrganizationProfile>(`/api/v1/admin/management/organization-profiles/${encodeURIComponent(organizationId)}`);
}

export function saveAdminOrganizationProfile(
  organizationId: string,
  input: Pick<AdminOrganizationProfile, "name" | "manager" | "mobile" | "activityArea">,
) {
  return authorizedRequest<AdminOrganizationProfile>(`/api/v1/admin/management/organization-profiles/${encodeURIComponent(organizationId)}`, {
    method: "PUT",
    body: JSON.stringify(input),
  });
}

export function listAdminManagedProjects() {
  return authorizedRequest<AdminManagedProject[]>("/api/v1/admin/management/projects");
}

export function getAdminManagedProject(id: string) {
  return authorizedRequest<AdminManagedProject>(`/api/v1/admin/management/projects/${encodeURIComponent(id)}`);
}

export function saveAdminManagedProject(
  id: string,
  input: Omit<AdminManagedProject, "id" | "updatedAtUtc">,
) {
  return authorizedRequest<AdminManagedProject>(`/api/v1/admin/management/projects/${encodeURIComponent(id)}`, {
    method: "PUT",
    body: JSON.stringify(input),
  });
}

export function listAdminManagedNews() {
  return authorizedRequest<AdminManagedNews[]>("/api/v1/admin/management/content/news");
}

export function saveAdminManagedNews(input: Omit<AdminManagedNews, "updatedAtUtc">) {
  return authorizedRequest<AdminManagedNews>("/api/v1/admin/management/content/news", {
    method: "PUT",
    body: JSON.stringify(input),
  });
}

export function deleteAdminManagedNews(id: string) {
  return authorizedRequest<void>(`/api/v1/admin/management/content/news/${encodeURIComponent(id)}`, { method: "DELETE" });
}

export function loadAdminNewsImage(id: string) {
  return authorizedBlobRequest(`/api/v1/admin/management/content/news/${encodeURIComponent(id)}/image`);
}

export function saveAdminNewsImage(id: string, file: File) {
  const body = new FormData();
  body.append("file", file, file.name);
  return authorizedRequest<AdminNewsImageMeta>(`/api/v1/admin/management/content/news/${encodeURIComponent(id)}/image`, {
    method: "PUT",
    body,
  });
}

export function deleteAdminNewsImage(id: string) {
  return authorizedRequest<void>(`/api/v1/admin/management/content/news/${encodeURIComponent(id)}/image`, { method: "DELETE" });
}

export function publicNewsImageUrl(id: string) {
  return `${apiBaseUrl}/api/v1/public/content/news/${encodeURIComponent(id)}/image`;
}

export async function loadPublicNewsImage(id: string): Promise<Blob | null> {
  const response = await fetch(publicNewsImageUrl(id), { headers: { Accept: "image/*" } });
  if (response.status === 404 || response.status === 204) return null;
  if (!response.ok) throw new Error(`public_news_image_${response.status}`);
  return response.blob();
}

export function getAdminHeroVideoMeta() {
  return authorizedRequest<AdminHeroVideoMeta | null>("/api/v1/admin/management/content/hero/meta");
}

export function saveAdminHeroVideo(file: File) {
  const body = new FormData();
  body.append("file", file, file.name);
  return authorizedRequest<AdminHeroVideoMeta>("/api/v1/admin/management/content/hero", { method: "PUT", body });
}

export function deleteAdminHeroVideo() {
  return authorizedRequest<void>("/api/v1/admin/management/content/hero", { method: "DELETE" });
}

export function listAdminTrustedCompanies() {
  return authorizedRequest<AdminTrustedCompany[]>("/api/v1/admin/management/content/trusted-companies");
}

export function saveAdminTrustedCompany(
  id: number | null,
  input: Pick<AdminTrustedCompany, "name" | "sortOrder" | "isPublished">,
) {
  return authorizedRequest<AdminTrustedCompany>(
    id === null ? "/api/v1/admin/management/content/trusted-companies" : `/api/v1/admin/management/content/trusted-companies/${id}`,
    { method: id === null ? "POST" : "PUT", body: JSON.stringify(input) },
  );
}

export function deleteAdminTrustedCompany(id: number) {
  return authorizedRequest<void>(`/api/v1/admin/management/content/trusted-companies/${id}`, { method: "DELETE" });
}

export function saveAdminTrustedCompanyLogo(id: number, file: File) {
  const body = new FormData();
  body.append("file", file, file.name);
  return authorizedRequest<{ companyId: number; fileName: string; contentType: string; size: number; updatedAtUtc: string }>(
    `/api/v1/admin/management/content/trusted-companies/${id}/logo`, { method: "PUT", body },
  );
}

export function loadAdminTrustedCompanyLogo(id: number) {
  return authorizedBlobRequest(`/api/v1/admin/management/content/trusted-companies/${id}/logo`);
}

export function deleteAdminTrustedCompanyLogo(id: number) {
  return authorizedRequest<void>(`/api/v1/admin/management/content/trusted-companies/${id}/logo`, { method: "DELETE" });
}

export async function listPublicTrustedCompanies(): Promise<PublicTrustedCompany[]> {
  const response = await fetch(`${apiBaseUrl}/api/v1/public/content/trusted-companies`, { headers: { Accept: "application/json" } });
  if (!response.ok) throw new Error(`public_trusted_companies_${response.status}`);
  return response.json() as Promise<PublicTrustedCompany[]>;
}

export function publicTrustedCompanyLogoUrl(id: number) {
  return `${apiBaseUrl}/api/v1/public/content/trusted-companies/${id}/logo`;
}

export async function getPublicHeroVideoMeta(signal?: AbortSignal): Promise<AdminHeroVideoMeta | null> {
  const response = await fetch(`${apiBaseUrl}/api/v1/public/content/hero/meta`, {
    signal, cache: "no-store", headers: { Accept: "application/json" },
  });
  if (response.status === 204 || response.status === 404) return null;
  if (!response.ok) throw new Error(`public_hero_meta_${response.status}`);
  const item = await response.json() as AdminHeroVideoMeta | null;
  return item && item.size > 0 && item.contentType.startsWith("video/") ? item : null;
}

export function publicHeroVideoUrl(updatedAtUtc?: string) {
  return `${apiBaseUrl}/api/v1/public/content/hero${updatedAtUtc ? "?v="+encodeURIComponent(updatedAtUtc) : ""}`;
}

export async function loadPublicHeroVideo(): Promise<Blob | null> {
  const response = await fetch(`${apiBaseUrl}/api/v1/public/content/hero`, { headers: { Accept: "video/*" } });
  if (response.status === 404 || response.status === 204) return null;
  if (!response.ok) throw new Error(`public_hero_${response.status}`);
  return response.blob();
}

export async function listPublicNews(): Promise<AdminManagedNews[]> {
  const response = await fetch(`${apiBaseUrl}/api/v1/public/content/news`, { headers: { Accept: "application/json" } });
  if (!response.ok) throw new Error(`public_news_${response.status}`);
  return response.json() as Promise<AdminManagedNews[]>;
}

export type AdminUserProvisioningResult = {
  requestId: string;
  status: "active" | "pending";
  userId?: string;
};

export function provisionAdminUser(input: {
  requestId: string;
  organizationId: string;
  roleCode: string;
  mobile: string;
  displayName: string;
  email: string;
  confirmAccess: boolean;
}) {
  return authorizedRequest<AdminUserProvisioningResult>("/api/v1/admin/management/users", {
    method: "POST",
    body: JSON.stringify(input),
  });
}

export function registerReceivingOrganization(name: string) {
  return authorizedRequest<{ organizationId: string }>("/api/v1/admin/management/receiving-organizations", {
    method: "POST",
    body: JSON.stringify({ name, type: "supervisor" }),
  });
}


export type AdminFooterContactSettings = {
  phone: string | null;
  email: string | null;
  address: string | null;
  instagramUrl: string | null;
  linkedInUrl: string | null;
  telegramUrl: string | null;
  baleUrl: string | null;
  revision: number;
  updatedAtUtc: string;
};

export function getAdminFooterContactSettings() {
  return authorizedRequest<AdminFooterContactSettings>("/api/v1/admin/settings/footer-contact", { cache: "no-store" });
}

export function saveAdminFooterContactSettings(
  input: Omit<AdminFooterContactSettings, "updatedAtUtc">,
) {
  return authorizedRequest<AdminFooterContactSettings>("/api/v1/admin/settings/footer-contact", {
    method: "PUT",
    body: JSON.stringify(input),
  });
}

export async function getPublicFooterContactSettings(signal?: AbortSignal): Promise<AdminFooterContactSettings> {
  const response = await fetch(`${apiBaseUrl}/api/v1/public/footer-contact`, {
    signal, cache: "no-store", headers: { Accept: "application/json" },
  });
  if (!response.ok) throw new Error(`public_footer_contact_${response.status}`);
  return response.json() as Promise<AdminFooterContactSettings>;
}

export type NewsGalleryEntry = {slot:number;fileName:string};
const adminGalleryPath = (id:string) => `/api/v1/admin/management/content/news/${encodeURIComponent(id)}/gallery`;
const publicGalleryPath = (id:string) => `${apiBaseUrl}/api/v1/public/content/news/${encodeURIComponent(id)}/gallery`;
export const listAdminNewsGallery = (id:string) => authorizedRequest<NewsGalleryEntry[]>(adminGalleryPath(id),{cache:"no-store"});
export const loadAdminNewsGalleryImage = (id:string,slot:number) => authorizedBlobRequest(adminGalleryPath(id)+"/"+slot);
export function saveAdminNewsGalleryImage(id:string,slot:number,file:File){
  const body=new FormData();body.append("file",file,file.name);
  return authorizedRequest<NewsGalleryEntry>(adminGalleryPath(id)+"/"+slot,{method:"PUT",body});
}
export const deleteAdminNewsGalleryImage = (id:string,slot:number) => authorizedRequest<void>(adminGalleryPath(id)+"/"+slot,{method:"DELETE"});
export async function listPublicNewsGallery(id:string,signal?:AbortSignal):Promise<{slot:number}[]>{
  const response=await fetch(publicGalleryPath(id),{signal,cache:"no-store",headers:{Accept:"application/json"}});
  if(!response.ok)throw new Error("public_news_gallery_"+response.status);
  return response.json();
}
export const publicNewsGalleryImageUrl=(id:string,slot:number)=>publicGalleryPath(id)+"/"+slot;

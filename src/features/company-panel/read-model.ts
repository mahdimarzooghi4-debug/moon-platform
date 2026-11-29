import type { CurrentIdentity } from "../../auth/api";
export type Project={projectId:string;title:string;description:string;startup:string;impactArea:string|null;region:string|null;targetGroup:string|null;publishedAtUtc:string;fundingCurrency:string|null;targetMinor:string|null};
export function requireCompanyContext(identity:CurrentIdentity){
 const memberships=identity.memberships.filter(m=>m.organizationType==="company"&&m.roleCode==="company");
 if(!identity.isActive||memberships.length!==1)throw new Error("company_context_missing_or_ambiguous");
 return memberships[0];
}
export function selectPublicProject(p:Project):Project{
 return {projectId:p.projectId,title:p.title,description:p.description,startup:p.startup,impactArea:p.impactArea,region:p.region,targetGroup:p.targetGroup,publishedAtUtc:p.publishedAtUtc,fundingCurrency:p.fundingCurrency,targetMinor:p.targetMinor};
}
export function fundingTarget(p:Project){
 if(!p.targetMinor||!p.fundingCurrency||!/^\d+$/.test(p.targetMinor))return "ناموجود";
 return new Intl.NumberFormat("fa-IR").format(BigInt(p.targetMinor))+" "+(p.fundingCurrency==="IRR"?"ریال":p.fundingCurrency+" (واحد ثبت‌شده)");
}
export function workspaceMode(path:string,projectId?:string){
 const root="/panel/company";
 if(path===root)return "dashboard";
 if(path===root+"/projects")return "catalog";
 if(projectId&&path===root+"/projects/"+projectId)return "project";
 if(path===root+"/account")return "account";
 if(path===root+"/participations")return "participations";
 if(/^\/panel\/company\/participations\/[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/.test(path))return "receipt-detail";
 return "unavailable";
}

import type { CurrentIdentity } from "../../auth/api";
import type { PublicProject } from "../projects/public-api";
export type Project=PublicProject;
export function requireCompanyContext(identity:CurrentIdentity){
 const memberships=identity.memberships.filter(m=>m.organizationType==="company"&&m.roleCode==="company");
 if(!identity.isActive||memberships.length!==1)throw new Error("company_context_missing_or_ambiguous");
 return memberships[0];
}
export function selectPublicProject(p:Project):Project{
 // Explicitly allowlist the published project card fields; no legacy commitments or payment state.
 return {projectId:p.projectId,title:p.title,description:p.description,startup:p.startup,impactArea:p.impactArea,region:p.region,targetGroup:p.targetGroup,publishedAtUtc:p.publishedAtUtc,fundingCurrency:p.fundingCurrency,targetMinor:p.targetMinor,receivingOrganization:p.receivingOrganization??null,raisedMinor:p.raisedMinor??null,fundingPercent:p.fundingPercent??null,hasCoverImage:p.hasCoverImage===true,isClosed:p.isClosed!==false,metrics:p.metrics??null};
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
 if(path===root+"/reports")return "reports";
 if(/^\/panel\/company\/participations\/[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/.test(path))return "receipt-detail";
 return "unavailable";
}

export function countAvailableCertificates(rows:unknown):number {
 if(!Array.isArray(rows))throw Error("invalid_certificates");
 const ids=new Set<string>();let count=0;
 for(const row of rows){
  if(!row||typeof row.receiptId!=="string"||!row.receiptId||ids.has(row.receiptId)||typeof row.receiptUnderCorrection!=="boolean")throw Error("invalid_certificates");
  ids.add(row.receiptId);
  const hasDate=row.issuedAtUtc!=null,hasLetter=row.letterNumber!=null;
  if(hasDate!==hasLetter||hasDate&&(typeof row.issuedAtUtc!=="string"||!Number.isFinite(Date.parse(row.issuedAtUtc))||typeof row.letterNumber!=="string"||!row.letterNumber.trim()))throw Error("invalid_certificates");
  if(hasDate&&!row.receiptUnderCorrection)count++;
 }
 return count;
}

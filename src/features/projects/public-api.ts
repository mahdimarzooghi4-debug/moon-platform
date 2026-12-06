export type PublicProjectMetric={label:string;value:string};
export type PublicProject={projectId:string;title:string;description:string;startup:string;receivingOrganization:string|null;impactArea:string|null;region:string|null;targetGroup:string|null;publishedAtUtc:string;isClosed:boolean;fundingCurrency:string|null;targetMinor:string|null;raisedMinor:string|null;fundingPercent:number|null;hasCoverImage:boolean;metrics?:PublicProjectMetric[]|null};
const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
export function publicCoverUrl(id:string){return base+"/api/v1/public/projects/"+encodeURIComponent(id)+"/cover"}
export async function fetchPublicProjects(signal?:AbortSignal){const r=await fetch(base+"/api/v1/public/projects",{signal,headers:{Accept:"application/json"}});if(!r.ok)throw new Error("project_list_"+r.status);return await r.json() as PublicProject[]}
export async function fetchPublicProject(id:string,signal?:AbortSignal){const r=await fetch(base+"/api/v1/public/projects/"+encodeURIComponent(id),{signal,headers:{Accept:"application/json"}});if(r.status===404)return null;if(!r.ok)throw new Error("project_detail_"+r.status);return await r.json() as PublicProject}
export const numberFa=new Intl.NumberFormat("fa-IR",{maximumFractionDigits:1});
export function toPersianDigits(value:string){return value.replace(/[0-9]/g,d=>"۰۱۲۳۴۵۶۷۸۹"[Number(d)])}
export function formatMoney(value:string|null,currency:string|null){if(value===null||!currency)return "—";if(!/^\d+(?:\.0+)?$/.test(value))return "—";const amount=BigInt(value.split(".")[0]);const fmt=new Intl.NumberFormat("fa-IR");if(currency==="IRR"){const tail=amount%10n;return fmt.format(amount/10n)+(tail?"٫"+fmt.format(tail):"")+" تومان"}return fmt.format(amount)+" "+currency}

export type PublicApprovedReport={reportId:string;stage:number|null;text:string;publishedAtUtc:string};
export async function fetchApprovedReports(id:string,signal?:AbortSignal){const r=await fetch(base+"/api/v1/public/projects/"+encodeURIComponent(id)+"/approved-reports",{signal,cache:"no-store",headers:{Accept:"application/json"}});if(!r.ok)throw new Error("approved_reports_"+r.status);return await r.json() as PublicApprovedReport[]}

export type PublicLinkedReport={projectId:string;projectTitle:string;report:PublicApprovedReport};
export async function fetchLinkedReport(code:string,signal?:AbortSignal):Promise<PublicLinkedReport|null>{if(!/^[0-9a-f]{32}$/i.test(code))return null;const r=await fetch(base+"/api/v1/public/reports/"+encodeURIComponent(code),{signal,cache:"no-store",headers:{Accept:"application/json"}});if(r.status===404)return null;if(!r.ok)throw new Error("linked_report_"+r.status);return await r.json() as PublicLinkedReport}

export type PublicContributionOptions={projectId:string;status:string;minimumRial:string;incrementRial:string;targetRial:string|null;recordedRemainingRial:string|null;canInitiate:boolean};
export async function fetchContributionOptions(id:string,signal?:AbortSignal):Promise<PublicContributionOptions|null>{const r=await fetch(base+"/api/v1/public/projects/"+encodeURIComponent(id)+"/contribution-options",{signal,cache:"no-store",headers:{Accept:"application/json"}});if(r.status===404)return null;if(!r.ok)throw new Error("contribution_options_"+r.status);const data=await r.json() as PublicContributionOptions;if(data.projectId.toLowerCase()!==id.toLowerCase())throw new Error("contribution_project_mismatch");return data}

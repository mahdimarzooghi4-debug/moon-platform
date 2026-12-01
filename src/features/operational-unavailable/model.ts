export function operationalArea(path:string){
 if(path==="/panel/fund-manager"||path.startsWith("/panel/fund-manager/"))return "retired-fund";
 if(path.startsWith("/panel/admin/funding"))return "admin-funding";
 if(path.startsWith("/panel/admin/revenues"))return "admin-revenues";
 if(path==="/panel/admin/fund")return "admin-fund";
 if(path==="/panel/admin/reports/individual-participations")return "admin-individual-participations";
 if(path.startsWith("/panel/admin/reports"))return "admin-reports";
 if(path==="/panel/startup/financing-fee")return "startup-fee";
 if(path.startsWith("/panel/startup/reports"))return "startup-reports";
 if(path.startsWith("/panel/startup/"))return "startup-stages";
 if(path.startsWith("/panel/creative-house/milestone-evaluations"))return "aineh-stages";
 if(path.startsWith("/panel/creative-house/evaluation-history"))return "aineh-history";
 if(path.startsWith("/panel/creative-house/"))return "aineh-reports";
 return "unknown";
}

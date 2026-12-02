import {useEffect,useState} from "react";
import {getValidSession} from "../auth/oidc";
import "./verified-project-cover.css";

const base=(import.meta.env.VITE_API_BASE_URL??"").replace(/\/$/,"");
type Props={projectId:string;versionId:string;digest:string;panel:"startup"|"aineh"};

export function VerifiedProjectCover({projectId,versionId,digest,panel}:Props){
 const [src,setSrc]=useState<string>(),[failed,setFailed]=useState(false);
 useEffect(()=>{
  const controller=new AbortController();let objectUrl:string|undefined;
  setSrc(undefined);setFailed(false);
  void(async()=>{
   if(!/^[a-f0-9]{64}$/.test(digest))throw new Error("invalid_digest");
   const session=await getValidSession();if(!session)throw new Error("missing_session");
   const route=panel==="startup"?"/api/v1/startup-panel/projects/":"/api/v1/creative-house/project-organization-review/";
   const response=await fetch(base+route+encodeURIComponent(projectId)+"/cover/"+encodeURIComponent(versionId),{
    signal:controller.signal,cache:"no-store",headers:{Authorization:"Bearer "+session.accessToken,Accept:"image/webp"},
   });
   if(!response.ok||!response.headers.get("content-type")?.toLowerCase().startsWith("image/webp"))throw new Error("cover_unavailable");
   const blob=await response.blob();const bytes=await blob.arrayBuffer();
   const hash=await crypto.subtle.digest("SHA-256",bytes);
   const actual=Array.from(new Uint8Array(hash),x=>x.toString(16).padStart(2,"0")).join("");
   if(actual!==digest)throw new Error("cover_digest_mismatch");
   if(!controller.signal.aborted){objectUrl=URL.createObjectURL(blob);setSrc(objectUrl);}
  })().catch(()=>{if(!controller.signal.aborted)setFailed(true)});
  return()=>{controller.abort();if(objectUrl)URL.revokeObjectURL(objectUrl)};
 },[projectId,versionId,digest,panel]);
 if(failed)return <p role="alert">دریافت یا صحت‌سنجی تصویر ثبت‌شده تأیید نشد.</p>;
 if(!src)return <p role="status">در حال دریافت تصویر ثبت‌شده…</p>;
 return <img src={src} alt="تصویر اصلی پروژه" className="moon-verified-project-cover" loading="lazy" decoding="async"/>;
}

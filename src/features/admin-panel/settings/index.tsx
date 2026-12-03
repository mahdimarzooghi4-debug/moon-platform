import { useState } from "react";
import { InternalUserRequests } from "../../../components/InternalUserRequests";
import { AdminSidebar } from "../components/AdminSidebar";
import { ContentWorkspace } from "../content";
import { FooterContactSettingsEditor } from "./FooterContactSettingsEditor";
import "../../../panels/creative-house/AinehShell";
import "../../startup-panel/startup-workspace.css";
import "../dashboard-live.css";
import "./settings.css";

const sections = [
  ["content","اخبار، شرکت‌های همکار و ویدئوی هیرو"],
  ["footer","اطلاعات تماس فوتر"],
  ["users","کاربران داخلی"],
] as const;
type Section = typeof sections[number][0];

export default function AdminSettings() {
  const [section, setSection] = useState<Section>("content");
  return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
    <main data-name="Main Content" className="aineh-review-main admin-settings-main">
      <header className="aineh-page-header"><div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>تنظیمات سامانه</h1></div></header>
      <nav className="aineh-review-card" aria-label="بخش‌های تنظیمات"><div className="aineh-header-actions">
        {sections.map(([key,label])=><button key={key} type="button" className={section===key?"aineh-action primary":"aineh-action"}
          aria-pressed={section===key} onClick={()=>setSection(key)}>{label}</button>)}
      </div></nav>
      <div hidden={section!=="content"} className="admin-content-main moon-settings-content">
        <ContentWorkspace embedded />
      </div>
      <div hidden={section!=="footer"}>
        <section className="aineh-review-card"><h2>اطلاعات تماس فوتر</h2><FooterContactSettingsEditor /></section>
      </div>
      <div hidden={section!=="users"}>
        <InternalUserRequests panel="moon" />
      </div>
    </main>
    <AdminSidebar active="settings" shared />
  </div>;
}

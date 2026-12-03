import { downloadCsv } from "../export-csv";
import { useEffect, useState } from "react";
import { Link, useParams, useSearchParams } from "react-router-dom";
import { getValidSession } from "../../../auth/oidc";
import { AinehNotice } from "../../../panels/creative-house/AinehShell";
import { AdminSidebar } from "../components/AdminSidebar";
import "../../startup-panel/startup-workspace.css";
import "../dashboard-live.css";
import "../organizations/directory-workspace.css";

type ProjectRecord = { id: string; projectId: string; projectTitle: string; action: string; occurredAtUtc: string };
type Records = { items: ProjectRecord[]; hasNextPage: boolean };
const root = "/panel/admin/reports";
const apiBase = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const date = new Intl.DateTimeFormat("fa-IR", { dateStyle: "medium", timeStyle: "short", timeZone: "Asia/Tehran" });
const number = new Intl.NumberFormat("fa-IR");
const actions: Record<string, string> = {
  "project.submitted": "ارسال پروژه به آینه",
  "project.initial_approval": "تأیید پروژه توسط آینه",
  "project.initial_rejection": "رد پروژه توسط آینه",
  "project.publication_completed": "انتشار پروژه",
  "project.fee.record": "ثبت کارمزد توافقی",
  "execution.report.recorded": "ثبت رویداد گزارش پروژه",
  "execution.operational_closed": "پایان اجرای پروژه",
  "finance.correction.requested": "درخواست اصلاح مالی",
  "finance.correction.approved": "تأیید اصلاح مالی",
};

export default function AdminReports() {
  const { reportId } = useParams();
  return <RecordsView key={reportId ?? root} id={reportId} />;
}
const reportKinds=[["","همهٔ گزارش‌ها"],["evaluation","ارزیابی آینه"],["execution","انتشار و اجرا"],["reports","گزارش‌های پروژه"],["finance","سوابق مالی"]] as const;

function RecordsView({ id }: { id?: string }) {
  const [filters,setFilters]=useSearchParams();
  const category=filters.get("category")??"";
  const query=filters.get("q")??"";
  const days=filters.get("days")??"";
  const [input,setInput]=useState(query);
  const page=Math.min(10000,Math.max(1,Number(filters.get("page"))||1));
  const search=filters.toString();
  function update(key:string,value:string){
    setFilters(previous=>{
      const next=new URLSearchParams(previous);
      if(key!=="page")next.delete("page");
      if(value)next.set(key,value);else next.delete(key);
      return next;
    });
  }
  const [retry, setRetry] = useState(0);
  const [data, setData] = useState<Records>();
  const [record, setRecord] = useState<ProjectRecord>();
  const [error, setError] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    setData(undefined);
    setRecord(undefined);
    setError("");
    void (async () => {
      const session = await getValidSession();
      if (!session) throw new Error("403");
      const suffix = id ? "/" + encodeURIComponent(id) : "?" + new URLSearchParams({page:String(page),...(category?{category}:{}),...(query?{q:query}:{}),...(days?{days}:{})});
      const response = await fetch(apiBase + "/api/v1/admin/project-records" + suffix, {
        signal: controller.signal, cache: "no-store", headers: { Authorization: "Bearer " + session.accessToken },
      });
      if (!response.ok) throw new Error(String(response.status));
      if (id) {
        const payload = await response.json() as ProjectRecord;
        if (!controller.signal.aborted) setRecord(payload);
      } else {
        const payload = await response.json() as Records;
        if (!controller.signal.aborted) setData(payload);
      }
    })().catch(reason => {
      if (!controller.signal.aborted) setError(reason instanceof Error && reason.message === "404" ? "سابقه یافت نشد." : "دریافت سوابق انجام نشد.");
    });
    return () => controller.abort();
  }, [id, page, retry, category, query, days]);

  return <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
    <main data-name="Main Content" className="aineh-review-main">
      <header className="aineh-page-header">
        <div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>{id ? "جزئیات سابقه" : "گزارش‌ها و سوابق پروژه"}</h1></div>
        {id && <Link className="aineh-action" to={root+(search?"?"+search:"")}>بازگشت به سوابق</Link>}
      </header>
      {!id&&<section className="aineh-review-card">
        <form className="moon-directory-filters" onSubmit={event=>{event.preventDefault();update("q",input.trim());}}>
          <select aria-label="نوع گزارش" value={category} onChange={event=>update("category",event.target.value)}>
            {reportKinds.map(([value,label])=><option key={value} value={value}>{label}</option>)}
          </select>
          <select aria-label="بازه زمانی" value={days} onChange={event=>update("days",event.target.value)}>
            <option value="">همهٔ تاریخ‌ها</option><option value="7">۷ روز اخیر</option><option value="30">۳۰ روز اخیر</option><option value="90">۹۰ روز اخیر</option>
          </select>
          <input aria-label="نام پروژه" placeholder="جست‌وجوی عنوان پروژه" maxLength={200} value={input} onChange={event=>setInput(event.target.value)} />
          <button type="submit" className="aineh-action">جست‌وجو</button>
          {(category||days||query||input)&&<button type="button" className="aineh-action" onClick={()=>{setInput("");setFilters({});}}>پاک کردن فیلترها</button>}
        </form>
      </section>}
      {error ? <AinehNotice message={error} retry={()=>setRetry(value=>value+1)} /> :
        record ? <section className="aineh-review-card">
          <h2>{actions[record.action] ?? "رویداد پروژه"}</h2>
          <p>پروژهٔ {record.projectTitle}</p>
          <time dateTime={record.occurredAtUtc}>{date.format(new Date(record.occurredAtUtc))}</time>
          <Link className="aineh-action" to={"/panel/admin/projects/"+encodeURIComponent(record.projectId)}>مشاهدهٔ پروندهٔ پروژه</Link>
        </section> : data ? <section className="aineh-review-card">
          <div className="aineh-header-actions"><button type="button" disabled={!data.items.length} onClick={()=>downloadCsv("moon-project-records-"+page,[
            {label:"پروژه",value:item=>item.projectTitle}, {label:"رویداد",value:item=>actions[item.action]??"رویداد پروژه"},
            {label:"زمان ثبت",value:item=>date.format(new Date(item.occurredAtUtc))},
          ],data.items)}>خروجی CSV این صفحه</button></div>
          {data.items.length ? <div className="aineh-table-wrap moon-directory-table"><table>
            <thead><tr><th scope="col">پروژه</th><th scope="col">رویداد</th><th scope="col">زمان ثبت</th><th scope="col">جزئیات</th></tr></thead>
            <tbody>{data.items.map(item => <tr key={item.id}>
              <th scope="row">{item.projectTitle}</th><td>{actions[item.action] ?? "رویداد پروژه"}</td>
              <td><time dateTime={item.occurredAtUtc}>{date.format(new Date(item.occurredAtUtc))}</time></td>
              <td><Link to={root+"/"+encodeURIComponent(item.id)+(search?"?"+search:"")}>مشاهدهٔ سابقه</Link></td>
            </tr>)}</tbody>
          </table></div> : <p>سابقه‌ای مطابق فیلترها یافت نشد.</p>}
          <nav aria-label="صفحه‌بندی" className="aineh-pager"><button type="button" disabled={page===1} onClick={()=>update("page",String(page-1))}>قبلی</button><span>صفحهٔ {number.format(page)}</span><button type="button" disabled={!data.hasNextPage||page>=10000} onClick={()=>update("page",String(page+1))}>بعدی</button></nav>
        </section> : <p role="status">در حال دریافت سوابق…</p>}
    </main>
    <AdminSidebar active="reports" shared />
  </div>;
}

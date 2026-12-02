import { useEffect, useState } from "react";
import { useSearchParams } from "react-router-dom";
import { AinehNotice } from "../../../panels/creative-house/AinehShell";
import { apiRequest } from "../../../lib/api/client";
import { StartupHeader } from "../StartupLayout";
import { currentProjectVersion, formatProjectStatus, getStartupOrganizationId, listStartupProjects, type StartupProject } from "../projects/api";
import { requireOwnedProjects } from "../projects/read-model";
import "./finance-table.css";

type Finance = {
  status: string;
  organizationName?: string | null;
  receiptsRial?: string | null;
  payoutsRial?: string | null;
  corrections?: { kind: string; originalRial: string; correctedRial: string }[] | null;
};

const statuses: Record<string, string> = {
  not_assigned: "سازمان دریافت‌کننده برای این پروژه تعیین نشده است.",
  no_records: "هنوز دریافتی یا پرداختی برای این پروژه ثبت نشده است.",
  correction_pending: "اصلاح مالی پروژه در انتظار تأیید است.",
  requires_review: "سوابق مالی پروژه نیاز به بررسی دارد.",
};
const number = new Intl.NumberFormat("fa-IR-u-nu-arabext");
function rial(amount?: string | null) {
  return amount != null && /^\d+$/.test(amount) ? number.format(BigInt(amount)) + " ریال" : "—";
}

export default function StartupFinancePage() {
  const [search, setSearch] = useSearchParams();
  const requested = search.get("projectId") ?? "";
  const [projects, setProjects] = useState<StartupProject[]>();
  const [error, setError] = useState(false);
  const [retry, setRetry] = useState(0);

  useEffect(() => {
    let active = true;
    setError(false);
    void (async () => {
      const session = await getStartupOrganizationId();
      const rows = await listStartupProjects(session.organizationId, session.accessToken);
      if (active) setProjects(requireOwnedProjects(rows, session.organizationId));
    })().catch(() => { if (active) setError(true); });
    return () => { active = false; };
  }, [retry]);

  const selected = projects?.find(project => project.projectId === requested);
  return <div className="startup-view">
    <StartupHeader title="امور مالی" subtitle="دریافتی‌ها، کارمزد و سوابق مالی هر پروژه" />
    {error ? <AinehNotice message="دریافت پروژه‌ها انجام نشد." retry={() => setRetry(value => value + 1)} />
      : !projects ? <p role="status">در حال دریافت پروژه‌ها…</p>
      : <section className="aineh-review-card">
        <h2>پرونده‌های مالی پروژه‌ها</h2>
        <div className="aineh-project-table startup-finance-table">
          <table>
            <thead>
              <tr><th scope="col">پروژه</th><th scope="col">وضعیت پروژه</th><th scope="col">پرونده مالی</th></tr>
            </thead>
            <tbody>
              {projects.length === 0 ? <tr><td colSpan={3}>هنوز پروژه‌ای ثبت نشده است.</td></tr>
                : projects.map(project => {
                  const title = currentProjectVersion(project)?.title ?? "پروژه بدون عنوان";
                  const active = selected?.projectId === project.projectId;
                  return <tr key={project.projectId} data-selected={active}>
                    <th scope="row">{title}</th>
                    <td><span className="aineh-status startup-status" data-status={project.status}>{formatProjectStatus(project.status)}</span></td>
                    <td><button type="button" className={active ? "aineh-action primary" : "aineh-action"} aria-pressed={active}
                      onClick={() => setSearch({ projectId: project.projectId })}>
                      {active ? "در حال نمایش" : "مشاهده جزئیات"}
                    </button></td>
                  </tr>;
                })}
            </tbody>
          </table>
        </div>
        {requested && !selected && <AinehNotice message="پروژه در محدوده حساب شما یافت نشد." />}
      </section>}
    {!error && selected && <ProjectFinance key={selected.projectId} projectId={selected.projectId} />}
  </div>;
}

function ProjectFinance({ projectId }: { projectId: string }) {
  const [finance, setFinance] = useState<Finance>();
  const [error, setError] = useState(false);
  const [retry, setRetry] = useState(0);

  useEffect(() => {
    let active = true;
    setError(false);
    void (async () => {
      const { accessToken } = await getStartupOrganizationId();
      const data = await apiRequest<Finance>(`/api/v1/startup-panel/projects/${encodeURIComponent(projectId)}/finance`, {
        accessToken, cache: "no-store",
      });
      if (active) setFinance(data);
    })().catch(() => { if (active) setError(true); });
    return () => { active = false; };
  }, [projectId, retry]);

  if (error) return <AinehNotice message="دریافت اطلاعات مالی انجام نشد." retry={() => setRetry(value => value + 1)} />;
  if (!finance) return <p role="status">در حال دریافت اطلاعات مالی…</p>;

  return <>
    <section className="aineh-review-card">
      <h2>تأمین مالی و دریافتی استارتاپ</h2>
      <dl className="aineh-review-facts">
        <div><dt>سازمان دریافت‌کننده</dt><dd>{finance.organizationName ?? (finance.status === "not_assigned" ? "هنوز تعیین نشده" : "در دسترس نیست")}</dd></div>
      </dl>
      <div className="aineh-project-table">
        <table>
          <thead><tr><th scope="col">شرح</th><th scope="col">مبلغ</th></tr></thead>
          <tbody>
            <tr><th scope="row">تأمین مالی ثبت‌شده</th><td>{rial(finance.receiptsRial)}</td></tr>
            <tr><th scope="row">دریافتی ثبت‌شده استارتاپ</th><td>{rial(finance.payoutsRial)}</td></tr>
          </tbody>
        </table>
      </div>
      {finance.status !== "recorded" && <p>{statuses[finance.status] ?? statuses.requires_review}</p>}
    </section>
    <section className="aineh-review-card">
      <h2>کارمزد توافقی پروژه</h2>
      <dl className="aineh-review-facts">
        <div><dt>نرخ و مبلغ توافق‌شده</dt><dd>—</dd></div>
        <div><dt>کارمزد پرداخت‌شده</dt><dd>—</dd></div>
        <div><dt>مانده کارمزد</dt><dd>—</dd></div>
      </dl>
      <p className="aineh-muted">توافق و پرداخت کارمزد هر پروژه خارج از سامانه انجام می‌شود. سوابق آن در این پنل در دسترس نیست.</p>
    </section>
    <section className="aineh-review-card">
      <h2>سوابق اصلاح مالی</h2>
      {finance.corrections?.length ? <div className="aineh-project-table">
        <table>
          <thead><tr><th scope="col">نوع اصلاح</th><th scope="col">مبلغ اولیه</th><th scope="col">مبلغ اصلاح‌شده</th></tr></thead>
          <tbody>{finance.corrections.map((item, index) => <tr key={index}>
            <td>{item.kind === "RECEIPT" ? "دریافت سازمان" : "پرداخت به استارتاپ"}</td>
            <td>{rial(item.originalRial)}</td><td>{rial(item.correctedRial)}</td>
          </tr>)}</tbody>
        </table>
      </div> : <p>{finance.status === "recorded" ? "اصلاح تأییدشده‌ای ثبت نشده است." : "سوابق اصلاح مالی برای نمایش در دسترس نیست."}</p>}
    </section>
  </>;
}

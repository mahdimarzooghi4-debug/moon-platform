import { useEffect, useState } from "react";
import { getValidSession } from "../../../auth/oidc";
import { ApiError, apiRequest } from "../../../lib/api/client";

type Project = {
  projectId: string;
  title: string;
  status: string;
  assignedOrganizationId: string | null;
  locked: boolean;
};

type Organization = { organizationId: string; name: string };

const projectsPath = "/api/v1/projects";

async function loadAssignments() {
  const session = await getValidSession();
  if (!session) throw new Error("session_required");

  return Promise.all([
    apiRequest<Project[]>(projectsPath + "/organization-assignments", { accessToken: session.accessToken }),
    apiRequest<Organization[]>(projectsPath + "/receiving-organizations", { accessToken: session.accessToken }),
  ]);
}

export default function ProjectOrganizationAssignments() {
  const [projects, setProjects] = useState<Project[]>([]);
  const [organizations, setOrganizations] = useState<Organization[]>([]);
  const [projectId, setProjectId] = useState("");
  const [organizationId, setOrganizationId] = useState("");
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const project = projects.find((item) => item.projectId === projectId);

  useEffect(() => {
    let active = true;
    loadAssignments().then(([items, options]) => {
      if (!active) return;
      setProjects(items);
      setOrganizations(options);
    }).catch(() => {
      if (active) setMessage("دریافت پروژه‌ها یا سازمان‌ها ممکن نشد.");
    }).finally(() => {
      if (active) setLoading(false);
    });
    return () => { active = false; };
  }, []);

  function selectProject(id: string) {
    setProjectId(id);
    setOrganizationId(projects.find((item) => item.projectId === id)?.assignedOrganizationId ?? "");
    setMessage("");
  }

  async function save(publish: boolean) {
    if (!project || busy) return;
    setBusy(true);
    setMessage("");
    try {
      const session = await getValidSession();
      if (!session) throw new Error("session_required");
      const path = projectsPath + "/" + encodeURIComponent(project.projectId);
      const updated = await apiRequest<{ status: string; assignedOrganizationId: string | null }>(
        path + (publish ? "/publish" : "/receiving-organization"),
        {
          accessToken: session.accessToken,
          method: publish ? "POST" : "PUT",
          body: publish ? undefined : { organizationId },
        },
      );
      setProjects((items) => items.map((item) => item.projectId === project.projectId
        ? { ...item, status: updated.status, assignedOrganizationId: updated.assignedOrganizationId }
        : item));
      setMessage(publish ? "پروژه منتشر شد." : "سازمان دریافت‌کننده ثبت شد.");
    } catch (error) {
      if (error instanceof ApiError && error.code === "project_organization_locked") {
        setProjects((items) => items.map((item) => item.projectId === project.projectId ? { ...item, locked: true } : item));
        setMessage("اولین مشارکت ثبت شده و سازمان پروژه قابل تغییر نیست.");
      } else {
        setMessage(publish ? "انتشار پروژه انجام نشد. وضعیت تأیید پروژه را بررسی کنید." : "سازمان دریافت‌کننده ثبت نشد.");
      }
    } finally {
      setBusy(false);
    }
  }

  return (
    <section dir="rtl" className="relative z-10 m-6 max-w-4xl rounded-2xl border border-[#e4ebf1] bg-white p-5 text-[#17324d]">
      <h2 className="mb-4 text-lg font-bold">سازمان دریافت‌کننده و انتشار پروژه</h2>
      {loading ? <p role="status">در حال دریافت اطلاعات…</p> : (
        <>
          <div className="grid gap-3 md:grid-cols-2">
            <label className="grid gap-1">
              پروژه
              <select className="rounded-lg border p-2" value={projectId} disabled={busy || projects.length === 0} onChange={(event) => selectProject(event.target.value)}>
                <option value="">{projects.length ? "انتخاب پروژه" : "پروژه‌ای برای انتخاب وجود ندارد"}</option>
                {projects.map((item) => <option key={item.projectId} value={item.projectId}>{item.title}</option>)}
              </select>
            </label>
            <label className="grid gap-1">
              سازمان دریافت‌کننده
              <select className="rounded-lg border p-2" value={organizationId} disabled={!project || project.locked || busy} onChange={(event) => setOrganizationId(event.target.value)}>
                <option value="">{organizations.length ? "انتخاب سازمان" : "سازمان فعالی برای انتخاب وجود ندارد"}</option>
                {organizations.map((item) => <option key={item.organizationId} value={item.organizationId}>{item.name}</option>)}
              </select>
            </label>
          </div>
          {project?.locked && <p className="mt-3">سازمان پروژه با ثبت اولین مشارکت قفل شده است.</p>}
          <div className="mt-4 flex flex-wrap gap-3">
            <button type="button" className="rounded-lg bg-[#156ca7] px-4 py-2 text-white disabled:opacity-50" disabled={!project || project.locked || !organizationId || organizationId === project.assignedOrganizationId || busy} onClick={() => void save(false)}>ثبت سازمان</button>
            {project?.status === "approved" && <button type="button" className="rounded-lg bg-[#156ca7] px-4 py-2 text-white disabled:opacity-50" disabled={!project.assignedOrganizationId || organizationId !== project.assignedOrganizationId || busy} onClick={() => void save(true)}>انتشار پروژه</button>}
          </div>
        </>
      )}
      {message && <p role="status" className="mt-3">{message}</p>}
    </section>
  );
}

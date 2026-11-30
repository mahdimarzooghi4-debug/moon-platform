import { useEffect, useRef, useState, type FormEvent } from "react";
import { Link, useParams } from "react-router-dom";
import { getValidSession } from "../auth/oidc";
import PublicSiteHeader from "../shared/PublicSiteHeader";

const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");
const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
type Kind = "" | "RETURN" | "TRANSFER" | "DELEGATE_AINEH";

const messages: Record<string, string> = {
  decision_window_closed: "مهلت ثبت انتخاب به پایان رسیده است.",
  instruction_already_recorded: "قبلاً برای این سهم انتخابی ثبت شده است.",
  destination_capacity_not_verified: "ظرفیت کافی برای پروژه مقصد تأیید نشد.",
  same_organization_destination_required: "پروژه مقصد باید متعلق به همان سازمان دریافت‌کننده باشد.",
  residual_reconciliation_unavailable: "مانده پروژه هنوز آماده تعیین تکلیف نیست.",
  residual_choice_source_unavailable: "ثبت انتخاب در حال حاضر در دسترس نیست.",
};

function destinationProjectId(value: string) {
  const trimmed = value.trim();
  if (guid.test(trimmed)) return trimmed.toLowerCase();
  try {
    const url = new URL(trimmed, window.location.origin);
    const match = url.pathname.match(/^\/projects\/([^/]+)\/?$/);
    if (url.origin === window.location.origin && match && guid.test(match[1])) return match[1].toLowerCase();
  } catch {
    return null;
  }
  return null;
}

export default function ResidualChoice() {
  const { projectId } = useParams();
  return <div className="main-container mah-live-project-detail" dir="rtl">
    <PublicSiteHeader />
    <section className="mah-public-project-results">
      <article className="mah-public-project-card">
        <h1>انتخاب برای مانده مشارکت</h1>
        {projectId && guid.test(projectId)
          ? <ChoiceForm key={projectId} projectId={projectId} />
          : <p role="status">نشانی پروژه معتبر نیست.</p>}
        <p><Link to={projectId && guid.test(projectId) ? `/projects/${projectId}` : "/projects"}>بازگشت به پروژه‌ها</Link></p>
      </article>
    </section>
  </div>;
}

function ChoiceForm({ projectId }: { projectId: string }) {
  const [kind, setKind] = useState<Kind>("");
  const [destination, setDestination] = useState("");
  const [busy, setBusy] = useState(false);
  const [recorded, setRecorded] = useState(false);
  const [message, setMessage] = useState("");
  const [deadline, setDeadline] = useState<string>();
  const [viewError, setViewError] = useState("");
  const [viewAttempt, setViewAttempt] = useState(0);
  const sending = useRef(false);
  const path = `${base}/api/v1/public/projects/${encodeURIComponent(projectId)}/residual-choice`;

  useEffect(() => {
    const controller = new AbortController();
    setViewError("");
    async function view() {
      const session = await getValidSession();
      if (controller.signal.aborted) return;
      if (!session) {
        setViewError("برای مشاهده مهلت انتخاب، با همان شماره موبایل وارد ماه شوید.");
        return;
      }
      const response = await fetch(path + "/view", {
        method: "POST", cache: "no-store", signal: controller.signal,
        headers: { Accept: "application/json", Authorization: `Bearer ${session.accessToken}` },
      });
      if (!response.ok) throw new Error("view");
      const result = await response.json() as { decisionDeadlineUtc: string };
      if (!controller.signal.aborted) setDeadline(result.decisionDeadlineUtc);
    }
    void view().catch(() => {
      if (!controller.signal.aborted) setViewError("اعلان یا سهم این مشارکت برای مشاهده در دسترس نیست.");
    });
    return () => controller.abort();
  }, [path, viewAttempt]);
  const previous = useRef<{ key: string; commandId: string } | null>(null);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (sending.current || recorded || !kind || !deadline) return;
    const destinationId = kind === "TRANSFER" ? destinationProjectId(destination) : null;
    if (kind === "TRANSFER" && (!destinationId || destinationId === projectId.toLowerCase())) {
      setMessage("نشانی یا شناسه یک پروژه مقصد دیگر را وارد کنید.");
      return;
    }

    sending.current = true;
    setBusy(true);
    setMessage("");
    try {
      const session = await getValidSession();
      if (!session) {
        setMessage("برای ثبت انتخاب، با همان شماره موبایل وارد ماه شوید.");
        return;
      }
      const key = JSON.stringify([kind, destinationId]);
      const commandId = previous.current?.key === key ? previous.current.commandId : crypto.randomUUID();
      previous.current = { key, commandId };
      const response = await fetch(`${base}/api/v1/public/projects/${encodeURIComponent(projectId)}/residual-choice`, {
        method: "POST",
        cache: "no-store",
        headers: { Accept: "application/json", "Content-Type": "application/json", Authorization: `Bearer ${session.accessToken}` },
        body: JSON.stringify({ commandId, kind, destinationProjectId: destinationId }),
      });
      if (response.status === 401 || response.status === 403) {
        setMessage("برای ثبت انتخاب، با همان شماره موبایل وارد ماه شوید.");
        return;
      }
      if (response.status === 404) {
        setMessage("سهمی برای ثبت انتخاب با این حساب و نشانی یافت نشد.");
        return;
      }
      const result = await response.json() as { code?: string };
      if (response.ok && (result.code === "recorded" || result.code === "already_recorded")) {
        setRecorded(true);
        setMessage("انتخاب شما در سامانه ماه ثبت شد.");
      } else {
        setMessage(messages[result.code ?? ""] ?? "ثبت انتخاب انجام نشد. دوباره تلاش کنید.");
      }
    } catch {
      setMessage("نتیجه ثبت مشخص نیست. برای پیگیری، همین انتخاب را دوباره بفرستید.");
    } finally {
      sending.current = false;
      setBusy(false);
    }
  }

  return <form onSubmit={submit}>
    {deadline && <p>مهلت انتخاب <time dateTime={deadline}>
      {new Date(deadline).toLocaleString("fa-IR", { timeZone: "Asia/Tehran" })}
    </time></p>}
    {viewError && <p role="alert">{viewError} <button type="button" onClick={() => setViewAttempt(value => value + 1)}>تلاش مجدد</button></p>}
    {!deadline && !viewError && <p role="status">در حال دریافت مهلت انتخاب…</p>}
    {!recorded && deadline && <fieldset disabled={busy}>
      <legend>با سهم باقی‌مانده چه کنیم؟</legend>
      <label><input type="radio" name="residual-choice" required checked={kind === "RETURN"}
        onChange={() => setKind("RETURN")} /> استرداد سهم</label>
      <label><input type="radio" name="residual-choice" checked={kind === "TRANSFER"}
        onChange={() => setKind("TRANSFER")} /> انتقال به پروژه دیگر</label>
      <label><input type="radio" name="residual-choice" checked={kind === "DELEGATE_AINEH"}
        onChange={() => setKind("DELEGATE_AINEH")} /> واگذاری انتخاب مقصد به خانه خلاق</label>
      {kind === "TRANSFER" && <label>نشانی یا شناسه پروژه مقصد
        <input dir="ltr" required value={destination} onChange={event => setDestination(event.target.value)} />
      </label>}
      <button type="submit">{busy ? "در حال ثبت…" : "ثبت انتخاب"}</button>
    </fieldset>}
    {message && <p role="status">{message}</p>}
  </form>;
}

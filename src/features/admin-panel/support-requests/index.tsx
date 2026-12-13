import { useEffect, useRef, useState, type KeyboardEvent } from "react";
import { getValidSession } from "../../../auth/oidc";
import { AdminSidebar } from "../components/AdminSidebar";
import "../index.css";
import "../company-applications/layout.css";

const base = (import.meta.env.VITE_API_BASE_URL ?? "").replace(/\/$/, "") + "/api/v1/admin/support-requests";

type Summary = {
  id: string;
  trackingCode: string;
  title: string;
  topic: string;
  audience: string;
  status: string;
  submittedAtUtc: string;
};

type Ticket = Summary & {
  name: string;
  mobile: string;
  email: string | null;
  description: string;
  responseNote: string | null;
  assignedToSubject: string | null;
  revision: number;
  updatedAtUtc: string;
};

const status: Record<string, string> = {
  received: "ثبت‌شده",
  in_review: "در حال بررسی",
  closed: "بسته‌شده",
};

const audience: Record<string, string> = {
  individual: "فرد حقیقی",
  company: "شرکت",
  startup: "استارتاپ",
  other: "سایر",
};

const topic: Record<string, string> = {
  participation: "مشارکت",
  registration: "ثبت‌نام",
  projects: "پروژه‌ها",
  contact: "درخواست تماس",
  general: "عمومی",
};

async function request(path: string, init?: RequestInit) {
  const session = await getValidSession();
  if (!session) throw Error("نشست شما پایان یافته است.");

  const response = await fetch(base + path, {
    ...init,
    cache: "no-store",
    headers: {
      Authorization: "Bearer " + session.accessToken,
      Accept: "application/json",
      ...(init?.body ? { "Content-Type": "application/json" } : {}),
    },
  });

  if (!response.ok) {
    throw Error(
      response.status === 409
        ? "پرونده تغییر کرده است؛ دوباره دریافت کنید."
        : response.status === 403
          ? "دسترسی مدیر سامانه لازم است."
          : "درخواست انجام نشد.",
    );
  }

  return response.json();
}

function formatDate(value: string) {
  const date = new Date(value);
  return Number.isNaN(date.getTime())
    ? "—"
    : new Intl.DateTimeFormat("fa-IR", { dateStyle: "medium" }).format(date);
}

function persianDigits(value: string) {
  return value.replace(/[0-9]/g, (digit) => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)]);
}

export default function AdminSupportRequests() {
  const [page, setPage] = useState(1);
  const [items, setItems] = useState<Summary[] | null>(null);
  const [detail, setDetail] = useState<Ticket | null>(null);
  const [selected, setSelected] = useState("");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const [next, setNext] = useState("received");
  const [note, setNote] = useState("");
  const [assign, setAssign] = useState(false);
  const [reload, setReload] = useState(0);
  const lock = useRef(false);

  useEffect(() => {
    let active = true;
    setItems(null);
    setError("");

    request("?page=" + page)
      .then((result) => {
        if (active) setItems(result);
      })
      .catch((failure) => {
        if (active) setError(failure.message);
      });

    return () => {
      active = false;
    };
  }, [page, reload]);

  useEffect(() => {
    if (!selected) return;

    let active = true;
    setDetail(null);

    request("/" + selected)
      .then((result: Ticket) => {
        if (active) {
          setDetail(result);
          setNext(result.status);
          setNote(result.responseNote ?? "");
          setAssign(false);
        }
      })
      .catch((failure) => {
        if (active) setError(failure.message);
      });

    return () => {
      active = false;
    };
  }, [selected, reload]);

  async function save() {
    if (!detail || lock.current) return;

    lock.current = true;
    setBusy(true);
    setError("");

    try {
      await request("/" + detail.id, {
        method: "PUT",
        body: JSON.stringify({
          revision: detail.revision,
          status: next,
          responseNote: note,
          assignToSelf: assign,
        }),
      });
      setReload((value) => value + 1);
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : "ذخیره تأیید نشد.");
    } finally {
      lock.current = false;
      setBusy(false);
    }
  }

  function openDetails(id: string) {
    setSelected(id);
    setError("");
  }

  function handleRowKeyDown(event: KeyboardEvent<HTMLTableRowElement>, id: string) {
    if (event.key === "Enter" || event.key === " ") {
      event.preventDefault();
      openDetails(id);
    }
  }

  return (
    <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
      <main data-name="Main Content" className="aineh-review-main admin-support-main" dir="rtl">
        <header className="aineh-page-header"><div><p className="aineh-eyebrow">پنل مدیر ماه</p><h1>درخواست‌های پشتیبانی</h1><p>پاسخ ثبت‌شده یادداشت داخلی است و به معنی ارسال پیامک یا ایمیل نیست.</p></div><div className="aineh-header-actions"><button className="aineh-action" disabled={busy} onClick={() => setReload((value) => value + 1)}>به‌روزرسانی</button></div></header>

        {error && <p role="alert" className="admin-support-error">{error}</p>}

        <section className="aineh-review-card admin-support-list" aria-label="فهرست درخواست‌های پشتیبانی">
          <div className="overflow-x-auto">
            <table className="w-full min-w-[850px] border-collapse text-right">
              <thead className="bg-[#f6f9fc] text-[#60758a]">
                <tr>
                  <th scope="col" className="whitespace-nowrap px-4 py-3 font-medium">کد پیگیری</th>
                  <th scope="col" className="px-4 py-3 font-medium">موضوع درخواست</th>
                  <th scope="col" className="whitespace-nowrap px-4 py-3 font-medium">مخاطب</th>
                  <th scope="col" className="whitespace-nowrap px-4 py-3 font-medium">دسته درخواست</th>
                  <th scope="col" className="whitespace-nowrap px-4 py-3 font-medium">وضعیت</th>
                  <th scope="col" className="whitespace-nowrap px-4 py-3 font-medium">تاریخ ثبت</th>
                </tr>
              </thead>
              <tbody>
                {items === null ? (
                  <tr>
                    <td colSpan={6} className="px-4 py-10 text-center text-[#60758a]">
                      {error ? "فهرست در دسترس نیست." : "در حال دریافت درخواست‌ها…"}
                    </td>
                  </tr>
                ) : items.length === 0 ? (
                  <tr>
                    <td colSpan={6} className="px-4 py-10 text-center text-[#60758a]">
                      درخواستی در این صفحه وجود ندارد.
                    </td>
                  </tr>
                ) : (
                  items.map((item) => {
                    const isSelected = selected === item.id;
                    return (
                      <tr
                        key={item.id}
                        tabIndex={0}
                        role="button"
                        aria-label={`نمایش جزئیات درخواست ${item.trackingCode}، ${item.title}`}
                        aria-pressed={isSelected}
                        onClick={() => openDetails(item.id)}
                        onKeyDown={(event) => handleRowKeyDown(event, item.id)}
                        className={`border-b border-[#e4ebf1] cursor-pointer transition-colors hover:bg-[#f6faff] focus-visible:outline focus-visible:outline-2 focus-visible:outline-[#2094e3] ${isSelected ? "bg-[#f0f8fe]" : ""}`}
                      >
                        <td className="whitespace-nowrap px-4 py-4 font-medium text-[#17324d]">
                          <bdi>{persianDigits(item.trackingCode)}</bdi>
                        </td>
                        <td className="max-w-[320px] px-4 py-4 text-[#17324d]">
                          <span className="block truncate" title={item.title}>{item.title}</span>
                        </td>
                        <td className="whitespace-nowrap px-4 py-4">{audience[item.audience] ?? "نامشخص"}</td>
                        <td className="whitespace-nowrap px-4 py-4">{topic[item.topic] ?? "نامشخص"}</td>
                        <td className="whitespace-nowrap px-4 py-4">
                          <span className="inline-flex rounded-full bg-[#e8f4fc] px-3 py-1 text-sm text-[#1976b9]">
                            {status[item.status] ?? "نامشخص"}
                          </span>
                        </td>
                        <td className="whitespace-nowrap px-4 py-4 text-[#60758a]">
                          {formatDate(item.submittedAtUtc)}
                        </td>
                      </tr>
                    );
                  })
                )}
              </tbody>
            </table>
          </div>

          <nav className="mt-4 flex items-center justify-start gap-3" aria-label="صفحه‌بندی درخواست‌ها">
            <button
              className="rounded border px-4 py-2 disabled:opacity-50"
              disabled={page === 1 || busy}
              onClick={() => {
                setSelected("");
                setDetail(null);
                setPage((value) => value - 1);
              }}
            >
              قبلی
            </button>
            <span aria-current="page">{page.toLocaleString("fa-IR")}</span>
            <button
              className="rounded border px-4 py-2 disabled:opacity-50"
              disabled={items?.length !== 50 || busy}
              onClick={() => {
                setSelected("");
                setDetail(null);
                setPage((value) => value + 1);
              }}
            >
              بعدی
            </button>
          </nav>
        </section>

        {detail && (
          <section className="aineh-review-card admin-support-detail grid gap-3" aria-labelledby="support-request-detail-title">
            <div className="flex items-center justify-between gap-4">
              <h2 id="support-request-detail-title" className="font-bold">{detail.title}</h2>
              <button
                type="button"
                className="rounded border px-3 py-2"
                disabled={busy}
                onClick={() => {
                  setSelected("");
                  setDetail(null);
                }}
              >
                بستن جزئیات
              </button>
            </div>
            <p>کد پیگیری: <bdi>{persianDigits(detail.trackingCode)}</bdi></p>
            <p>نام: {detail.name}</p>
            <p>موبایل: <bdi dir="ltr">{persianDigits(detail.mobile)}</bdi></p>
            {detail.email && <p>ایمیل: <a href={"mailto:" + detail.email}>{detail.email}</a></p>}
            <p>توضیحات: {detail.description}</p>
            <p>وضعیت ارجاع: {detail.assignedToSubject ? "ارجاع‌شده به مدیر" : "بدون ارجاع"}</p>
            <label>
              وضعیت
              <select
                className="block border rounded p-2"
                disabled={busy}
                value={next}
                onChange={(event) => setNext(event.target.value)}
              >
                {Object.entries(status).map(([value, label]) => (
                  <option key={value} value={value}>{label}</option>
                ))}
              </select>
            </label>
            <label>
              پاسخ / یادداشت رسیدگی
              <textarea
                className="block w-full border rounded p-2"
                rows={4}
                maxLength={4000}
                value={note}
                disabled={busy}
                onChange={(event) => setNote(event.target.value)}
              />
            </label>
            <label>
              <input
                type="checkbox"
                checked={assign}
                disabled={busy}
                onChange={(event) => setAssign(event.target.checked)}
              />
              {" "}ارجاع به خودم
            </label>
            <button
              className="bg-[#2094e3] rounded-lg p-3 text-white"
              disabled={busy || (next === "closed" && !note.trim())}
              onClick={() => void save()}
            >
              {busy ? "در حال ذخیره…" : "ثبت تغییرات"}
            </button>
          </section>
        )}
      </main>
      <AdminSidebar active="support" shared />
    </div>
  );
}

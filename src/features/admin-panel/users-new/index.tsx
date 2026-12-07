import type { FormEvent } from "react";
import { useEffect, useMemo, useState } from "react";
import { Link, useNavigate } from "react-router-dom";
import { AdminSidebar } from "../components/AdminSidebar";
import {
  createAdminOrganization,
  listAdminOrganizations,
  listAdminRoles,
  type AdminOrganization,
  type AdminRole,
} from "../api";
import { provisionAdminUser } from "../management-api";
import "../index.css";
import "../users-flow.css";
import "../../../panels/creative-house/AinehShell";
import "../../startup-panel/startup-workspace.css";
import "../dashboard-live.css";
import "./index.css";
import "../users-friendly.css";

const PENDING_ADMIN_USER_REQUEST_KEY = "moon.admin-user-provisioning.request-id.v1";
const faDigits = (value:string) => value.replace(/[0-9]/g, digit => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)]);
function readPendingAdminUserRequestId() {
  try {
    const value = window.sessionStorage.getItem(PENDING_ADMIN_USER_REQUEST_KEY) ?? "";
    return /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(value) ? value : "";
  } catch {
    return "";
  }
}
function clearPendingAdminUserRequestId() {
  try { window.sessionStorage.removeItem(PENDING_ADMIN_USER_REQUEST_KEY); } catch { /* session storage may be unavailable */ }
}
function toLatinDigits(value: string) {
  return value
    .replace(/[۰-۹]/g, (digit) => String("۰۱۲۳۴۵۶۷۸۹".indexOf(digit)))
    .replace(/[٠-٩]/g, (digit) => String("٠١٢٣٤٥٦٧٨٩".indexOf(digit)));
}

function normalizeMobile(value: string) {
  return toLatinDigits(value).replace(/\D/g, "").slice(0, 11);
}

const assignableRoleLabels: Readonly<Record<string, string>> = {
  supervisor: "دسترسی پنل سازمان",
};

function organizationMatchesRole(organization: AdminOrganization, roleCode: string) {
  if (!roleCode) return true;
  if (roleCode === "supervisor") return organization.type === "emdad" || organization.type === "supervisor";
  return false;
}

export default function AdminAddUser() {
  const navigate = useNavigate();
  const [organizations, setOrganizations] = useState<AdminOrganization[]>([]);
  const [roles, setRoles] = useState<AdminRole[]>([]);
  const [requestId, setRequestId] = useState(readPendingAdminUserRequestId);
  const [displayName, setDisplayName] = useState("");
  const [mobile, setMobile] = useState("");
  const [email, setEmail] = useState("");
  const [confirmed, setConfirmed] = useState(false);
  const [roleCode, setRoleCode] = useState("");
  const [organizationId, setOrganizationId] = useState("");
  const [loading, setLoading] = useState(true);
  const [organizationName, setOrganizationName] = useState("");
  const [creatingOrganization, setCreatingOrganization] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => {
    let active = true;
    Promise.allSettled([listAdminOrganizations(), listAdminRoles()])
      .then(([organizationsResult, rolesResult]) => {
        if (!active) return;
        if (organizationsResult.status === "fulfilled") {
          setOrganizations(organizationsResult.value.filter((item) => item.status === "active"));
        }
        if (rolesResult.status === "fulfilled") {
          setRoles(rolesResult.value.filter((role) => Object.hasOwn(assignableRoleLabels, role.code)));
        }
        if (rolesResult.status === "rejected") {
          setError("دریافت نقش‌های سامانه ناموفق بود.");
        }
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => { active = false; };
  }, []);

  const selectedRole = useMemo(
    () => roles.find((role) => role.code === roleCode),
    [roleCode, roles],
  );
  const organizationOptions = useMemo(
    () => organizations.filter((organization) => organizationMatchesRole(organization, roleCode)),
    [organizations, roleCode],
  );
  const selectedOrganization = useMemo(
    () => organizationOptions.find((organization) => organization.organizationId === organizationId),
    [organizationId, organizationOptions],
  );
  const mobileIsValid = /^09\d{9}$/.test(mobile);
  const formIsValid = Boolean(
    displayName.trim().split(/\s+/).length >= 2 &&
      mobileIsValid &&
      selectedRole &&
      selectedOrganization &&
      email.trim() && confirmed,
  );

  const newOrganizationType = roleCode === "supervisor" ? "supervisor" : null;

  async function addOrganization() {
    if (!newOrganizationType || !organizationName.trim() || creatingOrganization) return;
    setCreatingOrganization(true);
    setError("");
    try {
      const organization = await createAdminOrganization({
        name: organizationName.trim(),
        type: newOrganizationType,
      });
      setOrganizations((items) => [...items, organization]);
      setOrganizationId(organization.organizationId);
      setOrganizationName("");
    } catch {
      setError("ثبت سازمان انجام نشد. دوباره وارد پنل شوید یا وضعیت سرویس را بررسی کنید.");
    } finally {
      setCreatingOrganization(false);
    }
  }

  const submitUser = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!formIsValid || !selectedRole || saving) return;

    setSaving(true);
    setError("");

    if (!selectedOrganization) {
      setSaving(false);
      return;
    }

    let activeRequestId = requestId;
    if (!activeRequestId) {
      try {
        activeRequestId = window.crypto.randomUUID();
        window.sessionStorage.setItem(PENDING_ADMIN_USER_REQUEST_KEY, activeRequestId);
        setRequestId(activeRequestId);
      } catch {
        setError("مرورگر نتوانست شناسه امن بازیابی درخواست را در این نشست نگه دارد.");
        setSaving(false);
        return;
      }
    }

    try {
      const result = await provisionAdminUser({
        requestId: activeRequestId,
        displayName: displayName.trim(),
        mobile,
        email: email.trim(),
        confirmAccess: confirmed,
        roleCode: selectedRole.code,
        organizationId: selectedOrganization.organizationId,
      });
      if (result.requestId !== activeRequestId || result.status !== "active") {
        throw new Error("user_provisioning_result_unconfirmed");
      }
    } catch (failure) {
      const message = failure instanceof Error ? failure.message : "";
      const errorMessage = message === "account_exists_or_pending"
        ? "این شماره به حساب یا درخواست دیگری تعلق دارد؛ حساب موجود به این درخواست متصل نمی‌شود."
        : message === "invalid_account_details"
          ? "نام و نام خانوادگی، شمارهٔ موبایل، ایمیل و تأیید دسترسی را بررسی کنید."
        : message === "role_organization_mismatch" || message === "active_organization_required"
          ? "مجموعهٔ انتخاب‌شده باید فعال و با نوع دسترسی سازگار باشد."
        : message === "organization_role_unconfirmed"
          ? "دسترسی پنل سازمان در سرویس ورود هنوز تأیید نشده است. همین درخواست را دوباره بررسی کنید."
        : message === "provisioning_account_lineage_conflict"
          ? "سرویس هویت نتوانست تعلق حساب به همین درخواست را تأیید کند."
        : message === "admin_user_provisioning_request_conflict"
          ? "شناسه بازیابی با اطلاعات یا مدیر درخواست اولیه مطابقت ندارد؛ برای بررسی، دقیقاً همان اطلاعات اولیه را وارد کنید."
          : message === "user_provisioning_pending" || message === "user_activation_unconfirmed" || message === "user_provisioning_result_unconfirmed"
            ? "پاسخ قطعی از سرویس هویت دریافت نشد. شناسه همین درخواست حفظ شده است؛ دوباره «بررسی نتیجه ساخت حساب» را انتخاب کنید."
            : "ساخت حساب تأیید نشد. شناسه همین درخواست حفظ شده است؛ اطلاعات را تغییر ندهید و نتیجه را دوباره بررسی کنید.";
      setError(errorMessage);
      setSaving(false);
      return;
    }

    clearPendingAdminUserRequestId();
    setRequestId("");
    navigate("/panel/admin/users?provisioned=1");
  };

  return (
    <div dir="rtl" className="creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace">
      <main data-name="Main Content" className="aineh-review-main admin-user-workspace moon-users-friendly">
        <header className="aineh-page-header">
          <div >
            <p className="aineh-eyebrow">کاربران و نقش‌ها</p><h1>تعریف کاربر</h1>
            <p>مشخصات شخص را وارد کنید و دسترسی مناسب او را تعیین کنید.</p>
          </div>
          <div className="admin-users-actions">
            <Link className="admin-users-button admin-users-button-wide" to="/panel/admin/users">بازگشت به کاربران</Link>
          </div>
        </header>

        <form className="admin-users-create-form" onSubmit={submitUser}>
          <section className="aineh-review-card admin-user-definition moon-user-form-step">
            <div className="moon-user-step-heading"><span aria-hidden="true">۱</span><div><h2>مشخصات شخص</h2><p>نیازی نیست شخص از قبل در سامانه حساب داشته باشد.</p></div></div>

            <div className="admin-form-grid">
              <div className="admin-form-field">
                <label htmlFor="admin-person-name">نام و نام خانوادگی</label>
                <input id="admin-person-name" className="admin-form-input" value={displayName} onChange={(event) => setDisplayName(event.target.value)} placeholder="مثلاً علی رضایی" disabled={saving} required />
              </div>
              <div className="admin-form-field">
                <label htmlFor="admin-person-mobile">شماره موبایل</label>
                <input id="admin-person-mobile" className="admin-form-input" value={faDigits(mobile)} onChange={(event) => setMobile(normalizeMobile(event.target.value))} placeholder="۰۹۱۲۳۴۵۶۷۸۹" inputMode="numeric" dir="ltr" disabled={saving} required />
                {mobile && !mobileIsValid ? <small className="admin-field-error">شماره موبایل باید ۱۱ رقم و با ۰۹ شروع شود.</small> : null}
              </div>
              <div className="admin-form-field">
                <label htmlFor="admin-person-email">ایمیل</label>
                <input id="admin-person-email" className="admin-form-input" value={email} onChange={(event) => setEmail(event.target.value)} placeholder="name@example.com" type="email" dir="ltr" disabled={saving} required />
              </div>
            </div>

          </section>
          <section className="aineh-review-card moon-user-form-step">
            <div className="moon-user-step-heading"><span aria-hidden="true">۲</span><div><h2>نقش و مجموعه</h2><p>ابتدا نوع دسترسی و سپس سازمان مرتبط را انتخاب کنید.</p></div></div>

            <div className="admin-form-grid">
              <div className="admin-form-field">
                <label htmlFor="admin-user-role">نقش کاربری</label>
                <select
                  id="admin-user-role"
                  className="admin-form-input"
                  value={roleCode}
                  onChange={(event) => {
                    const nextRole = event.target.value;
                    setRoleCode(nextRole);
                    setOrganizationId("");

                  }}
                  disabled={loading || saving || roles.length === 0}
                  required
                >
                  <option value="">انتخاب نقش</option>
                  {roles.map((role) => <option value={role.code} key={role.roleId}>{assignableRoleLabels[role.code]}</option>)}
                </select>
              </div>

                <div className="admin-form-field">
                  <label htmlFor="admin-user-org">سازمان / مجموعه</label>
                  <select id="admin-user-org" className="admin-form-input" value={organizationId} onChange={(event) => setOrganizationId(event.target.value)} disabled={loading || saving || !selectedRole} required>
                    <option value="">{selectedRole?"انتخاب سازمان فعال":"ابتدا نقش را انتخاب کنید"}</option>
                    {organizationOptions.map((organization) => (
                      <option value={organization.organizationId} key={organization.organizationId}>{organization.name}</option>
                    ))}
                  </select>
                  {!loading && selectedRole && organizationOptions.length === 0 && (
                    <small>برای این نقش سازمان فعالی در فهرست نیست.</small>
                  )}
                  {!loading && newOrganizationType && (
                    <details className="moon-user-add-org" open={organizationName.trim()?true:undefined}>
                      <summary>سازمان مورد نظر در فهرست نیست؟</summary>
                      <label htmlFor="admin-new-organization">نام سازمان جدید برای این نقش</label>
                      <input id="admin-new-organization" className="admin-form-input"
                        value={organizationName} onChange={(event) => setOrganizationName(event.target.value)}
                        disabled={saving || creatingOrganization} />
                      <button type="button" className="admin-users-button"
                        disabled={saving || creatingOrganization || !organizationName.trim()}
                        onClick={addOrganization}>
                        {creatingOrganization ? "در حال ثبت…" : "افزودن سازمان"}
                      </button>
                    </details>
                  )}
                </div>
            </div>

            {error ? <p className="moon-user-form-error" role="alert">{error}</p> : null}
          </section>

          <section className="aineh-review-card moon-user-form-step moon-user-confirm-step">
            <div className="moon-user-step-heading"><span aria-hidden="true">۳</span><div><h2>مرور و تأیید نهایی</h2><p>پیش از ثبت، مشخصات و دسترسی را بررسی کنید.</p></div></div>
            <dl className="moon-user-review-summary">
              <div><dt>نام و نام خانوادگی</dt><dd>{displayName.trim()||"—"}</dd></div>
              <div><dt>شماره موبایل</dt><dd><bdi>{mobile?faDigits(mobile):"—"}</bdi></dd></div>
              <div><dt>ایمیل</dt><dd><bdi>{email.trim()||"—"}</bdi></dd></div>
              <div><dt>دسترسی</dt><dd>{selectedRole?assignableRoleLabels[selectedRole.code]:"—"}</dd></div>
              <div><dt>سازمان</dt><dd>{selectedOrganization?.name||"—"}</dd></div>
            </dl>
            <p className="moon-user-login-note">حساب با ورود پیامکی فعال می‌شود؛ نیازی به تعریف یا ارسال رمز موقت نیست. مالکیت شماره در زمان ورود احراز می‌شود.</p>
            <div className="moon-user-final-actions">
            <label className="admin-access-confirm"><input type="checkbox" checked={confirmed} disabled={saving} onChange={event=>setConfirmed(event.target.checked)} /> نقش و مجموعهٔ انتخاب‌شده را تأیید می‌کنم.</label>
            <button className="aineh-action primary" type="submit" disabled={loading || saving || !formIsValid}>{saving?"در حال بررسی…":requestId?"بررسی نتیجه ساخت حساب":"ثبت و تأیید دسترسی"}</button>
            <Link className="admin-users-button" to="/panel/admin/users">انصراف</Link>
            {requestId ? <p className="admin-form-actions-note" role="status">شناسه درخواست قبلی در این نشست حفظ شده است. برای بازیابی، همان مشخصات اولیه را وارد کنید.</p> : null}
            </div>
            <p className="moon-user-manager-note">برای تعیین مدیر آینه یا سازمان، از بخش <Link to="/panel/admin/users#manager-appointments">انتصاب مدیران</Link> استفاده کنید.</p>
          </section>
        </form>
      </main>
      <AdminSidebar active="users" shared />
    </div>
  );
}

import { useEffect, useState } from "react";
import { getValidSession, logout } from "../../../auth/oidc";
import { getCurrentIdentity } from "../../../auth/api";
import { apiRequest } from "../../../lib/api/client";
import { requireStartupContext } from "../projects/read-model";
import { StartupHeader } from "../StartupLayout";
import { AinehNotice } from "../../../panels/creative-house/AinehShell";

type Profile = {
  name: string;
  contactName: string;
  email: string;
  description: string;
  product?: string | null;
  team?: string | null;
  audience?: string | null;
  hasPitchDeck: boolean;
  hasLegalDocument: boolean;
  hasIdentityDocument: boolean;
};

export default function StartupSettings() {
  const [data, setData] = useState<{ name: string; representative?: string | null; profile?: Profile | null }>();
  const [error, setError] = useState(false);
  const [retry, setRetry] = useState(0);

  useEffect(() => {
    let active = true;
    setError(false);
    void (async () => {
      const session = await getValidSession();
      if (!session) throw new Error("session");
      const identity = await getCurrentIdentity(session);
      const member = requireStartupContext(identity);
      const profile = await apiRequest<Profile | null>("/api/v1/startup-panel/profile", {
        accessToken: session.accessToken, cache: "no-store",
      });
      if (active) setData({ name: member.organizationName, representative: identity.displayName, profile });
    })().catch(() => { if (active) setError(true); });
    return () => { active = false; };
  }, [retry]);

  const profile = data?.profile;
  return <div className="startup-view">
    <StartupHeader title="تنظیمات" subtitle="پروفایل استارتاپ و حساب کاربری" />
    {error ? <AinehNotice message="دریافت اطلاعات حساب انجام نشد." retry={() => setRetry(value => value + 1)} />
      : !data ? <p role="status">در حال دریافت حساب…</p> : <>
        <section className="aineh-review-card">
          <h2>اطلاعات استارتاپ</h2>
          <dl className="aineh-review-facts">
            <div><dt>نام استارتاپ</dt><dd>{data.name}</dd></div>
            <div><dt>نماینده حساب</dt><dd>{data.representative || profile?.contactName || "ثبت نشده"}</dd></div>
            {profile && <div><dt>ایمیل ثبت‌نام</dt><dd><bdi>{profile.email}</bdi></dd></div>}
          </dl>
          {profile ? <p className="whitespace-pre-wrap">{profile.description}</p> : <p>پرونده ثبت‌نام برای این حساب در دسترس نیست.</p>}
        </section>
        {profile && <>
          <section className="aineh-review-card">
            <h2>محصول و تیم</h2>
            <dl className="aineh-review-facts">
              <div><dt>محصول</dt><dd className="whitespace-pre-wrap">{profile.product || "ثبت نشده"}</dd></div>
              <div><dt>تیم</dt><dd className="whitespace-pre-wrap">{profile.team || "ثبت نشده"}</dd></div>
              <div><dt>مخاطبان</dt><dd>{profile.audience || "ثبت نشده"}</dd></div>
            </dl>
          </section>
          <section className="aineh-review-card">
            <h2>مدارک ثبتی</h2>
            <dl className="aineh-review-facts">
              <div><dt>فایل معرفی استارتاپ</dt><dd>{profile.hasPitchDeck ? "ثبت شده" : "ثبت نشده"}</dd></div>
              <div><dt>مدرک حقوقی</dt><dd>{profile.hasLegalDocument ? "ثبت شده" : "ثبت نشده"}</dd></div>
              <div><dt>مدرک هویتی نماینده</dt><dd>{profile.hasIdentityDocument ? "ثبت شده" : "ثبت نشده"}</dd></div>
            </dl>
          </section>
        </>}
      </>}
    <section className="aineh-review-card">
      <h2>امنیت حساب</h2>
      <p>ورود با کد یک‌بارمصرف پیامکی</p>
      <button className="aineh-action" type="button" onClick={logout}>خروج از سیستم</button>
    </section>
  </div>;
}

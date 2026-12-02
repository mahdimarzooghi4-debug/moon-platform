import { useEffect, useState, type ReactNode } from "react";
import { getValidSession, logout } from "../../../auth/oidc";
import { getCurrentIdentity } from "../../../auth/api";
import { apiRequest } from "../../../lib/api/client";
import { requireStartupContext } from "../projects/read-model";
import { StartupHeader } from "../StartupLayout";
import { AinehNotice } from "../../../panels/creative-house/AinehShell";

import { splitStartupDescription } from "../../../panels/creative-house/startup-evaluations/description-layout";
import { StartupShebaCard } from "./StartupShebaCard";
import "./settings.css";

function SettingField({ label, children, wide = false }: { label: string; children: ReactNode; wide?: boolean }) {
  return <div className={wide ? "startup-setting-field is-wide" : "startup-setting-field"}>
    <dt>{label}</dt>
    <dd>{children}</dd>
  </div>;
}

function DocumentStatus({ recorded }: { recorded: boolean }) {
  return <span className={recorded ? "startup-setting-status is-recorded" : "startup-setting-status"}>
    {recorded ? "ثبت‌شده" : "ثبت‌نشده"}
  </span>;
}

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
  const [data, setData] = useState<{ organizationId: string; name: string; representative?: string | null; profile?: Profile | null }>();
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
      if (active) setData({ organizationId: member.organizationId, name: member.organizationName, representative: identity.displayName, profile });
    })().catch(() => { if (active) setError(true); });
    return () => { active = false; };
  }, [retry]);

  const profile = data?.profile;
  const { narrative, groups } = splitStartupDescription(profile?.description);
  return <div className="startup-view">
    <StartupHeader title="تنظیمات" subtitle="پروفایل استارتاپ و حساب کاربری" />
    {error ? <AinehNotice message="دریافت اطلاعات حساب انجام نشد." retry={() => setRetry(value => value + 1)} />
      : !data ? <p role="status">در حال دریافت حساب…</p> : <div className="startup-settings-grid">
        <section className="aineh-review-card startup-settings-card is-wide">
          <h2>اطلاعات استارتاپ و نماینده</h2>
          <dl className="startup-setting-fields">
            <SettingField label="نام استارتاپ">{data.name}</SettingField>
            <SettingField label="نماینده حساب">{data.representative || profile?.contactName || "ثبت نشده"}</SettingField>
            {profile && <SettingField label="ایمیل ثبت‌نام"><bdi>{profile.email || "ثبت نشده"}</bdi></SettingField>}
            {narrative && <SettingField label="معرفی استارتاپ" wide>{narrative}</SettingField>}
          </dl>
          {!profile && <p className="aineh-muted">پرونده ثبت‌نام برای این حساب در دسترس نیست.</p>}
        </section>
        {profile && <>
          {groups.map(group => <section key={group.title} className="aineh-review-card startup-settings-card">
            <h2>{group.title}</h2>
            <dl className="startup-setting-fields">
              {group.fields.map((field, index) => <SettingField key={field.label + index} label={field.label} wide={field.wide}>
                {field.value.trim() || "ثبت نشده"}
              </SettingField>)}
            </dl>
          </section>)}
          <section className="aineh-review-card startup-settings-card">
            <h2>محصول و تیم</h2>
            <dl className="startup-setting-fields">
              <SettingField label="محصول">{profile.product || "ثبت نشده"}</SettingField>
              <SettingField label="مخاطبان">{profile.audience || "ثبت نشده"}</SettingField>
              <SettingField label="تیم" wide>{profile.team || "ثبت نشده"}</SettingField>
            </dl>
          </section>
          <section className="aineh-review-card startup-settings-card">
            <h2>مدارک ثبتی</h2>
            <dl className="startup-setting-fields">
              <SettingField label="فایل معرفی استارتاپ"><DocumentStatus recorded={profile.hasPitchDeck} /></SettingField>
              <SettingField label="مدرک حقوقی"><DocumentStatus recorded={profile.hasLegalDocument} /></SettingField>
              <SettingField label="مدرک هویتی نماینده"><DocumentStatus recorded={profile.hasIdentityDocument} /></SettingField>
            </dl>
          </section>
        </>}
        <StartupShebaCard key={data.organizationId} organizationId={data.organizationId} />
        <section className="aineh-review-card startup-settings-card">
          <h2>امنیت حساب</h2>
          <dl className="startup-setting-fields">
            <SettingField label="روش ورود" wide>کد یک‌بارمصرف پیامکی</SettingField>
          </dl>
          <button className="aineh-action startup-settings-logout" type="button" onClick={logout}>خروج از سیستم</button>
        </section>
      </div>}
  </div>;
}

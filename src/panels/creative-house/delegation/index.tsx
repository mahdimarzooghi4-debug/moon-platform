import {InternalUserRequests} from "../../../components/InternalUserRequests";
import {AinehShell,AinehIcon} from "../AinehShell";
import {PanelDelegation} from "../../../components/PanelDelegation";
import {PrincipalAcceptance} from "../../../components/PrincipalAcceptance";
import "./delegation.css";
export default function AinehDelegation(){return <AinehShell title="مدیریت اختیارات آینه" subtitle="مدیریت حکم، کاربران داخلی و دسترسی‌های عملیاتی">
<div className="aineh-delegation-layout">
  <article className="aineh-review-card aineh-delegation-card aineh-principal-card"><div className="aineh-delegation-icon"><AinehIcon name="nav-settings"/></div><PrincipalAcceptance panel="aineh"/></article>
  <article className="aineh-review-card aineh-delegation-card aineh-internal-card"><div className="aineh-delegation-icon"><AinehIcon name="kpi-startups"/></div><InternalUserRequests panel="aineh"/></article>
  <article className="aineh-review-card aineh-delegation-card aineh-permission-card"><div className="aineh-delegation-icon"><AinehIcon name="nav-settings"/></div><PanelDelegation panel="aineh"/></article>
</div></AinehShell>;}

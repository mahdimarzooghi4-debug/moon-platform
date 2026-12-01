import {UnifiedAinehUsers} from "./UnifiedAinehUsers";
import {AinehShell,AinehIcon} from "../AinehShell";
import {PrincipalAcceptance} from "../../../components/PrincipalAcceptance";
import "./delegation.css";
export default function AinehDelegation(){return <AinehShell title="مدیریت کاربران آینه" subtitle="تعریف کاربران و تعیین اختیارات عملیاتی">
<div className="aineh-delegation-layout">
  <article className="aineh-review-card aineh-delegation-card aineh-principal-card"><div className="aineh-delegation-icon"><AinehIcon name="nav-settings"/></div><PrincipalAcceptance panel="aineh"/></article>
  <article className="aineh-review-card aineh-delegation-card aineh-internal-card"><div className="aineh-delegation-icon"><AinehIcon name="kpi-startups"/></div><UnifiedAinehUsers/></article>
</div></AinehShell>;}

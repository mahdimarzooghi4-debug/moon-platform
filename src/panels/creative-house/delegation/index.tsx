import {InternalUserRequests} from "../../../components/InternalUserRequests";
import {AinehShell} from "../AinehShell";
import {PanelDelegation} from "../../../components/PanelDelegation";
import {PrincipalAcceptance} from "../../../components/PrincipalAcceptance";
import "../index.css";
export default function AinehDelegation(){return <AinehShell title="مدیریت اختیارات آینه" subtitle="انتصاب و تفویض دسترسی بر اساس قرارداد فعلی"><section className="aineh-review-card"><PrincipalAcceptance panel="aineh"/><InternalUserRequests panel="aineh"/><PanelDelegation panel="aineh"/></section></AinehShell>;}

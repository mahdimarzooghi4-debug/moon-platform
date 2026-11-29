import {Link} from "react-router-dom";
import {PanelDelegation} from "../../../components/PanelDelegation";
import {PrincipalAcceptance} from "../../../components/PrincipalAcceptance";
import "../index.css";
export default function AinehDelegation(){return <main dir="rtl" className="p-6"><Link to="/panel/creative-house/settings">بازگشت به تنظیمات آینه</Link><PrincipalAcceptance panel="aineh"/><PanelDelegation panel="aineh"/></main>;}

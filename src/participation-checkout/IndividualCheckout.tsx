import React, { useCallback, useMemo, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import CheckoutSidebar from "./CheckoutSidebar";
import ParticipantInfoCard, { type ParticipantIdentity } from "./ParticipantInfoCard";
import CheckoutFormCards from "./CheckoutFormCards";
import { CheckoutFooter, CheckoutHeader } from "./CheckoutChrome";
import { parseAmount } from "./checkout-utils";
import { fetchPublicProject, type PublicProject } from "../features/projects/public-api";

export default function IndividualCheckout() {
  const navigate = useNavigate();
  const { projectId = "" } = useParams();
  const [searchParams, setSearchParams] = useSearchParams();
  const amount = useMemo(() => parseAmount(searchParams.get("amount")), [searchParams]);
  const [participant, setParticipant] = useState<ParticipantIdentity>({ mobile: "", name: "", verified: false });
  const [project, setProject] = useState<PublicProject | null>(null);
  const [projectLoading, setProjectLoading] = useState(true);
  const [projectFailed, setProjectFailed] = useState(false);

  React.useEffect(() => {
    const controller = new AbortController();
    setProjectLoading(true);
    setProject(null);
    setProjectFailed(false);
    if (!projectId) {
      setProject(null);
      setProjectFailed(true);
      setProjectLoading(false);
      return () => controller.abort();
    }
    fetchPublicProject(projectId, controller.signal)
      .then((value) => { setProject(value); setProjectFailed(value === null); })
      .catch(() => { if (!controller.signal.aborted) setProjectFailed(true); })
      .finally(() => { if (!controller.signal.aborted) setProjectLoading(false); });
    return () => controller.abort();
  }, [projectId]);

  const projectPath = projectId ? `/projects/${projectId}` : "/projects";
  const companyPath = projectId ? `/panel/company/projects/${projectId}/participate` : "/projects";

  const handleAmountChange = useCallback((nextAmount: number) => {
    setSearchParams((previous) => {
      const next = new URLSearchParams(previous);
      next.set("amount", String(nextAmount));
      return next;
    }, { replace: true });
  }, [setSearchParams]);

  const handleParticipantChange = useCallback((identity: ParticipantIdentity) => {
    setParticipant(identity);
  }, []);

  const handlePay = () => {
    window.alert("درگاه پرداخت هنوز به سامانه متصل نشده است؛ مشارکت یا پرداختی ثبت نشد.");
  };

  return (
    <div className="main-container mah-individual-checkout mx-auto flex w-[1440px] max-w-full flex-col items-center bg-[#fcfbf8] text-right text-[#17324d]" dir="rtl">
      <CheckoutHeader projectTitle={project?.title ?? ""} onBack={() => navigate(projectPath)} />
      <main className="flex w-full items-start flex-col gap-8 px-[clamp(16px,8.33vw,120px)] pb-24 lg:flex-row" dir="ltr">
        <CheckoutSidebar amount={amount} project={project} onProject={() => navigate(projectPath)} onCompany={() => navigate(companyPath)} />
        <div className="flex w-full min-w-0 flex-1 flex-col gap-6 text-right" dir="rtl">
          {projectLoading ? <p role="status" className="w-full rounded-2xl bg-[#eaf5fd] p-4 text-right text-[#60758a]">در حال دریافت اطلاعات پروژه…</p> : projectFailed || !project ? <p role="alert" className="w-full rounded-2xl bg-[#fff1ef] p-4 text-right text-[#a9342b]">اطلاعات پروژه دریافت نشد یا پروژهٔ منتشرشده در دسترس نیست. از صفحهٔ پروژه دوباره وارد شوید.</p> : (project.isClosed || !project.receivingOrganization) ? <p role="alert" className="w-full rounded-2xl bg-[#fff8e8] p-4 text-right text-[#8b5a00]">{project.isClosed ? "این پروژه خاتمه یافته است." : "سازمان دریافت‌کنندهٔ این پروژه هنوز تعیین نشده است."}</p> : <>
          <ParticipantInfoCard onChange={handleParticipantChange} />
          <CheckoutFormCards
            amount={amount}
            project={project}
            onEditAmount={() => document.getElementById("participation-amount-options")?.scrollIntoView({ behavior: "smooth", block: "center" })}
            onChangeAmount={handleAmountChange}
            onHowItWorks={() => navigate("/how-it-works")}
            onTerms={() => navigate("/terms")}
            onPrivacy={() => navigate("/privacy-policy")}
            onPay={handlePay}
            onBack={() => navigate(projectPath)}
          />
          </>}
        </div>
      </main>
      <CheckoutFooter navigateTo={(path) => navigate(path)} />
    </div>
  );
}

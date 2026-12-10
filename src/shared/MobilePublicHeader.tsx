import { useEffect, useRef } from "react";

const links = [
  ["/", "صفحه اصلی"],
  ["/projects", "پروژه‌ها"],
  ["/startups", "استارتاپ‌ها"],
  ["/companies", "شرکت‌ها"],
  ["/contact", "تماس با ما"],
  ["/about", "درباره ما"],
] as const;

const supported = new Set(["/", "/startups", "/for-startups", "/companies", "/for-companies", "/about", "/projects", "/projects/variants/rural-women", "/contact", "/contact-support", "/news", "/faq", "/privacy-policy", "/terms", "/how-it-works", "/article-172-guide", "/impact", "/impact-overview", "/impact-reports"]);
const isCatalogLayout = (path: string) => /^(\/search(?:\/states\/(?:initial|loading|error|empty))?|\/startups-directory(?:\/[^/]+)?|\/startups\/directory|\/startups\/profile\/states\/(?:no-projects|unavailable)|\/404)$/.test(path) || /^\/startups\/[^/]+$/.test(path);
const isLiveDetail = (path: string) => /^\/(projects|news)\/[^/]+$/.test(path) || /^\/projects\/[^/]+\/impact-report$/.test(path);

const isListState = (path: string) => /^\/(?:projects\/states\/(?:loading|empty|error)|impact-reports\/states\/(?:loading|empty|no-results|error))$/.test(path);
const isReportState = (path: string) => /^\/projects\/impact-report\/states\/(?:final|pending)$/.test(path);

export function hasMobilePublicHeader(pathname: string) {
  const path = pathname.replace(/\/+$/, "") || "/";
  return supported.has(path) || isLiveDetail(path) || isCatalogLayout(path) || isListState(path) || isReportState(path);
}

export default function MobilePublicHeader({ pathname }: { pathname: string }) {
  const details = useRef<HTMLDetailsElement>(null);
  const path = pathname.replace(/\/+$/, "") || "/";
  useEffect(() => {
    if (details.current) details.current.open = false;
  }, [path]);
  if (!hasMobilePublicHeader(path)) return null;
  const active = path === "/contact-support" ? "/contact" : path.startsWith("/projects/") ? "/projects" : path.replace(/^\/for-/, "/");
  return (
    <header className="mah-mobile-public-header" data-catalog-layout={isReportState(path) ? "report-state" : isListState(path) ? "list-state" : isCatalogLayout(path) ? (path.startsWith("/search") ? "search" : "catalog") : undefined} dir="rtl" aria-label="سربرگ موبایل ماه">
      <div className="mah-mobile-header-top">
        <a href="/" aria-label="سامانه ماه، صفحه اصلی"><img src="/assets/codia/4T7A4AiY30.png" alt="ماه" width="137" height="46" /></a>
        <details ref={details} className="mah-mobile-menu" onKeyDown={event => {
          if (event.key === "Escape" && details.current?.open) {
            details.current.open = false;
            details.current.querySelector("summary")?.focus();
          }
        }}>
          <summary aria-label="منوی اصلی">
            <svg aria-hidden="true" width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><path d="M4 6h16M4 12h16M4 18h16" /></svg>
            <span>منو</span>
          </summary>
          <nav aria-label="ناوبری موبایل">
            {links.map(([href, label]) => <a key={href} href={href} aria-current={active === href ? "page" : undefined}>{label}</a>)}
          </nav>
        </details>
      </div>
      <div className="mah-mobile-header-actions">
        <a href="/auth">ورود کاربران</a>
        <a href="/projects">شروع مشارکت</a>
      </div>
    </header>
  );
}

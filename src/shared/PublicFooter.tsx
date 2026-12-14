import React, { useEffect, useLayoutEffect, useState } from "react";
import "./PublicFooter.css";
import { PUBLIC_FOOTER_CONTACT_UPDATED } from "./public-footer-contact-events";

const HIDDEN_PREFIXES = ["/panel/", "/auth", "/register/"];
const env = import.meta.env as Record<string, string | undefined>;
const apiBaseUrl = (env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");

type FooterContact = {
  phone: string | null;
  email: string | null;
  address: string | null;
  instagramUrl: string | null;
  linkedInUrl: string | null;
  telegramUrl: string | null;
  baleUrl: string | null;
};

const DEFAULT_FOOTER_CONTACT: FooterContact = {
  phone: "021-66485374",
  email: "info@mahcsr.ir",
  address: "تهران، خیابان انقلاب، خیابان رازی، کوچه شهبازیان، پلاک ۲۲",
  instagramUrl: null,
  linkedInUrl: null,
  telegramUrl: null,
  baleUrl: null,
};

function toPersianDigits(value: string) {
  return value.replace(/[0-9]/g, digit => "۰۱۲۳۴۵۶۷۸۹"[Number(digit)]);
}

function phoneHref(value: string) {
  const latin = value.replace(/[۰-۹]/g, digit => String("۰۱۲۳۴۵۶۷۸۹".indexOf(digit)))
    .replace(/[٠-٩]/g, digit => String("٠١٢٣٤٥٦٧٨٩".indexOf(digit)));
  const compact = latin.replace(/[^\d+]/g, "");
  if (!compact) return "";
  if (compact.startsWith("+")) return "tel:" + compact;
  if (compact.startsWith("0")) return "tel:+98" + compact.slice(1);
  return "tel:+" + compact;
}

function usePathname() {
  const [pathname, setPathname] = useState(() => window.location.pathname);

  useEffect(() => {
    const sync = () => setPathname(window.location.pathname);
    const onClick = () => window.setTimeout(sync, 0);

    window.addEventListener("popstate", sync);
    window.addEventListener("hashchange", sync);
    window.addEventListener("click", onClick);
    const timer = window.setInterval(sync, 750);

    return () => {
      window.removeEventListener("popstate", sync);
      window.removeEventListener("hashchange", sync);
      window.removeEventListener("click", onClick);
      window.clearInterval(timer);
    };
  }, []);

  return pathname;
}

function hasMountedRouteContent() {
  const app = document.getElementById("app");
  if (!app) return false;

  return Array.from(app.children).some(
    (child) => !(child instanceof HTMLElement && child.classList.contains("moon-shared-footer")),
  );
}

function useRouteContentReady() {
  const [ready, setReady] = useState(false);

  useLayoutEffect(() => {
    const app = document.getElementById("app");
    if (!app) return;

    const sync = () => setReady(hasMountedRouteContent());
    sync();

    const observer = new MutationObserver(sync);
    observer.observe(app, { childList: true });

    const hideBeforeNavigation = (event: MouseEvent) => {
      const target = event.target;
      if (!(target instanceof Element)) return;

      const anchor = target.closest<HTMLAnchorElement>("a[href]");
      if (!anchor) return;

      try {
        const destination = new URL(anchor.href, window.location.href);
        if (destination.origin !== window.location.origin) return;
        if (destination.pathname === window.location.pathname && destination.search === window.location.search) return;
        setReady(false);
      } catch {
        // Ignore malformed/non-navigation href values.
      }
    };

    const hideForHistoryNavigation = () => setReady(false);

    document.addEventListener("click", hideBeforeNavigation, true);
    window.addEventListener("popstate", hideForHistoryNavigation);

    return () => {
      observer.disconnect();
      document.removeEventListener("click", hideBeforeNavigation, true);
      window.removeEventListener("popstate", hideForHistoryNavigation);
    };
  }, []);

  return ready;
}

function shouldShowFooter(pathname: string) {
  if (pathname.includes("/print")) return false;
  return !HIDDEN_PREFIXES.some((prefix) => pathname === prefix || pathname.startsWith(prefix));
}

const FooterLink = ({ href, children }: { href: string; children: React.ReactNode }) => (
  <a className="moon-footer-link" href={href}>{children}</a>
);

export default function PublicFooter() {
  const pathname = usePathname();
  const routeContentReady = useRouteContentReady();
  const visible = shouldShowFooter(pathname) && routeContentReady;
  const [contact, setContact] = useState<FooterContact>(DEFAULT_FOOTER_CONTACT);

  useEffect(() => {
    let controller: AbortController | undefined;
    const loadContact = () => {
      controller?.abort();
      const requestController = new AbortController();
      controller = requestController;
      void fetch(apiBaseUrl + "/api/v1/public/footer-contact", {
        signal: requestController.signal,
        cache: "no-store",
        headers: { Accept: "application/json" },
      })
        .then(response => {
          if (!response.ok) throw new Error("footer_contact_unavailable");
          return response.json() as Promise<FooterContact>;
        })
        .then(value => {
          if (!requestController.signal.aborted) setContact({ ...DEFAULT_FOOTER_CONTACT, ...value });
        })
        .catch(() => {
          // Keep the last server-confirmed footer values if refresh is unavailable.
        });
    };
    loadContact();
    window.addEventListener(PUBLIC_FOOTER_CONTACT_UPDATED, loadContact);
    return () => {
      window.removeEventListener(PUBLIC_FOOTER_CONTACT_UPDATED, loadContact);
      controller?.abort();
    };
  }, [pathname]);

  useEffect(() => {
    document.documentElement.classList.toggle("moon-public-footer-active", visible);
    return () => document.documentElement.classList.remove("moon-public-footer-active");
  }, [visible]);

  if (!visible) return null;

  const safeSocialUrl = (value: string | null) => {
    if (!value) return null;
    try { const url = new URL(value); return (url.protocol === "https:" || url.protocol === "http:") && !url.username && !url.password ? url.href : null; }
    catch { return null; }
  };
  const socialItems = [
    { key: "instagram", url: contact.instagramUrl, src: "/assets/startups/icons/instagram.svg", label: "اینستاگرام" },
    { key: "linkedin", url: contact.linkedInUrl, src: "/assets/startups/icons/linkedin.svg", label: "لینکدین" },
    { key: "telegram", url: contact.telegramUrl, src: "/assets/telegram-brand.png", label: "تلگرام", className: "moon-footer-social-telegram" },
    { key: "bale", url: contact.baleUrl, src: "/assets/bale-brand.png", label: "بله", className: "moon-footer-social-bale" },
  ].flatMap(item => { const url = safeSocialUrl(item.url); return url ? [{...item,url}] : []; });

  return (
    <footer className="moon-shared-footer" dir="rtl">
      <div className="moon-shared-footer__inner">
        <div className="moon-shared-footer__grid">
          <section className="moon-footer-brand">
            <a className="moon-footer-logo-lockup" href="/" aria-label="بازگشت به صفحه اصلی سامانه ماه" style={{ display: "block" }}>
              <img className="moon-footer-logo" src="/assets/codia/2u7HsAp67E.png" alt="سامانه ماه" />
              <span className="moon-footer-logo-tagline">مسئولیت اجتماعی هوشمند</span>
            </a>
            <p>سامانه مشارکت در پروژه‌های دارای اثر اجتماعی با مسیر مالی شفاف و اثر قابل‌اندازه‌گیری.</p>
          </section>

          <nav className="moon-footer-column" aria-label="دسترسی سریع">
            <strong>دسترسی سریع</strong>
            <FooterLink href="/projects">پروژه‌ها</FooterLink>
            <FooterLink href="/companies">برای شرکت‌ها</FooterLink>
            <FooterLink href="/how-it-works">نحوه مشارکت</FooterLink>
            <FooterLink href="/register/startup">ثبت‌نام استارتاپ</FooterLink>
            <FooterLink href="/news">اخبار و رویدادها</FooterLink>
          </nav>

          <nav className="moon-footer-column" aria-label="پشتیبانی">
            <strong>پشتیبانی</strong>
            <FooterLink href="/contact">تماس با ما</FooterLink>
            <FooterLink href="/faq">سؤالات متداول</FooterLink>
          </nav>

          <nav className="moon-footer-column" aria-label="حقوقی">
            <strong>حقوقی</strong>
            <FooterLink href="/terms">قوانین و مقررات</FooterLink>
            <FooterLink href="/privacy-policy">حریم خصوصی</FooterLink>
          </nav>

          <section className="moon-footer-contact">
            <strong>ارتباط با ما</strong>
            {contact.phone && <div className="moon-footer-contact-row">
              <span>تلفن:</span>
              <a className="moon-footer-link" href={phoneHref(contact.phone)} aria-label="تماس با سامانه ماه">
                <bdi dir="ltr">{toPersianDigits(contact.phone)}</bdi>
              </a>
            </div>}
            {contact.email && <div className="moon-footer-contact-row">
              <span>ایمیل:</span>
              <a className="moon-footer-link" href={"mailto:" + contact.email}>
                <bdi dir="ltr">{contact.email}</bdi>
              </a>
            </div>}
            {contact.address && <p className="moon-footer-address">آدرس: {contact.address}</p>}
            {socialItems.length > 0 && <div className="moon-footer-socials" aria-label="شبکه‌های اجتماعی">
              {socialItems.map(item => <a key={item.key} href={item.url} target="_blank" rel="noopener noreferrer" aria-label={item.label}>
                <img className={item.className} src={item.src} alt="" />
              </a>)}
            </div>}
          </section>
        </div>

        <div className="moon-footer-bottom">
          <span>طراحی و توسعه با هدف ارتقای عدالت اجتماعی</span>
          <span>تمامی حقوق برای سامانه ماه محفوظ است.</span>
        </div>
      </div>
    </footer>
  );
}

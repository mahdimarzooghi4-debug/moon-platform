import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");

test("admin individual-participation navigation uses its dedicated route", () => {
  const router = read("src/app/router.tsx");
  const sidebar = read("src/features/admin-panel/components/AdminSidebar.tsx");
  assert.match(router, /AdminIndividualParticipationsPage = lazy\(\(\) => import\("\.\.\/features\/admin-panel\/individual-participations"\)\)/);
  assert.match(router, /path="\/panel\/admin\/individual-participations" element=\{lazyElement\(AdminIndividualParticipationsPage\)\}/);
  assert.match(sidebar, /to: "\/panel\/admin\/individual-participations"/);
  assert.doesNotMatch(sidebar, /to: "\/panel\/admin\/reports\/individual-participations"/);
});

test("individual participations never presents browser-local records as Production finance data", () => {
  const page = read("src/features/admin-panel/individual-participations/index.tsx");
  assert.match(page, /const isDevelopment = Boolean\(import\.meta\.env\.DEV\)/);
  assert.match(page, /if \(!isDevelopment\) return;/);
  assert.match(page, /if \(!isDevelopment\) \{/);
  assert.match(page, /read model رسمی و قابل اتکای Backend/);
  assert.match(page, /پیش‌نمایش توسعه؛ داده‌ها فقط از حافظه محلی همین مرورگر/);
});

test("Production CMS initial state does not flash local browser content", () => {
  const page = read("src/features/admin-panel/content/index.tsx");
  assert.match(page, /const localInitial = isDevelopment \? readAdminNews\(\) : \[\];/);
  assert.match(page, /useState<HeroVideoMeta \| null>\(\(\) => isDevelopment \? readHeroVideoMeta\(\) : null\)/);
  assert.match(page, /CMS Backend: در حال بررسی/);
  assert.match(page, /CMS Backend: در دسترس نیست/);
});

test("all central Moon admin pages use the same responsive Aineh workspace shell", () => {
  const pages = [
    ["src/features/admin-panel/content/index.tsx", "content"],
    ["src/features/admin-panel/settings/index.tsx", "settings"],
    ["src/features/admin-panel/access-policy/index.tsx", "settings"],
    ["src/features/admin-panel/individual-participations/index.tsx", "individual-participations"],
    ["src/features/admin-panel/support-requests/index.tsx", "support"],
  ];
  for (const [path, active] of pages) {
    const source = read(path);
    assert.match(source, /creative-house-dashboard aineh-live-review aineh-workspace startup-shared-workspace admin-shared-workspace/);
    assert.match(source, /data-name="Main Content"/);
    assert.match(source, new RegExp('AdminSidebar active="' + active + '" shared'));
  }
  const sidebar = read("src/features/admin-panel/components/AdminSidebar.tsx");
  assert.match(sidebar, /creative-house\/workspace\.css/);
  const css = read("src/features/admin-panel/shared-workspace.css");
  assert.match(css, /@media \(max-width: 900px\)/);
  assert.match(css, /@media \(max-width: 560px\)/);
  assert.match(css, /admin-users-table \{[\s\S]*overflow-x: auto/);
  assert.match(css, /admin-content-table \{[\s\S]*overflow-x: auto/);
});

test("Production CMS never reads or writes browser-local news or media stores", () => {
  const page = read("src/features/admin-panel/content/index.tsx");
  assert.match(page, /const localInitial = isDevelopment \? readAdminNews\(\) : \[\];/);
  assert.match(page, /if \(isDevelopment\) saveAdminNews\(/);
  assert.match(page, /if \(isDevelopment\) deleteAdminNews\(/);
  assert.match(page, /if \(isDevelopment\) \{[\s\S]*saveNewsImage\(/);
  assert.match(page, /if \(isDevelopment\) \{[\s\S]*removeNewsImage\(/);
  assert.match(page, /if \(isDevelopment\) \{[\s\S]*saveHeroVideo\(/);
  assert.match(page, /if \(isDevelopment\) \{[\s\S]*removeHeroVideo\(/);
  assert.match(page, /if \(isDevelopment\) \{[\s\S]*loadNewsImage\(/);
  assert.match(page, /if \(isDevelopment\) \{[\s\S]*loadHeroVideo\(/);
  assert.match(page, /CMS Backend: در حال بررسی/);
  assert.match(page, /CMS Backend: در دسترس نیست/);
});

test("admin user directory keeps local invitation previews out of Production and normalizes Persian digits", () => {
  const page = read("src/features/admin-panel/users/index.tsx");
  assert.match(page, /isDevelopment \? readAdminProvisioningRecords\(\) : \[\]/);
  assert.match(page, /normalizeSearchDigits\(query\.trim\(\)\)/);
  assert.match(page, /در Production از داده محلی استفاده نمی‌شود/);
});

test("footer save notifies the mounted public footer to refresh from the API", () => {
  const event = read("src/shared/public-footer-contact-events.ts");
  const editor = read("src/features/admin-panel/settings/FooterContactSettingsEditor.tsx");
  const footer = read("src/shared/PublicFooter.tsx");
  assert.match(event, /moon:public-footer-contact-updated/);
  assert.match(editor, /window\.dispatchEvent\(new Event\(PUBLIC_FOOTER_CONTACT_UPDATED\)\)/);
  assert.match(footer, /window\.addEventListener\(PUBLIC_FOOTER_CONTACT_UPDATED, loadContact\)/);
});

test("footer revision conflict exposes an explicit latest-version reload action", () => {
  const editor = read("src/features/admin-panel/settings/FooterContactSettingsEditor.tsx");
  assert.match(editor, /setRevisionConflict\(isRevisionConflict\(reason\)\)/);
  assert.match(editor, /revisionConflict && <button/);
  assert.match(editor, /بارگذاری آخرین نسخه/);
});

test("generic admin user creation preserves a request id for safe Keycloak recovery", () => {
  const form = read("src/features/admin-panel/users-new/index.tsx");
  const api = read("src/features/admin-panel/management-api.ts");
  assert.match(form, /window\.crypto\.randomUUID\(\)/);
  assert.match(form, /window\.sessionStorage\.setItem\(PENDING_ADMIN_USER_REQUEST_KEY, activeRequestId\)/);
  assert.match(form, /requestId: activeRequestId/);
  assert.match(form, /requestId\?"بررسی نتیجه ساخت حساب"/);
  assert.match(api, /requestId: string/);
  assert.match(api, /AdminUserProvisioningResult/);
  assert.doesNotMatch(form, /readApprovedStartupAccessQueue|setRoleCode\("startup"\)/);
  assert.match(form, /ورود پیامکی فعال می‌شود/);
});

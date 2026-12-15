import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";

const read = path => readFileSync(new URL("../" + path, import.meta.url), "utf8");

test("Moon admin user creation uses SMS-only activation and never requests a temporary password", () => {
  const page = read("src/features/admin-panel/users-new/index.tsx");
  const api = read("src/features/admin-panel/management-api.ts");
  const endpoint = read("backend/src/Moon.Platform.Api/Modules/AdminManagement/AdminManagementEndpoints.cs");
  assert.doesNotMatch(page, /temporaryPassword|رمز موقت \(/);
  assert.match(page, /رمز موقت ساخته یا ارسال نمی‌شود/);
  assert.match(page, /confirmAccess: confirmed/);
  assert.match(api, /requestId: string/);
  assert.match(endpoint, /AdminUserProvisioningService/);
});

test("Moon admin user creation retains the same request ID for safe recovery", () => {
  const page = read("src/features/admin-panel/users-new/index.tsx");
  const api = read("src/features/admin-panel/management-api.ts");
  assert.match(page, /window\.crypto\.randomUUID\(\)/);
  assert.match(page, /sessionStorage\.setItem\(PENDING_ADMIN_USER_REQUEST_KEY, activeRequestId\)/);
  assert.match(page, /requestId: activeRequestId/);
  assert.match(page, /بررسی نتیجه ساخت حساب/);
  assert.match(api, /AdminUserProvisioningResult/);
});

test("Moon admin user form normalizes and displays Persian mobile digits", () => {
  const page = read("src/features/admin-panel/users-new/index.tsx");
  assert.match(page, /value=\{faDigits\(mobile\)\}/);
  assert.match(page, /۰۹ شروع شود/);
  assert.match(page, /replace\(\/\[۰-۹\]/);
});

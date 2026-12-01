import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import ts from "typescript";

function moduleUrl(path, dependencies = {}) {
  let source = readFileSync(new URL("../" + path, import.meta.url), "utf8")
    .replace("import.meta.env", "({})");
  for (const [specifier, url] of Object.entries(dependencies)) {
    source = source.replace(JSON.stringify(specifier), JSON.stringify(url));
  }
  const { outputText } = ts.transpileModule(source, {
    compilerOptions: { module: ts.ModuleKind.ESNext, target: ts.ScriptTarget.ES2022 },
  });
  return "data:text/javascript;base64," + Buffer.from(outputText).toString("base64");
}

const oidcUrl = moduleUrl("src/auth/oidc.ts");
const { canAccessPanelPath, defaultPanelForRoles } = await import(oidcUrl);
const { panelRolesFromIdentity } = await import(moduleUrl("src/auth/api.ts", { "./oidc": oidcUrl }));
const manager = "creative_house_manager";
const membership = (roleCode, organizationType = "creative_house") => ({ roleCode, organizationType });
const panel = "/panel/creative-house";

function project(identityRoles, memberships, isActive = true) {
  return panelRolesFromIdentity({ identityRoles, memberships, isActive });
}

test("active scoped manager can open Aineh and reach it after sign-in", () => {
  const roles = project([manager, "default-roles-moon"], [membership(manager)]);
  assert.equal(defaultPanelForRoles(roles), panel);
  assert.equal(canAccessPanelPath(roles, panel + "/reports"), true);
  assert.equal(canAccessPanelPath(roles, "/panel/admin"), false);
});

test("incomplete or conflicting manager identity cannot open Aineh", () => {
  const cases = [
    project([manager], []),
    project([], [membership(manager)]),
    project([manager], [membership(manager, "organization")]),
    project([manager], [membership(manager)], false),
    project([manager, "product_owner"], [membership(manager)]),
    project(["product_owner"], [membership(manager)]),
    project([manager], [membership(manager), membership("evaluator")]),
    project(["creative_house_user"], [membership("creative_house_user")]),
  ];
  for (const roles of cases) assert.equal(canAccessPanelPath(roles, panel), false);
});

test("legacy-only and representative panel routing continue to work", () => {
  assert.equal(defaultPanelForRoles(project(["product_owner"], [])), panel);
  assert.equal(defaultPanelForRoles(project([], [membership("company", "company")])), "/panel/company");
});

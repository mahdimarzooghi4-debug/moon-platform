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
    project(["creative_house_user"], [membership(manager)]),
  ];
  for (const roles of cases) assert.equal(canAccessPanelPath(roles, panel), false);
});

test("legacy-only and representative panel routing continue to work", () => {
  assert.equal(defaultPanelForRoles(project(["product_owner"], [])), panel);
  assert.equal(defaultPanelForRoles(project([], [membership("company", "company")])), "/panel/company");
});

test("exact Aineh worker is restricted to own account and project workspace routes",()=>{
 const role="creative_house_user";
 const roles=project([role],[membership(role)]);
 assert.deepEqual(roles,[role]);
 assert.equal(defaultPanelForRoles(roles),panel+"/settings");
 for(const suffix of ["/settings","/project-evaluations","/milestone-evaluations","/reports"])
   assert.equal(canAccessPanelPath(roles,panel+suffix),true);
 for(const path of [panel,panel+"/delegation",panel+"/startup-evaluations",panel+"/evaluation-history","/panel/admin","/panel/organization"])
   assert.equal(canAccessPanelPath(roles,path),false);
 for(const candidate of [project([role,"system_admin"],[membership(role)]),project([role],[membership(role),membership("supervisor","emdad")]),project([role],[]),project([role],[membership(role)],false)])
   assert.deepEqual(candidate,[]);
});

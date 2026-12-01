import { CREATIVE_HOUSE_MANAGER_ROLE, ORGANIZATION_MANAGER_ROLE, type AuthSession } from "./oidc";

export type CurrentMembership = {
  membershipId: string;
  organizationId: string;
  organizationName: string;
  organizationType: string;
  roleCode: string;
  roleName: string;
};

export type CurrentIdentity = {
  userId: string;
  externalSubject: string;
  displayName?: string | null;
  isActive: boolean;
  identityRoles: string[];
  memberships: CurrentMembership[];
};

export class IdentityApiError extends Error {
  constructor(
    public readonly status: number,
    message: string,
  ) {
    super(message);
    this.name = "IdentityApiError";
  }
}

const env = import.meta.env as Record<string, string | undefined>;
const apiBaseUrl = (env.VITE_API_BASE_URL ?? "").replace(/\/$/, "");

async function identityRequest(
  path: string,
  session: AuthSession,
  init?: RequestInit,
): Promise<CurrentIdentity> {
  const response = await fetch(`${apiBaseUrl}${path}`, {
    ...init,
    headers: {
      Accept: "application/json",
      Authorization: `Bearer ${session.accessToken}`,
      ...(init?.headers ?? {}),
    },
  });

  if (!response.ok) {
    throw new IdentityApiError(response.status, `identity_api_${response.status}`);
  }

  return (await response.json()) as CurrentIdentity;
}

export function syncIdentity(session: AuthSession) {
  return identityRequest("/api/v1/session/sync", session, { method: "POST" });
}

export function getCurrentIdentity(session: AuthSession) {
  return identityRequest("/api/v1/me", session, { cache: "no-store" });
}

const GLOBAL_PANEL_ROLES = new Set([
  "system_admin",
  "product_owner",
  "evaluator",
  "finance",
  "supervisor",
]);

const governedPanelRoles = new Set([
  CREATIVE_HOUSE_MANAGER_ROLE,
  "creative_house_user",
  ORGANIZATION_MANAGER_ROLE,
  "organization_user",
  "moon_internal_user",
]);
const conflictingManagerRoles = new Set([...governedPanelRoles, ...GLOBAL_PANEL_ROLES, "auditor", "company", "startup"]);

export function panelRolesFromIdentity(identity: CurrentIdentity) {
  if (!identity.isActive) return [];

  const roles = new Set<string>();
  const hasGovernedIdentity = identity.identityRoles.some(role => governedPanelRoles.has(role))
    || identity.memberships.some(membership => governedPanelRoles.has(membership.roleCode));
  const ainehMemberships = identity.memberships.filter(membership => membership.organizationType === "creative_house");

  for (const membership of identity.memberships) {
    if (membership.roleCode.toLowerCase() !== "auditor" && !governedPanelRoles.has(membership.roleCode)) {
      roles.add(membership.roleCode);
    }
  }

  for (const role of identity.identityRoles) {
    if (GLOBAL_PANEL_ROLES.has(role)) {
      roles.add(role);
    }
  }

  // Worker navigation is exact and cannot retain any conflicting panel role.
  if(identity.identityRoles.includes("creative_house_user") || identity.memberships.some(m=>m.roleCode==="creative_house_user")){
    const exact=identity.identityRoles.includes("creative_house_user")
      && !identity.identityRoles.some(role=>role!=="creative_house_user"&&conflictingManagerRoles.has(role))
      && identity.memberships.length===1 && ainehMemberships.length===1
      && ainehMemberships[0].roleCode==="creative_house_user";
    return exact?["creative_house_user"]:[];
  }
  if (hasGovernedIdentity) {
    roles.delete("product_owner");
    roles.delete("evaluator");
    const hasConflictingRole = (managerRole: string) => identity.identityRoles.some(role =>
      role !== managerRole && conflictingManagerRoles.has(role));
    if (!hasConflictingRole(CREATIVE_HOUSE_MANAGER_ROLE) && identity.identityRoles.includes(CREATIVE_HOUSE_MANAGER_ROLE)
      && ainehMemberships.length === 1 && ainehMemberships[0].roleCode === CREATIVE_HOUSE_MANAGER_ROLE) {
      // Project APIs independently check the accepted designation and operation authority.
      roles.add(CREATIVE_HOUSE_MANAGER_ROLE);
    }
    const organizationMemberships = identity.memberships.filter(membership =>
      membership.organizationType === "emdad" || membership.organizationType === "supervisor");
    if (identity.identityRoles.includes(ORGANIZATION_MANAGER_ROLE)) {
      roles.delete("supervisor");
      if (!hasConflictingRole(ORGANIZATION_MANAGER_ROLE) && organizationMemberships.length === 1
        && organizationMemberships[0].roleCode === ORGANIZATION_MANAGER_ROLE) {
        roles.add(ORGANIZATION_MANAGER_ROLE);
      }
    }
  }

  return [...roles];
}

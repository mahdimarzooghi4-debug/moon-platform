"""Internal-user lifecycle against the disposable Moon API, PostgreSQL, and Keycloak."""
import json
from pathlib import Path
import subprocess
import urllib.error
import urllib.parse
import urllib.request
import uuid

API = "http://127.0.0.1:18084"
IDENTITY = "http://127.0.0.1:18083/identity"
REALM = IDENTITY + "/admin/realms/moon"


def call(url, token=None, method="GET", body=None, expected=200):
    headers = {"Accept": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    data = None
    if body is not None:
        headers["Content-Type"] = "application/json"
        data = json.dumps(body).encode()
    request = urllib.request.Request(url, data=data, method=method, headers=headers)
    try:
        response = urllib.request.urlopen(request, timeout=30)
    except urllib.error.HTTPError as error:
        response = error
    with response:
        assert response.status == expected, f"{method} {urllib.parse.urlsplit(url).path}: HTTP {response.status}, expected {expected}"
        raw = response.read()
        return json.loads(raw) if raw else None


def setup_keycloak():
    data = urllib.parse.urlencode(dict(grant_type="password", client_id="admin-cli",
                                      username="ci-admin", password="ci-only-admin-password")).encode()
    with urllib.request.urlopen(IDENTITY + "/realms/master/protocol/openid-connect/token",
                                data=data, timeout=20) as response:
        admin = json.load(response)["access_token"]
    provisioner = "moon-account-provisioner"
    call(REALM + "/clients", admin, "POST", {
        "clientId": provisioner, "secret": "ci-only-account-provisioning",
        "enabled": True, "publicClient": False, "serviceAccountsEnabled": True,
        "standardFlowEnabled": False, "directAccessGrantsEnabled": False,
    }, 201)
    client = call(REALM + "/clients?clientId=" + provisioner, admin)[0]
    service = call(REALM + "/clients/" + client["id"] + "/service-account-user", admin)
    manager = call(REALM + "/clients?clientId=realm-management", admin)[0]
    roles = [call(REALM + "/clients/" + manager["id"] + "/roles/" + role, admin)
             for role in ("manage-users", "view-realm", "view-clients")]
    call(REALM + "/users/" + service["id"] + "/role-mappings/clients/" + manager["id"],
         admin, "POST", roles, 204)
    return admin


def sql(statement):
    return subprocess.check_output(
        ["docker", "exec", "-i", "moon-ci-pg", "psql", "-U", "moonci", "-d", "moon_api",
         "-v", "ON_ERROR_STOP=1", "-qAt"], input=statement, text=True).strip()


def seed_manager(panel, manager_role, user, subject, central_subject):
    # All interpolated identifiers are canonical fixture UUIDs; the other
    # values are chosen by this test, never read from a request.
    org, member, appointed, accepted = (uuid.uuid4() for _ in range(4))
    user, subject, central_subject = map(uuid.UUID, (user, subject, central_subject))
    org_type = "creative_house" if panel == "aineh" else "emdad"
    scope = "aineh" if panel == "aineh" else f"organization:{org}"
    sql(f"""
        INSERT INTO moon.organizations ("Id","Name","Type","Status","CreatedAtUtc")
          VALUES ('{org}','CI {panel}','{org_type}','active',now());
        INSERT INTO moon.memberships ("Id","OrganizationId","RoleId","UserId","IsActive","CreatedAtUtc")
          SELECT '{member}','{org}', "Id", '{user}', true, now() FROM moon.roles WHERE "Code"='{manager_role}';
        INSERT INTO moon.principal_designation_events
          ("Id","ScopeKey","OrganizationId","Revision","PreviousEventId","Kind",
           "TargetUserId","TargetSubject","ActorSubject","EvidenceRef","CorrelationId","OccurredAtUtc")
          VALUES ('{appointed}','{scope}','{org}',1,NULL,'APPOINTED','{user}','{subject}',
                  '{central_subject}','ci-fixture','{appointed}',now()-interval '2 seconds'),
                 ('{accepted}','{scope}','{org}',2,'{appointed}','ACCEPTED','{user}','{subject}',
                  '{subject}','ci-fixture','{accepted}',now()-interval '1 second');
    """)
    return str(org)


def run(browser, login, fixture_users):
    admin = setup_keycloak()
    central_user = fixture_users["system_admin"]
    central = login(browser, central_user)
    call(API + "/api/v1/session/sync", central, "POST", {})
    for index, (panel, manager_role, internal_role) in enumerate((
        ("moon", "system_admin", "moon_internal_user"),
        ("aineh", "creative_house_manager", "creative_house_user"),
        ("organization", "organization_manager", "organization_user"),
    )):
        manager = fixture_users[manager_role]
        token = central if panel == "moon" else login(browser, manager)
        org = None
        if panel != "moon":
            identity = call(API + "/api/v1/session/sync", token, "POST", {})
            org = seed_manager(panel, manager_role, identity["userId"], manager["id"], central_user["id"])
        query = "?organizationId=" + org if org else ""
        endpoint = API + f"/api/v1/panel-access/{panel}/internal-user-requests"
        if org:
            call(endpoint + "/" + query, central, expected=403)
        if panel == "organization":
            assert call(API + "/api/v1/organization-panel/contexts", token)[0]["organizationId"] == org
        assert call(endpoint + "/" + query, token)["items"] == []
        mobile = f"0912000070{index}"
        definition = {"commandId": str(uuid.uuid4()), "mobile": mobile}
        account = call(endpoint + "/" + query, token, "POST", definition)
        assert account["state"] == "defined"
        assert call(endpoint + "/" + query, token, "POST", definition)["id"] == account["id"]
        path = endpoint + "/" + account["id"]
        call(path + "/activate" + query, token, "POST", {}, 409)
        approval = {"commandId": str(uuid.uuid4())}
        assert call(path + "/approve" + query, token, "POST", approval)["state"] == "approved_pending_provisioning"
        assert call(path + "/provision-disabled" + query, token, "POST", {})["state"] == "disabled_account_verified"
        users = call(REALM + "/users?" + urllib.parse.urlencode({"username": mobile, "exact": "true"}), admin)
        assert len(users) == 1 and users[0]["enabled"] is False
        subject = str(uuid.UUID(users[0]["id"]))
        assert sql(f'SELECT count(*) FROM moon.users WHERE "ExternalSubject"=\'{subject}\';') == "0"
        assert call(path + "/activate" + query, token, "POST", {})["state"] == "active"
        assert call(path + "/activate" + query, token, "POST", {})["state"] == "active"
        provisioned = call(REALM + "/users/" + subject, admin)
        assert provisioned["enabled"] and provisioned["username"] == mobile
        internal = login(browser, {"id": subject, "username": mobile, "realmRoles": [internal_role], "newInternalAccount": True})
        identity = call(API + "/api/v1/session/sync", internal, "POST", {})
        assert identity["isActive"] and internal_role in identity["identityRoles"]
        scope = [(m["organizationId"], m["roleCode"]) for m in identity["memberships"]]
        assert scope == ([(org, internal_role)] if org else [])
        call(endpoint + "/" + query, internal, expected=403)
        print(f"Real internal user lifecycle passed: {panel}", flush=True)

    inventory_sql = Path(__file__).resolve().parents[4] / "deploy/production/identity-migration-preview.sql"
    report = json.loads(sql(inventory_sql.read_text()))
    assert report["activeCreativeHouseContexts"] == 1
    for role in ("creative_house_manager", "organization_manager"):
        assert report["roles"][role] == {
            "activeMemberships": 1, "membershipsOnMultiScopeAccounts": 0, "matchingLatestAcceptance": 1
        }
    for role in ("creative_house_user", "organization_user"):
        assert report["roles"][role]["matchingLatestAcceptance"] == 0
    print("Read-only PostgreSQL identity migration inventory passed.", flush=True)

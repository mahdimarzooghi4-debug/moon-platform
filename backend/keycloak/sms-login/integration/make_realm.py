"""Derive a disposable realm from the committed production roles and client."""
import json
import pathlib
import sys
import uuid

source, destination = map(pathlib.Path, sys.argv[1:])
realm = json.loads(source.read_text())
realm.update(sslRequired="none", resetPasswordAllowed=False, rememberMe=False,
             bruteForceProtected=True)
web = next(c for c in realm["clients"] if c["clientId"] == "moon-web")
# Exercise an upgrade of an existing realm, not just a fresh import.
# The operator rehearsal installs this one mapper before browser tests.
web["protocolMappers"] = [m for m in web.get("protocolMappers", [])
                          if m["name"] != "moon-sms-consumption-proof-v1"]
web.update(redirectUris=["http://127.0.0.1:18081/callback"],
           webOrigins=["http://127.0.0.1:18081"],
           attributes={"pkce.code.challenge.method": "S256"})
roles = [r["name"] for r in realm["roles"]["realm"]]
assert set(roles) == {"product_owner", "evaluator", "company", "startup", "finance", "supervisor", "system_admin",
                      "creative_house_manager", "creative_house_user", "organization_manager", "organization_user", "moon_internal_user"}
realm["users"] = [
    {"id": str(uuid.uuid5(uuid.NAMESPACE_URL, "moon-ci-" + role)),
     "username": f"091200001{i:02d}", "enabled": True, "firstName": "CI", "lastName": "Test",
     "email": f"ci-{i}@example.invalid", "emailVerified": True, "realmRoles": [role],
     "requiredActions": []}
    for i, role in enumerate(roles)
]
realm["users"].append({"username": "09120000999", "enabled": False,
                       "firstName": "Disabled", "lastName": "CI", "email": "disabled@example.invalid",
                       "realmRoles": ["startup"]})
realm["users"].append({"username": "09120000998", "enabled": True,
                       "firstName": "Required", "lastName": "CI", "email": "required@example.invalid",
                       "realmRoles": ["startup"], "requiredActions": ["UPDATE_PASSWORD"]})
destination.write_text(json.dumps(realm))

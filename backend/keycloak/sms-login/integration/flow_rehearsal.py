"""Rehearse real client-only activation and rollback against disposable Keycloak."""
import hashlib
import importlib.util
import json
import os
import pathlib
import subprocess
import sys
import urllib.parse
import urllib.request

fixture, script = map(pathlib.Path, sys.argv[1:])
base = "http://127.0.0.1:18083/identity"
sha = "a" * 40
# CI-only temporary master administrator; no direct grants enabled on moon-web.
with urllib.request.urlopen(base + "/realms/master/protocol/openid-connect/token",
        data=urllib.parse.urlencode({"grant_type": "password", "client_id": "admin-cli",
                "username": "ci-admin", "password": "ci-only-admin-password"}).encode(),
        timeout=20) as response:
    token = json.load(response)["access_token"]
token_file = fixture / "admin.token"
fd = os.open(token_file, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
with os.fdopen(fd, "w") as f:
    f.write(token)
snapshot = fixture / "binding.json"
args = ["--base", base, "--token-file", str(token_file), "--snapshot", str(snapshot),
        "--release-sha", sha]
def invoke(action, extra, expect=True):
    result = subprocess.run([sys.executable, str(script), action, *args, *extra],
                            capture_output=True, text=True)
    assert (result.returncode == 0) == expect, result.stdout + result.stderr
    return result.stdout
try:
    # Inspect the same real disposable realm using the production read-only code.
    spec = importlib.util.spec_from_file_location("readiness", script.with_name("sms-account-readiness.py"))
    readiness = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(readiness)
    report = readiness.inspect(readiness.ReadOnlyAdmin(base, token_file), "http://127.0.0.1:18081")
    assert report["counts"]["total"] == 14
    for role in ("creative_house_manager", "creative_house_user", "organization_manager",
                 "organization_user", "moon_internal_user"):
        assert report["roles"][role]["enabled"] == 1
    assert report["counts"]["enabledDomainRequiredActions"] == 1
    assert report["counts"]["enabledDomainNoncanonical"] == 0
    assert report["roles"]["startup"]["disabled"] == 1
    assert report["roles"]["system_admin"]["enabled"] == 1
    assert report["humanChecks"]["mobileOwnership"] == "UNVERIFIED"
    print("Disposable Keycloak read-only account inventory verified.")
    invoke("prepare", [], False)
    invoke("prepare", ["--approve-sha", sha])
    raw = snapshot.read_bytes()
    saved = json.loads(raw)
    assert saved["browserOverride"] is None
    assert saved["defaultBrowserFlow"] != "moon-sms-login-v1"
    digest = hashlib.sha256(raw).hexdigest()
    evidence = ["--snapshot-digest", digest]
    approved = evidence + ["--approve-sha", sha]
    assert "PREVIOUS" in invoke("verify", evidence)
    invoke("activate", evidence + ["--approve-sha", "b" * 40], False)
    invoke("activate", ["--approve-sha", sha, "--snapshot-digest", "0" * 64], False)
    assert "ACTIVE" in invoke("activate", approved)
    assert "ACTIVE" in invoke("activate", approved)
    assert "PREVIOUS" in invoke("rollback", approved)
    assert "PREVIOUS" in invoke("rollback", approved)
    assert "PREVIOUS" in invoke("verify", evidence)
    # Deliberately break the candidate while it is bound. Activation/verify must
    # reject the damaged flow, but recovery must restore the pinned previous binding.
    assert "ACTIVE" in invoke("activate", approved)
    admin = base + "/admin/realms/moon"
    def call(path, method="GET", data=None):
        request = urllib.request.Request(admin + path, method=method,
            headers={"Authorization": "Bearer " + token, "Content-Type": "application/json"},
            data=None if data is None else json.dumps(data).encode())
        with urllib.request.urlopen(request, timeout=20) as response:
            raw = response.read()
            return json.loads(raw) if raw else None
    execution_path = "/authentication/flows/moon-sms-login-v1/executions"
    executions = call(execution_path)
    assert len(executions) == 1
    call("/authentication/executions/" + urllib.parse.quote(executions[0]["id"], safe=""), "DELETE")
    invoke("verify", evidence, False)
    invoke("activate", approved, False)
    assert "PREVIOUS" in invoke("rollback", approved)
    assert "PREVIOUS" in invoke("rollback", approved)
    client = call("/clients/" + urllib.parse.quote(saved["clientId"], safe=""))
    assert not (client.get("authenticationFlowBindingOverrides") or {}).get("browser")
    assert call("")["browserFlow"] == saved["defaultBrowserFlow"]
    # Repair the same unbound candidate flow for the subsequent browser suite.
    call(execution_path + "/execution", "POST", {"provider": "moon-sms-login", "priority": 10})
    assert "PREVIOUS" in invoke("verify", evidence)
    assert "ACTIVE" in invoke("activate", approved)
    assert "ACTIVE" in invoke("verify", evidence)
    print("Real Keycloak client-only activation and rollback rehearsal passed.")
    mapper_script = script.with_name("sms-proof-mapper.py")
    mapper_snapshot = fixture / "proof-mapper.json"
    mapper_args = ["--base", base, "--token-file", str(token_file), "--snapshot", str(mapper_snapshot),
                   "--release-sha", sha]
    def mapper(action, extra, expect=True):
        result = subprocess.run([sys.executable, str(mapper_script), action, *mapper_args, *extra],
                                capture_output=True, text=True)
        assert (result.returncode == 0) == expect, result.stdout + result.stderr
        return result.stdout
    mapper("prepare", [], False)
    mapper("prepare", ["--approve-sha", sha])
    prior = json.loads(mapper_snapshot.read_bytes())
    assert prior["previousMapperId"] is None
    mapper_digest = hashlib.sha256(mapper_snapshot.read_bytes()).hexdigest()
    mapper_evidence = ["--snapshot-digest", mapper_digest]
    mapper_approved = mapper_evidence + ["--approve-sha", sha]
    assert "ABSENT" in mapper("verify", mapper_evidence)
    mapper("activate", ["--approve-sha", sha, "--snapshot-digest", "0"*64], False)
    assert "PRESENT" in mapper("activate", mapper_approved)
    assert "PRESENT" in mapper("activate", mapper_approved)
    # Verify effective read-back and fail closed on broadened claim exposure.
    mapper_path = "/clients/" + urllib.parse.quote(saved["clientId"], safe="") + "/protocol-mappers/models"
    proof_mapper = next(m for m in call(mapper_path) if m["name"] == "moon-sms-consumption-proof-v1")
    assert proof_mapper["config"]["introspection.token.claim"] == "false"
    item_path = mapper_path + "/" + urllib.parse.quote(proof_mapper["id"], safe="")
    altered = dict(proof_mapper, config=dict(proof_mapper["config"], **{"introspection.token.claim": "true"}))
    call(item_path, "PUT", altered)
    try:
        mapper("verify", mapper_evidence, False)
        mapper("activate", mapper_approved, False)
        mapper("rollback", mapper_approved, False)
    finally:
        call(item_path, "PUT", proof_mapper)
    assert "PRESENT" in mapper("verify", mapper_evidence)
    assert "ABSENT" in mapper("rollback", mapper_approved)
    assert "ABSENT" in mapper("rollback", mapper_approved)
    assert "PRESENT" in mapper("activate", mapper_approved)
    assert "PRESENT" in mapper("verify", mapper_evidence)
    assert call("")["browserFlow"] == saved["defaultBrowserFlow"]
    print("Real existing-realm OTP proof mapper activation and rollback rehearsal passed.")
finally:
    token_file.unlink(missing_ok=True)

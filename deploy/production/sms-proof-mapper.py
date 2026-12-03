"""Private operator-only deployment of the exact moon-web OTP evidence mapper.

Never changes realm defaults, other mappers or authentication flow bindings.
An exclusive maintenance window and independent owner approval are required.
"""
import argparse
import hashlib
import importlib.util
import json
import os
import pathlib
import re
import sys

spec = importlib.util.spec_from_file_location("client_flow", pathlib.Path(__file__).with_name("sms-client-flow.py"))
common = importlib.util.module_from_spec(spec)
spec.loader.exec_module(common)
require, Admin, quote = common.require, common.Admin, common.quote
NAME = "moon-sms-consumption-proof-v1"
CLAIM = "moon_sms_proof"
EXPECTED = {
    "name": NAME, "protocol": "openid-connect",
    "protocolMapper": "oidc-usersessionmodel-note-mapper",
    "consentRequired": False,
    "config": {
        "user.session.note": "moon.sms.proof.v1", "claim.name": CLAIM,
        "jsonType.label": "String", "access.token.claim": "true",
        "id.token.claim": "false", "userinfo.token.claim": "false",
        "introspection.token.claim": "false",
    },
}
def digest(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, separators=(",", ":")).encode()).hexdigest()

def observe(admin):
    realm, client = admin.current()
    require((client.get("attributes") or {}).get("pkce.code.challenge.method") == "S256", "PKCE S256 required")
    path = "/clients/" + quote(client["id"]) + "/protocol-mappers/models"
    rows = admin.call(path)
    require(isinstance(rows, list), "Mapper inventory unavailable")
    matching = [x for x in rows if x.get("name") == NAME or (x.get("config") or {}).get("claim.name") == CLAIM]
    require(len(matching) <= 1, "Ambiguous OTP proof mapper")
    item = matching[0] if matching else None
    if item is not None:
        # Keycloak 26.7.3 returns effective mapper configuration and may omit
        # the deprecated consentRequired field. Explicitly disable introspection;
        # do not accept extra keys or mismatched claim destinations.
        require(all(item.get(k) == v for k, v in EXPECTED.items() if k != "consentRequired")
                and item.get("consentRequired", False) is False and isinstance(item.get("id"), str)
                and bool(item["id"]), "Unexpected OTP proof mapper; manual review required")
    # Keep only hashes of other mapper configurations in the private snapshot.
    others = sorted((x for x in rows if x not in matching), key=lambda x: x["id"])
    fixed = {"realmId": realm["id"], "clientId": client["id"],
             "realmDefaultBrowser": realm["browserFlow"], "otherMappersDigest": digest(others)}
    return fixed, path, item["id"] if item else None

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("command", choices=["prepare", "activate", "verify", "rollback"])
    parser.add_argument("--base", required=True)
    parser.add_argument("--token-file", required=True)
    parser.add_argument("--snapshot", required=True)
    parser.add_argument("--release-sha", required=True)
    parser.add_argument("--approve-sha")
    parser.add_argument("--snapshot-digest")
    args = parser.parse_args()
    require(re.fullmatch("[a-f0-9]{40}", args.release_sha), "Exact release SHA required")
    if args.command != "verify":
        require(args.approve_sha == args.release_sha, "Explicit matching release approval required")
    admin = Admin(args.base, args.token_file)
    fixed, path, current = observe(admin)
    if args.command == "prepare":
        require(not os.path.lexists(args.snapshot), "Snapshot already exists")
        require(observe(admin) == (fixed, path, current), "Mapper inventory changed during prepare")
        common.save_new(args.snapshot, dict(fixed, version=1, releaseSha=args.release_sha,
                                           base=args.base, previousMapperId=current))
        return
    raw = common.read_private(args.snapshot)
    require(hashlib.sha256(raw).hexdigest() == args.snapshot_digest, "Snapshot digest mismatch")
    saved = json.loads(raw)
    require(saved.get("version") == 1 and saved.get("base") == args.base
            and saved.get("releaseSha") == args.release_sha, "Snapshot target/release mismatch")
    require(all(saved.get(k) == v for k, v in fixed.items()), "Realm or unrelated mapper drift")
    prior = saved["previousMapperId"]
    require(prior is None or current == prior, "Existing mapper identity changed; refuse overwrite")
    if args.command == "activate" and current is None:
        admin.call(path, "POST", EXPECTED)
    elif args.command == "rollback" and prior is None and current is not None:
        # Observe the exact reviewed mapping immediately before removal.
        require(observe(admin) == (fixed, path, current), "Mapper drift before rollback")
        admin.call(path + "/" + quote(current), "DELETE")
    observed, _, after = observe(admin)
    require(observed == fixed, "Unrelated mapper or realm drift; inspect privately")
    if args.command == "activate":
        require(after is not None, "Mapper activation read-back failed")
    if args.command == "rollback":
        require(after == prior, "Mapper rollback read-back failed")
    print("OTP proof mapper: " + ("PRESENT" if after is not None else "ABSENT"))

if __name__ == "__main__":
    try:
        main()
    except (RuntimeError, OSError, ValueError, KeyError, TypeError) as e:
        print(str(e) if type(e) is RuntimeError else "Private mapper operation failed; inspect locally", file=sys.stderr)
        sys.exit(1)

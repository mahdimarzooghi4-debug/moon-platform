#!/usr/bin/env python3
"""Minimal configuration edit; preserve live SMS/OTP topology, validate resolved diff."""
import copy
import json
import pathlib
import re
import sys

SHA = "89d8ecc3a0f4c6362047a3e5f94724265453b5c9"
NEW = {
    "ExternalServices__Sms__PaymentConfirmationEnabled": "false",
    "ExternalServices__Sms__PaymentConfirmationTemplateId": "341233",
    "ExternalServices__Sms__GuestCheckoutEnabled": "false",
    "Reports__ProductionStorageEnabled": "false",
    "Reports__MaxArtifactBytes": "1048576",
    "Reports__AutomaticPublicationEnabled": "false",
    "Reports__NotificationPreparationEnabled": "false",
    "ExternalServices__Sms__ReportNotificationsEnabled": "false",
    "ExternalServices__Sms__ReportNotificationTemplateId": "811872",
    "ExternalServices__Sms__ReportPublicOrigin": "https://mahcsr.ir",
}
VOLUME = "moon-private-reports"
DEST = "/var/lib/moon/reports"

def prepare(compose, env):
    # The admitted live YAML is not replaced by repository YAML.
    api = re.search(r"(?ms)^  api:\s*\n.*?(?=^  [A-Za-z0-9_-]+:\s*$|\Z)", compose)
    assert api, "API service block not recognized"
    block = api.group()
    anchor = re.search(r"(?m)^    environment: &moon_api_environment[ \t]*$", block)
    assert anchor, "API environment anchor not recognized"
    for key in NEW:
        assert not re.search(r"(?m)^\s*" + re.escape(key) + r"\s*:", compose), "new setting already present"
    settings = "".join(f'\n      {key}: "{value}"' for key, value in NEW.items())
    block = block[:anchor.end()] + settings + block[anchor.end():]
    assert DEST not in compose and not re.search(r"(?m)^  moon-private-reports:", compose)
    mount = f"      - {VOLUME}:{DEST}\n"
    section = re.search(r"(?m)^    volumes:[ \t]*\n", block)
    if section:
        block = block[:section.end()] + mount + block[section.end():]
    else:
        section = re.search(r"(?m)^    expose:[ \t]*\n", block)
        assert section, "API expose block not recognized"
        block = block[:section.start()] + "    volumes:\n" + mount + block[section.start():]
    compose = compose[:api.start()] + block + compose[api.end():]
    top = re.search(r"(?m)^volumes:[ \t]*\n", compose)
    assert top, "volume declaration not recognized"
    compose = compose[:top.end()] + f"  {VOLUME}:\n" + compose[top.end():]
    for key in ("MOON_IMAGE_TAG", "MOON_API_IMAGE_TAG"):
        pat = r"(?m)^" + key + r"=.*$"
        assert len(re.findall(pat, env)) <= 1
        if re.search(pat, env):
            env = re.sub(pat, key + "=" + SHA, env)
        else:
            env = env.rstrip("\n") + "\n" + key + "=" + SHA + "\n"
    return compose, env

def validate(before, after):
    expected = copy.deepcopy(before)
    assert set(before["services"]) == {"api","web","migrate","moon-db","keycloak-db","moon-login-otp-db","keycloak","gateway"}, "unexpected topology"
    s = expected["services"]
    old = "dd55074fe49b9d8b84e066ad3dd08639b34fdae3"
    assert s["api"]["image"] == f"moon-platform/api:{old}"
    assert s["web"]["image"] == f"moon-platform/web:{old}"
    for name in ("api", "migrate"):
        e = s[name]["environment"]
        assert e.get("Database__MigrateOnStartup") == "false"
        assert e.get("Messaging__OutboxDispatchEnabled") == "false"
        assert e.get("ExternalServices__Payment__Provider") == "Disabled"
        assert not e.get("DATABASE_URL")
        assert "Host=moon-db;" in e["ConnectionStrings__Postgres"]
        assert "Database=moon;" in e["ConnectionStrings__Postgres"]
        assert "Username=moon;" in e["ConnectionStrings__Postgres"]
        for key in NEW:
            assert key not in e
        e.update(NEW)
        s[name]["image"] = f"moon-platform/api:{SHA}"
    assert s["migrate"]["environment"].get("Database__MigrateOnly") == "true"
    assert s["migrate"]["environment"]["ConnectionStrings__Postgres"] == s["api"]["environment"]["ConnectionStrings__Postgres"] + ";Search Path=public,moon"
    assert "migrations" in s["migrate"].get("profiles", [])
    assert s["api"]["environment"].get("Database__MigrateOnly", "false") == "false"
    s["web"]["image"] = f"moon-platform/web:{SHA}"
    actual_mounts = after["services"]["api"].get("volumes", [])
    matches = [v for v in actual_mounts if v.get("target") == DEST]
    assert len(matches) == 1
    mount = matches[0]
    assert mount.get("type") == "volume" and mount.get("source") == VOLUME
    assert not mount.get("read_only", False)
    s["api"].setdefault("volumes", []).append(mount)
    # Compose may canonicalize mount ordering.
    for model in (expected, after):
        model["services"]["api"]["volumes"].sort(key=lambda v: v["target"])
    assert VOLUME not in expected["volumes"]
    volume = after["volumes"][VOLUME]
    assert volume == {"name": "moon-platform-" + VOLUME} or volume == {"name": "moon-platform_" + VOLUME}
    expected["volumes"][VOLUME] = volume
    assert expected == after, "unapproved resolved configuration change"
    for name in ("api","web","moon-db","keycloak-db","moon-login-otp-db","keycloak"):
        assert not s[name].get("ports"), "unexpected published private port"
    print("LIVE_CONFIG_DIFF_VERIFIED")

def main():
    mode, *args = sys.argv[1:]
    if mode == "prepare":
        c, e, nc, ne = map(pathlib.Path,args)
        result = prepare(c.read_text(),e.read_text())
        for p, data in zip((nc,ne),result):
            with p.open("x") as f:
                f.write(data)
    elif mode == "validate":
        with open(args[0]) as a, open(args[1]) as b:
            validate(json.load(a),json.load(b))
    elif mode == "self-test":
        c = "services:\n  api:\n    environment: &moon_api_environment\n      KEEP: existing\n    expose:\n      - 8080\n  web:\n    image: web\nvolumes:\n  keep:\n"
        new, e = prepare(c,"MOON_IMAGE_TAG=old\nKEEP=secret\n")
        assert "KEEP: existing" in new and "  keep:" in new
        assert DEST in new and "KEEP=secret" in e and e.count(SHA)==2
        try:
            prepare(new,e)
        except AssertionError:
            pass
        else:
            raise AssertionError("duplicate patch accepted")
        print("CONFIG_EDIT_FIXTURES_VERIFIED")
    else:
        raise SystemExit(2)

if __name__ == "__main__":
    main()

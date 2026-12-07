#!/usr/bin/env python3
"""Read-only re-attestation of images loaded by workflow run 47809365845."""
import hashlib
import io
import json
import subprocess
import sys
import tarfile

SHA = "89d8ecc3a0f4c6362047a3e5f94724265453b5c9"
EXPECTED = {
    f"moon-platform/api:{SHA}": "sha256:dad5046cde7756880916aa3b9f4d0dec072affdb1a8de3f025bcb3095b802afc",
    f"moon-platform/web:{SHA}": "sha256:b782eff8eb2ec2bee8575e30aa4298e3a927596f9e24eae0901fc8b32cc45748",
}

def archive_config(stream, tag):
    # No extraction or temporary image archive on the server.
    manifest = None
    configs = {}
    with tarfile.open(fileobj=stream, mode="r|*") as archive:
        for member in archive:
            if not member.isfile() or member.size > 4 * 1024 * 1024:
                continue
            name = member.name.removeprefix("./")
            if name != "manifest.json" and not (
                name.endswith(".json") or name.startswith("blobs/sha256/")
            ):
                continue
            data = archive.extractfile(member).read()
            try:
                obj = json.loads(data)
            except (ValueError, UnicodeError):
                continue
            if name == "manifest.json":
                if manifest is not None:
                    raise ValueError("duplicate manifest")
                manifest = obj
            elif isinstance(obj, dict) and isinstance(obj.get("rootfs"), dict):
                if name in configs:
                    raise ValueError("duplicate image configuration")
                configs[name] = (
                    "sha256:" + hashlib.sha256(data).hexdigest(),
                    obj.get("os"), obj.get("architecture"),
                )
    if not isinstance(manifest, list):
        raise ValueError("missing Docker archive manifest")
    matches = [
        item for item in manifest
        if isinstance(item, dict) and tag in (item.get("RepoTags") or [])
    ]
    if len(matches) != 1:
        raise ValueError("image tag absent or ambiguous")
    config = matches[0]["Config"].removeprefix("./")
    return configs[config]

def verify_image(tag, expected):
    info = json.loads(subprocess.check_output(
        ["docker", "image", "inspect", tag], text=True
    ))
    if len(info) != 1:
        raise ValueError("ambiguous image")
    info = info[0]
    actual = info["Id"]
    if info.get("Os") != "linux" or info.get("Architecture") != "amd64":
        raise ValueError("unexpected image platform")
    print(f"IMAGE_INSPECT {tag} {actual}", flush=True)
    if actual == expected:
        print(f"IMAGE_ID_VERIFIED {tag} {expected}", flush=True)
        return
    # Image-store versions can expose a different ID. Do not waive identity:
    # compare the exact original build configuration digest to exported bytes.
    with subprocess.Popen(["docker", "image", "save", tag], stdout=subprocess.PIPE) as proc:
        digest, os_name, architecture = archive_config(proc.stdout, tag)
        if proc.wait() != 0:
            raise RuntimeError("docker image save failed")
    print(f"IMAGE_CONFIG_DIGEST {tag} {digest}", flush=True)
    if (digest, os_name, architecture) != (expected, "linux", "amd64"):
        raise ValueError("original build digest mismatch; do not activate")
    print(f"IMAGE_CONFIG_VERIFIED {tag} {digest}", flush=True)

def self_test():
    tag = next(iter(EXPECTED))
    config = json.dumps({"os":"linux","architecture":"amd64","rootfs":{"type":"layers","diff_ids":[]}}).encode()
    manifest = json.dumps([{"Config":"config.json","RepoTags":[tag],"Layers":[]}]).encode()
    buf = io.BytesIO()
    with tarfile.open(fileobj=buf, mode="w") as archive:
        for name, data in [("config.json", config), ("manifest.json", manifest)]:
            entry = tarfile.TarInfo(name)
            entry.size = len(data)
            archive.addfile(entry, io.BytesIO(data))
    raw = buf.getvalue()
    assert archive_config(io.BytesIO(raw), tag) == (
        "sha256:" + hashlib.sha256(config).hexdigest(), "linux", "amd64"
    )
    try:
        archive_config(io.BytesIO(raw), "wrong:tag")
    except ValueError:
        pass
    else:
        raise AssertionError("incorrect tag accepted")
    print("IMAGE_ATTESTATION_FIXTURES_VERIFIED")

if __name__ == "__main__":
    if sys.argv[1:] == ["--self-test"]:
        self_test()
    elif not sys.argv[1:]:
        for tag, expected in EXPECTED.items():
            verify_image(tag, expected)
        print("ORIGINAL_STAGED_IMAGES_ATTESTED")
    else:
        raise SystemExit(2)

#!/usr/bin/env python3
"""Read exact Docker archive image config without extracting layers."""
import hashlib
import json
import pathlib
import sys
import tarfile

TAG = "moon-platform/web:0206496898056a43d685dcefd54a108e9eefe074"

def config_from_archive(stream):
    manifest = None
    configs = {}
    with tarfile.open(fileobj=stream, mode="r|*") as archive:
        for member in archive:
            if not member.isfile() or member.size > 4 * 1024 * 1024:
                continue
            name = member.name.removeprefix("./")
            if name != "manifest.json" and not (name.endswith(".json") or name.startswith("blobs/sha256/")):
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
                    raise ValueError("duplicate configuration")
                configs[name] = data
    if not isinstance(manifest, list):
        raise ValueError("missing manifest")
    matches = [m for m in manifest if isinstance(m, dict) and TAG in (m.get("RepoTags") or [])]
    if len(matches) != 1:
        raise ValueError("incorrect or ambiguous image tag")
    data = configs[matches[0]["Config"].removeprefix("./")]
    obj = json.loads(data)
    if obj.get("os") != "linux" or obj.get("architecture") != "amd64":
        raise ValueError("unexpected platform")
    if not obj["rootfs"].get("diff_ids"):
        raise ValueError("missing layer identity")
    return data

if __name__ == "__main__":
    data = config_from_archive(sys.stdin.buffer)
    pathlib.Path(sys.argv[1]).write_bytes(data)
    print("ARCHIVE_CONFIG_DIGEST sha256:" + hashlib.sha256(data).hexdigest())

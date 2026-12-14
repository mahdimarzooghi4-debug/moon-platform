# 2026-12-14 production incident follow-up

Owner confirmed login and the approved cover in the browser after the live incident mitigation.

- The shared Caddy gateway resolved the generic keycloak alias on the other project network. The live Moon route was changed to moon-platform-keycloak-1:8080, preserving the other site's routes; public OIDC and the other homepage returned HTTP 200.
- A restart exposed a stale bind source in a disposable .sms-transfer checkout. The operator restored a verified realm file at the existing source and started the same custom image. This is a temporary recovery, not a durable container definition.
- The active API and web baseline was 0fd45130925f202fc9049bad5e08109e6de76feb. The active web container received the approved image in its writable layer; both old filenames were backed up, and the public asset matched. Browser cache required a refresh.
- The source cover is the approved Git blob b45dda1682a7217a4ce044f62f9e09f884951e0d. The new versioned URL is /assets/mah-hero/landing-b45dda16.webp; build verifies exact bytes. No duplicate headline overlay.

## Release gate (no automatic production cutover)

Main and the live baseline are divergent. Do not deploy main or retry the old pinned 03e2ba13 release to resolve this incident. Preserve the active native video behavior and all live API/schema/identity contracts by building any web-only release from the exact attested live baseline with the approved asset change only. Confirm real playback and all login entrypoints before and after cutover.

The repository Caddyfile is a Moon-only template, not the live multi-domain gateway file. Never replace the live Caddyfile wholesale. Preserve the other domains, private admin restrictions and Mehrad callback route. Validate a minimal diff, backup and rollback, public issuer and JWKS, and the other site's authentication before acceptance.

Before recreating Keycloak, privately attest the actual custom image, command, networks, database, OTP provider/flow, and existing mount file hash. Stage the matching verified realm JSON at a stable operator-owned path (MOON_REALM_IMPORT_FILE); confirm regular file, correct digest, read-only bind, database backup and restore plan. Do not use the stock image from this historical compose template to replace the active custom image. Do not reset or import over existing account data. The live mount is not yet permanently fixed; require operator-approved coordinated recreation and login verification.

No production deployment is authorized by this change.

The durable template uses the project-specific frontend network alias `moon-keycloak-identity` instead of a generated container name. The CI integration container declares the same alias and exercises the unmodified production Caddyfile. The existing live Caddyfile still points to `moon-platform-keycloak-1`; do not switch it to the new alias until that alias has been verified on the live Keycloak network. Retain the current live fix meanwhile.

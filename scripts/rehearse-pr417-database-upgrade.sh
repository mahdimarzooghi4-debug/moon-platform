#!/usr/bin/env bash
# CI-only disposable PostgreSQL 18 service. Never accepts a production connection string or host.
set -Eeuo pipefail
umask 077
[[ "${GITHUB_ACTIONS:-}" == true && "${CI:-}" == true ]]
container="${MOON_REHEARSAL_POSTGRES_CONTAINER:?CI postgres service required}"
[[ "$container" =~ ^[a-f0-9]{64}$ ]]
[[ "$(docker inspect -f '{{.Config.Image}}' "$container")" == postgres:18 ]]
[[ "$(docker inspect -f '{{.State.Running}}' "$container")" == true ]]
docker port "$container" 5432/tcp | grep -Eq ':5432$'
cd "$(dirname "$0")/.."
root="$(pwd)"
tmp="$(mktemp -d)"
suffix="$(tr -d '-' </proc/sys/kernel/random/uuid)"
source_db="moon_rehearsal_${suffix}_source"
before_db="moon_rehearsal_${suffix}_before"
after_db="moon_rehearsal_${suffix}_after"
baseline=20261203153000_AdminUserProvisioningRequests
latest=20261207143000_TaxCertificateSignatureTruncateGuard
cleanup(){
  for database in "$source_db" "$before_db" "$after_db"; do
    [[ "$database" =~ ^moon_rehearsal_[a-f0-9]{32}_(source|before|after)$ ]] || continue
    docker exec "$container" dropdb -U moon --if-exists --force "$database" >/dev/null 2>&1 || true
  done
  rm -rf -- "$tmp"
}
trap cleanup EXIT
for database in "$source_db" "$before_db" "$after_db"; do
  docker exec "$container" createdb -U moon -T template0 "$database"
done
query(){ local db="$1"; shift; docker exec -i "$container" psql -X -v ON_ERROR_STOP=1 -At -U moon -d "$db" "$@"; }
migrate(){
  local db="$1" target="$2"
  local conn="Host=127.0.0.1;Port=5432;Database=$db;Username=moon;Password=moon-ci-only;Pooling=false;Search Path=public,moon"
  (cd "$root/backend"; unset DATABASE_URL; export ConnectionStrings__Postgres="$conn"
    dotnet ef database update "$target" --project src/Moon.Platform.Api/Moon.Platform.Api.csproj --startup-project src/Moon.Platform.Api/Moon.Platform.Api.csproj --configuration Release --no-build --connection "$conn")
}
history(){ query "$1" -c 'SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId"'; }
# List and hash every original application table (including empty ones), in a stable order.
# Synthetic fixture only; outputs are local to CI and removed by the trap.
snapshot(){
  local db="$1" tables="$2"
  while IFS= read -r table; do
    [[ "$table" =~ ^[a-z_][a-z0-9_]*$ ]]
    query "$db" -c "SELECT '$table', count(*), md5(COALESCE(string_agg(to_jsonb(t)::text, E'\\n' ORDER BY to_jsonb(t)::text),'')) FROM moon.\"$table\" t"
  done < "$tables"
}
dump(){
  docker exec "$container" pg_dump -U moon -d "$1" -Fc > "$2"
  test -s "$2"
  (cd "$tmp"; sha256sum "$(basename "$2")" > "$(basename "$2").sha256"; sha256sum -c "$(basename "$2").sha256")
  docker exec -i "$container" pg_restore --list < "$2" >/dev/null
}
restore(){ docker exec -i "$container" pg_restore --exit-on-error --no-owner --no-privileges -U moon -d "$1" < "$2"; }
tables(){ query "$1" -c "SELECT tablename FROM pg_tables WHERE schemaname='moon' ORDER BY tablename"; }

migrate "$source_db" "$baseline"
history "$source_db" > "$tmp/baseline.history"
[[ "$(tail -n1 "$tmp/baseline.history")" == "$baseline" ]]
tables "$source_db" > "$tmp/baseline.tables"
# All data is invented solely for the disposable migration/restore rehearsal, not operational evidence.
query "$source_db" <<'SQL'
INSERT INTO moon.organizations ("Id","Name","Type","Status","CreatedAtUtc") VALUES
 ('10000000-0000-4000-8000-000000000001','Fixture startup','startup','active','2026-12-01T00:00:00Z'),
 ('10000000-0000-4000-8000-000000000002','Fixture recipient','supervisor','active','2026-12-01T00:00:00Z'),
 ('10000000-0000-4000-8000-000000000003','Fixture company','company','active','2026-12-01T00:00:00Z');
INSERT INTO moon.projects ("Id","OrganizationId","Status","CurrentVersionNumber","CreatedBySubject","CreatedAtUtc")
 VALUES ('20000000-0000-4000-8000-000000000001','10000000-0000-4000-8000-000000000001','draft',1,'fixture','2026-12-01T00:00:00Z');
INSERT INTO moon.project_versions ("Id","ProjectId","VersionNumber","Title","Description","IsLocked","CreatedBySubject","CreatedAtUtc","FundingTargetMinor","FundingTargetCurrency")
 VALUES ('30000000-0000-4000-8000-000000000001','20000000-0000-4000-8000-000000000001',1,'Fixture project','Synthetic rehearsal',false,'fixture','2026-12-01T00:00:00Z',1000000,'IRR');
INSERT INTO moon.project_receiving_organizations ("ProjectId","AssociationId","RegisteredOrganizationId","ReviewedVersionNumber","SelectedBySubject","CorrelationId","SelectedAtUtc")
 VALUES ('20000000-0000-4000-8000-000000000001','40000000-0000-4000-8000-000000000001','10000000-0000-4000-8000-000000000002',1,'fixture','fixture-association','2026-12-01T01:00:00Z');
INSERT INTO moon.official_account_events ("Id","OrganizationId","Revision","PreviousEventId","Kind","AccountRef","ActorSubject","EvidenceRef","CorrelationId","OccurredAtUtc") VALUES
 ('50000000-0000-4000-8000-000000000001','10000000-0000-4000-8000-000000000002',1,NULL,'REGISTERED','60000000-0000-4000-8000-000000000001','fixture','fixture-registration','fixture-registration','2026-12-01T01:00:00Z'),
 ('50000000-0000-4000-8000-000000000002','10000000-0000-4000-8000-000000000002',2,'50000000-0000-4000-8000-000000000001','VERIFIED','60000000-0000-4000-8000-000000000001','fixture','fixture-verification','fixture-verification','2026-12-01T02:00:00Z');
INSERT INTO moon.direct_funding_receipts ("Id","ProjectId","ProjectVersionId","AssociationId","OrganizationId","AccountRef","AccountVerificationEventId","ContributorRef","ContributorKind","AmountRial","ReceivedAtUtc","TransactionFingerprint","EvidenceRef","ReconciliationEvidenceRef","ActorSubject","CommandId","RecordedAtUtc")
 VALUES ('70000000-0000-4000-8000-000000000001','20000000-0000-4000-8000-000000000001','30000000-0000-4000-8000-000000000001','40000000-0000-4000-8000-000000000001','10000000-0000-4000-8000-000000000002','60000000-0000-4000-8000-000000000001','50000000-0000-4000-8000-000000000002','10000000-0000-4000-8000-000000000003','COMPANY',123450,'2026-12-01T03:00:00Z',repeat('a',64),'fixture-receipt','fixture-reconciliation','fixture','80000000-0000-4000-8000-000000000001','2026-12-01T03:01:00Z');
INSERT INTO moon.audit_events ("Id","ActorSubject","Action","SubjectType","SubjectId","OrganizationId","ProjectId","AfterJson","CorrelationId","OccurredAtUtc")
 VALUES ('90000000-0000-4000-8000-000000000001','fixture','funding.direct_receipt.reconciled','direct_receipt','70000000-0000-4000-8000-000000000001','10000000-0000-4000-8000-000000000002','20000000-0000-4000-8000-000000000001','{}','80000000-0000-4000-8000-000000000001','2026-12-01T03:01:00Z');
SQL
snapshot "$source_db" "$tmp/baseline.tables" > "$tmp/baseline.data"
dump "$source_db" "$tmp/before.dump"
# Recovery from the pre-upgrade backup into a NEW database; never destructive restore in place.
restore "$before_db" "$tmp/before.dump"
history "$before_db" > "$tmp/before.history"
diff -u "$tmp/baseline.history" "$tmp/before.history"
tables "$before_db" > "$tmp/before.tables"
diff -u "$tmp/baseline.tables" "$tmp/before.tables"
snapshot "$before_db" "$tmp/baseline.tables" > "$tmp/before.data"
diff -u "$tmp/baseline.data" "$tmp/before.data"
cat "$tmp/baseline.history" > "$tmp/expected.history"
printf '%s\n' 20261206180500_TaxCertificateSignatureArtifacts 20261207123000_GuestCheckoutMobileChallenges 20261207133000_DirectPaymentSmsEvidence "$latest" >> "$tmp/expected.history"
for db in "$source_db" "$before_db"; do
  migrate "$db" "$latest"
  history "$db" > "$tmp/$db.history"
  diff -u "$tmp/expected.history" "$tmp/$db.history"
  snapshot "$db" "$tmp/baseline.tables" > "$tmp/$db.data"
  diff -u "$tmp/baseline.data" "$tmp/$db.data"
done
tables "$source_db" > "$tmp/after.tables"
# Verify the new tables and protect persisted evidence even after the second backup/restore.
query "$source_db" <<'SQL'
INSERT INTO moon.audit_events ("Id","ActorSubject","Action","SubjectType","SubjectId","CorrelationId","OccurredAtUtc")
 VALUES ('90000000-0000-4000-8000-000000000002','fixture','tax_certificate.signature_approved','tax_certificate_signature','10000000-0000-4000-8000-000000000002','fixture-signature','2026-12-02T00:00:00Z');
INSERT INTO moon.tax_certificate_signature_artifacts ("RevisionId","Data")
 VALUES ('90000000-0000-4000-8000-000000000002',decode('010203','hex'));
INSERT INTO moon.guest_checkout_mobile_challenges ("Id","ProjectId","MobileDigest","AddressDigest","CodeDigest","CreatedAtUtc","CodeExpiresUtc")
 VALUES ('a0000000-0000-4000-8000-000000000001','20000000-0000-4000-8000-000000000001',repeat('a',64),repeat('b',64),repeat('c',64),'2026-12-02T00:00:00Z','2026-12-02T00:02:00Z');
INSERT INTO moon.direct_payment_sms_evidence ("ReceiptId","Mobile","BankReference")
 VALUES ('70000000-0000-4000-8000-000000000001','09000000000','fixture-bank-reference');
SQL
snapshot "$source_db" "$tmp/after.tables" > "$tmp/after.data"
dump "$source_db" "$tmp/after.dump"
restore "$after_db" "$tmp/after.dump"
history "$after_db" > "$tmp/restored.history"
diff -u "$tmp/expected.history" "$tmp/restored.history"
tables "$after_db" > "$tmp/restored.tables"
diff -u "$tmp/after.tables" "$tmp/restored.tables"
snapshot "$after_db" "$tmp/after.tables" > "$tmp/restored.data"
diff -u "$tmp/after.data" "$tmp/restored.data"
query "$after_db" <<'SQL'
DO $$
BEGIN
  BEGIN
    TRUNCATE moon.tax_certificate_signature_artifacts;
    RAISE EXCEPTION 'signature truncation unexpectedly succeeded';
  EXCEPTION WHEN check_violation THEN NULL;
  END;
  BEGIN
    DELETE FROM moon.direct_payment_sms_evidence;
    RAISE EXCEPTION 'payment evidence deletion unexpectedly succeeded';
  EXCEPTION WHEN check_violation THEN NULL;
  END;
  BEGIN
    UPDATE moon.direct_funding_receipts SET "AmountRial"=1;
    RAISE EXCEPTION 'receipt modification unexpectedly succeeded';
  EXCEPTION WHEN check_violation THEN NULL;
  END;
END $$;
SQL
snapshot "$after_db" "$tmp/after.tables" > "$tmp/guarded.data"
diff -u "$tmp/after.data" "$tmp/guarded.data"
echo "PR417_BASELINE_UPGRADE_AND_RESTORE_VERIFIED"
printf '### PR #417 database rehearsal\n\n- Baseline migration: %s\n- Candidate migration: %s\n- Original tables compared: %s\n- Upgraded tables compared: %s\n- Pre/post backup restore and immutable guards: PASS\n- Disposable synthetic PostgreSQL only; no production admission.\n' "$baseline" "$latest" "$(wc -l < "$tmp/baseline.tables")" "$(wc -l < "$tmp/after.tables")" >> "$GITHUB_STEP_SUMMARY"

# Follow-up news schema upgrade from the exact published PR417 baseline.
query "$after_db" <<'SQL'
INSERT INTO moon.admin_news_articles ("Id","Title","Summary","Status","UpdatedAtUtc")
VALUES ('news-legacy-fixture','عنوان قبلی','هدلاین قبلی','published','2026-12-07T08:00:00Z');
SQL
news_before=$(query "$after_db" -c "SELECT to_jsonb(t)::text FROM moon.admin_news_articles t WHERE \"Id\"='news-legacy-fixture'")
migrate "$after_db" 20261207160000_AdminNewsArticleBody
history "$after_db" > "$tmp/news-upgrade.history"
cp "$tmp/expected.history" "$tmp/news-expected.history"
printf '%s\n' 20261207160000_AdminNewsArticleBody >> "$tmp/news-expected.history"
diff -u "$tmp/news-expected.history" "$tmp/news-upgrade.history"
news_after=$(query "$after_db" -c "SELECT (to_jsonb(t)-'Body')::text FROM moon.admin_news_articles t WHERE \"Id\"='news-legacy-fixture' AND \"Body\" IS NULL")
test "$news_before" = "$news_after"
query "$after_db" -c "UPDATE moon.admin_news_articles SET \"Body\"='شرح کامل مستقل' WHERE \"Id\"='news-legacy-fixture'" >/dev/null
test "$(query "$after_db" -c "SELECT \"Summary\" || '|' || \"Body\" FROM moon.admin_news_articles WHERE \"Id\"='news-legacy-fixture'")" = 'هدلاین قبلی|شرح کامل مستقل'
echo NEWS_BODY_UPGRADE_AND_LEGACY_HEADLINE_VERIFIED

# Verify schema 49 retains the original article and supports independently numbered images.
query "$after_db" -c "UPDATE moon.admin_news_articles SET \"ImageData\"=decode('010203','hex'),\"ImageContentType\"='image/png' WHERE \"Id\"='news-legacy-fixture'" >/dev/null
migrate "$after_db" 20261207190000_AdminNewsGalleryImages
printf '%s\n' 20261207190000_AdminNewsGalleryImages >> "$tmp/news-expected.history"
history "$after_db" > "$tmp/news-gallery.history"
diff -u "$tmp/news-expected.history" "$tmp/news-gallery.history"
query "$after_db" <<'SQL'
INSERT INTO moon.admin_news_gallery_images ("NewsId","Slot","FileName","ContentType","Data") VALUES
('news-legacy-fixture',2,'a.webp','image/webp',decode('0102','hex')),
('news-legacy-fixture',3,'b.webp','image/webp',decode('0304','hex'));
DO $$ BEGIN
 IF (SELECT count(*) FROM moon.admin_news_gallery_images WHERE "NewsId"='news-legacy-fixture') <> 2 THEN RAISE EXCEPTION 'gallery rows missing'; END IF;
 IF (SELECT encode("ImageData",'hex') FROM moon.admin_news_articles WHERE "Id"='news-legacy-fixture') <> '010203' THEN RAISE EXCEPTION 'original cover changed'; END IF;
 BEGIN
  INSERT INTO moon.admin_news_gallery_images ("NewsId","Slot","FileName","ContentType","Data") VALUES ('news-legacy-fixture',7,'invalid.webp','image/webp',decode('01','hex'));
  RAISE EXCEPTION 'slot bound not enforced';
 EXCEPTION WHEN check_violation THEN NULL; END;
END $$;
DELETE FROM moon.admin_news_articles WHERE "Id"='news-legacy-fixture';
DO $$ BEGIN IF EXISTS(SELECT 1 FROM moon.admin_news_gallery_images WHERE "NewsId"='news-legacy-fixture') THEN RAISE EXCEPTION 'gallery orphan'; END IF; END $$;
SQL
echo NEWS_GALLERY_49_MIGRATION_VERIFIED

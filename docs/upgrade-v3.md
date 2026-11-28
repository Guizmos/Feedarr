# Upgrading from Feedarr 2.x to 3.0.0

> Draft — the final migration test and release approval are pending. Do not treat these instructions as a certification that every 2.x installation can upgrade without issues.

## Before upgrading

1. Disable automatic updates for this container during the migration. Record the current image digest, Compose configuration, environment and volume paths.
2. Stop Feedarr and make a consistent copy of the entire persistent data directory (including SQLite database, any WAL/SHM files, posters, keys and other files). Keep the existing image available. Preserve permissions, ownership and any external master key.
3. Test 3.0.0 on an isolated copy with a separate container name, host port and data volume. Avoid duplicate automatic syncs or external actions from the test instance.
4. Review the [network security guide](network-security.md). Keep the actual trusted reverse proxy IP(s) and required private integration destinations. Use HTTPS for remote access.

## Authentication and configuration changes

Feedarr 3 uses an administrator account and web sessions. If the application requests an initial administrator, create it from a trusted connection before exposing the service. Check login, logout, PWA access and any clients using Basic authentication. Verify HTTPS policy in the security settings.

Legacy deployment options `FEEDARR_BOOTSTRAP_SECRET`, `Security__TrustedReverseProxyTls`, `Security__RequireHttpsForBasicAuth` and experimental movie matching rollout flags are not part of the recommended 3.0 deployment. Keep the original Compose file for rollback. The V2 matching pipeline is the default.

The password-encrypted configuration archive (`.feedarr`) is **not** a full data backup. It contains settings, connections and secrets, not releases, entities, artwork, administrator credentials, sessions, transport policy or logs. Legacy full-backup archive formats are not supported by the new configuration restore. Do not use configuration restore as a substitute for a consistent volume copy.

## Update

After the official version is published and the isolated migration is validated, update the image to the explicit `guizmos/feedarr:v3.0.0` tag, retain the original persistent volume and recreate the container. Check startup logs, health, administrator access, integrations, library and poster availability. Verify counts and representative manual matches against the pre-upgrade copy. Leave automatic history cleanup and derived-store eviction disabled during validation.

## Rollback

Stop the new container. Restore the complete pre-upgrade data directory to a clean target, restore the original Compose settings and run the previous image by its recorded digest. Do not run a 2.x image against the upgraded database or merge old and new SQLite files. Changes made after the backup will not be preserved by this rollback.

Only re-enable automatic updates after validation.

# Moving from Feedarr V1 to Feedarr 3.0

> [!WARNING]
> A fresh installation is required for legacy V1 users, including users of the previous stable Docker image. In-place migration is not supported. Never mount the V1 data directory into V3.

## Preserve your existing installation

1. Disable automatic updates (including Watchtower) for the V1 container. Record its image digest, Compose configuration, environment and volume paths.
2. Stop V1 and make a consistent backup of its entire persistent data directory, including SQLite and any WAL/SHM files, posters, keys and other files. Preserve permissions, ownership and any external master key.
3. Keep the old image available and pin it by its recorded digest if you want to continue using V1. Do not delete the original volume.

## Start fresh with V3

1. Once V3 is published, use `guizmos/feedarr:v3.0.0` and a **new, empty host data directory**, for example `./data-v3:/app/data`. Use a separate container name and port if keeping V1 running.
2. Restrict access to a trusted administrator until the initial account has been created. Use HTTPS for remote access and configure the actual trusted reverse proxy and required integration destinations as described in the [network security guide](network-security.md).
3. Reconfigure sources, providers and integrations. Let Feedarr rebuild its library from available feeds; historical releases, manual matches and activity are not carried over. Avoid duplicate external actions if both instances run simultaneously.
4. Verify startup logs, health, login/logout, integrations and posters before exposing the new installation. Leave automatic history cleanup disabled during initial validation.

Do not copy the V1 database, keys or poster files into the new volume. Old bootstrap/authentication and experimental matching rollout variables are not part of the recommended V3 Compose.

## First administrator

On a fresh installation, create the administrator within five minutes of the server starting. If the window expires, restart the container to reopen it. Refreshing the page does not extend the deadline. No initialization token or additional environment variable is required. Keep the instance inaccessible to untrusted users until the account is created; the time limit does not authenticate the first visitor. Existing administrators are unaffected.

## Configuration backups and existing V2 beta users

The new encrypted `.feedarr` configuration archive contains settings, connections and secrets, not releases, artwork, administrator credentials, sessions, transport policy or logs. Legacy full-backup archives are unsupported. V1 users must configure V3 again.

Existing V2 beta users are a separate case: preserve a consistent full backup, check that their specific database is supported by the final release and test on an isolated copy before reusing the original volume. Compatibility is not guaranteed for every historical beta.

## Return to V1

Stop V3 and restart the original V1 image using the untouched original V1 volume and Compose settings. If necessary restore the complete V1 backup. Never run V1 against a V3 database. Changes made in V3 will not transfer back.

Only re-enable automatic updates when you are ready for the selected release channel.

## V1 comparison image

`guizmos/feedarr:legacy-auth` remains the V1 comparison reference. The stable workflow publishes only `latest`, `v3.0.0` and `3.0.0`; it does not overwrite `legacy-auth`. Its recorded index digest is `sha256:46449b6f72d5b8cb5d977a10f5cfd1bc8de6345d6163b5ac08ce8312c47c1d0e`. This image does not carry an OCI revision label proving its Git source; retain the digest when comparing V1 and V3.

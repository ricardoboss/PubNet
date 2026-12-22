# Unreleased

- Search Browse Packages by package name and the latest version's PubSpec description.

# v2.1.1

- Fixed an error when disabling local patches for a mirrored package with analyzed local versions.
- After deleting the version you are viewing, PubNet returns to the package page and shows the latest remaining version.
- Using browser Back from a mirrored dependency restores the README and analysis badges for the local package.

# v2.1.0

## Upgrade from v2.0.0

1. Back up PostgreSQL and package storage before starting the new API. This release adds database tables for local patches and per-version source choices.
2. Keep the existing database and package volume. Upgrade the API, frontend, and worker together to `v2.1.0`.

## Changes

- Added an administration dashboard for instance settings and author roles. Administrators can manage packages and versions across the instance. Settings supplied by the environment are shown as read-only.
- Administrators can create regular accounts without opening public registration. PubNet sends a one-time setup link if email is available and lets the administrator copy the same link. Administrators can also generate reset links for existing regular accounts, but not for administrator accounts.
- Signed-in authors can change their password from their account settings.
- Enable local patches on a mirrored package to publish local versions alongside mirrored releases. When the same version exists in both places, PubNet serves the local copy by default and the package owner can choose which copy to serve. Private packages are not checked against the mirror unless explicitly linked.
- Package and version feedback now appears above the README and Versions card. Dependency lists have consistent spacing, and confirmations and prompts use in-app dialogs.
- Fixed stale frontend startup files causing loading failures after an upgrade. Missing WebAssembly files now return a 404 instead of the frontend HTML.

# v2.0.0

## Upgrade from v1.2.1

1. Back up PostgreSQL and package storage. Keep the existing database and package volume. Upgrade the API, frontend, and worker together using the `v2.0.0` images. Back up before starting the new API because the release changes the database schema.
2. Set `Frontend:BaseUrl` (Docker: `Frontend__BaseUrl`) to the public frontend URL, including its scheme, such as `https://pubnet.example.com`. Email links use this URL.
3. If you use a reverse proxy, point API traffic at the backend container’s port `8080`, not `80`. Leave the frontend target on port `80`. Preserve the original host and scheme, and add your reverse proxy IP or its dedicated network to `ForwardedHeaders:KnownProxies` or `ForwardedHeaders:KnownNetworks`. Forwarded headers from untrusted sources are ignored.
4. Configure every private PubNet consumer, including CI, for authenticated reads. Run `dart pub token add https://pubnet.example.com` (or `dart pub token add https://pubnet.example.com --env-var PUB_TOKEN` in CI). Anonymous package and author reads no longer work.

## Changes

* Redesigned the frontend, including navigation, package and author browsing, onboarding, and account screens. Added the animated PubNet logo and updated light and dark themes.
* Handle packages with no remaining published versions without leaving the page loading or returning a malformed version list.

* **Breaking:** the new required setting `Frontend:BaseUrl` is now used for links in e-mails, instead of the request's `Referer`/`Host` headers which could be spoofed to steal password reset tokens
* **Breaking:** `X-Forwarded-*` headers are only honored from proxies configured in `ForwardedHeaders:KnownProxies`/`ForwardedHeaders:KnownNetworks` (or loopback)
* Added a "forgot password" flow: the login form now links to a page that e-mails a single-use reset link, valid for one hour ([#7](https://github.com/ricardoboss/PubNet/issues/7))
* Added a first-time setup for the administrator account: new instances ask for one before they can be used, existing installations have their oldest account promoted, and the last administrator can no longer delete their own account ([#98](https://github.com/ricardoboss/PubNet/pull/98))
* Reading packages and authors now requires authentication, not just publishing. Consumers have to run `dart pub token add <url>` for the instance; anonymous `dart pub get` no longer works. Metadata mirrored from the hosted upstream is authenticated as well, while mirrored archives are still fetched directly from the upstream
* Reject invalid dart package names during upload
* Ensure package names can't write outside package base path
* Updated all dependencies to their latest versions
* Migrated to .NET 11; the API description is now emitted as OpenAPI 3.2

# v1.2.1

* Fixed a security issue in package uploads by rejecting invalid Dart package names and keeping upload storage within the configured package directory. Thanks to [EQSTLab](https://github.com/EQSTLab) for reporting the issue.

[Full changelog](https://github.com/ricardoboss/PubNet/compare/v1.2.0...v1.2.1)

# v1.2.0

* Added configurable hosted upstream option (`HostedUpstream:BaseUrl`) to allow fallback to alternative package repositories
* In case your token expires, you will be redirected to the login page.

# v1.1.5

* Fixed some small layout issues with navbar/footer
* Fixed an issue with packages bigger than 30 MB (now allows up to 100 MB)

# v1.1.4

* Fixed a startup issue with the previous version

# v1.1.3

> [!Warning]
> This release contains a fix for a security vulnerability. Please update immediately.

* Fixed an issue with upload endpoint authentication; thanks to @VADDEBANDE for the report

# v1.1.2

* Fixed an issue with unrecognized properties in pubspec.yaml

# v1.1.1

* Fixed an issue with hosting PubNet behind a reverse proxy

# v1.1.0

* Added task to upgrade/precache flutter by @ricardoboss in https://github.com/ricardoboss/PubNet/pull/5
* Align login and register buttons by @chucker in https://github.com/ricardoboss/PubNet/commit/adb3c27846bd9d345e9e9d619969c4b16cbe271d

# v1.0.0

* Initial release

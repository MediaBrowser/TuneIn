# TuneIn upstream review roadmap

## PR #8: scope and review

This PR updates `System.Memory` from `4.5.4` to `4.6.3` and adds this
roadmap and its illustrative images. No runtime behavior change is intended.
It does **not** include the proposed browsing, playback, parser, artwork or
refresh changes described below.

Review the package change for compatibility and restore/build impact, then
use this guide to assess whether the proposed sequence is suitable for
upstream review. The images and workflow below describe possible later work,
not functionality delivered by this PR.

## Overview of Upcoming PRs

PR #8 is the first PR in a proposed six-PR series. **PRs 2-6 are future
proposals; none has been opened or submitted.** Each depends on review and
merge of its predecessor before it can be opened, and should be reviewed
against its immediate merged base.

The table describes six stages, not six established PR scopes. Stage 6
(review artifacts) is already included in PR #8. The prepared work currently
has five code-review layers including this PR; how to divide the remaining
work into five future PRs is not yet settled. Later layers are preparation
checkpoints, not submitted PRs or final heads.

| Stage | Scope and reviewer focus |
| --- | --- |
| 1. Dependency and overview | **This PR:** package compatibility, build and the review plan. |
| 2. Browsing and playback | Review saved selections, scoped navigation and pagination; catalog bounds, pacing and cancellation; then redirects, public-address checks, connection pinning, relay and FFmpeg behavior. Check existing-settings migration and category isolation. |
| 3. Parser cleanup | Remove the unused vendored HtmlAgilityPack after browsing no longer uses it. |
| 4. Library artwork | Bundle the library image for plugin and channel images; check the channel data-version bump that invalidates cached data. |
| 5. Coupled feature remainder | Review scoped discovery/import and verification; refresh state, scheduling and recovery; admin settings, backup and destructive cleanup; artwork installation; and diagnostics and dashboard behavior. These are review passes within one large change, not independent PRs. |
| 6. Review artifacts | This roadmap and placeholder images, included in stage 1 and not runtime resources. |

The order follows dependencies: parser removal depends on the browsing
changes, and later artwork and refresh work builds on earlier channel changes.
The remaining refresh, artwork, settings, maintenance and diagnostic code is
coupled. Attempts to separate refresh and artwork resulted in missing shared
types and coordination dependencies; the current remainder is still large.
This does not prove a smaller split is impossible. If small independent PRs
are required, further decomposition is needed before submission.

For the coupled layer, pay particular attention to scope and token
verification, cancellation and restart recovery, persisted state before
cleanup, and backup coordination. Progressive discovery imports are
experimental and opt-in. Diagnostics are local unless an administrator
configures a reporting destination; review redaction, consent and behavior
when the destination is missing or changed.

## Validation and limits

- **PR #8:** the .NET 8 solution build succeeded and browsing tests passed
  (14/14), as reported in the PR description. No live Emby compatibility test
  has been performed.
- **Prepared later layers, not this PR:** the library-artwork checkpoint
  passed 174 .NET tests with FFmpeg enabled and 11 Node dashboard tests. The
  coupled checkpoint built and passed 748 .NET tests (three skipped) and
  208 Node dashboard tests, with real FFmpeg tests enabled. These results
  apply to preparation checkpoints, not future rebased PR heads. Some
  earlier full runs had failures that passed on subsequent runs; their
  causes were not established.
- Before submitting affected functional layers, validate upgrade and settings
  migration, baseline import, scope isolation, interruption/recovery,
  schedules, optional discovery imports, backup and cleanup on disposable
  Emby instances with synthetic selections. Verify Emby import token and
  scope behavior, library observation, supported SDK/runtime versions and
  accessibility. Automated tests and static images do not establish these.

## Workflow and illustrative views

The diagram describes the proposed later functionality, not the contents of
PR #8.

```mermaid
flowchart LR
  Settings["Admin settings and selections"] --> Browse["Scoped browsing"]
  Browse --> Discover["Staged discovery"]
  Discover --> Verify["Scoped import and verification"]
  Verify --> Library["Emby library"]
  Verify --> Recovery["Recovery and retained data"]
  Recovery --> Verify
  Schedule["Schedule and settings lock"] --> Discover
  Cleanup["Cleanup and backup coordination"] --> Recovery
  Browse --> Playback["Validated playback relay"]
  Artwork["Artwork packs"] --> Library
  Verify --> Diagnostics["Optional local diagnostics"]
  Diagnostics --> Review["User review before issue draft"]
```

The following images are **illustrative placeholders, not real Emby
captures**. They render source HTML in a synthetic host; controls are
nonfunctional, data and server status are not loaded, and styling is
approximate. They do not demonstrate real layout, interaction, accessibility
or migration. Replace them with genuine disposable-Emby captures before
product visual review.

[Base settings](images/review-before.png) |
[Later settings](images/review-after-settings.png) |
[Refresh](images/review-after-refresh.png) |
[Cleanup](images/review-after-cleanup.png) |
[Diagnostics](images/review-after-diagnostics.png)

## Maintainer decisions and risks

- Is the proposed sequence acceptable, given the large coupled remainder?
- Confirm supported Emby and FFmpeg versions, compatibility expectations,
  third-party notices and localization ownership before affected layers are
  submitted.
- Decide whether and where diagnostic issue reports may be published. No
  upstream issue acceptance or release/push access is assumed.
- Review ownership, licenses, trademark rights and attribution for artwork
  packs, including whether plugin documentation may recommend or redistribute
  them. The external EmbyTuneInArt repository is separate from the plugin.
- Recheck upstream master and the pending Emby Server.Core dependency update
  before each submission; resolve any base or version conflict.

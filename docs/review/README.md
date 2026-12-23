# TuneIn upstream review roadmap

This overview and its illustrative images live on a separate fork branch,
outside upstream PR diffs. Update it when a PR is submitted or its status changes.

## Submitted upstream PRs and layer mapping

The layer labels are planning labels, not PR numbers. Layers C–E remain
proposed and have not been submitted.

### Layer A — dependency: [upstream PR #8](https://github.com/MediaBrowser/TuneIn/pull/8) — merged

Updates `System.Memory` from `4.5.4` to `4.6.3` without intended runtime
changes. The PR reports a successful .NET 8 build and 14 passing browsing
tests; no live Emby compatibility test was performed.

### Layer B — browsing and playback: [upstream PR #9](https://github.com/MediaBrowser/TuneIn/pull/9) — open

Current head: `b0f08468cfafcbab0ecc51ee1c644566563c1223`, based on upstream
`master` at `dd6e206eeec4acc3fdc934c5f781e1c213d07796`.

Layer B makes browsing configurable and improves playback:

- Choose Music, Talk, Sports, Podcasts, Favorites, Local Radio, language and
  location sections; Local Radio requires a source. Browse all Music, Language
  or Location entries or narrow them with saved selections. API discovery and
  discovery scoping from these selections are planned for Layer E.
- Play recognized TuneIn pre-roll introductions before the live stream using
  Emby's FFmpeg, addressing the known silent-after-introduction case. This does
  not claim to fix every mid-stream advertisement or silence issue.
- Route playback through a loopback-only relay that restricts destinations to
  public addresses, pins connections, validates redirects and bounds playlist
  expansion.
- Optionally use direct HLS for HLS-only stations. This disabled-by-default
  legacy path bypasses the relay's network checks and is intended only for
  trusted networks.
- After setup or scope changes, manually run Emby's **Refresh Internet
  Channels** task to replace stale channel IDs. Layer B neither starts nor
  prompts for a refresh; controls and prompts are planned for Layer E.

Requires Emby Server 4.9.1.90+ stable or 4.9.2.7+ beta.

Review selection migration and category isolation, pagination, catalog bounds,
pacing and cancellation, and playback redirect, relay and FFmpeg behavior.
The channel integration, settings page and catalog-session bridge are
transitional; scoped refresh, recovery, artwork and the final control panel
are deferred.

The PR reports a successful solution build, 173 passing .NET tests including
real FFmpeg decoder tests, and 11 passing Node settings tests. No live Emby or
real provider integration test or before/after screenshots are reported.
German localization is outside PR #9; its
[reference material](https://github.com/oconnoradv/EmbyTuneIn/blob/tunein-german-localization-reference/docs/localization/README.md)
is retained separately.

## Proposed remaining layers

Open each layer only after its predecessor is reviewed and merged; review it
against that immediate merged base. This overview is not an additional PR.

| Planned layer | Scope and reviewer focus |
| --- | --- |
| Layer C — parser cleanup | Remove the unused vendored HtmlAgilityPack after browsing no longer uses it. |
| Layer D — library artwork | Bundle the library image for plugin and channel images; check the channel data-version bump that invalidates cached data. |
| Layer E — refresh, artwork, diagnostics and dashboard | Review scoped discovery/import and verification; refresh state, scheduling and recovery; admin settings, backup and destructive cleanup; artwork installation; and diagnostics and dashboard behavior. These are review passes within one large change, not independent PRs. |

The fork-only preparation refs for Layers C and D are
`oconnoradv-tunein-post-pr9-parser` at
[`9190830`](https://github.com/oconnoradv/EmbyTuneIn/commit/9190830f527c31cf2d1f70467ee74f2a5ba1ba23)
and `oconnoradv-tunein-post-pr9-artwork` at
[`1725275`](https://github.com/oconnoradv/EmbyTuneIn/commit/1725275556a8e7d4e1232707f99fdb5ca9a2a874),
respectively; neither is a submitted PR.

### Layer E candidate: refresh resilience and diagnostics

The candidate is prepared in fork branch
[`oconnoradv-tunein-post-pr9-refresh`](https://github.com/oconnoradv/EmbyTuneIn/tree/oconnoradv-tunein-post-pr9-refresh);
PR #9's current head is an ancestor. The separate
[upstream PR #5](https://github.com/MediaBrowser/TuneIn/pull/5) is closed.
The current fork prerelease is
[RC5.15 build 1.2.10.22](https://github.com/oconnoradv/EmbyTuneIn/releases/tag/v1.2.10-music-refresh-resilience-rc.5.15),
tagged from
[`5eb1390`](https://github.com/oconnoradv/EmbyTuneIn/commit/5eb1390ec86fc1f0d38aca98714246da716c4d89).
Its source and later README update are on
[`oconnoradv-upstream-pr-plan`](https://github.com/oconnoradv/EmbyTuneIn/tree/oconnoradv-upstream-pr-plan).
The separate Layer E preparation branch still points to
[`03f3a8a`](https://github.com/oconnoradv/EmbyTuneIn/commit/03f3a8ad965c30f947a045bd89078008fb9407dc);
the scoped-refresh branch points to
[`0e7f0ce`](https://github.com/oconnoradv/EmbyTuneIn/commit/0e7f0ce2bebf589dc468e23a072321f4360a2166).
Neither preparation branch has been synchronized to RC5.15. The RC5.15 DLL
SHA-256 is `3e6ccaa01800f0a284147dfe58faccd6738fb6dec861c3caab4a476588451d11`
and the ZIP SHA-256 is
`accb112533a73ddd5873a051efe90e02753e3fe94553bf94b98faddb4a535f6e`.
Verify release checksums before installing.

RC5.15 adds a browser-local logo-animation setting, category last-refresh
dates and a limited Music subgenre checkpoint fix. It also adds repository
release-check automation. The maintainer reported manual testing of the local
1.2.10.22 candidate; the published DLL was rebuilt from the committed source.
The host, platform and scenario matrix was not recorded, so complete
compatibility and accessibility coverage remain unverified. Layer B's open PR
is unchanged.

The fork's [RC5.13 prerelease](https://github.com/oconnoradv/EmbyTuneIn/releases/tag/v1.2.10-music-refresh-resilience-rc.5.13)
is not an upstream release. Its replacement build `1.2.10.19` uses Layer E
source and tag
[`1bbf836`](https://github.com/oconnoradv/EmbyTuneIn/commit/1bbf8366951bd17fa549b41c78b9f28962ec4942);
the corresponding scoped-refresh candidate is
[`1e90e85`](https://github.com/oconnoradv/EmbyTuneIn/commit/1e90e85d8fc4ff86638258d80befa9831e4702a8).
This build supersedes earlier RC5.13 downloads; verify the current checksums
before installation. DLL SHA-256:
`00007bb8fcc2124bd733d27bb09339def0d99e2f3351495633a5c4e4e0f3a40d`;
ZIP SHA-256:
`5b824f03433dccb05501efec8d3cdd157a189f2cef3f627923afff6c85dc6ed7`.

The replacement uses state-colored borders rather than shading:
configured-limit-only Limited is green, genuine Partial orange, Error red,
and Refreshing has a dashed border. State labels remain visible.

The candidate mitigates intermittent catalog failures, but the provider's
HTTP 403 cause remains unknown; this is not a confirmed fix.

- Preserve successfully fetched discovery pages when possible on HTTP 403,
  408, 504, exhausted 429/rate-limit waits, or exhausted wait budget.
  Incomplete discovery is not treated as a successful catalog. No extra
  automatic retries are added for other errors.
- Refresh-wide HTTP 403 retries default to enabled for new or missing settings;
  an explicitly saved `false` remains disabled. The retry budget is 1–20
  (default 10). A global 60-second cooldown pauses new catalog requests, not
  in-flight requests or playback. Catalog concurrency is 1–4 (default 2),
  with staggered starts.
- Failed-response diagnostics are opt-in and administrator-only, retained
  in memory for five minutes and bounded to 4096 response-body bytes. An
  administrator may request a separate one-use comparison; it is not
  automatic. Review diagnostic previews for private information before
  sharing.
- Diagnostic issue drafts support a selectable GitHub repository, including a
  custom destination. Saving the destination is independent of other settings;
  unreadable saved packs are reported without blocking readable packs. Storage
  privacy checks and filesystem compatibility requirements are described in
  the candidate README.

The sequence follows dependencies: parser removal depends on browsing, and
artwork and refresh build on earlier channel changes. Attempts to separate
refresh and artwork exposed shared types and coordination dependencies. The
coupled remainder is still large; a smaller split may be possible but requires
more work.

For the coupled layer, pay particular attention to scope and token
verification, cancellation and restart recovery, persisted state before
cleanup, and backup coordination. Progressive discovery imports are
experimental and opt-in. Diagnostics are local unless an administrator
configures a reporting destination; review redaction, consent and behavior
when the destination is missing or changed.

## Issues and future work

See the fork's [open issues](https://github.com/oconnoradv/EmbyTuneIn/issues)
and [recommended priority order](https://github.com/oconnoradv/EmbyTuneIn#open-issues-and-future-enhancements)
(updated 2026-12-22). Preparation branches may contain older backlog snapshots.
The order is triage guidance, not a delivery commitment or dependency order;
not every item belongs in the upstream layers. Demonstrated data-integrity or
core playback/refresh blockers take precedence, without relaxing safety gates.

<a id="music-catalog-follow-ups-not-implemented"></a>
### Music catalog follow-ups (historical RC5.13 assessment)

The RC5.13 build `1.2.10.19` assessment identified two separate catalog issues.
Neither fix nor the proposed configuration setting is present in that build.
The supplied patches are review inputs, not accepted implementations.

| Priority | Tracking | Evidence and intended scope |
| --- | --- | --- |
| High; first in the recommended backlog | [Music topic pagination (#13)](https://github.com/oconnoradv/EmbyTuneIn/issues/13), reopened | Offline reproduction and public OPML checks confirm rejected positive-offset `p:topic` continuations. Fix independently, without a setting, using verified genre/category relationships. |
| Medium-high; second in the recommended backlog | [Optional music subgenre folders (#31)](https://github.com/oconnoradv/EmbyTuneIn/issues/31), new | Related genre links are available from the provider but skipped by ordinary browsing, so nested folders can be absent while refresh reports Complete. Add bounded Music subgenre expansion with a setting proposed to default On. |

On 2026-12-22, verified `p:topic` continuations at offset 26 included
`g403 -> c100002503` (Trance), `g2757 -> c100002501` (House),
`g2758 -> c100002502` (Techno) and `g2804 -> c100000947`. The supplied
fallback also accepted a wrong cross-genre pair (`g403 -> c100002501`) and an
unrecognized destination. Avoid arbitrary unlisted category IDs and preserve
incomplete-discovery protection. The former #13 closure covered bounded
podcast cases, not these Music failures.

The live Dance & Electronic response (`c57941`) placed House, Techno, Trance
and other genre links under `related`. This establishes provider shape, not
full catalog counts or Emby import behavior. The issue was missing nested
folders, not all top-level genres; refresh depth alone cannot restore links
that browsing never emits.

The proposed setting covered Music All and selected parent genres, not music
under By Language. Missing settings, including upgrades, would default On;
explicit Off remains Off. Off suppresses only additional related-genre
expansion, not selected genres, ordinary folders, stations or pagination.
Expansion needs bounds, recursion and duplicate prevention, without promising
a complete or unlimited hierarchy.

Changing the setting needs Music catalog invalidation, flat-snapshot migration
and normal reconciliation without silent destructive cleanup. Document extra
folders, work and station/depth-limit usage; preserve partial-import,
retained-catalog and recovery safeguards.

At this checkpoint, the proposed work called for separate focused Layer E
commits, scoped-refresh synchronization and disposable-Emby migration/import
validation; pagination should not wait for the subgenre switch. This
historical assessment is not a change to submitted Layers A/B. RC5.14 and
RC5.15 include later work on both items.

## Validation and limits

### Live-server and accessibility checks

The user reports the following manual testing of RC5.11 and has also tested
the diagnostics selector and stale-tab fix in build `1.2.10.14`. The matrix
below is not established for that build. The RC5.13 replacement build
`1.2.10.19` has not been reported as live-host or assistive-technology tested.
These results do not establish complete scenario coverage.

**Tested — browsing and playback**

- Windows 10 and 11; Windows screen-reader and touch testing was completed.
- Firefox on Linux, using Emby Server 4.10.3.0 on Debian 13.
- Emby Theater, the Android app and Apple TV.
- iOS app: browsing.

**Tested — administration**

- Windows 10 and 11; Windows screen-reader and touch testing was completed.
- Firefox on Linux; the server ran the official Emby 4.10.3.0 Debian package.
- Android and iOS browsers.

**Not yet tested**

- Desktop Safari and Android TV.
- Administration in the Android and iOS native apps. The iOS administration
  menu entry was reported missing; see [#27](https://github.com/oconnoradv/EmbyTuneIn/issues/27).

Automated tests don't prove live Emby behavior. Before release, validate the
relevant build on a backed-up server: settings and selectors, full and
single-category refreshes, schedules, interrupted imports, cleanup and stop,
and playback (including introductions and changing settings during playback).

Accessibility review is not a WCAG 2.2 AA conformance claim. RC5.15 honors
reduced-motion preferences and provides a browser-local animation toggle in
Advanced Settings. Record any remaining keyboard, screen-reader, touch and
theme checks and the environments used.

### Preparation checkpoints

- **RC5.15 build `1.2.10.22`:** 884 .NET tests passed and seven were skipped;
  261 dashboard tests passed in the prior Node 24 run. Release-helper tests,
  the .NET support check and NuGet dependency audit passed. The
  [release checks workflow](https://github.com/oconnoradv/EmbyTuneIn/actions/runs/51402024016)
  passed on the release commit. Manual testing was reported for the local
  candidate, but the full live-host and accessibility matrix is not established.
- **RC5.14 replacement build `1.2.10.21`:** the release reports 260 dashboard
  tests and 140 targeted `ConfiguredBrowsingTests` passed. A synthetic Edge
  preview checked visible and hidden checklists at desktop and narrower
  widths, not the full Emby environment. The replacement DLL has not been
  tested on a live Emby server; the broader backend run reported for the
  earlier RC5.14 source did not finish.
- **RC5.13 replacement build `1.2.10.19`:** the release reports 859 .NET
  tests passed and three skipped on Windows, and 240 dashboard tests passed.
  Synthetic Edge checks covered expanded/collapsed borders and forced colors.
  No live Emby or assistive-technology testing was reported for this build;
  earlier Linux results do not establish Linux validation for this replacement.
- **Earlier RC5.13 fork checkpoint:** on commit
  [`8821ea9`](https://github.com/oconnoradv/EmbyTuneIn/commit/8821ea97bc18c75bda587cb0fd0ca977eadbe1a4),
  the full .NET suite reported 855 passed and 7 skipped on each of Windows and
  WSL Linux; the Node dashboard suite reported 238 passed. Platform-specific
  and mount-fixture test bodies are gated. A separate WSL overlay and ext4
  bind-mount fixture passed. An initial Windows full run had one failure whose
  cause was not established; the focused cases and a full rerun passed. These
  results do not establish live Emby compatibility or apply to future rebases.
- **Prepared later layers, not submitted PRs:** the library-artwork checkpoint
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

The diagram describes the broader planned functionality, not the contents of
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
- Recheck upstream master and the Emby Server.Core dependency version
  before each submission; resolve any base or version conflict.

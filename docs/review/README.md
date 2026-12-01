# TuneIn upstream review roadmap

**Status:** this is the canonical overview included in the first PR. No
subsequent PR is ready for submission until the preceding PR has been reviewed
and merged. The remaining functional commit is still large and does **not**
deliver the originally proposed small-PR review scope. Its topical review
groups are reading guides, not separate PRs.

The source reference is `oconnoradv-tunein-refresh-improvements` at
`7f6b28b9447c4260b7abf9465f87a5724bf26098`; the prepared aggregate is
`oconnoradv-tunein-scoped-refresh` at `a0e179e58363810a12810a9bb5eadfa404c82da4`.
The aggregate deliberately enables the artwork retry test, requires an
explicit diagnostic reporting destination, neutralizes fork-only release and
issue links, and adds this guide and its images. The German reference catalog
remains unchanged. The final candidate differs from the aggregate only in
this guide and the channel data version and corresponding assertion: the
version is `50` rather than `49` so the earlier library-image change
invalidates cached channel data and the next layer does not revert it.
The branch and commit IDs below identify preparation checkpoints, not the
eventual PR heads: later branches must be updated onto each merged predecessor,
including this overview.

## How to review and submit

The six ordered stages below separate the dependency, browsing/playback,
parser cleanup, library artwork, coupled feature remainder, and review
artifacts. Their order follows real dependencies: the parser cannot be removed
until browsing stops using it; later artwork and refresh work builds on the
earlier channel changes; and the coupled remainder retains shared maintenance
and safety mechanisms. The sixth stage's overview and illustrative assets are
carried in PR1, not duplicated in a separate PR. Thus six stages do not imply
six PRs.

Review each proposed layer **only against its immediate base**, rather than
against main or the final source. Open later PRs sequentially only after
feedback is addressed and the preceding PR has merged. Update each downstream
branch onto the merged predecessor before opening it. This first PR contains
only the System.Memory update and the overview assets; it has no intended
runtime behavior change.

## What was and was not split

The earlier refresh-only integration attempted source refresh, staged import,
channel, plugin, settings locks, cleanup, backup and refresh diagnostic
helpers. Its build failed with missing types
`TuneInArtworkPackStatusCache`, `TuneInDiagnosticRun`, `TuneInDiagnosticPack`
and `TuneInDiagnosticCollector`. An artwork-first attempt from the library
artwork layer brought in the aggregate artwork classes, plugin integration,
resources and artwork tests. Its build failed on the refresh-owned
`TuneInArtworkPackStatus`, settings lock and `TuneInRefresh` types. Extracting
the actual status DTO and adding the actual settings lock still failed on
`TuneInRefresh` in the plugin. Artwork installation and upload also use
`TuneInRefreshService` to coordinate maintenance and status; disabling that
coordination would not be a safe boundary. This does not prove all other
decompositions impossible. The remaining feature scope is combined without
inventing an adapter or weakening safeguards.

The bundled library image and channel thumbnail are now a separately
validated first functional layer. The earlier parser-removal branch is also
an actual predecessor. The rest remains one large coupled functional commit;
further work is needed if small upstream PRs are mandatory.

## Stages and reading guidance

1. **Dependency and overview:** base/main `752ac3c2b0b73e92eaec005bc77b780031f63f13`
   to layer 1 `0cec658790aef8ada4c8c2311cbb962e46a1b95c` updates
   System.Memory. Review package compatibility and restore/build. No intended
   UI change. This PR also carries the review artifacts described in stage 6.
2. **Browsing and playback:** layer 1 to layer 3
   `17b20f868bf2b9526793b62374b317c220137744`. Review saved selections,
   signed scope/navigation and pagination first; then catalog bounds,
   pacing and cancellation; finally playback redirects, public-address
   checks, connection pinning, relay and FFmpeg behavior. Check migration
   from existing settings and selected-category isolation. German files are
   reference material, not runtime translation support. Layer 2 has no net
   diff and is not in this branch's ancestry.
3. **Parser cleanup:** layer 3 to
   `oconnoradv-tunein-parser-cleanup-layer` at
   `f11122b2808e2a7da52e958e946057601055e081` removes the unused vendored
   HtmlAgilityPack. Its direct parent is layer 3.
4. **Library artwork:** parser cleanup to
   `oconnoradv-tunein-library-artwork-layer` at
   `e7d055dcb392d7b2939728bed155fab42527fcad` bundles the library image and
   uses it for plugin and channel images. Its data-version bump invalidates
   the old channel cache.
5. **Coupled remainder:** library artwork to
   `oconnoradv-tunein-refresh-artwork-layer` at
   `7dfd63a4a8d16063342b2e6572ac290c5657f0fd`. Review in these conceptual
   passes, while recognizing that they are one large commit:
   - Follow discovery to staged import and `TuneInChannel`'s Emby bridge.
     Inspect complete traversal/token verification and out-of-scope
     rejection together with `ScopedRefreshTests` and
     `ImportTraversalChainTests`.
   - Inspect `TuneInRefreshState`, retry/recovery and schedules with dirty
     markers, retained data and sibling isolation; verify cancellation and
     restart never masquerade as success. Read `SchedulePersistenceTests`.
   - Review administrator routes, configuration locks, backup coordination
     and cleanup preview/deletion safeguards together. Cleanup is destructive;
     examine persisted pre-removal state and `LibraryCleanupTests` and
     `BackupTests`. Progressive discovery imports are experimental, opt-in,
     and require explicit current-risk acceptance.
   - Review artwork archive/upload/install validation and recovery with its
     storage and scanner tests. Check external pack ownership and licensing.
   - Review diagnostic collection, redaction, retention and issue-draft
     consent with `DiagnosticsTests`; capture is local and nothing is
     automatically uploaded. Inspect the dashboard and Node tests for
     state, disabled actions, risk disclosures and error handling.
   - The previous transitional session and configured-core tests are
     replaced by final state/session and final test coverage. Source README,
     control-panel color reference and distribution notices are included.
   - The artwork retry regression is enabled, the implicit fork diagnostic
     destination and fork-only issue/release links are removed, and the
     dashboard handles omitted destinations. Diagnostics remain local-only
     unless an administrator configures an approved owner/repo. Review both
     missing/invalid and changed destinations, including the intentional
     change for installations that relied on the fork default.
6. **Review artifacts:** this guide and its images were prepared in
   `oconnoradv-tunein-review-layers-integration` and are included in PR1
   instead of a later PR. They are not runtime resources.

## Validation and migration caveats

The library-artwork layer passed 174 .NET tests with FFmpeg enabled and 11
Node dashboard tests. One full run initially failed the playback cooldown
test; its isolated rerun and subsequent full run passed.

The coupled functional layer built; 748 .NET tests passed and three were
skipped (published artwork pack and two Defender/environment-specific checks).
Real FFmpeg tests were enabled; 208 Node dashboard tests passed. One initial
full run failed one test whose identity was not captured; the subsequent full
run passed. An earlier aggregate full run reported a failure in
`CommittedListingIsAvailableOnlyDuringRefreshAndFreshDiscoverySkipsUnchangedScope`
while another .NET suite was running; the isolated test and a subsequent full
run passed. The cause was not established. The artwork retry regression now
has `[Fact]` and was run. The obsolete SDK member and unassigned `IniParser`
field warnings were present at the pinned base and were not changed.

No live Emby compatibility test was performed. Before submitting the affected
functional layers, test upgrade,
first manual baseline, scope isolation, interrupted import/recovery, schedule
replay, optional discovery imports, backup and cleanup on disposable isolated
Emby instances with synthetic selections. Validate Emby's import token and
scope behavior, stored-library observation and supported SDK/runtime versions.
Do not treat static visuals or automated tests as a substitute.

## Workflow overview

```mermaid
flowchart LR
  Settings["Admin settings and selections"] --> Browse["Validated scoped browsing and pacing"]
  Browse --> Discover["Staged discovery"]
  Discover --> Verify["Scoped import and traversal verification"]
  Verify --> Library["Emby library"]
  Verify --> Recovery["Dirty markers, retained data and recovery"]
  Recovery --> Verify
  Schedule["Schedule and settings lock"] --> Discover
  Cleanup["Admin cleanup and backup coordination"] --> Recovery
  Browse --> Playback["Validated playback relay"]
  Artwork["Artwork packs"] --> Library
  Verify --> Diagnostics["Optional local diagnostics"]
  Diagnostics --> Review["User review before issue draft"]
```

## Illustrative static views

These are **placeholders requiring replacement** with genuine disposable-Emby
captures before product visual review. Each renders actual source HTML
in a minimal synthetic host, isolates a section and opens it where needed.
The host supplies approximate basic styling and labels. It does not run Emby,
the controller, API calls or theme components; controls are nonfunctional,
values are not loaded, lists/status are not representative and the views do
not demonstrate interaction, accessibility, migration or real layout.
The before view uses base `752ac3c`; final views use preparation commit
`7b714fe`. Screenshots use 1440x1600 viewports. No live installation was touched.

**Base settings form** — source `752ac3c`; text inputs are empty.

![Illustrative static base settings form](images/review-before.png)

**Final settings section** — source `7b714fe`; isolated markup, not loaded
settings or a full dashboard.

![Illustrative static final settings controls](images/review-after-settings.png)

**Final refresh section** — no category data or server status is loaded.

![Illustrative static catalog refresh controls](images/review-after-refresh.png)

**Final cleanup section** — shows source warning text, not an active operation.

![Illustrative static cleanup warning and controls](images/review-after-cleanup.png)

**Final diagnostic section** — shows source disclosures; no diagnostic pack
or repository status has been read.

![Illustrative static diagnostic review controls](images/review-after-diagnostics.png)

## Decisions for upstream

- **Reporting and publication:** choose an authorized issue-report destination
  and publishing/release channel; neither upstream issue acceptance nor push
  access is assumed. The diagnostic default is local-only until configured.
- **Artwork:** EmbyTuneInArt is a separate public GPL-3.0 repository and
  external packs are not bundled as plugin code. Who owns each supplied image,
  and what licenses, trademark rights and attribution apply to individual
  packs? May the MIT plugin documentation recommend or redistribute them, and
  under what terms? Maintainer/legal review is needed; no conclusion is claimed.
- Confirm supported Emby versions, FFmpeg expectations, third-party notices,
  artwork/trademark rights and localization ownership. Capture real visuals
  and validate accessibility on a disposable test host before submitting the
  affected functional layers.
- Recheck upstream master and the pending Emby Server.Core dependency update
  immediately before submission; resolve any base/version conflict then.

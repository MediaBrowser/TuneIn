# TuneIn

## Configured browsing and playback

This transitional layer targets Emby 4.9.1.90+ stable or 4.9.2.7+ beta. Open
the TuneIn settings, enable configured browsing and the desired categories, and save.
Existing username and coordinates are retained, but browsing is not enabled
automatically. Music, Language, and Location can browse all entries or only
enabled saved selections; Local Radio requires a source.

After upgrading or changing the browsing scope, run Emby's **Refresh Internet
Channels** task to replace stale TuneIn items. Old channel item IDs do not work
with scoped browsing. Saving settings does not start a refresh; scoped refresh
and recovery controls are not yet part of this layer.

Playback uses a server-loopback relay with validated, address-pinned network
connections. Recognized TuneIn introductions play before the live stream using
Emby's configured FFmpeg. HLS-only stations require the disabled-by-default
**Allow direct HLS playback** option. Direct HLS bypasses the relay's address
and redirect checks, so enable it only on a trusted network.

The channel integration, settings page, and
`TuneInCatalogueSession.Transitional.cs` bridge are temporary; later layers
must replace them with the pinned source's refresh-aware integration and UI.

## Development

Build the plugin with `dotnet build MediaBrowser.Plugins.TuneIn.sln`.
Run the browsing and playback regression tests with the .NET 8 SDK:

```text
dotnet test MediaBrowser.Plugins.TuneIn.Tests\MediaBrowser.Plugins.TuneIn.Tests.csproj
```

Set `TUNEIN_TEST_FFMPEG` to an FFmpeg executable to include the real decoder
tests; they are skipped otherwise. Run the settings page tests with Node.js:

```text
node --test MediaBrowser.Plugins.TuneIn.Tests\configPage.test.cjs
```
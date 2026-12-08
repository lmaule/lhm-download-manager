# Releasing

## First time

The code lives at https://github.com/lmaule/lhm-download-manager. The **CI** workflow (Actions tab) runs the tests on Linux and builds the Windows app on every push and pull request. Wait for both to go green before releasing.

## Before each release

- [ ] Run the app on Windows and try it out: a big HTTP download, pause/resume, closing to the tray and reopening, a magnet link and a .torrent file.
- [ ] Update `CHANGELOG.md`. Its text becomes the release notes.
- [ ] Set `<Version>` in `Directory.Build.props`. The release workflow also stamps the version from the tag.
- [ ] Screenshots (first release): take one in light mode and one in dark mode (Win+Shift+S), save them as `docs/screenshot-light.png` and `docs/screenshot-dark.png`, and remove the comment markers around the images in `README.md`.

## Publish

```powershell
git tag v1.0.0
git push origin v1.0.0
```

The **Release** workflow tests the code, builds self-contained zips for x64 and ARM64, and creates the GitHub release with both zips attached.

## Code signing (optional, later)

Unsigned apps get a SmartScreen warning until they have built up a reputation. To remove the warning, sign `DownloadManager.exe` in the release workflow, for example with [Azure Trusted Signing](https://learn.microsoft.com/azure/trusted-signing/), which costs a few pounds a month.

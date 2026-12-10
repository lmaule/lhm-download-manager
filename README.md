# Download Manager

[![CI](https://github.com/lmaule/lhm-download-manager/actions/workflows/ci.yml/badge.svg)](https://github.com/lmaule/lhm-download-manager/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/lmaule/lhm-download-manager)](https://github.com/lmaule/lhm-download-manager/releases/latest)
[![GPL-3.0 licence](https://img.shields.io/badge/licence-GPL--3.0-blue)](LICENSE)

A fast, modern download manager for Windows 10 and 11, built with C# and WinUI 3.

<p align="center">
  <img src="docs/screenshot-light.png" width="49%" alt="Download Manager in light mode" />
  <img src="docs/screenshot-dark.png" width="49%" alt="Download Manager in dark mode" />
</p>

## Features

- **Faster downloads.** Splits each file into up to 32 parts (8 by default) and fetches them in parallel.
- **Resume anything.** Pause, close the app, lose your connection or reboot, and it carries on where it stopped. Dropped connections retry on their own.
- **Fix expired links.** Right-click and choose **Change link…** to continue with a fresh link. The app checks it's the same file before carrying on.
- **Torrents and magnet links.** DHT, peer exchange and encryption are built in. You can choose which files inside a torrent to download. Torrents stop when they finish; they don't seed.
- **Speed limits.** Set one for everything, or for single downloads. You can switch it on or off from the tray.
- **Categories.** Video, music, documents and so on are sorted into their own folders. You can edit the categories.
- **History** of finished and failed downloads, with search.
- **Stays out of the way.** It keeps running in the notification area, shows a notification when a download is done, can open magnet links and .torrent files for you, and can offer to download links you copy.
- **Keeps itself current.** It tells you when a new version is out.
- **Light, dark or system theme**, with the Windows 11 Mica background.

## Install

1. Download the zip for your PC from the [latest release](https://github.com/lmaule/lhm-download-manager/releases/latest). Most PCs need **win-x64**; Snapdragon/ARM laptops need **win-arm64**.
2. Unzip it anywhere, for example `C:\Users\you\Apps\DownloadManager`.
3. Run **DownloadManager.exe**.

You don't need to install anything else; .NET and the Windows App SDK are included.

> **"Windows protected your PC"?** The app isn't code-signed yet, so Windows SmartScreen warns about it the first time. Choose **More info › Run anyway**. You can check the zip against the source, because every release is built from this repository by [GitHub Actions](.github/workflows/release.yml).

To open magnet links and .torrent files with the app, turn on **Settings › Behaviour › Open magnet links and .torrent files**.

Your download list, settings and log are kept in `%LocalAppData%\DownloadManager`. To uninstall, delete the app folder and that folder.

## Use responsibly

Download Manager is a general-purpose tool. Only download files you have the right to download. You are responsible for what you download and share, including over BitTorrent, where your IP address is visible to other peers.

## Build from source

You need Windows 10 1809 or later, plus either of these:

- **Visual Studio 2026** with the *WinUI application development* workload. Open `DownloadManager.sln`, set **DownloadManager.App** as the startup project, choose **x64** and press F5.
- The **.NET 10 SDK**:

  ```powershell
  dotnet run --project src/DownloadManager.App -p:Platform=x64
  ```

### Tests

The core library has no Windows code, so its tests run on Windows, macOS or Linux:

```powershell
dotnet test tests/DownloadManager.Core.Tests
```

They run against a local web server that can go slowly, ignore resume requests or drop connections at random. They also run real torrent transfers, using a local tracker and seeder. No internet is needed.

## How the code is organised

```
src/
  DownloadManager.Core/            No UI and no Windows dependencies
    Models/                        DownloadItem, DownloadSegment, Category, AppSettings
    Engines/
      HttpDownloadEngine.cs        Multipart HTTP: check link → split → parallel ranges → rename
      TorrentDownloadEngine.cs     Torrents and magnets via MonoTorrent
      DiskSpace.cs                 Free-space check before downloading
    Services/
      DownloadService.cs           The queue: add, pause, resume, change link, remove
      JsonStore.cs                 Saves settings.json and downloads.json
    Diagnostics/Log.cs             log.txt (attach it to bug reports)

  DownloadManager.App/             WinUI 3
    Program.cs                     Single-instance start-up
    MainWindow                     Title bar, navigation, theme, tray behaviour
    Views/                         Downloads list, New download dialog, Settings
    ViewModels/                    Filtering, search and commands
    Services/
      TrayIcon.cs                  Notification-area icon and menu
      Notifier.cs                  "Download complete" notifications
      ActivationHandler.cs         Magnet links, .torrent files, command line
      ShellIntegration.cs          Registers for magnet: and .torrent
    Controls/SegmentBar.cs         The split progress bar, one slice per connection

tests/DownloadManager.Core.Tests   Download, resume, torrent and settings tests
```

### How multipart download and resume work

1. **Check the link.** The app requests just the first byte. A `206 Partial Content` reply means the server supports ranges, and it gives the size. `Content-Disposition` gives the real file name, and with it the category.
2. **Check the disk** has room for the whole file.
3. **Split** the file into equal parts, none smaller than 1 MB.
4. **Download** each part over its own connection, written straight to its position in one pre-sized `name.part` file. A stalled or dropped connection is retried up to 5 times, picking up where it stopped.
5. **Save progress.** Each part's progress is saved every 5 seconds and whenever a download pauses, so resuming works after closing the app or a crash.
6. **Finish.** When every part is complete, `name.part` is renamed to `name`, or to `name (2)` if that name is taken.

If a server doesn't support ranges, the file is downloaded over a single connection, and resuming starts it again from the beginning.

### Adding features

- **A new protocol:** implement `IDownloadEngine`, add a `DownloadKind` and choose the engine in `DownloadService.EngineFor`.
- **A new view filter:** add a case to `DownloadFilter.FromTag` and a `NavigationViewItem` in `MainWindow.xaml`.
- **A new setting:** add a property to `AppSettings` and a control on `SettingsPage`. It's saved automatically.

## Reporting bugs

Please [open an issue](https://github.com/lmaule/lhm-download-manager/issues) and attach `log.txt`. To find it, go to **Settings › About › Open log folder**.

## Roadmap

A scheduler, recent save folders, checksum checks, a browser extension, and code signing.

## Licence

[GNU GPL v3](LICENSE). You're free to use, change and share it, and anything you distribute that's based on it must stay open source under the same licence. This project includes MIT-licensed libraries; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

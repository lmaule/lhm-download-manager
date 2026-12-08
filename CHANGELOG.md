# Changelog

## 1.0.1

- Fixed: the app closed straight away when started from the release zip, because a resource file holding its screens was missing from the build.
- Start-up problems now show an error message and are written to the log, instead of failing silently.

## 1.0.0

The first release.

**Downloads**
- Multipart HTTP/HTTPS downloads: up to 32 parallel connections per file (8 by default).
- Resume after pausing, closing the app, losing the connection or a crash. Dropped connections are retried automatically.
- **Change link…** for expired download links. The download continues from where it stopped, and the app refuses to continue if the new link is a different file.
- Checks there's enough free disk space before starting.
- Torrents and magnet links (DHT, peer exchange, encryption). Torrents stop when finished; they don't seed.

**Organising**
- Categories by file type (Video, Music, Documents, Software, Compressed, Images), each with its own folder. You can edit them in Settings.
- History of finished and failed downloads, with search.

**Windows integration**
- Keeps running in the notification area when you close the window (can be turned off).
- Notifications when a download finishes or fails, with **Open** and **Show in folder** buttons.
- Can open magnet links and .torrent files (turn it on in Settings).
- Single instance: opening a link while the app is running adds it to the running copy.
- Light, dark or system theme.

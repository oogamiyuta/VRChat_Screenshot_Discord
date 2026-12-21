# VSD (VRChat_Screenshot_Discord)

[![Latest Release](https://img.shields.io/github/v/release/oogamiyuta/VRChat_Screenshot_Discord?label=release)](https://github.com/oogamiyuta/VRChat_Screenshot_Discord/releases)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10%20LTS-512BD4.svg)](https://dotnet.microsoft.com/)
[![BOOTH](https://img.shields.io/badge/BOOTH-%E7%84%A1%E6%96%99%E7%89%88%E3%81%82%E3%82%8A%20%2F%20Pro%20500%E5%86%86-fc4d50.svg)](https://booth.pm/ja/items/6396052)


[日本語](README.md) | [English](README.en.md) | [한국어](README.ko.md) | [简体中文](README.zh.md)

A Windows tool that automatically sends your VRChat screenshots to Discord, together with the world name.

The paid Pro version (burst shots in one post, date-based forum threads, monthly archiving, auto-watch on VRChat launch, log-analysis embeds) is available on BOOTH for 500 yen: https://booth.pm/ja/items/6396052

![VSD](icon/icon.png)

🎉 **Available on BOOTH!** 👉 [Get it on BOOTH](https://yuta-vtuber.booth.pm/items/6396052)
📖 [Manual](https://docs.google.com/document/d/14dMVd8EGtMno6WoyTJy1ply1nl4FLZevTR6Idnh23lc/edit?usp=sharing)

![Screenshot](https://github.com/user-attachments/assets/7e94485a-dd04-4f30-acf7-c8e89c5ede7a)
![Screenshot](https://github.com/user-attachments/assets/e4ee12f8-608e-4654-a16a-7a472a32a164)

## Features

- Automatically sends new PNG files added to a watched folder (including subfolders) to a Discord webhook
- Reads the world name from the VRChat log and attaches it as an embed with the capture time
- Waits for the file write to finish before sending, so partially written screenshots are never posted
- Register multiple destination webhooks and toggle each row on or off
- Images over 10MB are automatically JPEG-converted and resized to fit Discord's attachment limit (when compression is on)
- Conversion happens only in memory at send time; the original screenshot file is never modified (the app verifies the original is unchanged and aborts the send if it changed)
- Each webhook destination can be auto-routed by world-name pattern and instance type (Public/Friends+/Friends/Invite+/Invite/Group) on the Send Control tab; destinations without rules always receive
- Failed sends are kept in a persistent retry queue: failures that certainly did not post (429, connection errors) retry automatically, while possibly-posted failures (5xx, timeouts) wait for manual resend to avoid duplicates
- Webhook URLs are stored encrypted with Windows DPAPI and masked on screen (legacy plaintext settings migrate automatically)
- Destination profiles and delayed sending with a cancel grace period (Send Settings tab)
- UI available in Japanese, English, Korean, and Chinese
- Checks GitHub for the latest version on startup

### Paid edition (Pro) features

Pro-only features are burst grouping (several shots taken in quick succession combined into one post), posting to forum channels in date-based threads, automatically archiving sent photos into year/month folders, starting/stopping watching automatically when VRChat launches/exits, and attaching the world ID and co-present users from VRChat log analysis as embed fields.

Broadcasting to multiple webhooks (per-row on/off) is also in the free edition. The persistent retry queue, DPAPI encryption of webhook URLs, destination profiles, and delayed sending are shared by both editions from v1.4.0.0 (they are not in the currently released free v1.3.2).

## Requirements

- Windows
- .NET 10 Desktop Runtime (LTS)
- VRChat (its log files are used to detect the world name)
- A Discord server webhook URL

Version in development: 1.4.0.0 (the feature list in this README describes v1.4.0.0). The latest released version is v1.3.2.

## Installation

1. Download from [BOOTH](https://yuta-vtuber.booth.pm/items/6396052) and extract the ZIP.
2. If the .NET 10 Desktop Runtime is not installed, install it from Microsoft's official site.
3. Run `VRChat_Screenshot_Discord.exe`.

With the MSI installer, a silent install (`msiexec /i <MSI file> /qn`) shows no startup-registration dialog and does not register the app in Startup. Add `ADDSTARTUP=1` to register it silently (`ADDSTARTUP=0` to skip registration). Repairing/reinstalling with `ADDSTARTUP=0` removes an existing registration, and uninstalling also removes this edition's startup registration.

## Usage

1. Create a webhook for the destination channel in Discord (Server Settings → Integrations → Webhooks → New Webhook → Copy URL).
2. In VSD's "Webhook Settings" tab, register a server name and the webhook URL, and turn the row on.
3. On the main tab, choose your VRChat screenshot folder.
4. Press "Start Watching". From then on, every PNG added to that folder is sent to Discord.

## FAQ / Troubleshooting

**Q. Images are not being sent.**
A. Make sure you pressed "Start Watching", the webhook URL is correct, and the destination row is on. If the world name cannot be detected (no VRChat log found), nothing is sent. Launch VRChat and enter a world once, then try again.

**Q. Large images fail to send.**
A. They may exceed Discord's file size limit. Turn on "10MB Compression" to compress oversized images before sending.

**Q. Can I share my webhook URL?**
A. No. Anyone who knows the URL can post to that channel. Keep it private, and recreate the webhook in Discord if it ever leaks.

## License

GPL-3.0 (see [LICENSE](LICENSE))

## Disclaimer

This is an unofficial community tool, not affiliated with VRChat Inc. or Discord Inc.

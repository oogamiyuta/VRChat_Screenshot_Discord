# VSD (VRChat_Screenshot_Discord)

[![Latest Release](https://img.shields.io/github/v/release/oogamiyuta/VRChat_Screenshot_Discord?label=release)](https://github.com/oogamiyuta/VRChat_Screenshot_Discord/releases)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10%20LTS-512BD4.svg)](https://dotnet.microsoft.com/)
[![BOOTH](https://img.shields.io/badge/BOOTH-%E7%84%A1%E6%96%99%E7%89%88%E3%81%82%E3%82%8A%20%2F%20Pro%20500%E5%86%86-fc4d50.svg)](https://booth.pm/ja/items/6396052?utm_source=github&utm_medium=readme&utm_campaign=vsdpro)


[日本語](README.md) | [English](README.en.md) | [한국어](README.ko.md) | [简体中文](README.zh.md)

VRChatで撮ったスクリーンショットを、ワールド名と一緒にDiscordへ自動送信するWindowsツールです。

有料版Pro (連写まとめ送信・フォーラム日付別スレッド・年月別アーカイブ・VRChat起動検知による自動監視・ログ解析Embed) はBOOTHで500円で販売中です: https://booth.pm/ja/items/6396052?utm_source=github&utm_medium=readme&utm_campaign=vsdpro

![VSD](docs/images/booth-main.png)

![画面 (日本語)](docs/images/screenshot-ja.png)
![有料版Pro画面](docs/images/screenshot-pro-ja.png)

🎉 **BOOTHにて配布中！** 👉 [BOOTHはこちら](https://yuta-vtuber.booth.pm/items/6396052)
📖 [マニュアルはこちら](https://docs.google.com/document/d/14dMVd8EGtMno6WoyTJy1ply1nl4FLZevTR6Idnh23lc/edit?usp=sharing)


## 機能

- 指定フォルダ (サブフォルダ含む) に新しいPNGが追加されると、Discord Webhookへ自動送信
- VRChatのログからワールド名を取得し、撮影日時と一緒にEmbedで添付
- 撮影直後の書き込み中ファイルを送らないよう、書き込み完了を待ってから送信
- 送信先Webhookを複数登録でき、行ごとにON/OFF切り替え可能
- 10MBを超える画像はJPEG変換・リサイズでDiscordの添付上限に合わせて自動調整 (圧縮オプションON時)
- 変換は送信時だけの一時変換で、元のスクリーンショットファイルは変更されません (変換前後で元ファイルが不変か自動検証し、変わっていた場合は送信しません)
- 送信先Webhookごとに、ワールド名パターンとインスタンス種別 (Public/Friends+/Friends/Invite+/Invite/Group) で自動振り分けできます (送信コントロールタブ。ルールの無い送信先は常に送信)
- 送信に失敗した写真は永続リトライキューへ保存され、未投稿が確実な失敗 (429/接続失敗等) は自動再送、投稿済みの可能性がある失敗 (5xx/タイムアウト等) は二重投稿を避けて手動再送
- Webhook URLはWindows DPAPIで暗号化して保存し、画面ではマスク表示 (旧形式の平文設定は自動移行)
- 投稿先プロファイルの保存・切り替えと、キャンセル猶予付き遅延送信 (送信設定タブ)
- UI言語は日本語・英語・韓国語・中国語に対応
- 起動時にGitHubの最新バージョンを確認してお知らせ

### 有料版 (Pro) の機能

有料版だけの機能は、短時間に撮った連写を1投稿にまとめる送信、フォーラムチャンネルへの日付別スレッド投稿、送信成功した写真の年月別フォルダへの自動アーカイブ、VRChatの起動・終了検知による監視の自動開始・停止、VRChatログ解析によるワールドID・同席者のEmbed添付です。

複数Webhookへの一斉送信 (行ごとのON/OFF) は無料版にもあります。永続リトライキュー、Webhook URLのDPAPI暗号化、投稿先プロファイルの保存・切り替え、遅延送信も、v1.4.0.0から無料版・有料版共通の機能です (公開中のv1.3.2の無料版には含まれません)。

## 動作環境

- Windows
- .NET 10 デスクトップランタイム (LTS)
- VRChat (ワールド名取得のため、VRChatのログが存在すること)
- DiscordサーバーのWebhook URL

開発中のバージョンは1.4.0.0です (このREADMEの機能一覧はv1.4.0.0の内容です)。公開中の最新版はv1.3.2です。

## インストール

1. [BOOTH](https://yuta-vtuber.booth.pm/items/6396052)からダウンロードし、ZIPを展開します。
2. .NET 10 デスクトップランタイムが入っていない場合は、Microsoftの公式サイトからインストールします。
3. `VRChat_Screenshot_Discord.exe` を起動します。

MSIインストーラーを使う場合、サイレントインストール(`msiexec /i <MSIファイル> /qn`)ではスタートアップ登録の確認ダイアログは表示されず、登録もされません。サイレント時に登録したい場合は `ADDSTARTUP=1` を付けてください(登録しない場合は `ADDSTARTUP=0`)。 `ADDSTARTUP=0`を付けて修復/再インストールすると既存の登録を解除でき、アンインストール時にも自版のスタートアップ登録は解除されます。

## 使い方

1. Discordで送信先チャンネルのWebhookを作成します (サーバー設定 → 連携サービス → ウェブフック → 新しいウェブフック → URLをコピー)。
2. VSDの「Webhook設定」タブにサーバー名とWebhook URLを登録し、ONにします。
3. メインタブでVRChatのスクリーンショット保存フォルダを指定します。
4. 「監視開始」を押します。以後、そのフォルダにPNGが追加されるたびにDiscordへ送信されます。

## FAQ・トラブルシューティング

**Q. 画像が送信されません。**
A. 「監視開始」を押しているか、Webhook URLが正しいか、送信先の行がONになっているかを確認してください。ワールド名が取得できない場合 (VRChatのログが見つからない場合) は送信されません。VRChatを一度起動してワールドに入ってからお試しください。

**Q. 大きい画像が送れません。**
A. Discordのファイルサイズ上限に引っかかる場合があります。「10MB圧縮」をONにすると、上限を超える画像を圧縮して送信します。

**Q. Webhook URLは公開してもいいですか?**
A. いいえ。Webhook URLを知っている人は誰でもそのチャンネルへ投稿できます。URLは他人に教えず、漏れた場合はDiscord側でWebhookを作り直してください。

## ライセンス

Copyright (c) 大狼ユタ (oogamiyuta)

本ソフトウェア(無料版)はGNU General Public License v3.0 (GPL-3.0) の下で提供されています。詳細は [LICENSE](LICENSE) を参照してください。有料版Proは別ライセンスです。

## 免責

本ツールはVRChat Inc.およびDiscord Inc.とは無関係の、非公式のコミュニティツールです。

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org). See [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md) for team roles and the privacy policy. This applies to the free edition in this repository only; the commercial Pro edition is not signed under this policy.

# VSD 無償版 MSIX / Microsoft Store パッケージング

VRChat_Screenshot_Discord 無償版を Microsoft Store で配布するための
Windows Application Packaging Project (`VSD_MSIX_Package.wapproj`) と
`Package.appxmanifest`。Pro 版のコードは含まない。

## 構成

- `Package.appxmanifest`
  - `runFullTrust` + `internetClient` capability
  - `desktop:StartupTask` (`TaskId=VSDStartupTask`, 既定 `Enabled="false"`)
    - 従来版はインストーラーが確認の上でスタートアップフォルダに
      ショートカットを作る。MSIX 版はアプリ内の
      「Windows起動時に自動起動」チェックボックス
      (`VRChat_Screenshot_Discord/Form1.PackageStartup.vb` /
      `PackageStartup.vb`) でユーザーが有効化する。
    - パッケージ外実行 (MSI/ZIP 版) ではチェックボックス自体を表示せず、
      従来動作を変えない。
  - Store 版では GitHub バージョン確認と外部ダウンロード誘導を無効化する
    (更新は Store 経由)。
- 本体プロジェクトの TargetFramework は
  `net10.0-windows10.0.19041.0` (WinRT の `StartupTask` API を使うため)。
  最低 OS は Windows 10 バージョン 2004 (19041)。

## ★ Store 申請時に置き換えるプレースホルダー

Partner Center でアプリ名を予約すると、次の値が割り当てられる。
`Package.appxmanifest` の該当箇所をそのまま置き換えること。

| 場所 | 現在の値 | 置き換え先 |
|---|---|---|
| `Identity/@Name` | `REPLACE-WITH-STORE-IDENTITY-NAME` | Partner Center の「パッケージ ID 名」 |
| `Identity/@Publisher` | `CN=REPLACE-WITH-STORE-PUBLISHER-ID` | Partner Center の「パッケージ発行者 ID」(`CN=...`) |
| `Properties/PublisherDisplayName` | `REPLACE-WITH-STORE-PUBLISHER-DISPLAY-NAME` | 発行者表示名 |
| `Identity/@Version` | `1.4.0.0` | 提出バージョン (4 桁目リビジョンは Store 用に 0) |

Visual Studio で「公開 > アプリ パッケージの作成 > Microsoft Store」を
選んでサインインすると、上記は自動で書き換わる。手で書き換えてもよい。
Store 提出用パッケージは Microsoft が再署名するため、自己署名証明書は
不要 (SmartScreen 警告も出ない)。

## ビルド

前提: Visual Studio (DesktopBridge / Windows アプリケーション
パッケージング) + Windows 10/11 SDK のあるマシン。
sz0 には SDK が無いため、ビルドは vtuber2 で行う。

```powershell
& "C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" `
  VSD_MSIX_Package\VSD_MSIX_Package.wapproj `
  /p:Configuration=Release /p:Platform=x64 `
  /p:GenerateAppxPackageOnBuild=true
```

出力: `VSD_MSIX_Package\AppPackages\...\*.msix`
(署名なし。Store 提出はこの形式の `.msixupload` を作るか、
VS の公開ウィザードを使う)。

## サイドロード検証 (自己署名)

検証用にだけ自己署名証明書で署名する。**配布には使わない。**
証明書の Subject はマニフェストの `Identity/@Publisher` と
完全一致させること。

```powershell
$cert = New-SelfSignedCertificate -Type Custom `
  -Subject "CN=REPLACE-WITH-STORE-PUBLISHER-ID" `
  -KeyUsage DigitalSignature -FriendlyName "VSD MSIX test (do not distribute)" `
  -CertStoreLocation "Cert:\CurrentUser\My" `
  -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
$pw = ConvertTo-SecureString "test-password" -AsPlainText -Force
Export-PfxCertificate -Cert $cert -FilePath .\VSD_MSIX_test.pfx -Password $pw

& "...\MSBuild.exe" VSD_MSIX_Package\VSD_MSIX_Package.wapproj `
  /p:Configuration=Release /p:Platform=x64 `
  /p:GenerateAppxPackageOnBuild=true `
  /p:AppxPackageSigningEnabled=true `
  /p:PackageCertificateKeyFile=<pfx のフルパス> `
  /p:PackageCertificatePassword=test-password
```

インストール先では証明書を「信頼されたユーザー」または
「信頼されたルート証明機関」にインポートしてから
`Add-AppxPackage` する。検証後はパッケージと証明書を削除する。
`*.pfx` は `.gitignore` 済みでコミットされない。

## 設定ファイルと AppData 仮想化

本体は設定 (`VRChat_Screenshot_Discord.dll.config`,
`DataGridViewData.json`, `SendProfiles.json`, `RetryQueue.json`) を
保存する。保存先は実行形態で切り替える
(`PackageStartup.SettingsFolderPath()`)。

- 従来版 (MSI/ZIP): `%AppData%\VRChat_Screenshot_Discord\` (従来どおり)
- MSIX 版: `ApplicationData.Current.LocalFolder` 配下
  (`%LocalAppData%\Packages\<PackageFamilyName>\LocalState\VRChat_Screenshot_Discord\`)

MSIX パッケージ実行時は
`Environment.GetFolderPath(SpecialFolder.ApplicationData)` が空文字を返し、
従来コードのままでは `Path.Combine` で起動時例外になることを
win-vm 実機検証で確認したため、この切り替えが必要。

- 従来版の設定は Store 版へ自動では引き継がれない (逆も同じ)。
  移行が必要なら初回起動時に従来パスからコピーする処理を別途検討する。
- アンインストールで設定も一緒に消える。
- VRChat ログフォルダは `%UserProfile%\AppData\LocalLow\VRChat\VRChat`
  を直接組み立てる (`PackageStartup.VrChatLogFolderPath()`)。
  従来の `LocalApplicationData.Replace("Local", "LocalLow")` は
  MSIX 仮想化パスで壊れる可能性があるため。
  スクリーンショットフォルダの監視は実パスをそのまま読む。

## 既知の注意

- 管理者権限は要求しない (マニフェスト・本体とも昇格なし)。
- パッケージサイズは .NET ランタイム同梱 (自己完結 publish) のため
  従来版より大きくなる。
- `Microsoft.Windows.SDK.NET.dll` (約 25MB) が出力に含まれる
  (WinRT 投影)。従来版の配布物にも含まれるようになる。

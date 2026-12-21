# VSD (VRChat_Screenshot_Discord)

[![Latest Release](https://img.shields.io/github/v/release/oogamiyuta/VRChat_Screenshot_Discord?label=release)](https://github.com/oogamiyuta/VRChat_Screenshot_Discord/releases)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10%20LTS-512BD4.svg)](https://dotnet.microsoft.com/)
[![BOOTH](https://img.shields.io/badge/BOOTH-%E7%84%A1%E6%96%99%E7%89%88%E3%81%82%E3%82%8A%20%2F%20Pro%20500%E5%86%86-fc4d50.svg)](https://booth.pm/ja/items/6396052)


[日本語](README.md) | [English](README.en.md) | [한국어](README.ko.md) | [简体中文](README.zh.md)

一款 Windows 工具，可将您在 VRChat 中拍摄的截图连同世界名称自动发送到 Discord。

付费Pro版 (连拍合并发送、论坛按日期分帖、按年月归档、检测VRChat启动自动监视、日志解析Embed) 正在BOOTH以500日元销售: https://booth.pm/ja/items/6396052

![VSD](icon/icon.png)

🎉 **正在 BOOTH 上发布！** 👉 [前往 BOOTH](https://yuta-vtuber.booth.pm/items/6396052)
📖 [使用手册](https://docs.google.com/document/d/14dMVd8EGtMno6WoyTJy1ply1nl4FLZevTR6Idnh23lc/edit?usp=sharing)

![截图](https://github.com/user-attachments/assets/af70a0d6-6bd8-4477-8e12-af8160cae58d)
![截图](https://github.com/user-attachments/assets/c3486a95-42d3-4ef9-97ae-9eba0f103329)

## 功能

- 当指定文件夹（含子文件夹）中新增 PNG 时，自动通过 Discord Webhook 发送
- 从 VRChat 日志中获取世界名称，并与拍摄时间一起以 Embed 形式附上
- 等待文件写入完成后再发送，不会发送拍摄后仍在写入中的文件
- 可注册多个发送目标 Webhook，并逐行开关 ON/OFF
- 超过 10MB 的图片会自动转换为 JPEG 并缩放以符合 Discord 附件上限（开启压缩选项时）
- 转换仅在发送时临时进行，原始截图文件不会被修改（发送前后会自动验证原文件未发生变化，如有变化则不发送）
- 每个发送目标可按世界名称模式和实例类型（Public/Friends+/Friends/Invite+/Invite/Group）自动分发（发送设置选项卡；没有规则的目标始终发送）
- 发送失败的照片会保存在持久重试队列中：确定未发布的失败（429/连接失败等）自动重发，可能已发布的失败（5xx/超时等）为避免重复而手动重发
- Webhook URL 使用 Windows DPAPI 加密保存，界面上以掩码显示（旧版明文设置会自动迁移）
- 发送目标配置文件的保存与切换，以及带取消宽限的延迟发送（发送设置选项卡）
- 界面语言支持日语、英语、韩语、中文
- 启动时检查 GitHub 上的最新版本并通知

### 付费版（Pro）功能

Pro版独有功能包括：将短时间内连续拍摄的照片合并为一条帖子发送、向论坛频道按日期分帖发布、将发送成功的照片自动归档到年月文件夹、检测VRChat启动与退出以自动开始/停止监视、通过VRChat日志解析将世界ID和同场用户附加到Embed。

向多个Webhook同时发送（逐行ON/OFF）免费版也具备。持久重试队列、Webhook URL的DPAPI加密、发送目标配置文件的保存与切换、延迟发送自v1.4.0.0起为免费版与付费版的共同功能（不包含在已发布的v1.3.2免费版中）。

## 运行环境

- Windows
- .NET 10 桌面运行时（LTS）
- VRChat（需要存在 VRChat 日志以获取世界名称）
- Discord 服务器的 Webhook URL

开发中版本为 1.4.0.0（本README的功能列表为v1.4.0.0的内容）。已发布的最新版本为v1.3.2。

## 安装

1. 从 [BOOTH](https://yuta-vtuber.booth.pm/items/6396052) 下载并解压 ZIP。
2. 如果未安装 .NET 10 桌面运行时，请从 Microsoft 官方网站安装。
3. 运行 `VRChat_Screenshot_Discord.exe`。

使用 MSI 安装程序时，静默安装(`msiexec /i <MSI 文件> /qn`)不会显示启动项注册确认对话框，也不会注册。如需在静默安装时注册，请添加 `ADDSTARTUP=1`(不注册则为 `ADDSTARTUP=0`)。 使用 `ADDSTARTUP=0` 修复/重新安装可取消现有注册，卸载时也会取消本版本的启动项注册。

## 使用方法

1. 在 Discord 中为目标频道创建 Webhook（服务器设置 → 整合 → Webhook → 新建 Webhook → 复制 URL）。
2. 在 VSD 的「Webhook 设置」选项卡中注册服务器名称和 Webhook URL，并将其打开。
3. 在主选项卡中指定 VRChat 截图保存文件夹。
4. 点击「开始监视」。之后，该文件夹中每新增一张 PNG，都会发送到 Discord。

## 常见问题与故障排除

**Q. 图片没有发送。**
A. 请确认已点击「开始监视」、Webhook URL 正确、发送目标行处于 ON 状态。如果无法获取世界名称（找不到 VRChat 日志），将不会发送。请先启动 VRChat 并进入一个世界后再试。

**Q. 大图片发送失败。**
A. 可能超过了 Discord 的文件大小上限。打开「10MB 压缩」后，超过上限的图片会压缩后再发送。

**Q. 可以公开 Webhook URL 吗？**
A. 不可以。任何知道该 URL 的人都可以向该频道发帖。请勿将 URL 告诉他人；如已泄露，请在 Discord 中重新创建 Webhook。

## 许可证

GPL-3.0（见 [LICENSE](LICENSE)）

## 免责声明

本工具是与 VRChat Inc. 和 Discord Inc. 无关的非官方社区工具。

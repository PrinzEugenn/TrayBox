# TrayBox

**Windows 11 通知区域图标收纳 · A tray icon organizer for Windows 11**

[简体中文](#简体中文) · [English](#english)

| 收纳与分组 · Tray and groups | 外观与启动 · Appearance and startup |
| --- | --- |
| <img src="docs/screenshots/box-light.png" width="370" alt="TrayBox 浅色收纳盒，显示三组示例图标"> | <img src="docs/screenshots/appearance.png" width="435" alt="TrayBox 外观设置，含图标尺寸和名称开关"> |

[深色收纳盒截图 · Dark mode screenshot](docs/screenshots/box-dark.png) · 截图使用示例数据 · Screenshots use demo data

## 简体中文

### 下载

适用于 **Windows 11 x64**。从 [发布页](https://github.com/PrinzEugenn/TrayBox/releases/tag/v0.23.4) 下载 ZIP，完整解压后运行 `TrayBox.exe`。程序静默启动，点通知区域的 TrayBox 图标打开或收起收纳盒。

| 下载 | 运行要求 |
| --- | --- |
| `TrayBox-0.23.4-win-x64-portable.zip` | 自带运行库，解压即用 |
| `TrayBox-0.23.4-win-x64-compact.zip` | 已安装 [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) |

### 使用

- 拖入图标收纳，拖出恢复，盒内可拖动排序。单击、双击和右键转发给原应用。
- 点击「整理」创建和管理分组，随时可拖动分组标题调整顺序。拖动窗口顶部空白区可移动位置。
- 自动识别商店应用（MSIX）与带版本号目录应用的更新，更新后保持原有收纳与分组，不产生重复记录。
- 在「设置 → 语言」选择「跟随系统」「简体中文」或「English」，切换立即生效。
- 在「设置 → 外观与启动」调整主题、毛玻璃、尺寸、名称显示与开机自启。在「图标收纳」查看暂不可收纳的原因。
- 所有操作仅在本地完成，配置保存在 `%LOCALAPPDATA%\TrayBox`。升级或退出时，从托盘右键菜单选择「退出并恢复图标」。

## English

| Grouped tray icons | Language settings |
| --- | --- |
| <img src="docs/screenshots/box-en.png" width="370" alt="TrayBox in English with three icon groups"> | <img src="docs/screenshots/settings-en.png" width="370" alt="TrayBox Settings in English with the Language selector"> |

[Appearance & startup screenshot](docs/screenshots/appearance-en.png)

### Download

For **Windows 11 x64**. Download a ZIP from the [release page](https://github.com/PrinzEugenn/TrayBox/releases/tag/v0.23.4), extract the full folder, and run `TrayBox.exe`. Click its notification-area icon to open or hide the box.

| Download | Requirements |
| --- | --- |
| `TrayBox-0.23.4-win-x64-portable.zip` | Includes the runtimes |
| `TrayBox-0.23.4-win-x64-compact.zip` | Requires [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) |

### Use

- Drag icons in to collect them, out to restore them, or within the box to reorder. Clicks and context menus go to the original app.
- Select **Organize** to manage groups. Drag a group header any time to reorder it, or drag the empty top bar area to move the window.
- Automatically keeps collection and group assignments across app updates for Store/MSIX and versioned-folder apps without creating duplicate entries.
- Use **Settings** (the gear button) → **Language** to choose **English**, **System default**, or Simplified Chinese. Changes apply immediately.
- Open **Settings → Appearance & startup** for theme, Acrylic, icon size, icon names, and startup on login. **Tray icons** explains why an icon is unavailable.
- Everything runs locally and saves settings in `%LOCALAPPDATA%\TrayBox`. Before updating or quitting, choose **Exit and restore icons** from the tray menu.

[第三方声明 · Third-party notices](THIRD-PARTY.md) · Author: DownBad

# WDM · 清风输入法词库管理器

WindInput Dictionary Manager 是一款 Windows 桌面工具，可以在同一个窗口里查找词条、整理分库、管理短语和撤销修改。WDM 独立运行，切换查看的词库方案不会改变清风当前的输入方案。

[使用手册](docs/usage.md) · [快捷键](docs/usage.md#窗口快捷键) · [数据与备份](docs/usage.md#路径与数据) · [开发与测试](docs/development.md) · [许可证](LICENSE)

![在拼音词库中查看“星河”的编码、权重和收录来源，图中使用合成词条](docs/images/browse.png)

## 主要功能

- **查词与加词**　按词条或编码搜索拼音、英文、五笔和其他标准码表，查看同词在各库中的收录情况，缺词时直接添加。
- **整理词库**　新建分库，按方案启停、分类或设置只读保护。对比两个词库时，可以区分重复收录、编码差异和独有词条。
- **批量编辑**　跨页选择用户词条，批量调权、移动或删除。临时词库支持按使用次数和闲置天数筛选。
- **管理短语**　按分组和适用方案查看系统短语，维护用户短语分库。命令和占位符按原文显示，WDM 不执行其中的命令。

## 下载与运行

在 [GitHub Releases](https://github.com/luaotix/WindInput-Dictionary-Manager/releases/latest) 下载文件名以 `-windows-x64.zip` 结尾的便携包，完整解压到可写目录，运行 `清风输入法词库管理器.exe`。

运行环境为 Windows x64、.NET Framework 4.8、WebView2 Runtime 和清风输入法 **0.137.0-beta.2 或更高版本**。

首次打开时，WDM 会检测清风版本。使用自定义安装目录时，请在「设置 → 常规 → 词库位置」核对清风安装目录和用户数据目录。按 **Ctrl+F** 搜索，点击词条即可查看来源。

## 从源码运行

构建需要 PowerShell 7 和 .NET SDK，首次还原依赖时需要访问 NuGet。在项目根目录运行以下命令即可启动开发预览版。

```powershell
./build.ps1
& './src/Desktop/bin/Release/net48/清风输入法词库管理器 Preview.exe'
```

## 数据保护

浏览、搜索、排序和对比不会改写词库。关闭窗口时，尚未保存的词条或短语会提示继续编辑或放弃。设置页遇到[版本检查](docs/usage.md#首次使用)时，重新检测成功或关闭窗口会放弃未保存的设置。保存和恢复词库前会核对文件变化并备份受影响的原件，可在「保存记录」里撤销。备份有保留上限，批量整理前请另存一份重要数据。

独立版首次使用默认把个人数据放在程序旁的 `Data/`。更换程序目录后，可在「设置 → 存储管理 → 使用已有目录」接回原有配置和操作备份。要将当前数据复制到新位置，请选择「迁移到空目录」。两项操作均在下次启动时生效。

升级前关闭所有 WDM 窗口，将新版便携包解压覆盖到原程序目录，保留 `Data/`、`data-location.json` 和自备的 `wdm.paths`。首次升级旧格式时会先备份并校验个人配置。制作正式版便携包请运行 `./build.ps1 -Stable`，详见[分发说明](docs/development.md#本地数据与源码分发)。

WDM 的个人数据目录可能包含完整词库、短语备份和搜索记录。反馈问题时，请使用示例词条并遮盖截图中的个人路径。详见[路径与数据](docs/usage.md#路径与数据)。

## 复用说明

WDM 使用 [LGPL-3.0-only](LICENSE)，另附 [GPL 第三版条款](LICENSES/GPL-3.0.txt)。

标题栏、调色板及本机字体扫描源自 WindInput Theme Manager 0.8.0，通用界面组件、排版、设置与关于页布局及山水插图沿用其 0.9.0 设计。WDM 对窗口、页面宿主、词库操作和偏好保存做了适配。Copyright © 2026 WindInput Theme Manager contributors.

构建输出会附带许可与声明。分发前请使用[独立的输出目录](docs/development.md#本地数据与源码分发)，避免带上本机配置或个人备份。

第三方组件的许可与声明见 [WebView2 许可](LICENSES/WebView2-LICENSE.txt)、[WebView2 声明](LICENSES/WebView2-NOTICE.txt)、[Tomlyn 许可](LICENSES/Tomlyn-LICENSE.txt)、[.NET 支持库许可](LICENSES/dotnet-MIT.txt)及其 [9.x](LICENSES/dotnet-9-NOTICE.txt) 和 [10.x](LICENSES/dotnet-10-NOTICE.txt) 第三方声明。

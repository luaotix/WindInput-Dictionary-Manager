# WDM · 清风输入法词库管理器

WindInput Dictionary Manager 是一款 Windows 桌面工具，可以在同一个窗口里查找词条、整理分库、管理短语和撤销修改。WDM 独立运行，切换查看的词库方案不会改变清风当前的输入方案。

WDM 也可以与 [清风输入法主题管理器（WTM）](https://github.com/luaotix/WindInput-Theme-Manager) 配合使用。你可以在 WTM 中为主题方案绑定切换短语，再到 WDM 中查看和整理这些短语。

[使用手册](docs/usage.md) · [快捷键](docs/usage.md#窗口快捷键) · [数据与备份](docs/usage.md#路径与数据) · [开发与测试](docs/development.md) · [许可证](LICENSE)

![在拼音词库中查看“星河”的编码、权重和收录来源，图中使用合成词条](docs/images/browse.png)

## 主要功能

- **查词与加词**　在「全部词库」按内容或编码查找当前方案的词条、用户短语和系统短语。切换词库或方案时沿用搜索框的当前内容，清空后保持空白，重新打开窗口也从空搜索开始。快捷加词时，点搜索框的 × 或改搜其他词即可放弃本次加词。
- **一词多码**　搜索加词时可以直接在原卡片里逐行添加编码，共用权重和目标词库。新增用户短语也支持多个编码。已有词条或短语可在详情中补充编码，填好一个即可保存，需要更多时再加行。重复项自动跳过，整批新增可以一次撤销。
- **[编码提示](docs/usage.md#编码提示)**　含异常空格、零宽字符等的记录自动排到列表顶部。内置词库中仅编码超长的词条只在详情中提示。可直接选择「修复」或「忽略」。忽略后，同一库中该词条的原编码不再提醒，重启后仍有效。
- **整理词库**　新建分库，按方案启停、分类或设置只读保护。对比两个词库时，可以区分重复收录、编码差异和独有词条。
- **批量编辑**　跨页选择用户词条，批量调权、移动或删除。临时词库支持按使用次数和闲置天数筛选，转移时默认选中主词库，改选的目标仅在当前窗口内记住。
- **[词频与候选调整](docs/usage.md#词频与候选调整)**　在侧栏「其他」里查看临时词库、词频和候选调整。可删除词频，添加、编辑或撤销置顶与屏蔽规则，支持批量处理、文件编辑、导入、导出和清空。单个导入文件上限为 8 MiB，修改前自动备份。
- **管理短语**　在列表的「状态」列或详情里直接启停单条短语，切换后立即保存，可在保存记录中撤销。编辑时直接显示权重、顺序和状态。侧栏的用户短语库和系统短语分组可分别拖动排序。用户短语可跨页、跨库勾选，批量移入默认库或分库。命令和占位符按原文显示，WDM 不执行其中的命令。
- **[短语模板](docs/usage.md#短语模板)**　在「短语 → 模板」一起查看自己的模板和清风预制示例。用 `__1__`、`__2__` 标出每次要填的地方，重复编号只填一次。新增时可以直接编辑下方原文，也可以为分库设置默认模板，按 Ctrl+Enter 连续录入。

## 下载与运行

在 [GitHub Releases](https://github.com/luaotix/WindInput-Dictionary-Manager/releases/latest) 下载文件名以 `-windows-x64.zip` 结尾的便携包，完整解压到可写目录，运行 `清风输入法词库管理器.exe`。

运行环境为 Windows x64、.NET Framework 4.8、WebView2 Runtime 和清风输入法 **0.137.0-beta.2 或更高版本**。

首次打开时，WDM 会检测清风版本。使用自定义安装目录时，请在「设置 → 常规 → 词库位置」核对清风安装目录和用户数据目录。按 **Ctrl+F** 搜索，点击词条即可查看来源。

## 清风输入法辅助工具

这是我为[清风输入法](https://github.com/huanfeng/WindInput)开发的一系列开源辅助工具，围绕日常使用中的不同需求制作，均可独立运行，按需选用。

| 工具 | 主要功能 |
|---|---|
| [WTM · 清风输入法主题管理器](https://github.com/luaotix/WindInput-Theme-Manager) | 主题预览、试打、分组管理、自动轮换与主题制作 |
| **WDM · 清风输入法词库管理器**（当前项目） | 词条搜索、词库整理、编码编辑与短语管理 |
| [清风万象模型更新器](https://github.com/luaotix/WindInput-Wanxiang-Updater) | 模型下载、更新、加载验证与权重调节 |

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

WDM 的个人数据目录可能包含完整词库、短语备份和旧版本保存的搜索记录。反馈问题时，请使用示例词条并遮盖截图中的个人路径。详见[路径与数据](docs/usage.md#路径与数据)。

## 复用说明

WDM 的独立窗口与可嵌入组件共用词库工作区源码。日常构建同时生成 `Wdm.Workspace.dll` 和 `Wdm.Core.dll`，可供相邻的 WTM 开发预览版使用。嵌入 WTM 时，清风路径统一在 WTM 的「设置 → 常规」中修改。WDM 单独构建、运行和发行均无需 WTM。详见[窗口与工作区](docs/development.md#窗口与工作区)。

WDM 使用 [LGPL-3.0-only](LICENSE)，另附 [GPL 第三版条款](LICENSES/GPL-3.0.txt)。Copyright © 2026 WindInput Dictionary Manager contributors.

标题栏、调色板及本机字体扫描源自 WindInput Theme Manager 0.8.0，通用界面组件、排版、设置与关于页布局及山水插图沿用其 0.9.0 设计。WDM 对窗口、页面宿主、词库操作和偏好保存做了适配。Copyright © 2026 WindInput Theme Manager contributors.

构建输出会附带许可与声明。分发前请使用[独立的输出目录](docs/development.md#本地数据与源码分发)，避免带上本机配置或个人备份。

第三方组件的许可与声明见 [WebView2 许可](LICENSES/WebView2-LICENSE.txt)、[WebView2 声明](LICENSES/WebView2-NOTICE.txt)、[Tomlyn 许可](LICENSES/Tomlyn-LICENSE.txt)、[.NET 支持库许可](LICENSES/dotnet-MIT.txt)及其 [9.x](LICENSES/dotnet-9-NOTICE.txt) 和 [10.x](LICENSES/dotnet-10-NOTICE.txt) 第三方声明。

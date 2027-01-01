# WDM 开发说明

[项目首页](../README.md) · [使用手册](usage.md)

## 项目结构

| 目录 | 职责 | 常用入口 |
| --- | --- | --- |
| [src/Core](../src/Core) | 方案发现、查询、差异比较、文件写入、备份和清风通信 | [Catalog](../src/Core/Catalog.cs)、[Editor](../src/Core/Editor.cs)、[Storage](../src/Core/Storage.cs)、[WindEdit](../src/Core/WindEdit.cs) |
| [src/Desktop](../src/Desktop) | WinForms 窗口、WebView2 宿主、设置和消息处理 | [App](../src/Desktop/App.cs)、[DictionaryWorkspace](../src/Desktop/DictionaryWorkspace.cs)、[Preferences](../src/Desktop/Preferences.cs) |
| [desktop](../desktop) | 工作区页面、交互、样式和图标 | [页面](../desktop/index.html)、[消息桥](../desktop/bridge.js)、[列表](../desktop/app.js) |
| [tests](../tests) | 合成数据回归和隔离窗口测试 | [核心测试](../tests/Tests.cs)、[窗口测试](../tests/UiTest.cs) |
| [tools](../tools) | 生成桌面图标及品牌图片 | [make-icon.ps1](../tools/make-icon.ps1) |
| [LICENSES](../LICENSES) | 依赖许可及引用条款 | [复用说明](../README.md#复用说明) |

例如，修改分库重命名时，从 [libraries.js](../desktop/libraries.js) 查看交互和请求，沿消息桥找到工作区处理逻辑，再检查 [BookLibraries](../src/Core/BookLibraries.cs) 与 [BookTransactions](../src/Core/BookTransactions.cs) 如何更新文件、开关、分类和顺序。对应回归用例见 [BookLibraryTests](../tests/BookLibraryTests.cs)。

## 构建与验证

使用 Windows x64、PowerShell 7 和现代 .NET SDK。目标框架为 .NET Framework 4.8，窗口需要 WebView2 Runtime。NuGet 还原框架引用程序集、Tomlyn 和 WebView2 SDK。无需安装其他管理器。

在仓库根目录执行下列命令，生成桌面程序并运行核心回归。只构建时可省略 `-Test`。

```powershell
./build.ps1 -Test
```

桌面程序位于 `src/Desktop/bin/Release/net48/`。构建前请关闭该目录中的预览窗口，脚本发现窗口在用时会停止。核心测试在自己的临时目录中使用 PowerShell 7 创建目录连接，以验证写入和备份保护。版本号见 [Directory.Build.props](../Directory.Build.props)，清风兼容门槛见 [WindVersion.Minimum](../src/Core/WindVersion.cs)。检测使用完整版本字符串，包含测试版序号。

窗口测试使用独立的 WebView2 配置和合成词库，程序退出时会清理本次夹具。每次使用新的输出目录，避免误读上次的测试结果。

```powershell
$out = "checks/ui-$([guid]::NewGuid().ToString('N'))"
dotnet build src/Desktop/Wdm.Desktop.csproj -c Release -p:UiTest=true -o $out
if ($LASTEXITCODE) { throw '窗口测试构建失败' }
$test = Start-Process -FilePath "$out/Wdm.UiTest.exe" -Wait -PassThru -WindowStyle Hidden
if ($test.ExitCode -ne 0) { throw "请检查 $out/result.txt" }
if ((Get-Content "$out/result.txt" -Raw -ErrorAction Stop).Trim() -ne 'PASS') {
    throw "请检查 $out/result.txt"
}
```

如需保留截图，启动测试前将 `$env:WDM_TEST_SCREENSHOTS` 设为 `1`，测试结束后移除该环境变量。截图仅供本地验收，分享前请逐张核对。

测试入口仅在 `UiTest=true` 时编译。核心和窗口测试不需要日用词库，无法代替与清风服务的实际联调。修改写入逻辑时，应覆盖只读保护、冲突、外部修改、备份和回退。验证在线写入还需单独准备隔离的清风进程、用户目录和编辑会话。

## 窗口与工作区

[工作区项目](../src/Workspace/Wdm.Workspace.csproj) 编译同一份桌面源码，排除独立窗口、窗口布局及进程入口，界面资源嵌入组件。日常运行 `./build.ps1` 会同时更新 `src/Workspace/bin/Release/net48/`，独立版发行包保持原有清单。WTM 的固定预览入口预加载时从此处读入两个程序集，再次进入时检查本工程的 `desktop/`，界面资源有变动才重建工作区。修改 C# 后请重启正在使用该组件的 WTM 预览版。

正式版 WTM 构建时使用 Stable 配置，工作区和核心库均开启优化，关闭调试符号。WTM 在还原和构建时传入 `WtmWebView2Root`，工作区直接使用宿主校验的 WebView2 SDK。单独构建 WDM 时仍通过 NuGet 还原。正式版宿主传入空的第三个参数以使用组件内置的界面资源。

宿主传入的个人目录独立于本机 WDM 数据目录，初始化前调用 `ProfileFormat.Prepare`。默认情况下，已保存的词库路径优先于 `DefaultInstallation` 和 `DefaultUserDirectory`。WTM 在初始化前设置 `UseHostPaths = true` 并指定这两个目录，工作区只使用宿主路径，忽略 `wdm.paths` 和 `roots.txt`，重新检测不会改写路径文件。

开启词库管理后，WTM 在主界面就绪时预加载隐藏的工作区。宿主预先注册 `wdm-local://app`，通过 `InitializeAsync` 的 `hostEnvironment` 参数传入主窗口的 WebView2 环境。词库使用独立的浏览器配置，按该配置目录统计和清理缓存，共享进程不单设启动缓存参数。页面就绪后，宿主在首次显示词库或词库设置时调用 `Activate()`，此时才读取词条，重复调用不会重载。独立版自行创建环境，启动时直接加载词库。组件使用「词库方案」旁的齿轮，主窗口的标题栏与左侧导航始终由 WTM 管理。切换菜单前调用 `CanHideAsync` 检查编辑状态，允许后隐藏控件并保留实例。修改共用短语后用 `NotifyPhrasesChanged` 通知工作区刷新，关闭窗口前使用 `CanCloseAsync` 处理未保存的内容。

[DictionaryView](../src/Desktop/DictionaryView.cs) 按顺序读取页面资源并组装 HTML。新增脚本或样式时，同步检查资源顺序、[桌面项目](../src/Desktop/Wdm.Desktop.csproj)的复制范围和 Git 文件清单。页面通过 `{op,args,id?}` 发送请求，带编号的请求接收 `{id,data}` 或 `{id,error}`。

独立窗口挂载 `Wdm.Desktop.DictionaryWorkspace.View`。其他 WinForms 宿主可按以下方式复用工作区。

1. 创建工作区时传入程序目录和独立配置目录，挂载 `View` 后调用 `InitializeAsync`，按需传入初始配色。初始化前可设置 `LaunchDomain` 和 `LaunchScope`，优先于上次保存的位置。范围使用分类标识、短语分支标识或 `Book.identity`。
2. 用 `UpdateCaption` 传入标题和 DPI，监听 `WindowTheme`、`CaptionSettings` 和 `CaptionMask`，通过 `ToggleSettings` 切换设置。运行时用 `TrySetUiThemeAsync` 同步配色，有未保存的草稿时会返回 false。宿主指定的配色只影响本次会话。
3. 关闭前检查 `CanCloseAsync`，需要确认时等待 `CloseRequested`，最后释放工作区。初始化失败时也要释放工作区，重试请创建新实例。遇到同一配置的旧浏览器尚未退出，WDM 会对参数冲突做有限重试。
4. 监听 `RendererFailed`，向用户提示重新打开窗口。若中断时正在保存，先核对词库与保存记录，避免重复提交。共用个人数据目录时，先开的窗口决定本次 WebView2 缓存参数。

## 本地数据与源码分发

日常脚本生成的固定预览程序按 `roots.txt`、程序旁的 `wdm.paths`、项目根目录的 `wdm.paths`、系统默认目录的顺序查找路径。构建不会把本机路径文件复制到输出。直接构建桌面项目时不读取项目根目录的配置，窗口测试使用独立数据。

日常构建先输出到 `src/Desktop/obj/WdmPreview/`，再按运行文件清单更新固定入口。独立打包使用下列命令，禁用项目根目录路径回退，输出到全新的 `checks/release-<GUID>/`，保留固定预览入口和个人文件。

```powershell
./build.ps1 -Stable
```

正式包为 `WDM-<版本>-windows-x64.zip`，入口为 `清风输入法词库管理器.exe`。使用 `-Package` 代替 `-Stable` 可单独生成预览包 `WDM-<版本>-Preview.zip`，入口为 `清风输入法词库管理器 Preview.exe`。发布预览包时在说明中注明包名和入口，选择 Pre-release，取消 Latest。两种打包方式都可以加上 `-Test` 运行核心回归。验证正式版界面时，在窗口测试构建命令中追加 `-p:WdmStable=true`。

仅取脚本输出的 ZIP 作为便携包。核对包内程序、`desktop/`、运行依赖、`LICENSE` 和 `LICENSES/` 完整，排除 `wdm.paths`、`data-location.json`、`Data/` 和测试输出。依赖或界面入口调整时同步检查 [build.ps1](../build.ps1) 的清单。验证覆盖升级时使用旧版程序与合成数据，分别检查默认和自定义目录，重启两次确认配置副本只生成一次。

[ProfileLocation](../src/Core/ProfileLocation.cs) 负责默认位置、迁移、接管与启动恢复。[ProfileFormat](../src/Core/ProfileFormat.cs) 单独管理数据格式，当前为 v1。接管确认和重启均需核对目标配置及备份清单。以后改变数据结构时须为旧格式增加相应的升级步骤，校验成功后再提交格式标记。常规版本递增沿用原数据格式。

- 构建输出可能包含个人路径、完整备份和浏览器缓存。分发源码使用已审核的 Git 文件，避免直接压缩工作目录或已运行过的程序目录。
- [忽略规则](../.gitignore)按用途排除本机资料、联调脚本、构建输出和个人数据。新增源码、回归测试、文档和许可文件通常无需改规则。个人草稿和截图原件放在 `local/`，测试结果与打包输出放在 `checks/`。公开截图使用合成数据，核对画面和文件元数据后再放入 `docs/images/`。
- 自定义数据目录可以任意命名，JSON 默认忽略，界面调色板单独放行。新增公共 JSON 资源时先检查内容，再按需开放具体路径。用 `git check-ignore -v -- 路径` 诊断遗漏，提交前用 `git status --short --untracked-files=all` 和 `git diff --cached --name-only` 核对文件清单。

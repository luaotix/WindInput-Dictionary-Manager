[CmdletBinding()]
param([switch]$Test,[switch]$Package,[switch]$Stable)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $output = Join-Path $PSScriptRoot 'src/Desktop/bin/Release/net48'
    if ($Stable) { $Package = $true }
    $name = if ($Stable) { '清风输入法词库管理器' } else { '清风输入法词库管理器 Preview' }
    $preview = Join-Path $output "$name.exe"
    # 构建与个人目录隔离。发布始终使用全新目录，固定预览只替换程序清单里的文件。
    $stage = if ($Package) { "checks/release-$([guid]::NewGuid().ToString('N'))" } else { 'src/Desktop/obj/WdmPreview' }
    if ($Package) {
        dotnet build src/Desktop/Wdm.Desktop.csproj -c Release -p:UseSharedCompilation=false -p:UseLocalPaths=false "-p:WdmStable=$($Stable.IsPresent)" -o $stage
    } else {
        foreach ($process in Get-Process -Name $name -ErrorAction SilentlyContinue) {
            if ($process.Path -eq $preview) { throw '预览窗口正在运行，请先保存并关闭。' }
        }
        dotnet build src/Desktop/Wdm.Desktop.csproj -c Release -p:UseSharedCompilation=false -p:UseLocalPaths=true -o $stage
    }
    if ($LASTEXITCODE) { throw 'WDM 构建失败' }
    if (!$Package) {
        dotnet build src/Workspace/Wdm.Workspace.csproj -c Release -p:UseSharedCompilation=false
        if ($LASTEXITCODE) { throw 'WDM 工作区构建失败' }
    }
    $stage = (Resolve-Path -LiteralPath $stage).Path
    $files = @("$name.exe","$name.exe.config",'LICENSE','Wdm.Core.dll','WebView2Loader.dll','Tomlyn.dll',
        'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','Microsoft.Bcl.AsyncInterfaces.dll',
        'System.Buffers.dll','System.Collections.Immutable.dll','System.IO.Pipelines.dll','System.Memory.dll',
        'System.Numerics.Vectors.dll','System.Runtime.CompilerServices.Unsafe.dll','System.Text.Encodings.Web.dll',
        'System.Text.Json.dll','System.Threading.Tasks.Extensions.dll')
    $files += 'GPL-3.0.txt','Tomlyn-LICENSE.txt','WebView2-LICENSE.txt','WebView2-NOTICE.txt','dotnet-MIT.txt',
        'dotnet-9-NOTICE.txt','dotnet-10-NOTICE.txt' | ForEach-Object { "LICENSES/$_" }
    $files += 'desktop/index.html','desktop/palettes.json','desktop/app.ico','desktop/brand.png','desktop/design.css'
    $view = Get-Content -LiteralPath 'src/Desktop/DictionaryView.cs' -Raw
    foreach ($type in 'Scripts','Styles') {
        $extension = if ($type -eq 'Scripts') { 'js' } else { 'css' }
        $items = [regex]::Match($view, "$type\s*=\s*\{([^}]+)\}").Groups[1].Value
        if (!$items) { throw "无法核对界面资源 $type" }
        foreach ($item in [regex]::Matches($items,'"([A-Za-z0-9_-]+)"')) {
            $files += "desktop/$($item.Groups[1].Value).$extension"
        }
    }
    foreach ($relative in $files) {
        $source = Join-Path $stage $relative
        if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw "缺少运行文件 $relative" }
    }
    if ($Package) {
        $version = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $stage "$name.exe")).Version.ToString(3)
        $suffix = if ($Stable) { 'windows-x64' } else { 'Preview' }
        $archive = Join-Path $stage "WDM-$version-$suffix.zip"
        $zip = [IO.Compression.ZipFile]::Open($archive, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($relative in $files) {
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $stage $relative),$relative)
            }
        } finally { $zip.Dispose() }
        Write-Host "便携包 $archive"
    } else {
        foreach ($folder in $output,(Join-Path $output 'desktop'),(Join-Path $output 'LICENSES')) {
            $created = [IO.Directory]::CreateDirectory($folder)
            if ($created.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "输出目录不能是链接 $folder" }
        }
        foreach ($relative in $files) {
            $source = Join-Path $stage $relative
            $dst = Join-Path $output $relative
            if (Test-Path -LiteralPath $dst) {
                if ((Get-Item -LiteralPath $dst).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "输出文件不能是链接 $dst" }
                if ((Get-FileHash -LiteralPath $dst).Hash -eq (Get-FileHash -LiteralPath $source).Hash) { continue }
            }
            $tmp = "$dst.$([guid]::NewGuid().ToString('N')).tmp"
            [IO.File]::Copy($source,$tmp)
            try { [IO.File]::Move($tmp,$dst,$true) }
            finally { if ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) } }
        }
        Write-Host "预览程序 $preview"
    }
    if ($Test) {
        dotnet build tests/Wdm.Tests.csproj -c Release -p:UseSharedCompilation=false
        if ($LASTEXITCODE) { throw '测试构建失败' }
        & ./tests/bin/Release/net48/Wdm.Tests.exe
        if ($LASTEXITCODE) { throw '测试失败' }
    }
} finally {
    Pop-Location
}

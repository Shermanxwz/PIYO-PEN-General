$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$installDir = Join-Path $env:LOCALAPPDATA 'PiyoConverter'
if ((Get-Process PiyoConverter -ErrorAction SilentlyContinue)) { throw '请先右键托盘退出小猴点读转换，再安装。' }
$sourceDir = $PSScriptRoot
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
if ($sourceDir -ne $installDir) {
    foreach ($name in @('src','vectors.json','使用说明.txt','Install.ps1','Install.cmd')) {
        Copy-Item -LiteralPath (Join-Path $sourceDir $name) -Destination $installDir -Recurse -Force
    }
}
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
& $compiler /nologo /target:winexe /optimize+ /codepage:65001 ('/out:'+(Join-Path $installDir 'PiyoConverter.exe')) /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll (Join-Path $installDir 'src\PiyoConverter.cs') (Join-Path $installDir 'src\SelfTests.cs')
if ($LASTEXITCODE -ne 0) { throw '编译失败，尚未设置开机运行。' }
$report = Join-Path $installDir 'self-test.json'
$p = Start-Process (Join-Path $installDir 'PiyoConverter.exe') -ArgumentList ('--self-test --report "'+$report+'"') -Wait -PassThru
if ($p.ExitCode -ne 0) { throw ('自检失败，请查看 '+$report) }
$dataRoot = Join-Path $env:USERPROFILE '小猴点读转换'
foreach ($name in @('待转换','已转换','记录')) { New-Item -ItemType Directory -Force -Path (Join-Path $dataRoot $name) | Out-Null }
$shell = New-Object -ComObject WScript.Shell
$desktop = [Environment]::GetFolderPath('Desktop')
$link = $shell.CreateShortcut((Join-Path $desktop '小猴点读转换.lnk'))
$link.TargetPath = Join-Path $installDir 'PiyoConverter.exe'
$link.WorkingDirectory = $installDir
$link.Description = '自动转换 BNL，校验后点击导入点读笔'
$link.Save()
$folderLink = $shell.CreateShortcut((Join-Path $desktop '点读资源-待转换.lnk'))
$folderLink.TargetPath = Join-Path $dataRoot '待转换'
$folderLink.Save()
$startupDir = [Environment]::GetFolderPath('Startup')
if ([string]::IsNullOrWhiteSpace($startupDir)) { $startupDir = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Startup' }
New-Item -ItemType Directory -Force -Path $startupDir | Out-Null
$startup = $shell.CreateShortcut((Join-Path $startupDir '小猴点读转换.lnk'))
$startup.TargetPath = Join-Path $installDir 'PiyoConverter.exe'
$startup.Arguments = '--quiet'
$startup.WorkingDirectory = $installDir
$startup.Save()
Write-Output ('Installed '+$installDir)
Get-Content -LiteralPath $report -Encoding UTF8

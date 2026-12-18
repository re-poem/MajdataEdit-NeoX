<#
.SYNOPSIS
把 .release/editor 和 .release/view 里已经编好的产物拼成便携包。

.DESCRIPTION
不编译任何东西，只做拼包 + vpk pack。产物先按下面的目录放好：
  .release/editor  <- MajdataEdit-NeoX.exe 及其依赖（dotnet publish 的 win-x64 输出）
  .release/view    <- MajdataViewX.exe 及其 Data 目录（Unity 的 StandaloneWindows64 输出）
打包结果在 .release/Releases。默认只打本地包，把 $Upload 改成 $true 才上传 Release。

.EXAMPLE
pwsh .release/pack-release.ps1
#>
[CmdletBinding()]
param(
	# 产物目录，相对 .release；也可以用绝对路径覆盖
	[string]$EditorDir = 'editor',
	[string]$ViewDir = 'view',

	# 加上 -Upload 才上传 GitHub Release；token 从 GH_TOKEN / GITHUB_TOKEN 环境变量读
	[switch]$Upload,
	# 加上 -Stable 发正式 Release（tag 为 v<版本>）；不加发 pre-release（tag 带日期与短哈希，先删掉上一个）
	[switch]$Stable,
	# 与 UpdaterManager.ReleasesRepoUrl 保持一致，写岔了客户端就查不到更新
	[string]$Repo = 're-poem/MajdataEdit-NeoX',

	# 暂存目录与输出目录，同样相对 .release，一般不用动
	[string]$StageDir = 'pkg',
	[string]$OutputDir = 'Releases'
)

$ErrorActionPreference = 'Stop'

$workDir = $PSScriptRoot
$root = Split-Path -Parent $workDir
$packId = 'MajdataEdit-NeoX'
$mainExe = 'MajdataEdit-NeoX.exe'
$viewExe = 'MajdataViewX.exe'

function Resolve-WorkPath([string]$path) {
	if ([System.IO.Path]::IsPathRooted($path)) { return $path }
	return (Join-Path $workDir $path)
}

function Resolve-InputDir([string]$path, [string]$what) {
	$full = Resolve-WorkPath $path
	if (-not (Test-Path -LiteralPath $full -PathType Container)) { throw "$what 目录不存在: $full" }
	return (Resolve-Path -LiteralPath $full).Path
}

# 版本从主项目 csproj 取；vpk 只接受三段 SemVer
$versionCsproj = Join-Path $root 'MajdataEdit-NeoX/MajdataEdit_NeoX/MajdataEdit_NeoX.csproj'
$version = ([regex]'<Version>([^<]+)</Version>').Match((Get-Content -Raw -LiteralPath $versionCsproj)).Groups[1].Value
if ($version -notmatch '^\d+\.\d+\.\d+') { throw "csproj 里的 Version '$version' 不是三段 SemVer" }

# vpk 版本跟着 Directory.Packages.props 里的 Velopack，别让 CLI 和运行库版本错开
$packagesProps = Join-Path $root 'MajdataEdit-NeoX/Directory.Packages.props'
$vpkVersion = ([regex]'Include="Velopack"\s+Version="([^"]+)"').Match((Get-Content -Raw -LiteralPath $packagesProps)).Groups[1].Value
if (-not $vpkVersion) { throw 'Directory.Packages.props 里找不到 Velopack 版本' }

$editorPath = Resolve-InputDir $EditorDir '编辑器产物'
$viewPath = Resolve-InputDir $ViewDir 'View 产物'
$stagePath = Resolve-WorkPath $StageDir
$outPath = Resolve-WorkPath $OutputDir

foreach ($pair in @(@{ Dir = $editorPath; Exe = $mainExe }, @{ Dir = $viewPath; Exe = $viewExe })) {
	if (-not (Test-Path -LiteralPath (Join-Path $pair.Dir $pair.Exe))) {
		throw "$($pair.Exe) 不在 $($pair.Dir) 里，先把产物编齐"
	}
}

# 上一轮的残留会混进包里
if (Test-Path -LiteralPath $stagePath) { Remove-Item -LiteralPath $stagePath -Recurse -Force }
New-Item -ItemType Directory -Path $stagePath -Force | Out-Null
Copy-Item -Path (Join-Path $editorPath '*') -Destination $stagePath -Recurse -Force
Copy-Item -Path (Join-Path $viewPath '*') -Destination $stagePath -Recurse -Force

if (-not (Test-Path -LiteralPath (Join-Path $stagePath 'MajdataViewX_Data/Plugins/x86_64'))) {
	Write-Warning 'MajdataViewX_Data/Plugins/x86_64 不在产物里，ffmpeg 波形解码会挂'
}

if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) {
	Write-Host "安装 vpk $vpkVersion"
	dotnet tool install --global vpk --version $vpkVersion
	$env:PATH = "$env:USERPROFILE\.dotnet\tools;$env:PATH"
}

Write-Host "打包 v$version (输出 $outPath)"
$packArgs = @(
	'pack'
	'--packId', $packId
	'--packVersion', $version
	'--packDir', $stagePath
	'--channel', 'win'
	'--mainExe', $mainExe
	'--packTitle', 'MajdataEdit-NeoX'
	'--packAuthors', 're-poem'
	'--outputDir', $outPath
	'--noInst'
	'--runtime', 'win-x64'
	'--exclude', '.*(DoNotShip|BackUpThisFolder).*'
)
& vpk @packArgs
if ($LASTEXITCODE -ne 0) { throw "vpk pack 失败 (exit $LASTEXITCODE)" }

if ($Upload) {
	$token = if ($env:GH_TOKEN) { $env:GH_TOKEN } else { $env:GITHUB_TOKEN }
	if (-not $token) { throw '上传需要 GH_TOKEN 或 GITHUB_TOKEN 环境变量' }

	$tag = "v$version"
	$preArgs = @()
	if (-not $Stable) {
		# 短哈希跟 CI 一样取 7 位；不在 git 仓库里就省略
		$sha = git -C $root rev-parse --short=7 HEAD 2>$null | Select-Object -First 1
		$tag = "v$version-$((Get-Date).ToUniversalTime().ToString('yyyyMMdd'))"
		if ($sha -match '^[0-9a-f]{7}$') { $tag = "$tag-$sha" }
		$preArgs = @('--pre')

		# 只清上一个 pre-release，免得堆积
		$stale = gh release list --repo $Repo --json tagName,isPrerelease --limit 50 |
			ConvertFrom-Json | Where-Object { $_.isPrerelease } | Select-Object -First 1
		if ($stale) {
			Write-Host "删除旧 pre-release $($stale.tagName)"
			gh release delete $stale.tagName --repo $Repo --cleanup-tag -y
		}
	}

	Write-Host "上传 $tag 到 $Repo"
	$uploadArgs = @(
		'upload', 'github'
		'--outputDir', $outPath
		'--repoUrl', "https://github.com/$Repo"
		'--token', $token
		'--channel', 'win'
		'--tag', $tag
		'--publish'
		'--merge'
	) + $preArgs
	& vpk @uploadArgs
	if ($LASTEXITCODE -ne 0) { throw "vpk upload 失败 (exit $LASTEXITCODE)" }
	Write-Host "已发布 $tag"
} else {
	Write-Host '未上传，产物留在本地，自己传。'
}

Get-ChildItem -LiteralPath $outPath | ForEach-Object { Write-Host "  $($_.Name)" }

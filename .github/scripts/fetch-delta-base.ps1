<#
给 vpk pack 准备 delta 基线：从发布仓库拉回上一版 full 包，放进输出目录。
CI runner 的输出目录是空的，vpk 找不到更旧的 full 就不会生成 delta；这里拉不到
（首发、远端没有 release、拉回来的不比当前版本旧）就打 ::warning:: 说明本次没有
delta、客户端会下载全量包，流程照常继续。
#>
[CmdletBinding()]
param(
	[Parameter(Mandatory)][string]$Channel,
	[string]$Version = $env:VERSION,
	[string]$RepoUrl = "https://github.com/$env:RELEASE_REPO",
	[string]$OutputDir = 'Releases'
)

$ErrorActionPreference = 'Stop'

$current = $null
if (-not [System.Management.Automation.SemanticVersion]::TryParse($Version, [ref]$current)) {
	Write-Host "::warning::Version '$Version' 不是 SemVer，跳过 delta 基线，本次没有 delta。"
	exit 0
}

function Get-FullPackages {
	if (-not (Test-Path -LiteralPath $OutputDir)) { return }
	Get-ChildItem -LiteralPath $OutputDir -Filter '*-full.nupkg' -File | ForEach-Object { $_.FullName }
}

# 文件名形如 MajdataEdit-NeoX-6.3.0-alpha.1-full.nupkg，只认比当前版本旧的
function Get-OldFullPackages {
	@(Get-FullPackages) | Where-Object {
		$m = [regex]::Match((Split-Path -Leaf $_), '(?<ver>\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)-full\.nupkg$')
		if (-not $m.Success) { return $false }
		$ver = $null
		if (-not [System.Management.Automation.SemanticVersion]::TryParse($m.Groups['ver'].Value, [ref]$ver)) { return $false }
		$ver -lt $current
	}
}

# --pre 把 pre-release 也纳入候选，稳定版发布链才是它的下级；两个都试是防 release 列表被翻页截断
$attempts = @(
	@{ Label = 'pre-release'; Extra = @('--pre') },
	@{ Label = 'stable'; Extra = @() }
)

foreach ($attempt in $attempts) {
	# 上一轮拉回来的包如果不合格就清掉，别留着干扰判断
	Get-FullPackages | Remove-Item -Force

	Write-Host "Fetching delta baseline ($($attempt.Label)) from $RepoUrl [$Channel]"
	$vpkArgs = @('download', 'github', '--repoUrl', $RepoUrl, '--channel', $Channel, '--outputDir', $OutputDir) + $attempt.Extra
	if ($env:GH_TOKEN) { $vpkArgs += @('--token', $env:GH_TOKEN) }

	& vpk @vpkArgs
	if ($LASTEXITCODE -ne 0) { Write-Host "vpk download exited with $LASTEXITCODE" }

	$old = @(Get-OldFullPackages)
	if ($old.Count -gt 0) {
		Write-Host "Delta baseline: $(Split-Path -Leaf $old[0])"
		exit 0
	}
}

# 留下的只有不比当前版本旧的包，删掉免得 vpk pack 把它当基线或混进产物
Get-FullPackages | Remove-Item -Force

Write-Host "::warning::在 $RepoUrl [$Channel] 找不到比 $Version 更旧的 full 包（首发 / 远端没有 release / 只有同版本包），本次不生成 delta，客户端会下载全量包。"
exit 0

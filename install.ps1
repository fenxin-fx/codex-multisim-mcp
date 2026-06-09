[CmdletBinding()]
param(
  [ValidateSet("User", "Project")]
  [string]$Scope = "User",

  [string]$ProjectPath = (Get-Location).Path,

  [switch]$DryRun
)

$ErrorActionPreference = "Stop"

function Write-Utf8NoBom {
  param([string]$Path, [string]$Content)
  $encoding = New-Object System.Text.UTF8Encoding($false)
  [System.IO.File]::WriteAllText($Path, $Content, $encoding)
}

function Update-CodexConfig {
  param([string]$ConfigPath, [string]$ServerPath)

  $begin = "# BEGIN multisim-mcp managed block"
  $end = "# END multisim-mcp managed block"
  $normalizedServer = $ServerPath.Replace("\", "/").Replace('"', '\"')
  $block = @"
$begin
[mcp_servers.multisim]
command = "node"
args = ["$normalizedServer"]
startup_timeout_sec = 10
tool_timeout_sec = 45
enabled = true
required = false
default_tools_approval_mode = "prompt"

[mcp_servers.multisim.tools.multisim_status]
approval_mode = "approve"

[mcp_servers.multisim.tools.multisim_inspect_controls]
approval_mode = "approve"
$end
"@

  $existing = if (Test-Path -LiteralPath $ConfigPath) {
    [System.IO.File]::ReadAllText($ConfigPath)
  } else {
    ""
  }
  $escapedBegin = [System.Text.RegularExpressions.Regex]::Escape($begin)
  $escapedEnd = [System.Text.RegularExpressions.Regex]::Escape($end)
  $pattern = "(?ms)^$escapedBegin\r?\n.*?^$escapedEnd\r?\n?"
  $clean = [System.Text.RegularExpressions.Regex]::Replace($existing, $pattern, "").TrimEnd()
  $updated = if ($clean) { "$clean`r`n`r`n$block`r`n" } else { "$block`r`n" }

  if ($DryRun) {
    Write-Host "[dry-run] Would update $ConfigPath"
    Write-Host $block
    return
  }

  $configDirectory = Split-Path -Parent $ConfigPath
  New-Item -ItemType Directory -Force -Path $configDirectory | Out-Null
  Write-Utf8NoBom -Path $ConfigPath -Content $updated
}

if (-not $IsWindows -and $PSVersionTable.PSVersion.Major -ge 6) {
  throw "Multisim MCP supports Windows only."
}

$node = Get-Command node.exe -ErrorAction SilentlyContinue
if (-not $node) {
  throw "Node.js 18 or newer is required. Install it from https://nodejs.org/ and rerun this script."
}

$nodeMajor = [int]((& $node.Source --version).TrimStart("v").Split(".")[0])
if ($nodeMajor -lt 18) {
  throw "Node.js 18 or newer is required. Found version $(& $node.Source --version)."
}

$sourceRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$sourceBinary = Join-Path $sourceRoot "bin\multisim-cli.exe"
if (-not (Test-Path -LiteralPath $sourceBinary)) {
  if ($DryRun) {
    Write-Host "[dry-run] Native bridge is missing and would be built."
  } else {
    & (Join-Path $sourceRoot "build.ps1")
  }
}

if ($Scope -eq "User") {
  $installRoot = Join-Path $env:LOCALAPPDATA "MultisimMCP"
  $configPath = Join-Path $HOME ".codex\config.toml"
} else {
  $resolvedProject = [System.IO.Path]::GetFullPath($ProjectPath)
  $installRoot = Join-Path $resolvedProject ".codex\tools\multisim-mcp"
  $configPath = Join-Path $resolvedProject ".codex\config.toml"
}

$serverPath = Join-Path $installRoot "src\server.js"

if ($DryRun) {
  Write-Host "[dry-run] Would install runtime to $installRoot"
} else {
  if ([System.IO.Path]::GetFullPath($sourceRoot).TrimEnd("\") -ne
      [System.IO.Path]::GetFullPath($installRoot).TrimEnd("\")) {
    New-Item -ItemType Directory -Force -Path $installRoot | Out-Null
    foreach ($directory in @("bin", "src")) {
      $destination = Join-Path $installRoot $directory
      New-Item -ItemType Directory -Force -Path $destination | Out-Null
      Copy-Item -Path (Join-Path $sourceRoot "$directory\*") -Destination $destination -Recurse -Force
    }
    foreach ($file in @("LICENSE", "README.md", "package.json")) {
      $source = Join-Path $sourceRoot $file
      if (Test-Path -LiteralPath $source) {
        Copy-Item -LiteralPath $source -Destination (Join-Path $installRoot $file) -Force
      }
    }
  }
}

Update-CodexConfig -ConfigPath $configPath -ServerPath $serverPath

if (-not $DryRun) {
  & $node.Source (Join-Path $sourceRoot "test\protocol-smoke.js")
}

Write-Host ""
Write-Host $(if ($DryRun) { "Multisim MCP installation validation succeeded." } else { "Multisim MCP installed successfully." })
Write-Host "Scope: $Scope"
Write-Host "Runtime: $installRoot"
Write-Host "Codex config: $configPath"
Write-Host "Restart Codex or start a new thread, then ask it to call multisim_status."

[CmdletBinding()]
param(
  [ValidateSet("User", "Project")]
  [string]$Scope = "User",

  [string]$ProjectPath = (Get-Location).Path,

  [switch]$KeepFiles,

  [switch]$DryRun
)

$ErrorActionPreference = "Stop"
$begin = "# BEGIN multisim-mcp managed block"
$end = "# END multisim-mcp managed block"

if ($Scope -eq "User") {
  $installRoot = Join-Path $env:LOCALAPPDATA "MultisimMCP"
  $configPath = Join-Path $HOME ".codex\config.toml"
} else {
  $resolvedProject = [System.IO.Path]::GetFullPath($ProjectPath)
  $installRoot = Join-Path $resolvedProject ".codex\tools\multisim-mcp"
  $configPath = Join-Path $resolvedProject ".codex\config.toml"
}

if (Test-Path -LiteralPath $configPath) {
  $existing = [System.IO.File]::ReadAllText($configPath)
  $escapedBegin = [System.Text.RegularExpressions.Regex]::Escape($begin)
  $escapedEnd = [System.Text.RegularExpressions.Regex]::Escape($end)
  $pattern = "(?ms)^$escapedBegin\r?\n.*?^$escapedEnd\r?\n?"
  $updated = [System.Text.RegularExpressions.Regex]::Replace($existing, $pattern, "").TrimEnd()
  if ($DryRun) {
    Write-Host "[dry-run] Would remove managed config from $configPath"
  } else {
    $encoding = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($configPath, $(if ($updated) { "$updated`r`n" } else { "" }), $encoding)
  }
}

if (-not $KeepFiles -and (Test-Path -LiteralPath $installRoot)) {
  if ($DryRun) {
    Write-Host "[dry-run] Would remove $installRoot"
  } else {
    Remove-Item -LiteralPath $installRoot -Recurse -Force
  }
}

Write-Host "Multisim MCP uninstalled. Restart Codex to refresh MCP tools."

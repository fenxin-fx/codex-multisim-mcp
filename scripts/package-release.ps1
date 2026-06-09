[CmdletBinding()]
param(
  [string]$Version = "1.0.0",
  [string]$OutputDirectory
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
if (-not $OutputDirectory) {
  $OutputDirectory = Join-Path $root "dist"
}

& (Join-Path $root "build.ps1")
& node (Join-Path $root "test\protocol-smoke.js")

$stage = Join-Path $env:TEMP "multisim-mcp-release-$Version"
if (Test-Path -LiteralPath $stage) {
  Remove-Item -LiteralPath $stage -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $stage | Out-Null

foreach ($directory in @("bin", "native", "scripts", "src", "test")) {
  Copy-Item -LiteralPath (Join-Path $root $directory) -Destination (Join-Path $stage $directory) -Recurse
}
Copy-Item -LiteralPath (Join-Path $root ".github") -Destination (Join-Path $stage ".github") -Recurse
foreach ($file in @(
  ".gitattributes",
  ".gitignore",
  "build.ps1",
  "CHANGELOG.md",
  "install.ps1",
  "LICENSE",
  "package.json",
  "README.md",
  "SECURITY.md",
  "uninstall.ps1"
)) {
  $source = Join-Path $root $file
  if (Test-Path -LiteralPath $source) {
    Copy-Item -LiteralPath $source -Destination (Join-Path $stage $file)
  }
}

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$archive = Join-Path $OutputDirectory "codex-multisim-mcp-windows-v$Version.zip"
if (Test-Path -LiteralPath $archive) {
  Remove-Item -LiteralPath $archive -Force
}
Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $archive -CompressionLevel Optimal
Remove-Item -LiteralPath $stage -Recurse -Force

Write-Host "Created $archive"

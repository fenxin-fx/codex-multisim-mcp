$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$source = Join-Path $root "native\MultisimCli.cs"
$bin = Join-Path $root "bin"
$output = Join-Path $bin "multisim-cli.exe"
$compiler = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"

New-Item -ItemType Directory -Force -Path $bin | Out-Null

& $compiler `
  /nologo `
  /target:exe `
  /platform:anycpu `
  /optimize+ `
  /out:$output `
  /reference:System.dll `
  /reference:System.Drawing.dll `
  /reference:System.Windows.Forms.dll `
  $source

if ($LASTEXITCODE -ne 0) {
  throw "C# compiler exited with code $LASTEXITCODE"
}

Write-Host "Built $output"


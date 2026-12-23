# Refreshes BUILD_INPUTS.json (version, date and SHA-256 of every bundled binary) after one of them was rebuilt.
param([string]$TemplateToolset)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$file = Join-Path $root 'BUILD_INPUTS.json'
$previous = [IO.File]::ReadAllText($file) | ConvertFrom-Json
if (!$TemplateToolset) { $TemplateToolset = $previous.templateToolset }

$appInfo = [IO.File]::ReadAllText((Join-Path $root 'src\AppInfo.cs'))
if ($appInfo -notmatch 'Version\s*=\s*"([^"]+)"') { throw 'The version was not found in src\AppInfo.cs.' }
$version = $Matches[1]

$binaries = foreach ($path in @('SimpleFontHook/x32/winmm.dll', 'SimpleFontHook/x64/winmm.dll', 'prebuilt/x86/proxy.dll', 'prebuilt/x64/proxy.dll')) {
    [ordered]@{ path = $path; sha256 = (Get-FileHash -LiteralPath (Join-Path $root $path) -Algorithm SHA256).Hash.ToLowerInvariant() }
}
$inputs = [ordered]@{
    version = $version
    date = (Get-Date).ToString('yyyy-MM-dd')
    system = [Environment]::OSVersion.VersionString
    sfhSource = $previous.sfhSource
    templateSource = 'src/native, built by tools/build-templates.ps1'
    templateToolset = $TemplateToolset
    binaries = @($binaries)
}
[IO.File]::WriteAllText($file, ($inputs | ConvertTo-Json -Depth 4).Replace("`r`n", "`n") + "`n")

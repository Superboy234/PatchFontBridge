# Rebuilds the bundled native DLLs from source and compares them with the committed ones. ASCII only.
# Compilers differ between computers, so different bytes are only reported. The job fails when something a game
# or the tool depends on differs: architecture, exports, imported DLLs, security flags, or sections.
param([Parameter(Mandatory = $true)][ValidateSet('proxies', 'sfh')][string]$Kind, [string]$ResultDirectory = 'test-results\native')
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
Set-Location -LiteralPath $root
if (!('PatchFontBridgeCi.PeInfo' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'PeInfo.cs') }
$ResultDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ResultDirectory)
$committed = Join-Path $ResultDirectory "$Kind-committed"
$rebuilt = Join-Path $ResultDirectory "$Kind-rebuilt"

# The per-host proxies of 1.4 copy the export table of the Windows they are built on, so another image legitimately
# gives other exports. The generic templates that replace them must not differ.
$strict = $true
if ($Kind -eq 'proxies') {
    $files = @('x86', 'x64') | ForEach-Object { Get-ChildItem -LiteralPath "prebuilt\$_" -Filter '*.dll' }
    $script = 'tools\build-templates.ps1'
    if (!(Test-Path -LiteralPath $script)) { $script = 'tools\prepare-proxies.ps1'; $strict = $false }
} else {
    $files = @('SimpleFontHook\x32\winmm.dll', 'SimpleFontHook\x64\winmm.dll') | ForEach-Object { Get-Item -LiteralPath $_ }
    $script = 'build-font-hooks.ps1'
}
$names = @($files | ForEach-Object { $_.FullName.Substring($root.Length + 1) })
foreach ($name in $names) {
    New-Item -ItemType Directory -Force -Path (Split-Path (Join-Path $committed $name) -Parent) | Out-Null
    Copy-Item -LiteralPath $name -Destination (Join-Path $committed $name)
    Remove-Item -LiteralPath $name
}
if ($script -eq 'tools\prepare-proxies.ps1') {
    # The old script runs the built tool, which embeds the proxies.
    foreach ($name in $names) { Copy-Item -LiteralPath (Join-Path $committed $name) -Destination $name }
    if (!(Test-Path -LiteralPath 'PatchFontBridge.Cli.exe')) { & (Join-Path $root 'build.ps1') }
}
$clock = [Diagnostics.Stopwatch]::StartNew()
Write-Host "Running $script"
& (Join-Path $root $script)
Write-Host ('{0} finished in {1:N0} s' -f $script, $clock.Elapsed.TotalSeconds)

# Sections the linker adds or leaves out depending on the toolset version.
$toolsetSections = @('.fptable', '_RDATA', '.gfids', '.giats', '.00cfg', '.voltbl', '.gehcont', '.retplne', '.msvcjmc')
function Get-Structure($Pe) {
    [ordered]@{
        architecture = $Pe.Architecture
        'DLL flag' = [bool]($Pe.Characteristics -band 0x2000)
        subsystem = $Pe.Subsystem
        'security flags' = '0x{0:x4}' -f $Pe.DllCharacteristics
        'imported DLLs' = $Pe.Imports -join ' '
        'delay-loaded DLLs' = $Pe.DelayImports -join ' '
        sections = @($Pe.Sections | Where-Object { $toolsetSections -notcontains $_.Name } | ForEach-Object { '{0}:{1:x8}' -f $_.Name, $_.Flags }) -join ' '
    }
}
$problems = @(); $rows = @()
foreach ($name in $names) {
    if (!(Test-Path -LiteralPath $name)) { $problems += "${name}: $script did not produce it"; continue }
    New-Item -ItemType Directory -Force -Path (Split-Path (Join-Path $rebuilt $name) -Parent) | Out-Null
    Copy-Item -LiteralPath $name -Destination (Join-Path $rebuilt $name)
    $old = New-Object PatchFontBridgeCi.PeInfo (Join-Path $committed $name)
    $new = New-Object PatchFontBridgeCi.PeInfo (Join-Path $rebuilt $name)
    $missing = @($old.Exports | Where-Object { $new.Exports -notcontains $_ }); $added = @($new.Exports | Where-Object { $old.Exports -notcontains $_ })
    $found = @()
    if ($missing -or $added) { $found += "exports: missing [$($missing -join ', ')], added [$($added -join ', ')]" }
    $before = Get-Structure $old; $after = Get-Structure $new
    foreach ($key in $before.Keys) { if ($before[$key] -ne $after[$key]) { $found += "${key}: committed [$($before[$key])], rebuilt [$($after[$key])]" } }
    $found | ForEach-Object { $problems += "${name}: $_" }
    $bytes = if ($old.FileHash -eq $new.FileHash) { 'identical' } else { "$($old.Length) -> $($new.Length) bytes" }
    $rows += [pscustomobject]@{ File = $name.Replace('\', '/'); Exports = "$($old.Exports.Count) -> $($new.Exports.Count)"; Linker = "$($old.Linker) -> $($new.Linker)"; Bytes = $bytes; Structure = $(if ($found) { 'DIFFERENT' } else { 'same' }) }
}
$rows | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
if ($env:GITHUB_STEP_SUMMARY) {
    $lines = @("### Rebuilt ${Kind}: ``$script``, $([int]$clock.Elapsed.TotalSeconds) s", '', '| File | Exports | Linker | Bytes | Structure |', '| --- | --- | --- | --- | --- |')
    $lines += $rows | ForEach-Object { "| $($_.File) | $($_.Exports) | $($_.Linker) | $($_.Bytes) | $($_.Structure) |" }
    $lines += @('') + @($problems | ForEach-Object { "- $_" })
    [IO.File]::AppendAllText($env:GITHUB_STEP_SUMMARY, ($lines -join "`n") + "`n`n")
}
$level = if ($strict) { 'error' } else { 'warning' }
foreach ($problem in $problems) { Write-Host $(if ($env:GITHUB_ACTIONS) { "::${level}::$problem" } else { "${level}: $problem" }) }
if ($problems -and $strict) { exit 1 }
exit 0

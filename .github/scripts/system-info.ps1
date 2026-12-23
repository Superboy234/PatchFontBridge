# Prints the Windows build, the toolchain and the system DLLs the tool can stand in for. The export tables decide
# whether a proxy works on a Windows version, so CI records them for every image. Reads only; ASCII only.
param([string]$OutputPath)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
if (!('PatchFontBridgeCi.PeInfo' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'PeInfo.cs') }

$windows = Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
$framework = Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full'
$known = Get-Item -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\KnownDLLs'
$knownNames = @($known.GetValueNames() | ForEach-Object { "$($known.GetValue($_))".ToLowerInvariant() })
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$info = [ordered]@{
    windows = "$($windows.CurrentMajorVersionNumber).$($windows.CurrentMinorVersionNumber).$($windows.CurrentBuildNumber).$($windows.UBR)"
    edition = "$($windows.EditionID) $($windows.DisplayVersion)"
    image = "$env:ImageOS $env:ImageVersion".Trim()
    framework = "$($framework.Version) (release $($framework.Release))"
    compiler = (Get-Item -LiteralPath (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe')).VersionInfo.FileVersion
    visualStudio = if (Test-Path -LiteralPath $vswhere) { "$(& $vswhere -latest -products '*' -property installationVersion)" } else { '' }
    codePages = "ANSI $([Globalization.CultureInfo]::InstalledUICulture.TextInfo.ANSICodePage), OEM $((Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Nls\CodePage').OEMCP), UI $((Get-UICulture).Name)"
    hosts = @()
}
foreach ($arch in @('x86', 'x64')) {
    $folder = Join-Path $env:WINDIR $(if ($arch -eq 'x86') { 'SysWOW64' } else { 'System32' })
    foreach ($name in @('version', 'dinput8', 'dinput', 'dsound', 'ddraw', 'd3d8', 'd3d9', 'd3d11', 'dxgi', 'xinput1_3', 'xinput1_4', 'wininet', 'winhttp', 'winmm')) {
        $path = Join-Path $folder "$name.dll"
        $entry = [ordered]@{ arch = $arch; name = "$name.dll"; version = 'missing'; exports = 0; unnamed = 0; forwarded = 0; data = 0; exportHash = ''; known = $knownNames -contains "$name.dll"; template = ''; exportList = @() }
        if (Test-Path -LiteralPath $path) {
            $pe = New-Object PatchFontBridgeCi.PeInfo $path
            $v = (Get-Item -LiteralPath $path).VersionInfo
            $entry.version = "$($v.FileMajorPart).$($v.FileMinorPart).$($v.FileBuildPart).$($v.FilePrivatePart)"
            $entry.exports = $pe.Exports.Count
            $entry.unnamed = @($pe.Exports | Where-Object { $_ -like '*(none)' }).Count
            $entry.forwarded = $pe.Forwarders.Count
            $entry.data = $pe.DataExports.Count
            $entry.exportHash = $pe.ExportHash.Substring(0, 12)
            $entry.exportList = @($pe.Exports)
            # Only the per-host templates of 1.4 have a fixed export table to compare.
            $template = Join-Path $repoRoot "prebuilt\$arch\$name.dll"
            if (Test-Path -LiteralPath $template) { $entry.template = if ((New-Object PatchFontBridgeCi.PeInfo $template).ExportHash -eq $pe.ExportHash) { 'same exports' } else { 'DIFFERENT' } }
        }
        $info.hosts += [pscustomobject]$entry
    }
}

foreach ($key in @($info.Keys | Where-Object { $_ -ne 'hosts' })) { Write-Host ('{0,-13} {1}' -f $key, $info[$key]) }
$info.hosts | Select-Object arch, name, version, exports, unnamed, forwarded, data, exportHash, known, template | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
if ($env:GITHUB_STEP_SUMMARY) {
    $lines = @("### Windows $($info.windows) ($($info.edition), $($info.image))", '', "Compiler $($info.compiler), .NET Framework $($info.framework), Visual Studio $($info.visualStudio)", '',
        '| Arch | DLL | Version | Exports | Unnamed | Forwarded | Data | Export hash | KnownDLL | 1.4 template |', '| --- | --- | --- | ---: | ---: | ---: | ---: | --- | --- | --- |')
    $lines += $info.hosts | ForEach-Object { "| $($_.arch) | $($_.name) | $($_.version) | $($_.exports) | $($_.unnamed) | $($_.forwarded) | $($_.data) | $($_.exportHash) | $(if ($_.known) { 'yes' }) | $($_.template) |" }
    [IO.File]::AppendAllText($env:GITHUB_STEP_SUMMARY, ($lines -join "`n") + "`n`n")
}
if ($OutputPath) {
    $OutputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
    New-Item -ItemType Directory -Force -Path (Split-Path $OutputPath -Parent) | Out-Null
    [IO.File]::WriteAllText($OutputPath, ([pscustomobject]$info | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding($false)))
}

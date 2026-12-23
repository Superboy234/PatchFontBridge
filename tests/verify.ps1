# End-to-end check of the command line tool with a small native game: analyze, build, install, run, restore. ASCII only.
param(
    [switch]$KeepArtifacts,
    [string]$WorkDirectory = [IO.Path]::GetTempPath(),
    [string]$FixtureRoot = $env:PFB_TEST_FIXTURES
)
. (Join-Path $PSScriptRoot 'common.ps1')
$cli = Join-Path $repoRoot 'PatchFontBridge.Cli.exe'
$testRoot = New-TestDirectory $WorkDirectory
function Get-Sha([string]$Path) { (Get-FileHash -LiteralPath $Path).Hash }
function Get-Package([string]$Output) { (Get-ChildItem -LiteralPath $Output -Directory | Select-Object -First 1).FullName }

try {
    Copy-Fixtures $FixtureRoot $testRoot
    foreach ($arch in @('x86', 'x64')) {
        $root = Join-Path $testRoot $arch
        $exe = Join-Path $root 'fixture.exe'
        $patch = Join-Path $root 'patch.dll'
        $patchHash = Get-Sha $patch
        $ini = Join-Path $root 'FontHook.ini'
        $initialIni = "[FontHook]`r`nFontNameW=Microsoft YaHei`r`nPickerShowOnStartup=1`r`nEnableFontHook=1`r`n[Other]`r`nPickerShowOnStartup=1`r`n"
        [IO.File]::WriteAllText($ini, $initialIni, (New-Object Text.UTF8Encoding($false)))
        $iniHash = Get-Sha $ini
        $marker = Join-Path $root '.WinmmProxyMaker\install.xml'

        foreach ($scenario in @('root-bak', 'dll-delete', 'dll-bak-early')) {
            $placement = if ($scenario.StartsWith('dll')) { 'dll' } else { 'root' }
            $mode = if ($scenario.Contains('delete')) { 'delete' } else { 'bak' }
            $output = Join-Path $testRoot "$arch-$scenario"
            $arguments = @('build', $exe, $patch, 'version.dll', $output, '--placement', $placement, '--original', $mode)
            if ($scenario.Contains('early')) { $arguments += '--early' }
            Assert-Success $cli $arguments "$arch ${scenario}: build failed"
            $package = Get-Package $output
            Assert-Success $exe @((Join-Path $package 'version.dll')) "$arch ${scenario}: the proxy does not forward the version API"

            $fontTarget = Join-Path $root 'winmm.dll'
            [IO.File]::WriteAllText($fontTarget, 'old winmm sentinel')
            $fontHash = Get-Sha $fontTarget
            Assert-Success $cli @('install', $package) "$arch ${scenario}: install failed"
            if (Test-Path -LiteralPath $patch) { throw 'Original patch not retired' }
            if ($mode -eq 'bak' -and !(Test-Path -LiteralPath "$patch.bak")) { throw 'Original .bak missing' }
            if ($mode -eq 'delete' -and (Test-Path -LiteralPath "$patch.bak")) { throw 'Delete mode left .bak' }
            $lines = [IO.File]::ReadAllText($ini)
            if (!$lines.Contains('PickerShowOnStartup=0') -or $lines.Contains('PickerShowOnStartup=1') -or !$lines.Contains('FontNameW=Microsoft YaHei')) { throw "INI incorrectly changed:`n$lines" }
            if ($placement -eq 'dll' -and !(Test-Path -Path (Join-Path $root 'dll\translation_patch_*.dll'))) { throw 'Patch copy missing in the subfolder' }
            if ((Get-Sha $fontTarget) -ne (Get-Sha (Join-Path $package 'winmm.dll'))) { throw 'Wrong font DLL installed' }
            Assert-Success $exe @('--expect-font') "$arch ${scenario}: integrated runtime failed"

            if ($scenario -eq 'root-bak') {
                $hostTarget = Join-Path $root 'version.dll'
                [IO.File]::WriteAllText($hostTarget, 'changed by user')
                Assert-Rejected $cli @('restore', $marker) 'Restore must refuse a DLL changed after the installation'
                if ([IO.File]::ReadAllText($hostTarget) -ne 'changed by user') { throw 'Modified file overwritten' }
                Copy-Item -LiteralPath (Join-Path $package 'version.dll') -Destination $hostTarget -Force
            }
            Assert-Success $cli @('restore', $marker) "$arch ${scenario}: restore failed"
            foreach ($pair in @(@($patch, $patchHash), @($ini, $iniHash), @($fontTarget, $fontHash))) {
                if ((Get-Sha $pair[0]) -ne $pair[1]) { throw "Restore bytes differ: $(Split-Path $pair[0] -Leaf)" }
            }
            if (Test-Path -LiteralPath (Join-Path $root 'version.dll')) { throw 'Proxy not removed' }
            if (Test-Path -LiteralPath "$patch.bak") { throw '.bak not removed on restore' }
            if ($placement -eq 'dll' -and (Test-Path -LiteralPath (Join-Path $root 'dll'))) { throw 'Subfolder not removed' }
            Remove-Item -LiteralPath $fontTarget
            "PASS $arch ${scenario}: font, config, proxy, original DLL, rollback"
        }

        if ($arch -eq 'x86') {
            foreach ($relative in @('winmm.dll', 'version.dll', 'dll\winmm.dll')) {
                $raw = Join-Path $root $relative
                New-Item -ItemType Directory -Force -Path (Split-Path $raw) | Out-Null
                Copy-Item -LiteralPath $patch -Destination $raw -Force
                $rawHash = Get-Sha $raw
                $output = Join-Path $testRoot ('collision-' + [Guid]::NewGuid().ToString('N'))
                Assert-Success $cli @('build', $exe, $raw, 'version.dll', $output, '--placement', 'dll', '--original', 'bak') "Same-path build failed: $relative"
                Assert-Success $cli @('install', (Get-Package $output)) "Same-path install failed: $relative"
                Assert-Success $exe @('--expect-font') "Same-path runtime failed: $relative"
                Assert-Success $cli @('restore', $marker) "Same-path restore failed: $relative"
                if ((Get-Sha $raw) -ne $rawHash) { throw "Same-path restore changed $relative" }
                Remove-Item -LiteralPath $raw
                "PASS input matches installation target: $relative"
            }
        }
    }

    $x86Exe = Join-Path $testRoot 'x86\fixture.exe'
    $invalid = Join-Path $testRoot 'invalid.dll'
    [IO.File]::WriteAllBytes($invalid, [byte[]]@(1, 2, 3))
    Assert-Rejected $cli @('analyze', $x86Exe, (Join-Path $testRoot 'x64\patch.dll')) 'A patch of the other architecture must be refused'
    Assert-Rejected $cli @('build', $x86Exe, (Join-Path $testRoot 'x86\patch.dll'), 'kernel32.dll', $testRoot) 'A host outside the candidates must be refused'
    Assert-Rejected $cli @('build', $x86Exe, (Join-Path $repoRoot 'SimpleFontHook\x32\winmm.dll'), 'version.dll', $testRoot) 'SimpleFontHook must be refused as the patch'
    Assert-Rejected $cli @('analyze', $x86Exe, $invalid) 'A file that is not a DLL must be refused'
    'PASS wrong architecture, unknown host, SimpleFontHook as patch and invalid DLL are refused'

    Test-Gui $testRoot
    'ALL CHECKS PASSED'
} finally {
    Restore-Console
    if ($KeepArtifacts) { "Artifacts retained: $testRoot" } else { Remove-TestDirectory $testRoot }
}

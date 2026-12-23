# Nested patch folders, font presets, the load check before settings are applied, and settings kept by restore.
# FixtureRoot is a folder with <arch>\fixture.exe and <arch>\patch.dll, such as one kept by verify.ps1 -KeepArtifacts;
# it is only read. Without it the fixtures are compiled. ASCII only.
param(
    [string]$FixtureRoot = $env:PFB_TEST_FIXTURES,
    [switch]$KeepArtifacts,
    [string]$WorkDirectory = [IO.Path]::GetTempPath()
)
. (Join-Path $PSScriptRoot 'common.ps1')
$cli = Join-Path $repoRoot 'PatchFontBridge.Cli.exe'
$testRoot = New-TestDirectory $WorkDirectory
$engineFolder = [string][char]0x5F15 + [char]0x64CE + '\DLL' # "engine\DLL" in Chinese

try {
    Copy-Fixtures $FixtureRoot $testRoot
    foreach ($arch in @('x86', 'x64')) {
        $root = Join-Path $testRoot $arch
        $game = Join-Path $root 'fixture.exe'
        $folder = Join-Path $root $engineFolder
        New-Item -ItemType Directory -Force -Path $folder | Out-Null
        $raw = Join-Path $folder 'winmm.dll'
        Copy-Item -LiteralPath (Join-Path $root 'patch.dll') -Destination $raw -Force
        $preset = Join-Path $root 'preset.xml'
        [IO.File]::WriteAllText($preset, '<FontPreset Face="Microsoft YaHei" Height="110" Width="100" Spacing="0" Charset="-1" Bold="false" Vk="120" Modifiers="6"/>')
        $output = Join-Path $root '.WinmmProxyMaker\builds'

        Assert-Success $cli @('build', $game, $raw, 'version.dll', $output, '--placement', 'patch', '--preset', $preset) "${arch}: build with a preset failed"
        $package = (Get-ChildItem -LiteralPath $output -Directory | Sort-Object Name -Descending | Select-Object -First 1).FullName
        Assert-Success $cli @('install', $package) "${arch}: install failed"
        Assert-Rejected $cli @('apply', $game, $preset) 'Settings must be refused until the game has loaded the patch'
        Assert-Success $game @('--expect-font') "${arch}: nested runtime failed"
        Assert-Success $cli @('status', $game) "${arch}: status does not report a loaded installation"
        Assert-Success $cli @('apply', $game, $preset) "${arch}: apply failed"

        $iniPath = Join-Path $root 'FontHook.ini'
        $ini = [IO.File]::ReadAllText($iniPath)
        foreach ($line in @('PickerHotkeyVK=120', 'PickerHotkeyModifiers=6', 'PickerShowOnStartup=0')) {
            if (!$ini.Contains($line)) { throw "$line missing from FontHook.ini:`n$ini" }
        }
        Assert-Success $game @('--expect-font') "${arch}: runtime with the preset failed"
        $trace = [IO.File]::ReadAllText((Join-Path $root 'FontHook.trace.log'))
        if (!$trace.Contains('vk=120 modifiers=6')) { throw "SimpleFontHook did not use the custom hotkey. FontHook.trace.log:`n$trace" }

        [IO.File]::AppendAllText($iniPath, "FontCharSpacing=2`r`n")
        Assert-Success $cli @('restore', (Join-Path $root '.WinmmProxyMaker\install.xml')) "${arch}: restore failed"
        if (!(Test-Path -LiteralPath $raw)) { throw 'Raw patch not restored' }
        $saved = @(Get-ChildItem -LiteralPath (Join-Path $root '.WinmmProxyMaker\backups') -Recurse -Filter 'user-font-settings-*.ini')
        if ($saved.Count -ne 1 -or ![IO.File]::ReadAllText($saved[0].FullName).Contains('FontCharSpacing=2')) { throw 'Settings edited by the user were not kept by restore' }
        "PASS $arch nested directory, presets, successful-load gate, hotkey consumption and rollback"
    }

    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'gui\verify-gui.ps1')) { 'SKIP window navigation: covered by gui\verify-gui.ps1' }
    else { Test-Gui $testRoot (Join-Path $testRoot 'x86\fixture.exe') }
    'QOL CHECKS PASSED'
} finally {
    Restore-Console
    if ($KeepArtifacts) { "Artifacts retained: $testRoot" } else { Remove-TestDirectory $testRoot }
}

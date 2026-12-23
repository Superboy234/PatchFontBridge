# Drives the real PatchFontBridge.exe through reflection: game switching, races, every state, installing,
# starting and restoring a fixture game, both languages, both themes and 96/144/192 DPI. All windows live on
# a separate, invisible desktop, so nothing appears on the screen and no focus is taken. ASCII only.
#
#   -FixtureRoot      Folder with <arch>\fixture.exe and <arch>\patch.dll; only read. Compiled when missing.
#   -OutputDirectory  Where the rendered pages go. Default: PFB_TEST_RESULTS\gui, or the temporary test folder.
#   -Only             Run a single group: session, form, install, plan, patches, keep, fonts, states, input, looks or screenshots.
#   -Screenshots      Also regenerate assets\screenshots.
param(
    [string]$FixtureRoot = $env:PFB_TEST_FIXTURES,
    [string]$OutputDirectory,
    [string]$Only = 'all',
    [switch]$Screenshots,
    [switch]$KeepArtifacts,
    [string]$WorkDirectory = [IO.Path]::GetTempPath()
)
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'common.ps1')
$testRoot = New-TestDirectory $WorkDirectory

try {
    Copy-Fixtures $FixtureRoot (Join-Path $testRoot 'fixtures')
    if (!$OutputDirectory) { $OutputDirectory = if ($env:PFB_TEST_RESULTS) { Join-Path $env:PFB_TEST_RESULTS 'gui' } else { Join-Path $testRoot 'renders' } }
    $OutputDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
    New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

    # The driver runs next to a copy of the tool, so preferences are written there and not into the repository.
    $bin = Join-Path $testRoot 'bin'
    New-Item -ItemType Directory -Path $bin | Out-Null
    Copy-Item -LiteralPath (Join-Path $repoRoot 'PatchFontBridge.exe'), (Join-Path $PSScriptRoot 'GuiDriver.cs') -Destination $bin
    Copy-Item -LiteralPath (Join-Path $repoRoot 'src\app.config') -Destination (Join-Path $bin 'GuiDriver.exe.config')
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $arguments = @('/nologo', '/utf8output', '/codepage:65001', '/warn:4', '/warnaserror+', '/platform:x64', '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:System.Xml.Linq.dll', '/out:GuiDriver.exe', 'GuiDriver.cs')
    $result = Invoke-Program $compiler $arguments 300 $bin
    if ($result.TimedOut -or $result.ExitCode -ne 0) { Stop-Test 'GuiDriver.cs does not compile' $compiler $arguments $result }

    $shots = if ($Screenshots) { Join-Path $repoRoot 'assets\screenshots' } else { '-' }
    $arguments = @((Join-Path $testRoot 'fixtures'), (Join-Path $testRoot 'games'), $OutputDirectory, $shots, $Only)
    $result = Invoke-Program (Join-Path $bin 'GuiDriver.exe') $arguments 1140 $bin -Echo
    if ($result.TimedOut -or $result.ExitCode -ne 0) { throw "GUI checks failed, exit code $($result.ExitCode)" }
    'GUI CHECKS PASSED'
} finally {
    Restore-Console
    if ($KeepArtifacts) { "Artifacts retained: $testRoot" } else { Remove-TestDirectory $testRoot }
}

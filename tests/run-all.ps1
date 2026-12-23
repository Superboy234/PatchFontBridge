# Runs every test script in its own process and prints a summary. Exits 1 when any of them fails. ASCII only.
#
#   tests\run-all.ps1                      verify.ps1, verify-qol.ps1 and every tests\*\verify-*.ps1
#   tests\run-all.ps1 -Only core,native    only scripts whose relative path contains one of the words
#
# The scripts run in the PowerShell that runs this file, except those that say "#Requires -PSEdition".
# They find the compiled fixtures in PFB_TEST_FIXTURES and may leave files worth keeping in PFB_TEST_RESULTS.
param(
    [string[]]$Only = @(),
    [string]$ResultDirectory,
    [string]$FixtureDirectory,
    [int]$TimeoutMinutes = 20
)
. (Join-Path $PSScriptRoot 'common.ps1')

$edition = if ($PSVersionTable.PSEdition -eq 'Core') { 'Core' } else { 'Desktop' }
if (!$ResultDirectory) { $ResultDirectory = Join-Path $repoRoot "test-results\$edition" }
$ResultDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ResultDirectory)
New-Item -ItemType Directory -Force -Path $ResultDirectory | Out-Null

function Get-Shell([string]$Script) {
    $tokens = $null; $errors = $null
    $requirements = [Management.Automation.Language.Parser]::ParseFile($Script, [ref]$tokens, [ref]$errors).ScriptRequirements
    $wanted = if ($requirements -and $requirements.RequiredPSEditions) { @($requirements.RequiredPSEditions) } else { @($edition) }
    if ($wanted -contains $edition) { return Join-Path $PSHOME $(if ($edition -eq 'Core') { 'pwsh.exe' } else { 'powershell.exe' }) }
    if ($wanted -contains 'Desktop') { return Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe' }
    (Get-Command pwsh.exe -CommandType Application | Select-Object -First 1).Source
}

$previous = @{}
$results = @()
try {
    $scripts = @('verify.ps1', 'verify-qol.ps1')
    $found = @(Get-ChildItem -LiteralPath $PSScriptRoot -Directory | ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -Filter 'verify-*.ps1' } |
        ForEach-Object { $_.FullName.Substring($PSScriptRoot.Length + 1) })
    [Array]::Sort($found, [StringComparer]::OrdinalIgnoreCase)
    $words = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
    $scripts = @(($scripts + $found) | Where-Object { $name = $_; !$words -or ($words | Where-Object { $name -like "*$_*" }) })
    if (!$scripts) { throw "No test script matches: $($words -join ', ')" }

    foreach ($name in @('PatchFontBridge.exe', 'PatchFontBridge.Cli.exe')) {
        if (!(Test-Path -LiteralPath (Join-Path $repoRoot $name))) { throw "$name is missing. Run build.ps1 first." }
    }
    # Private compiler helpers: nothing started here is shared with other builds on this computer.
    $settings = @{ PFB_TEST_RESULTS = $ResultDirectory; _MSPDBSRV_ENDPOINT_ = [Guid]::NewGuid().ToString(); MSBUILDDISABLENODEREUSE = '1' }
    if ($scripts | Where-Object { $_ -notlike 'repo\*' }) {
        if (!$FixtureDirectory) { $FixtureDirectory = Join-Path $ResultDirectory 'fixtures' }
        $FixtureDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($FixtureDirectory)
        if (!(Test-Path -LiteralPath (Join-Path $FixtureDirectory 'x64\patch.dll'))) { Build-Fixtures $FixtureDirectory }
        $settings.PFB_TEST_FIXTURES = $FixtureDirectory
    }
    foreach ($name in $settings.Keys) { $previous[$name] = [Environment]::GetEnvironmentVariable($name); [Environment]::SetEnvironmentVariable($name, $settings[$name]) }

    foreach ($script in $scripts) {
        $path = Join-Path $PSScriptRoot $script
        $shell = Get-Shell $path
        $title = "$($script.Replace('\', '/')) ($([IO.Path]::GetFileNameWithoutExtension($shell)))"
        Write-Host $(if ($env:GITHUB_ACTIONS) { "::group::$title" } else { "`n=== $title" })
        $run = Invoke-Program $shell @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $path) ($TimeoutMinutes * 60) $repoRoot -Echo
        if ($env:GITHUB_ACTIONS) { Write-Host '::endgroup::' }
        $log = Join-Path $ResultDirectory (($script -replace '[\\/]', '-') + '.log')
        [IO.File]::WriteAllText($log, $run.Output, (New-Object Text.UTF8Encoding($false)))
        $outcome = if ($run.TimedOut) { 'TIMEOUT' } elseif ($run.ExitCode -eq 0) { 'PASS' } else { 'FAIL' }
        if ($outcome -ne 'PASS') { Write-Host $(if ($env:GITHUB_ACTIONS) { "::error title=$title::$outcome, exit code $($run.ExitCode). See the log of this step." } else { "$outcome $title, exit code $($run.ExitCode)" }) }
        $results += [pscustomobject]@{ Result = $outcome; Seconds = [Math]::Round($run.Seconds, 1); Script = $script.Replace('\', '/'); Shell = [IO.Path]::GetFileNameWithoutExtension($shell) }
    }
} finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
    Restore-Console
}

$results | Format-Table -AutoSize | Out-String -Width 160 | Write-Host
if ($env:GITHUB_STEP_SUMMARY) {
    $table = @("### Tests ($edition, PowerShell $($PSVersionTable.PSVersion))", '', '| Result | Seconds | Script | Shell |', '| --- | ---: | --- | --- |')
    $table += $results | ForEach-Object { "| $($_.Result) | $($_.Seconds) | $($_.Script) | $($_.Shell) |" }
    [IO.File]::AppendAllText($env:GITHUB_STEP_SUMMARY, ($table -join "`n") + "`n`n")
}
$failed = @($results | Where-Object { $_.Result -ne 'PASS' })
if ($failed) { Write-Host "$($failed.Count) of $($results.Count) test scripts failed. Logs: $ResultDirectory"; exit 1 }
Write-Host "All $($results.Count) test scripts passed."
exit 0

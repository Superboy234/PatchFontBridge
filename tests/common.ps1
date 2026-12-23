# Shared helpers; dot-source from the test scripts. Works in Windows PowerShell 5.1 and PowerShell 7. ASCII only.
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
if (!('PatchFontBridgeTests.ProcessRunner' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'ProcessRunner.cs') }

$oemCodePage = [int](Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Nls\CodePage').OEMCP

# Programs started here inherit this console, so a UTF-8 console keeps their Chinese messages readable on every
# system. Without a console each program gets a hidden one of its own, never a visible window.
$originalConsoleEncoding = [Console]::OutputEncoding
try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false); $hasConsole = $true } catch { $hasConsole = $false }
function Restore-Console { if ($hasConsole) { [Console]::OutputEncoding = $originalConsoleEncoding } }

function Invoke-Program([string]$File, [string[]]$Arguments = @(), [int]$TimeoutSeconds = 300, [string]$Directory = (Get-Location).ProviderPath, [switch]$Echo) {
    [PatchFontBridgeTests.ProcessRunner]::Run($File, $Arguments, $Directory, $TimeoutSeconds, $oemCodePage, !$hasConsole, [bool]$Echo)
}

# Prints everything the program said, then throws only the reason: 5.1 wraps and repeats long exception texts.
function Stop-Test([string]$Reason, [string]$File, [string[]]$Arguments, $Result) {
    $text = if ($Result.Output.Trim()) { $Result.Output.TrimEnd() } else { '(no output)' }
    $code = if ($Result.TimedOut) { 'killed after the time limit' } else { 'exit code {0} (0x{0:X8})' -f $Result.ExitCode }
    Write-Host "FAIL $Reason`n  command: $(Split-Path $File -Leaf) $($Arguments -join ' ')`n  result: $code, $('{0:N1}' -f $Result.Seconds) s`n  output:`n    $($text -replace "`r?`n", "`n    ")"
    throw $Reason
}

# Runs a program, prints what it said and fails the test unless it ends the expected way.
function Assert-Success([string]$File, [string[]]$Arguments = @(), [string]$Reason = 'Expected success', [int]$TimeoutSeconds = 300) {
    $result = Invoke-Program $File $Arguments $TimeoutSeconds
    if ($result.TimedOut -or $result.ExitCode -ne 0) { Stop-Test $Reason $File $Arguments $result }
    $result.Output -split "`r?`n" | Where-Object { $_ } | ForEach-Object { Write-Host "  $_" }
}
function Assert-Rejected([string]$File, [string[]]$Arguments = @(), [string]$Reason = 'Expected rejection') {
    $result = Invoke-Program $File $Arguments
    # A crash is not a rejection: the tool reports refusals with small exit codes and a message.
    if ($result.TimedOut -or $result.ExitCode -le 0 -or $result.ExitCode -gt 255 -or !$result.Output.Trim()) { Stop-Test $Reason $File $Arguments $result }
    $result.Output -split "`r?`n" | Where-Object { $_ } | ForEach-Object { Write-Host "  rejected: $_" }
}

# Compiles tests\fixture.cpp and tests\payload.cpp to <Directory>\<arch>\fixture.exe and patch.dll.
function Build-Fixtures([string]$Directory) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (!(Test-Path -LiteralPath $vswhere)) { throw 'The tests compile native programs and need the Visual Studio C++ Build Tools.' }
    $location = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (!$location) { throw 'Visual Studio is installed without the C++ x86/x64 tools the tests need.' }
    # Paths travel in the environment: a batch file would be read in the OEM code page.
    $env:PFB_VSDEVCMD = Join-Path "$location".Trim() 'Common7\Tools\VsDevCmd.bat'
    $env:VSCMD_SKIP_SENDTELEMETRY = '1'
    foreach ($arch in @('x86', 'x64')) {
        $folder = Join-Path $Directory $arch
        New-Item -ItemType Directory -Force -Path $folder | Out-Null
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'fixture.cpp'), (Join-Path $PSScriptRoot 'payload.cpp') -Destination $folder
        [IO.File]::WriteAllText((Join-Path $folder 'build.cmd'), @"
@echo off
call "%PFB_VSDEVCMD%" -arch=$arch -host_arch=x64 >nul
if errorlevel 1 exit /b 1
cl /nologo /W4 /WX /O2 /MT /EHsc fixture.cpp /Fe:fixture.exe /link version.lib user32.lib
if errorlevel 1 exit /b 1
cl /nologo /W4 /WX /LD /O2 /MT payload.cpp /Fe:patch.dll
exit /b %errorlevel%
"@, [Text.Encoding]::ASCII)
        $result = Invoke-Program $env:COMSPEC @('/d', '/c', '.\build.cmd') 900 $folder
        if ($result.TimedOut -or $result.ExitCode -ne 0) { Stop-Test "Fixture compilation failed ($arch)" 'build.cmd' @() $result }
        Write-Host ('Compiled {0} fixtures in {1:N1} s' -f $arch, $result.Seconds)
    }
}

# Gives a test its own copy of the fixtures, compiling them first unless run-all.ps1 already did.
function Copy-Fixtures([string]$Source, [string]$Destination) {
    if (!$Source) { $Source = $Destination; Build-Fixtures $Source }
    foreach ($arch in @('x86', 'x64')) {
        $folder = Join-Path $Destination $arch
        New-Item -ItemType Directory -Force -Path $folder | Out-Null
        foreach ($name in @('fixture.exe', 'patch.dll')) {
            $file = Join-Path (Join-Path $Source $arch) $name
            if (!(Test-Path -LiteralPath $file)) { throw "Missing test fixture: $file" }
            if ($Source -ne $Destination) { Copy-Item -LiteralPath $file -Destination $folder }
        }
    }
}

function New-TestDirectory([string]$Parent) {
    $path = Join-Path ([IO.Path]::GetFullPath($Parent)) ('wpm-tests-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $path | Out-Null
    $path
}
function Remove-TestDirectory([string]$Path) {
    if ((Split-Path $Path -Leaf) -notmatch '^wpm-tests-[0-9a-f]{32}$') { throw "Refusing to delete an unverified test directory: $Path" }
    # Clean-up is best effort: a virus scanner may hold a file of a test that already passed.
    try { Remove-Item -LiteralPath $Path -Recurse -Force } catch { Write-Warning "Test directory not removed: $($_.Exception.Message)" }
}

# Runs gui-smoke.cs against a copy of the tool. It draws on a separate desktop and cannot take the focus.
function Test-Gui([string]$Work, [string]$Game = '') {
    $folder = Join-Path $Work 'gui'
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    Copy-Item -LiteralPath (Join-Path $repoRoot 'PatchFontBridge.exe'), (Join-Path $repoRoot 'PatchFontBridge.exe.config') -Destination $folder
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'gui-smoke.cs') -Destination $folder
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $arguments = @('/nologo', '/utf8output', '/codepage:65001', '/warnaserror+', '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/out:gui-smoke.exe', 'gui-smoke.cs')
    $result = Invoke-Program $compiler $arguments 300 $folder
    if ($result.ExitCode -ne 0) { Stop-Test 'gui-smoke.cs does not compile' $compiler $arguments $result }
    Assert-Success (Join-Path $folder 'gui-smoke.exe') (@((Join-Path $folder 'PatchFontBridge.exe')) + @($Game | Where-Object { $_ })) 'GUI smoke test failed'
}

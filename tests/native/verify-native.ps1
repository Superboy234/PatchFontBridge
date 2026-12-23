#Requires -PSEdition Core
# Tests the forwarding proxy on this computer: template runtime, generated PE files and every supported host.
# Needs PowerShell 7, PatchFontBridge.Cli.exe (build.ps1) and the MSVC x86/x64 tools. Nothing outside -WorkDirectory is changed.
param(
    [string]$WorkDirectory = [IO.Path]::GetTempPath(),
    [string[]]$Architectures = @('x86', 'x64'),
    [int]$Repeat = 100,
    [switch]$SkipRuntime,
    [switch]$SkipHosts,
    [switch]$KeepArtifacts
)
$ErrorActionPreference = 'Stop'
$toolRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$visualStudio = (& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath).Trim()
$devCmd = Join-Path $visualStudio 'Common7\Tools\VsDevCmd.bat'
$dumpbin = (Get-ChildItem (Join-Path $visualStudio 'VC\Tools\MSVC\*\bin\Hostx64\x64\dumpbin.exe') | Sort-Object FullName | Select-Object -Last 1).FullName

$work = Join-Path ([IO.Path]::GetFullPath($WorkDirectory)) ('pfb-native-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $work | Out-Null

$previousLanguage = $env:PFB_LANG
$env:PFB_LANG = 'en'
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $toolRoot 'PatchFontBridge.Cli.exe')))
$peType = $assembly.GetType('WinmmProxyMaker.Pe')
$imageType = $assembly.GetType('WinmmProxyMaker.ProxyImage')
$coreType = $assembly.GetType('WinmmProxyMaker.Core')
$modeType = $assembly.GetType('WinmmProxyMaker.StartupMode')
$machines = @{ x86 = [uint16]0x14C; x64 = [uint16]0x8664 }
$passed = 0

function Invoke-Static($type, [string]$name, [object[]]$arguments) {
    # Reflection rejects the wrappers PowerShell puts around command output.
    $plain = New-Object object[] $arguments.Count
    for ($i = 0; $i -lt $plain.Count; $i++) { if ($null -ne $arguments[$i]) { $plain[$i] = $arguments[$i].PSObject.BaseObject } }
    try { return , $type.GetMethod($name).Invoke($null, $plain) }
    catch [Reflection.TargetInvocationException] { throw $_.Exception.InnerException }
}
function Open-Pe([string]$path) { return [Activator]::CreateInstance($peType, [object[]]@($path)) }
function Get-Exports($pe) {
    $arguments = New-Object object[] 1
    return , $peType.GetMethod('Exports').Invoke($pe, $arguments)
}
function New-Proxy([string]$arch, [string]$systemPath, [string]$hostName, [string]$payload, [string]$mode, [string]$destination) {
    $arguments = New-Object object[] 5
    $arguments[0] = Invoke-Static $imageType 'Template' @($machines[$arch])
    $arguments[1] = Open-Pe $systemPath
    $arguments[2] = $hostName
    $arguments[3] = $payload
    $arguments[4] = [Enum]::Parse($modeType, $mode)
    [IO.File]::WriteAllBytes($destination, [byte[]](Invoke-Static $imageType 'Create' $arguments))
}
function Start-Check([string]$file, [string[]]$arguments, [int]$timeout = 180) {
    $start = New-Object Diagnostics.ProcessStartInfo $file
    $start.Arguments = ($arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $process = [Diagnostics.Process]::Start($start)
    $output = $process.StandardOutput.ReadToEndAsync()
    if (!$process.WaitForExit($timeout * 1000)) {
        $process.Kill()
        return @{ Code = 'timeout'; Output = '' }
    }
    return @{ Code = $process.ExitCode; Output = $output.Result.Trim() }
}
function Assert-Run([string]$what, [string]$file, [string[]]$arguments) {
    $run = Start-Check $file $arguments
    if ($run.Code -ne 0) { throw "${what}: exit code $($run.Code) $($run.Output)" }
    return $run.Output
}
function Pass([string]$text) { $script:passed++; Write-Host "PASS $text" }
function Get-LogLines([string]$proxy) { return @([IO.File]::ReadAllLines($proxy + '.proxy.log')) }
function Assert-Log([string]$proxy, [string]$mode, [int]$runs) {
    $lines = Get-LogLines $proxy
    if ($lines.Count -ne $runs) { throw "Expected $runs log lines, found $($lines.Count): $($lines -join ' / ')" }
    foreach ($line in $lines) {
        if ($line -notmatch "^utc=\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ pid=\d+ host=\S+ mode=$mode payload=translation_patch_test\.dll load_error=0\s+font_error=0(?:\s|$)") { throw "Unexpected log line: $line" }
    }
}
# Host name that leads from the system directory to a test DLL.
function Get-RelativeHost([string]$path) {
    if ([IO.Path]::GetPathRoot($path) -ne [IO.Path]::GetPathRoot([Environment]::SystemDirectory)) { throw 'The work directory must be on the Windows drive.' }
    return '..\..\' + $path.Substring(3)
}
# Gives the last name in the export table the same ordinal as another name, which the linker cannot do.
function Set-SharedOrdinal([string]$path, [string]$alias, [string]$target) {
    $bytes = [IO.File]::ReadAllBytes($path)
    $header = [BitConverter]::ToInt32($bytes, 0x3C)
    $optional = $header + 24
    $directories = $optional + $(if ([BitConverter]::ToUInt16($bytes, $optional) -eq 0x10B) { 96 } else { 112 })
    $table = $optional + [BitConverter]::ToUInt16($bytes, $header + 20)
    $count = [BitConverter]::ToUInt16($bytes, $header + 6)
    $offsetOf = {
        param([uint32]$rva)
        for ($i = 0; $i -lt $count; $i++) {
            $entry = $table + 40 * $i
            $start = [BitConverter]::ToUInt32($bytes, $entry + 12)
            if ($rva -ge $start -and $rva - $start -lt [BitConverter]::ToUInt32($bytes, $entry + 16)) { return [int]($rva - $start + [BitConverter]::ToUInt32($bytes, $entry + 20)) }
        }
        throw 'RVA not found'
    }
    $exports = & $offsetOf ([BitConverter]::ToUInt32($bytes, $directories))
    $names = & $offsetOf ([BitConverter]::ToUInt32($bytes, $exports + 32))
    $ordinals = & $offsetOf ([BitConverter]::ToUInt32($bytes, $exports + 36))
    $position = @{}
    for ($i = 0; $i -lt [BitConverter]::ToInt32($bytes, $exports + 24); $i++) {
        $start = & $offsetOf ([BitConverter]::ToUInt32($bytes, $names + 4 * $i))
        $end = [Array]::IndexOf($bytes, [byte]0, $start)
        $position[[Text.Encoding]::ASCII.GetString($bytes, $start, $end - $start)] = $ordinals + 2 * $i
    }
    [Array]::Copy($bytes, $position[$target], $bytes, $position[$alias], 2)
    [IO.File]::WriteAllBytes($path, $bytes)
}
function Get-DumpbinExports([string]$path) {
    $lines = & $dumpbin /nologo /exports $path
    if ($LASTEXITCODE -ne 0) { throw "dumpbin failed for $path" }
    foreach ($line in $lines) {
        # The ordinal column ends one character before the numbers of the header and the summary.
        if ($line -cmatch '^ *(\d+)(?<=^.{11}) +(?:([0-9A-F]{1,4}) +)?(?:[0-9A-F]{8} +)?([^\s=]+)') { '{0} {1} {2}' -f $Matches[1], $Matches[2], $Matches[3] }
    }
}

try {
    foreach ($arch in $Architectures) {
        # --- Fixtures -------------------------------------------------------------------------------------
        $build = Join-Path $work "$arch-build"
        # Compiling a copy keeps folder names out of the batch file, whose encoding depends on the system.
        Copy-Item -LiteralPath $PSScriptRoot -Destination $build -Recurse
        $common = @('Capture @10', 'Mixed @11', 'Fast @12', 'ReadLastError @13', 'Alias @15', 'Add @16', 'Hidden @40 NONAME', 'Tick=KERNEL32.GetTickCount64 @50')
        $numbered = 0..199 | ForEach-Object { "F$_ @$(100 + $_)" }
        $extra = 0..1099 | ForEach-Object { "Extra$_=Add @$(1000 + $_)" }
        $definitions = @{ fake = $common + $numbered + 'Missing @14'; short = $common + $numbered; data = $common + 'Variable @60 DATA'; large = $common + $extra }
        foreach ($name in $definitions.Keys) {
            [IO.File]::WriteAllLines((Join-Path $build "$name.def"), [string[]](@("LIBRARY $name", 'EXPORTS') + $definitions[$name]))
        }
        # Compiling copies keeps folder names out of the batch file, whose encoding depends on the system.
        Get-ChildItem -LiteralPath $PSScriptRoot -File | Copy-Item -Destination $build
        $assembler = if ($arch -eq 'x86') { 'ml /coff' } else { 'ml64' }
        $commands = @"
@echo off
set VSCMD_SKIP_SENDTELEMETRY=1
call "$devCmd" -arch=$arch -host_arch=x64 >nul
if errorlevel 1 exit /b 1
$assembler /nologo /c /DCALLER /Focaller.obj registers-$arch.asm || exit /b 1
$assembler /nologo /c /Fofunctions.obj registers-$arch.asm || exit /b 1
cl /nologo /LD /O2 /MT /DFONT_HOOK marker.cpp /Fofont.obj /Fe:font.dll /link user32.lib || exit /b 1
cl /nologo /LD /O2 /MT marker.cpp /Fopatch.obj /Fe:patch.dll /link user32.lib || exit /b 1
cl /nologo /LD /O2 /MT /DHELPER marker.cpp /Fohelper.obj /Fe:helper.dll /link user32.lib || exit /b 1
cl /nologo /LD /O2 /MT /DNEEDS_HELPER marker.cpp /Fopatch-helper.obj /Fe:patch-helper.dll /link user32.lib helper.lib || exit /b 1
cl /nologo /LD /O2 /MT locker.cpp /Folocker.obj /Fe:locker.dll /link version.lib || exit /b 1
cl /nologo /LD /O2 /MT /DALERTABLE locker.cpp /Foalertable.obj /Fe:alertable.dll /link version.lib || exit /b 1
cl /nologo /LD /O2 /MT /DCALLBACK_HOST locker.cpp /Focallback.obj /Fe:callback.dll /link version.lib || exit /b 1
cl /nologo /O2 /MT /EHsc game.cpp /Fogame.obj /Fe:game.exe /link /ENTRY:RawEntry /SUBSYSTEM:CONSOLE version.lib || exit /b 1
cl /nologo /O2 /MT /EHsc /DTHREAD_LOCAL game.cpp /Fogame-tls.obj /Fe:game-tls.exe /link /ENTRY:RawEntry /SUBSYSTEM:CONSOLE version.lib || exit /b 1
cl /nologo /O2 /MT /EHsc /DALERTABLE game.cpp /Fogame-alertable.obj /Fe:game-alertable.exe /link /ENTRY:RawEntry /SUBSYSTEM:CONSOLE version.lib alertable.lib || exit /b 1
cl /nologo /O2 /MT /EHsc /W4 /WX checks.cpp /Fe:checks.exe /link caller.obj imagehlp.lib || exit /b 1
cl /nologo /c /O2 /MT fake.cpp /Fofake.obj || exit /b 1
cl /nologo /c /O2 /MT /DWITH_DATA fake.cpp /Fofake-data.obj || exit /b 1
for %%n in (fake short large) do link /nologo /DLL /OPT:NOICF /DEF:%%n.def /OUT:%%n.dll fake.obj functions.obj || exit /b 1
link /nologo /DLL /OPT:NOICF /DEF:data.def /OUT:data.dll fake-data.obj functions.obj || exit /b 1
"@
        [IO.File]::WriteAllText((Join-Path $build 'build.cmd'), $commands, [Text.Encoding]::Default)
        Push-Location $build
        try {
            $output = & $env:COMSPEC /d /c .\build.cmd 2>&1
            if ($LASTEXITCODE -ne 0) { throw "Compiling the $arch fixtures failed:`n$($output -join "`n")" }
        } finally { Pop-Location }
        Set-SharedOrdinal (Join-Path $build 'fake.dll') 'Alias' 'Add'
        Set-SharedOrdinal (Join-Path $build 'short.dll') 'Alias' 'Add'
        $checks = Join-Path $build 'checks.exe'
        $systemFolder = if ($arch -eq 'x86' -and [Environment]::Is64BitOperatingSystem) { 'SysWOW64' } else { 'System32' }
        $systemFolder = Join-Path $env:WINDIR $systemFolder
        $version = Join-Path $systemFolder 'version.dll'
        $payload = '漢化補丁\translation_patch_test.dll'

        function New-GameFolder([string]$name, [string]$mode) {
            $folder = Join-Path $work "$arch $name 漢化 テスト"
            New-Item -ItemType Directory -Path (Join-Path $folder '漢化補丁') | Out-Null
            foreach ($file in @('game.exe', 'game-tls.exe', 'game-alertable.exe', 'alertable.dll')) { Copy-Item (Join-Path $build $file) $folder }
            Copy-Item (Join-Path $build 'font.dll') (Join-Path $folder 'winmm.dll')
            Copy-Item (Join-Path $build 'patch.dll') (Join-Path $folder $payload)
            New-Proxy $arch $version 'version.dll' $payload $mode (Join-Path $folder 'version.dll')
            return $folder
        }
        function New-FakeFolder([string]$name, [string]$runtimeDll) {
            $folder = Join-Path $work "$arch-$name"
            New-Item -ItemType Directory -Path (Join-Path $folder '漢化補丁') | Out-Null
            Copy-Item (Join-Path $build 'font.dll') (Join-Path $folder 'winmm.dll')
            Copy-Item (Join-Path $build 'patch.dll') (Join-Path $folder $payload)
            $proxy = Join-Path $folder 'proxy.dll'
            New-Proxy $arch (Join-Path $build 'fake.dll') (Get-RelativeHost (Join-Path $build $runtimeDll)) $payload 'Entry' $proxy
            return $proxy
        }

        if (!$SkipRuntime) {
        # --- Startup modes --------------------------------------------------------------------------------
        foreach ($mode in @('Entry', 'Deferred', 'Early')) {
            $folder = New-GameFolder $mode $mode
            $proxy = Join-Path $folder 'version.dll'
            $runs = if ($mode -eq 'Entry') { 30 } else { 5 }
            for ($i = 1; $i -le $runs; $i++) {
                Remove-Item -LiteralPath ($proxy + '.proxy.log') -ErrorAction SilentlyContinue
                Assert-Run "$arch $mode run $i" (Join-Path $folder 'game.exe') @($mode.ToLowerInvariant(), ($proxy + '.proxy.log')) | Out-Null
                Assert-Log $proxy $mode.ToLowerInvariant() 1
            }
            Pass "$arch static import, mode=$mode, $runs runs"
        }
        $folder = New-GameFolder 'thread-local' 'Entry'
        $proxy = Join-Path $folder 'version.dll'
        for ($i = 1; $i -le 30; $i++) { Assert-Run "$arch thread_local run $i" (Join-Path $folder 'game-tls.exe') @('entry', ($proxy + '.proxy.log')) | Out-Null }
        Pass "$arch no thread starts before a game with thread_local objects, 30 runs"

        $folder = New-GameFolder 'dependency' 'Entry'
        $proxy = Join-Path $folder 'version.dll'
        Copy-Item (Join-Path $build 'patch-helper.dll') (Join-Path $folder $payload) -Force
        Copy-Item (Join-Path $build 'helper.dll') $folder
        # Start-Check does not start it in the game folder, which Windows would search as well.
        Assert-Run "$arch dependency in the game folder" (Join-Path $folder 'game.exe') @('entry', ($proxy + '.proxy.log')) | Out-Null
        Assert-Log $proxy 'entry' 1
        Move-Item (Join-Path $folder 'helper.dll') (Join-Path $folder '漢化補丁')
        Remove-Item ($proxy + '.proxy.log')
        Assert-Run "$arch dependency beside the patch" (Join-Path $folder 'game.exe') @('entry', ($proxy + '.proxy.log')) | Out-Null
        Assert-Log $proxy 'entry' 1
        Pass "$arch DLL that the patch needs, in the game folder or beside the patch"

        $folder = New-GameFolder 'alertable' 'Entry'
        $proxy = Join-Path $folder 'version.dll'
        Assert-Run "$arch alertable DllMain" (Join-Path $folder 'game-alertable.exe') @('deferred', ($proxy + '.proxy.log')) | Out-Null
        Assert-Log $proxy 'deferred' 1
        Pass "$arch APC delivered inside DllMain falls back to the worker"

        $folder = New-GameFolder 'dynamic' 'Entry'
        $proxy = Join-Path $folder 'version.dll'
        for ($i = 1; $i -le 5; $i++) { Assert-Run "$arch dynamic run $i" $checks @('dynamic', $proxy) | Out-Null }
        Assert-Log $proxy 'deferred' 5
        Pass "$arch LoadLibrary and FreeLibrary at run time"

        [IO.File]::WriteAllText($proxy + '.proxy.log', ('x' * 70000) + "`r`n")
        Assert-Run "$arch log limit" $checks @('dynamic', $proxy) | Out-Null
        Assert-Log $proxy 'deferred' 1
        Pass "$arch log is truncated above 64 KB"

        $deep = '\\?\' + (Join-Path $work "$arch-long")
        for ($i = 0; $i -lt 6; $i++) { $deep = $deep + '\' + ('長い' * 25) }
        [IO.Directory]::CreateDirectory("$deep\漢化補丁") | Out-Null
        [IO.File]::Copy((Join-Path $folder 'winmm.dll'), "$deep\winmm.dll")
        [IO.File]::Copy((Join-Path $folder $payload), "$deep\$payload")
        [IO.File]::Copy($proxy, "$deep\version.dll")
        Assert-Run "$arch long path" $checks @('dynamic', "$deep\version.dll") | Out-Null
        Assert-Log "$deep\version.dll" 'deferred' 1
        Pass "$arch path of $($deep.Length) characters"

        # A game whose own path is short enough, while the paths of the log and the patch are not.
        $folder = Join-Path $work "$arch-edge"
        $folder += '\' + ('e' * (232 - $folder.Length))
        [IO.Directory]::CreateDirectory("$folder\漢化補丁") | Out-Null
        foreach ($file in @('winmm.dll', $payload, 'version.dll')) { [IO.File]::Copy("$deep\$file", "\\?\$folder\$file") }
        $places = @("$folder\version.dll")
        $share = '\\localhost\' + $folder[0] + '$' + $folder.Substring(2)
        if ([IO.Directory]::Exists($share)) { $places += "$share\version.dll" } else { Write-Host "SKIP $arch network path: this user cannot open $($share.Substring(0, 14))" }
        foreach ($place in $places) {
            [IO.File]::Delete("\\?\$folder\version.dll.proxy.log")
            Assert-Run "$arch edge path" $checks @('dynamic', $place) | Out-Null
            Assert-Log "\\?\$folder\version.dll" 'deferred' 1
            Pass "$arch path of $($place.Length) characters, $($place.Substring(0, 3))..."
        }

        # --- Stubs and resolution -------------------------------------------------------------------------
        $proxy = New-FakeFolder 'registers' 'fake.dll'
        Assert-Run "$arch registers" $checks @('registers', $proxy, (Join-Path $build 'callback.dll')) | Out-Null
        Pass "$arch registers, flags, stack and floating-point arguments, last error"
        $proxy = New-FakeFolder 'table' 'fake.dll'
        Assert-Run "$arch table" $checks @('table', $proxy) | Out-Null
        Pass "$arch ordinal gaps, nameless and shared ordinals, forwarded export"

        $proxy = New-FakeFolder 'missing' 'short.dll'
        $run = Start-Check $checks @('missing', $proxy)
        if ($run.Output -ne 'calling the missing export' -or $run.Code -ne [int]0xC0000602) { throw "$arch missing export: exit code $($run.Code) $($run.Output)" }
        $line = (Get-LogLines $proxy)[-1]
        if ($line -notmatch 'fatal=export_not_found export=Missing error=127') { throw "Unexpected log line: $line" }
        Pass "$arch missing export fails only when called and is named in the log"

        $proxy = New-FakeFolder 'threads' 'fake.dll'
        for ($i = 1; $i -le 20; $i++) { Assert-Run "$arch threads run $i" $checks @('threads', $proxy) | Out-Null }
        Pass "$arch 64 threads calling 200 exports for the first time, 20 runs"

        $folder = New-GameFolder 'stack' 'Entry'
        # The smallest stack Windows creates (64 KB), then 32 KB: LoadLibrary alone needs up to 28 KB of it on x64.
        foreach ($keep in @(0, 32)) {
            for ($i = 1; $i -le 30; $i++) {
                $run = Start-Check $checks @('stack', (Join-Path $folder 'version.dll'), "$keep")
                if ($run.Code -ne 3) { break }
            }
            if ($run.Code -ne 0) { throw "$arch small stack ($keep): exit code $($run.Code) $($run.Output)" }
            Pass "$arch first call on a small stack, attempt $i, $($run.Output)"
        }

        $folder = New-GameFolder 'deadlock' 'Deferred'
        0..3 | ForEach-Object { Copy-Item (Join-Path $build 'locker.dll') (Join-Path $build "locker$_.dll") }
        for ($i = 1; $i -le $Repeat; $i++) { Assert-Run "$arch loader lock run $i" $checks @('deadlock', (Join-Path $folder 'version.dll'), $build) | Out-Null }
        Pass "$arch DllMain calls through the proxy while it loads the patch, $Repeat runs"

        # --- Generator ------------------------------------------------------------------------------------
        foreach ($case in @(@('data.dll', 'fake.dll'), @('large.dll', 'fake.dll'), @('fake.dll', 'winmm.dll'))) {
            $reason = Invoke-Static $imageType 'Unsupported' @($case[1], (Open-Pe (Join-Path $build $case[0])))
            if (!$reason) { throw "$($case[0]) as $($case[1]) should be rejected" }
            Pass "$arch rejected $($case[0]) as $($case[1]): $reason"
        }
        if (Invoke-Static $imageType 'Unsupported' @('fake.dll', (Open-Pe (Join-Path $build 'fake.dll')))) { throw 'fake.dll should be accepted' }
        # Some packers write a raw size that reaches over the next sections. Windows maps only the virtual size.
        $bytes = [IO.File]::ReadAllBytes((Join-Path $build 'fake.dll'))
        $header = [BitConverter]::ToInt32($bytes, 0x3C)
        $section = $header + 24 + [BitConverter]::ToUInt16($bytes, $header + 20)
        [BitConverter]::GetBytes([uint32]($bytes.Length - [BitConverter]::ToUInt32($bytes, $section + 20))).CopyTo($bytes, $section + 16)
        [IO.File]::WriteAllBytes((Join-Path $build 'oversized.dll'), $bytes)
        $count = (Get-Exports (Open-Pe (Join-Path $build 'oversized.dll'))).Count
        if (!$count -or $count -ne (Get-Exports (Open-Pe (Join-Path $build 'fake.dll'))).Count) { throw 'A section with an oversized raw size hides the exports' }
        }

        # On x86 its exported GUIDs are in the code section.
        $avifil = Join-Path $systemFolder 'avifil32.dll'
        if ((Test-Path -LiteralPath $avifil) -and !(Invoke-Static $imageType 'Unsupported' @('avifil32.dll', (Open-Pe $avifil)))) { throw "$arch avifil32.dll should be rejected" }

        # --- Every supported host -------------------------------------------------------------------------
        if ($SkipHosts) { continue }
        $folder = Join-Path $work "$arch-hosts"
        New-Item -ItemType Directory -Path (Join-Path $folder '漢化補丁') | Out-Null
        Copy-Item (Join-Path $build 'font.dll') (Join-Path $folder 'winmm.dll')
        Copy-Item (Join-Path $build 'patch.dll') (Join-Path $folder $payload)
        foreach ($name in $coreType.GetField('SupportedHosts').GetValue($null)) {
            $system = Join-Path $systemFolder $name
            if (!(Test-Path -LiteralPath $system)) { Write-Host "SKIP $arch ${name}: not present in this Windows"; continue }
            $pe = Open-Pe $system
            $reason = Invoke-Static $imageType 'Unsupported' @($name, $pe)
            if ($reason) { throw "$arch ${name}: $reason" }
            $proxy = Join-Path $folder $name
            New-Proxy $arch $system $name $payload 'Early' $proxy
            $list = Join-Path $folder "$name.txt"
            $entries = foreach ($export in (Get-Exports $pe)) { '{0} {1}' -f $export.Ordinal, $(if ($export.Name) { $export.Name } else { '-' }) }
            [IO.File]::WriteAllLines($list, [string[]]$entries)
            $summary = Assert-Run "$arch $name" $checks @('exports', $proxy, $system, $list)
            Assert-Log $proxy 'early' 1
            $difference = Compare-Object @(Get-DumpbinExports $system) @(Get-DumpbinExports $proxy)
            if ($difference) { throw "$arch ${name}: dumpbin shows different exports: $($difference | Select-Object -First 5 | Out-String)" }
            Pass "$arch ${name}: $summary, dumpbin identical, $((Get-Item -LiteralPath $proxy).Length) bytes"
        }
    }

    # --- Damaged input files ------------------------------------------------------------------------------
    $random = New-Object Random 20261223
    $original = [IO.File]::ReadAllBytes((Join-Path $env:WINDIR 'System32\msacm32.dll'))
    $rejected = 0
    $clock = [Diagnostics.Stopwatch]::StartNew()
    for ($i = 0; $i -lt 400; $i++) {
        $bytes = [byte[]]$original.Clone()
        if ($i % 4 -eq 0) { [Array]::Resize([ref]$bytes, $random.Next(0, $original.Length)) }
        else { for ($n = 0; $n -lt 40; $n++) { $bytes[$random.Next(0, 0x400)] = [byte]$random.Next(256) } }
        try {
            $pe = [Activator]::CreateInstance($peType, [object[]]@($bytes, 'damaged.dll'))
            foreach ($method in @('Imports', 'DelayImports')) { $peType.GetMethod($method).Invoke($pe, $null) | Out-Null }
            Get-Exports $pe | Out-Null
        } catch {
            $failure = $_.Exception
            while ($failure -and $failure -isnot [IO.InvalidDataException]) { $failure = $failure.InnerException }
            if (!$failure) { throw }
            $rejected++
        }
    }
    Pass "400 damaged files, $rejected rejected with a clear message, $([int]$clock.Elapsed.TotalSeconds) s"

    # --- Package layout -----------------------------------------------------------------------------------
    $arch = $Architectures[0]
    $game = Join-Path $work 'package 遊戲'
    New-Item -ItemType Directory -Path (Join-Path $game '引擎\DLL') | Out-Null
    Copy-Item (Join-Path $work "$arch-build\game.exe") $game
    Copy-Item (Join-Path $work "$arch-build\patch.dll") (Join-Path $game '引擎\DLL\winmm.dll')
    $analysis = Invoke-Static $coreType 'Analyze' @((Join-Path $game 'game.exe'), (Join-Path $game '引擎\DLL\winmm.dll'))
    $candidate = [Activator]::CreateInstance($assembly.GetType('WinmmProxyMaker.Candidate'))
    $candidate.Name = 'version.dll'
    $candidate.SystemPath = Join-Path $env:WINDIR $(if ($arch -eq 'x86') { 'SysWOW64\version.dll' } else { 'System32\version.dll' })
    $folders = @{ root = ''; dll = 'dll'; patch = '引擎\DLL'; translation = '漢化補丁' }
    foreach ($placement in $folders.Keys) {
        $log = [Action[string]] { param($message) }
        $package = Invoke-Static $coreType 'Build' @($analysis, $candidate, (Join-Path $work 'packages'), [Enum]::Parse($modeType, 'Entry'), $log, $placement, 'bak', $null)
        $manifest = ([xml][IO.File]::ReadAllText((Join-Path $package 'package.xml'))).Package
        $files = @($manifest.File | ForEach-Object { $_.Path })
        $expected = @('winmm.dll', 'version.dll', [IO.Path]::Combine($folders[$placement], $manifest.Payload))
        if (Compare-Object $files $expected) { throw "Wrong files for ${placement}: $($files -join ', ')" }
        if ($manifest.PrimaryProxy -ne 'version.dll' -or $manifest.Folder -ne $folders[$placement] -or $manifest.Payload.Contains('\') -or $manifest.Startup -ne 'entry') { throw "Wrong manifest for $placement" }
        foreach ($file in $manifest.File) {
            if ((Get-FileHash -LiteralPath (Join-Path $package $file.Path) -Algorithm SHA256).Hash -ne $file.Hash) { throw "Wrong hash for $($file.Path)" }
        }
        Pass "package placement=${placement}: $($files -join ', ')"
    }
    Write-Host "ALL NATIVE CHECKS PASSED ($passed)"
} finally {
    $env:PFB_LANG = $previousLanguage
    if ($KeepArtifacts) { Write-Host "Artifacts: $work" }
    else { [IO.Directory]::Delete('\\?\' + $work, $true) }
}

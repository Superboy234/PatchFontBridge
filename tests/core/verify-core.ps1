<#
Checks analysis, install, restore and the command line against small fixtures in a temporary folder.
Needs the MSVC build tools and the output of build.ps1; no administrator rights. run-all.ps1 runs it too.
-LegacyCli: command-line programs of older releases to test updating from (the EXE and its .config are copied first).
-Only: run the tests whose name matches this wildcard.
#>
param([switch]$KeepArtifacts, [string]$WorkDirectory = [IO.Path]::GetTempPath(), [string[]]$LegacyCli = @(), [string]$Only = '*')
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'common.ps1')
$testRoot = New-TestDirectory $WorkDirectory
$fixtures = Join-Path $testRoot 'fixtures'
$tool = Join-Path $testRoot 'tool'
$cli = Join-Path $tool 'PatchFontBridge.Cli.exe'
$utf8 = New-Object Text.UTF8Encoding($false, $true)
$latin = [Text.Encoding]::GetEncoding(28591)
$oem = [Text.Encoding]::GetEncoding($oemCodePage)
$static = [Reflection.BindingFlags]'NonPublic,Public,Static'
$script:passed = 0; $script:failed = @(); $script:skipped = @(); $script:started = @()

function Assert($condition, [string]$message) { if (!$condition) { throw $message } }

function Test([string]$name, [scriptblock]$body) {
    if ($name -notlike $Only) { return }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    try { & $body | Out-Null; $script:passed++; "PASS $name ($([int]$watch.Elapsed.TotalSeconds) s)" }
    catch { $script:failed += $name; "FAIL $name`n$($_.Exception.Message)`n$($_.InvocationInfo.PositionMessage)" }
}

function Skip([string]$name, [string]$why) { if ($name -like $Only) { $script:skipped += $name; "SKIP $name - $why" } }

function Decode($stream) { $bytes = $stream.ToArray(); try { $utf8.GetString($bytes) } catch { '<not UTF-8> ' + $oem.GetString($bytes) } }

# Runs a program and returns its exit code and both outputs, decoded strictly as UTF-8.
function Run([string]$program, [string[]]$arguments) {
    $info = New-Object Diagnostics.ProcessStartInfo $program
    $info.Arguments = ($arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $info.UseShellExecute = $false; $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true
    $info.EnvironmentVariables['PFB_LANG'] = 'en'
    $info.EnvironmentVariables['LOCALAPPDATA'] = Join-Path $testRoot 'local'
    $process = [Diagnostics.Process]::Start($info)
    $output = New-Object IO.MemoryStream; $errors = New-Object IO.MemoryStream
    $copying = $process.StandardError.BaseStream.CopyToAsync($errors)
    $process.StandardOutput.BaseStream.CopyTo($output)
    $copying.Wait()
    if (!$process.WaitForExit(300000)) { $process.Kill(); throw "Timed out: $arguments" }
    New-Object PSObject -Property @{ Code = $process.ExitCode; Bytes = $output.ToArray(); Out = (Decode $output); Err = (Decode $errors) }
}

# Not named Cli: that is a built-in alias of Clear-Item, and aliases win over functions.
function Pfb([int]$expected, [string[]]$arguments) {
    $result = Run $cli $arguments
    if ($result.Code -ne $expected) { throw "Exit code $($result.Code) instead of ${expected}: $($arguments -join ' ')`n$($result.Out)$($result.Err)" }
    $result
}

function PfbJson([string[]]$arguments) { (Run $cli ($arguments + '--json')).Out | ConvertFrom-Json }
function HashOf([string]$file) { (Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant() }

# Every folder and file with its hash, except the tool's own folders.
function Tree([string]$folder) {
    (Get-ChildItem -LiteralPath $folder -Recurse -Force |
        Where-Object { $_.FullName -notlike '*\.WinmmProxyMaker*' -and $_.FullName -notlike '*\WinmmProxyMaker-backups*' } | Sort-Object FullName |
        ForEach-Object { $_.FullName.Substring($folder.Length) + $(if (!$_.PSIsContainer) { '|' + (HashOf $_.FullName) }) }) -join "`n"
}

function AssertTree([string]$folder, [string]$expected, [string]$message) {
    $actual = Tree $folder
    if ($actual -ne $expected) { throw "$message`nexpected:`n$expected`nactual:`n$actual" }
}

function NewFolder([string]$path) { New-Item -ItemType Directory -Force -Path $path | Out-Null; $path }
function WriteText([string]$path, [string]$text) { [IO.File]::WriteAllText($path, $text, $utf8) }
function LoadXml([string]$path) { $xml = New-Object Xml.XmlDocument; $xml.Load($path); $xml }
function Marker([string]$root) { Join-Path $root '.WinmmProxyMaker\install.xml' }
function Exe([string]$root) { Join-Path $root 'game.exe' }
function Patch([string]$root) { Join-Path $root 'DLL\winmm.dll' }

# A game with an earlier winmm.dll, a font configuration and the patch in a subfolder.
function NewGame([string]$name) {
    $root = NewFolder (Join-Path $testRoot $name)
    Copy-Item -LiteralPath (Join-Path $fixtures 'fixture.exe') -Destination (Exe $root)
    NewFolder (Join-Path $root 'DLL') | Out-Null
    Copy-Item -LiteralPath (Join-Path $fixtures 'patch.dll') -Destination (Patch $root)
    WriteText (Join-Path $root 'winmm.dll') 'the original winmm'
    WriteText (Join-Path $root 'FontHook.ini') "[FontHook]`r`nFontNameW=Before`r`nPickerShowOnStartup=1`r`n"
    $root
}

function Hold([int]$milliseconds, [string]$program, [string]$file) {
    $ready = Join-Path $testRoot ('ready-' + [Guid]::NewGuid().ToString('N'))
    $arguments = "$milliseconds `"$ready`"" + $(if ($file) { " `"$file`"" })
    $process = Start-Process -FilePath $program -ArgumentList $arguments -PassThru -WindowStyle Hidden
    $script:started += $process
    for ($i = 0; $i -lt 400 -and !(Test-Path $ready); $i++) { Start-Sleep -Milliseconds 50 }
    Assert (Test-Path $ready) 'The holding process did not start'
    $process
}

function Stop-Hold($process) { if (!$process.HasExited) { $process.Kill() }; $process.WaitForExit() }

try {
    NewFolder $fixtures | Out-Null; NewFolder $tool | Out-Null
    foreach ($name in 'PatchFontBridge.exe', 'PatchFontBridge.Cli.exe') {
        Copy-Item -LiteralPath (Join-Path $repoRoot $name), (Join-Path $repoRoot "$name.config") -Destination $tool
    }
    $common = Join-Path $testRoot 'common'
    Copy-Fixtures $env:PFB_TEST_FIXTURES $common
    Copy-Item -LiteralPath (Join-Path $common 'x86\fixture.exe'), (Join-Path $common 'x86\patch.dll') -Destination $fixtures
    Copy-Item -LiteralPath (Join-Path $common 'x64\patch.dll') -Destination (Join-Path $fixtures 'patch64.dll')
    Copy-Item -Path (Join-Path $PSScriptRoot '*.cpp') -Destination $fixtures
    if (!$env:PFB_VSDEVCMD) {
        $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
        $visualStudio = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        $env:PFB_VSDEVCMD = Join-Path "$visualStudio".Trim() 'Common7\Tools\VsDevCmd.bat'
    }
    [IO.File]::WriteAllText((Join-Path $fixtures 'build.cmd'), @'
@echo off
call "%PFB_VSDEVCMD%" -arch=x86 -host_arch=x64 >nul 2>&1 || exit /b 1
cl /nologo /LD /O2 /MT marked.cpp /Fe:neighbour.dll || exit /b 1
cl /nologo /LD /O2 /MT /DFONT_HOOK marked.cpp /Fe:fonthook.dll || exit /b 1
cl /nologo /O2 /MT hold.cpp || exit /b 1
cl /nologo /O2 /MT game.cpp /link version.lib winhttp.lib neighbour.lib dsound.lib delayimp.lib /DELAYLOAD:dsound.dll || exit /b 1
'@, [Text.Encoding]::ASCII)
    $build = Invoke-Program $env:COMSPEC @('/d', '/c', '.\build.cmd') 900 $fixtures
    if ($build.TimedOut -or $build.ExitCode -ne 0) { throw "Fixture compilation failed`n$($build.Output)" }
    # Loaded from memory so the test folder can be deleted afterwards.
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($cli))
    $core = $assembly.GetType('WinmmProxyMaker.Core')
    $integration = $assembly.GetType('WinmmProxyMaker.Integration')

    Test 'cli: help, version and exit codes' {
        Assert ((Pfb 0 @()).Out -match 'analyze <game.exe>') 'No help without arguments'
        Assert ((Pfb 0 @('help')).Out -match 'Exit codes') 'help'
        Assert ((Pfb 0 @('version')).Out -match '^PatchFontBridge \d') 'version'
        $wrong = @('nonsense'), @('status'), @('analyze', 'a', 'b', 'c'), @('status', 'a', '--force'), @('list', '--nonsense'), @('list', '--lang', 'fr'),
            @('install', 'a', '--placement', 'moon'), @('install', 'a', '--host'), @('build', 'a', 'b')
        foreach ($arguments in $wrong) { Pfb 2 $arguments }
        Pfb 1 @('status', (Join-Path $testRoot 'missing.exe'))
        Pfb 1 @('analyze', (Join-Path $fixtures 'patch.dll'))
        $chinese = (Pfb 0 @('help', '--lang', 'zh')).Out
        Assert ($chinese.Contains('還原') -and !$chinese.Contains([string][char]0xfffd)) 'Redirected Chinese output is not UTF-8'
    }

    Test 'analysis: hosts, skipped hosts and foreign DLLs' {
        $root = NewFolder (Join-Path $testRoot 'analysis 漢字')
        Copy-Item (Join-Path $fixtures 'game.exe'), (Join-Path $fixtures 'neighbour.dll') $root
        $raw = Pfb 0 @('analyze', (Exe $root), '--json')
        Assert (!($raw.Bytes | Where-Object { $_ -gt 126 })) 'JSON is not plain ASCII'
        $a = $raw.Out | ConvertFrom-Json
        Assert ($a.game -eq (Exe $root)) 'The path did not survive JSON'
        Assert ($a.candidates[0].name -eq 'version.dll') 'version.dll is not first'
        Assert (@(@($a.candidates) + @($a.skipped) | Where-Object { $_.name -eq 'winhttp.dll' }).Count -eq 1) 'winhttp.dll is neither offered nor explained'
        Copy-Item (Join-Path $fixtures 'neighbour.dll') (Join-Path $root 'version.dll')
        $last = @((PfbJson @('analyze', (Exe $root))).candidates)[-1]
        Assert ($last.name -eq 'version.dll' -and $last.foreign -and $last.evidence -match 'no longer load') 'A foreign host is not last'
        WriteText (Join-Path $root 'neighbour.dll') 'not a DLL'
        $a = PfbJson @('analyze', (Exe $root))
        Assert (@($a.skipped | Where-Object { $_.name -eq 'neighbour.dll' -and $_.reason }).Count -eq 1) 'The broken neighbour is not reported'
        Assert (@($a.candidates).Count -ge 1) 'The broken neighbour stopped the analysis'
    }

    if ($assembly.GetType('WinmmProxyMaker.Pe').GetMethod('DelayImports')) {
        Test 'analysis: delay-loaded hosts' {
            $a = PfbJson @('analyze', (Join-Path $fixtures 'game.exe'))
            $sound = @($a.candidates | Where-Object { $_.name -eq 'dsound.dll' })
            Assert ($sound.Count -eq 1 -and $sound[0].delayed) 'dsound.dll is not offered as delay-loaded'
            Assert (!@($a.candidates)[0].delayed) 'A delay-loaded host is ranked first'
        }
    } else { Skip 'analysis: delay-loaded hosts' 'Pe.DelayImports is not in this build' }

    Test 'analysis: a game of more than 2 GB' {
        $root = NewGame 'large'; $exe = Exe $root
        & "$env:SystemRoot\System32\fsutil.exe" sparse setflag $exe | Out-Null
        $file = [IO.File]::OpenWrite($exe); $file.SetLength(2200MB); $file.Dispose()
        $a = PfbJson @('analyze', $exe)
        Assert (@($a.candidates | ForEach-Object { $_.name }) -contains 'version.dll') "version.dll was not found: $a"
        Remove-Item -LiteralPath $exe
    }

    Test 'analysis: an unusable system DLL is explained' {
        $why = $core.GetMethod('WhyNot', $static)
        $system = Join-Path $env:WINDIR $(if ([Environment]::Is64BitOperatingSystem) { 'SysWOW64' } else { 'System32' })
        $ask = { param($name, $file, [string[]]$apis) $why.Invoke($null, [object[]]@([string]$name, [string]$file, [uint16]0x14c, $apis)) }
        foreach ($name in 'kernel32.dll', 'crypt32.dll') { Assert ((& $ask $name "$system\$name" @()) -match 'KnownDLLs') "KnownDLL accepted: $name" }
        Assert (& $ask 'version.dll' "$system\missing.dll" @()) 'Missing system DLL accepted'
        Assert (& $ask 'version.dll' (Join-Path $fixtures 'game.exe') @()) 'File without exports accepted'
        Assert ((& $ask 'version.dll' "$system\version.dll" @('NoSuchApi')) -match 'NoSuchApi') 'Missing API not named'
        Assert (!(& $ask 'version.dll' "$system\version.dll" @('VerQueryValueW'))) 'version.dll refused'
    }

    Test 'SimpleFontHook is recognized by content' {
        $check = { param($file) $core.GetMethod('IsFontHook', $static).Invoke($null, [object[]]@([string]$file)) }
        foreach ($arch in 'x32', 'x64') {
            $other = Join-Path $testRoot "sfh-$arch.dll"
            [IO.File]::WriteAllBytes($other, [byte[]]([IO.File]::ReadAllBytes((Join-Path $repoRoot "SimpleFontHook\$arch\winmm.dll")) + [byte]0))
            Assert (& $check $other) "Another build of $arch is not recognized"
        }
        Assert (& $check (Join-Path $fixtures 'fonthook.dll')) 'Unpacked build not recognized'
        foreach ($patch in 'patch.dll', 'neighbour.dll') { Assert (!(& $check (Join-Path $fixtures $patch))) "$patch taken for SimpleFontHook" }
        Assert (!(& $check "$env:WINDIR\System32\winmm.dll")) 'The system winmm.dll taken for SimpleFontHook'
    }

    Test 'patch search' {
        $root = NewFolder (Join-Path $testRoot 'search'); $exe = Exe $root
        Copy-Item (Join-Path $fixtures 'fixture.exe') $exe
        Assert ((Pfb 1 @('install', $exe)).Err -match 'No patch') 'Installed without a patch'
        foreach ($folder in 'cn patch\by someone', 'data', 'x64', '.WinmmProxyMaker\backups', 'a\b\c\d') { NewFolder (Join-Path $root $folder) }
        Copy-Item (Join-Path $repoRoot 'SimpleFontHook\x32\winmm.dll') (Join-Path $root 'winmm.dll')
        Copy-Item (Join-Path $fixtures 'patch.dll') (Join-Path $root 'cn patch\by someone\winmm.dll')
        Copy-Item (Join-Path $fixtures 'patch.dll') (Join-Path $root 'data\winmm.dll.bak')
        Copy-Item (Join-Path $fixtures 'patch64.dll') (Join-Path $root 'x64\winmm.dll')
        Copy-Item (Join-Path $fixtures 'neighbour.dll') (Join-Path $root '.WinmmProxyMaker\backups\winmm.dll')
        Copy-Item (Join-Path $fixtures 'neighbour.dll') (Join-Path $root 'a\b\c\d\winmm.dll')
        $found = @((PfbJson @('analyze', $exe)).patches)
        Assert ($found.Count -eq 1 -and $found[0].path -eq (Join-Path $root 'cn patch\by someone\winmm.dll')) "Unexpected patches: $(@($found | ForEach-Object { $_.path }) -join ', ')"
        Assert ($found[0].evidence -match 'patch folder' -and $found[0].evidence -match 'winmm\.dll\.bak') 'Evidence is incomplete'
        Copy-Item (Join-Path $fixtures 'neighbour.dll') (Join-Path $root 'data\winmm.dll')
        $several = Pfb 1 @('install', $exe)
        Assert ($several.Err -match 'by someone' -and $several.Err -match 'data\\winmm.dll') 'The candidates are not listed'
    }

    Test 'one-step install, load check, logs and restore' {
        $root = NewGame 'install'; $exe = Exe $root; $before = Tree $root
        Assert ((Pfb 0 @('install', $exe, '--placement', 'translation', '--dry-run')).Out -match 'version\.dll') 'Dry run shows no plan'
        AssertTree $root $before 'Dry run changed the game'
        Assert (!(Test-Path (Join-Path $root '.WinmmProxyMaker'))) 'Dry run wrote to the game'
        WriteText (Join-Path $root ('winmm.dll.wpm-' + 'a' * 32)) 'left by a crash'
        Pfb 0 @('install', $exe, '--placement', 'translation')
        Assert (!(Get-ChildItem $root -Recurse -Filter '*.wpm-*')) 'Temporary files left'
        Assert (!(Test-Path (Join-Path $root '.WinmmProxyMaker\builds'))) 'The staging package was not removed'
        $s = PfbJson @('status', $exe)
        Assert ($s.installed -and !$s.loaded -and $s.host -eq 'version.dll' -and $s.placement -eq 'translation' -and !$s.modified -and !$s.hostOutdated) "Unexpected status: $s"
        Assert (@(PfbJson @('list') | ForEach-Object { $_ } | Where-Object { $_.game -eq $exe -and $_.installed }).Count -eq 1) 'The game is not in the list'
        $run = Run $exe @('--expect-font')
        Assert ($run.Code -eq 0) "The game failed with $($run.Code)"
        Pfb 0 @('status', $exe)
        Assert (Get-ChildItem $root -Recurse -Filter '*.proxy.log') 'No proxy log to test with'
        Pfb 0 @('restore', $exe)
        AssertTree $root $before 'Restore left differences'
        Pfb 1 @('restore', $exe)
        AssertTree $root $before 'The second restore changed something'
    }

    Test 'logs that existed before are kept' {
        $root = NewGame 'logs'; WriteText (Join-Path $root 'FontHook.trace.log') 'mine'; $before = Tree $root
        Pfb 0 @('install', (Exe $root))
        Pfb 0 @('restore', (Exe $root))
        AssertTree $root $before 'The old log is gone'
    }

    Test 'a running program is named' {
        $root = NewGame 'running'; Copy-Item (Join-Path $fixtures 'hold.exe') (Join-Path $root 'launcher.exe')
        $process = Hold 120000 (Join-Path $root 'launcher.exe')
        try { Assert ((Pfb 1 @('install', (Exe $root))).Err -match "launcher\.exe \(PID $($process.Id)\)") 'The program is not named' }
        finally { Stop-Hold $process }
        Pfb 0 @('install', (Exe $root))
    }

    Test 'processes that start and exit during the process check' {
        $root = NewFolder (Join-Path $testRoot 'churn'); $elsewhere = NewFolder (Join-Path $testRoot 'churn elsewhere')
        # Only processes named like a file in the game folder are opened, so both folders have the same program.
        foreach ($folder in $root, $elsewhere) { Copy-Item (Join-Path $fixtures 'hold.exe') (Exe $folder) }
        $ensure = $assembly.GetType('WinmmProxyMaker.ProcessCheck').GetMethod('EnsureStopped')
        $check = { try { [void]$ensure.Invoke($null, [object[]]@([string](Exe $root))); '' } catch { "$($_.Exception.GetBaseException())" } }
        $churn = {
            param($folder, $loops)
            1..$loops | ForEach-Object { Start-Process $env:COMSPEC '/d /c for /L %i in (0,0,1) do @.\game.exe' -WorkingDirectory $folder -WindowStyle Hidden -PassThru }
        }
        $repeat = {
            $watch = [Diagnostics.Stopwatch]::StartNew()
            for ($i = 0; $i -lt 100 -or $watch.Elapsed.TotalSeconds -lt 10; $i++) { & $check }
        }
        $script:started += @(& $churn $elsewhere 4)
        $unexpected = @(& $repeat | Where-Object { $_ })
        Assert (!$unexpected) "$($unexpected.Count) checks failed although nothing in the game folder ran: $($unexpected | Select-Object -First 1)"
        $loop = & $churn $root 1; $script:started += $loop
        $results = @(& $repeat | Where-Object { $_ })
        $unexpected = @($results | Where-Object { $_ -notmatch 'InvalidOperationException.*game\.exe \(PID \d+\)' })
        Assert (!$unexpected) "The check failed instead of naming the program: $($unexpected | Select-Object -First 1)"
        Assert $results 'The program in the game folder was never noticed'
        $script:started | ForEach-Object { Stop-Hold $_ }
        for ($i = 0; $i -lt 50 -and (& $check); $i++) { Start-Sleep -Milliseconds 100 }
        Assert (!(& $check)) 'The check still reports a program that has exited'
    }

    Test 'a short lock is waited for, a long one is reported and can be retried' {
        $root = NewGame 'locks'; $exe = Exe $root; $before = Tree $root; $program = Join-Path $fixtures 'hold.exe'
        # Locking the patch makes the very last step of an installation fail, after everything else was written.
        $process = Hold 300000 $program (Patch $root)
        try { Assert ((Pfb 1 @('install', $exe)).Err.Contains((Patch $root))) 'The locked file is not named' } finally { Stop-Hold $process }
        AssertTree $root $before 'A failed installation left changes'
        Assert (!(Test-Path (Marker $root))) 'A failed installation left a record'
        $process = Hold 3000 $program (Join-Path $root 'winmm.dll')
        Pfb 0 @('install', $exe)
        $process = Hold 300000 $program (Join-Path $root 'version.dll')
        try { Assert ((Pfb 1 @('restore', $exe)).Err.Contains((Join-Path $root 'version.dll'))) 'The locked file is not named' } finally { Stop-Hold $process }
        Pfb 0 @('restore', $exe)
        AssertTree $root $before 'Restore after a lock left differences'
    }

    Test 'files changed by another tool: refused, then backed up with --force' {
        $root = NewGame 'modified'; $exe = Exe $root; $before = Tree $root
        Pfb 0 @('install', $exe, '--placement', 'translation')
        WriteText (Join-Path $root 'winmm.dll') 'another tool'
        WriteText (Patch $root) 'a newer patch'
        Remove-Item (Join-Path $root 'version.dll')
        Add-Content -LiteralPath (Join-Path $root 'FontHook.ini') -Value 'FontCharSpacing=2'
        $changed = Tree $root
        $refused = (Pfb 1 @('restore', $exe)).Err
        Assert ($refused.Contains((Join-Path $root 'winmm.dll')) -and $refused.Contains((Patch $root))) 'Not all changed files are listed'
        Pfb 1 @('install', $exe)
        AssertTree $root $changed 'A refused restore changed files'
        Assert (@((PfbJson @('status', $exe)).modified).Count -eq 2) 'status does not list the changed files'
        Pfb 0 @('restore', $exe, '--force')
        AssertTree $root $before 'Forced restore left differences'
        $backups = Join-Path $root '.WinmmProxyMaker\backups'
        $saved = @(Get-ChildItem $backups -Recurse | Where-Object { !$_.PSIsContainer -and $_.FullName -match '\\modified-' } | ForEach-Object { [IO.File]::ReadAllText($_.FullName) } | Sort-Object)
        Assert (($saved -join '|') -eq 'a newer patch|another tool') 'The changed files were not backed up'
        Assert (Get-ChildItem $backups -Recurse -Filter 'user-font-settings-*.ini') 'The font settings were not backed up'
    }

    Test 'a lost backup is taken from another copy or named' {
        $root = NewGame 'lost'; $exe = Exe $root
        Pfb 0 @('install', $exe, '--original', 'delete')
        Get-ChildItem (Join-Path $root '.WinmmProxyMaker\backups') -Recurse -Filter '*.bin' | Remove-Item
        $lost = @((PfbJson @('status', $exe)).lost | Sort-Object) -join '|'
        Assert ($lost -eq ((Join-Path $root 'FontHook.ini') + '|' + (Join-Path $root 'winmm.dll'))) "The status names other lost originals: $lost"
        $refused = (Pfb 1 @('restore', $exe)).Err
        Assert ($refused.Contains((Join-Path $root 'winmm.dll')) -and !$refused.Contains((Patch $root))) 'The lost originals are not named correctly'
        Pfb 0 @('restore', $exe, '--force')
        Assert ((HashOf (Patch $root)) -eq (HashOf (Join-Path $fixtures 'patch.dll'))) 'The patch was not recovered from its installed copy'
        Assert (!(Test-Path (Join-Path $root 'version.dll'))) 'The proxy is still there'
    }

    Test 'interruption at every step of installing and restoring' {
        $root = NewGame 'crash'; $exe = Exe $root; $marker = Marker $root; $before = Tree $root
        $old = Join-Path $testRoot 'crash-before'; $new = Join-Path $testRoot 'crash-after'
        Copy-Item -LiteralPath $root -Destination $old -Recurse
        Pfb 0 @('install', $exe, '--placement', 'translation')
        Copy-Item -LiteralPath $root -Destination $new -Recurse
        $files = @((LoadXml $marker).Installation.File)
        # Rebuilds the state in which only the first $count files have gone from $from to $to.
        $between = {
            param($from, $to, $count, $state)
            Get-ChildItem -LiteralPath $root -Force | Remove-Item -Recurse -Force
            Get-ChildItem -LiteralPath $from -Force | Where-Object { $_.Name -ne '.WinmmProxyMaker' } | Copy-Item -Destination $root -Recurse -Force
            Copy-Item -LiteralPath (Join-Path $new '.WinmmProxyMaker') -Destination $root -Recurse -Force
            foreach ($f in $files | Select-Object -First $count) {
                $source = Join-Path $to $f.Target.Substring($root.Length + 1)
                if (Test-Path -LiteralPath $source) { NewFolder (Split-Path $f.Target); Copy-Item -LiteralPath $source -Destination $f.Target -Force }
                elseif (Test-Path -LiteralPath $f.Target) { Remove-Item -LiteralPath $f.Target }
            }
            $xml = LoadXml $marker; $xml.Installation.State = $state; $xml.Save($marker)
        }
        Assert ($files.Count -ge 5) 'Too few files to interrupt'
        for ($i = 0; $i -le $files.Count; $i++) {
            & $between $old $new $i 'pending'
            Assert ((PfbJson @('status', $exe)).pending) 'The interruption is not reported'
            Pfb 0 @('restore', $exe)
            AssertTree $root $before "Restore after step $i of an installation"
            & $between $new $old $i 'complete'
            Pfb 0 @('restore', $exe)
            AssertTree $root $before "Restore after step $i of a restore"
        }
        & $between $old $new 3 'pending'
        Pfb 0 @('install', $exe)
        Assert (!(PfbJson @('status', $exe)).pending) 'Installing over an interrupted installation failed'
        Pfb 0 @('restore', $exe)
        AssertTree $root $before 'Restore after recovering by installing'
        & $between $old $new 3 'pending'
        WriteText $marker '<Installation'
        Assert ((Pfb 1 @('restore', $exe)).Err -match 'damaged') 'A damaged record is not explained'
        Pfb 1 @('status', $exe)
    }

    Test 'paths cannot leave the game folder' {
        $root = NewGame 'paths'; $exe = Exe $root; $outside = NewFolder (Join-Path $testRoot 'outside')
        WriteText (Join-Path $outside 'version.dll') 'precious'
        & $env:COMSPEC /d /c mklink /J (Join-Path $root 'link') $outside
        $link = Join-Path $root 'link\winmm.dll'
        Copy-Item (Join-Path $fixtures 'patch.dll') $link; $precious = Tree $outside
        Pfb 1 @('install', $exe, $link, '--placement', 'patch')
        AssertTree $outside $precious 'An installation wrote through a junction'
        Pfb 0 @('install', $exe, (Patch $root))
        $marker = Marker $root; $good = [IO.File]::ReadAllText($marker); $installed = Tree $root
        foreach ($target in "$root\link\version.dll", "$root\..\outside\version.dll", "$outside\version.dll", "$root\link.\version.dll", "$root\LINK\version.dll.",
                "$root\version.dll:stream", "\\?\$outside\version.dll", 'version.dll', "$($root)x\version.dll") {
            $xml = LoadXml $marker
            $entry = @($xml.Installation.File | Where-Object { $_.Target -eq "$root\version.dll" })[0]
            $entry.SetAttribute('Target', $target); $entry.SetAttribute('InstalledHash', (HashOf (Join-Path $outside 'version.dll')))
            $xml.Save($marker)
            Pfb 1 @('restore', $exe, '--force')
            Assert ((Tree $outside) -eq $precious) "Restore reached $target"
            WriteText $marker $good
        }
        AssertTree $root $installed 'A refused record changed files'
        Pfb 0 @('restore', $exe)
        [IO.Directory]::Delete((Join-Path $root 'link'))
    }

    Test 'a moved game folder, read-only originals and an outdated host' {
        $root = NewGame 'moving'; $before = Tree $root
        Set-ItemProperty (Join-Path $root 'winmm.dll') IsReadOnly $true
        Pfb 0 @('install', (Exe $root))
        $moved = Join-Path $testRoot 'moved here'; Move-Item $root $moved
        $marker = Marker $moved; $xml = LoadXml $marker; $xml.Installation.SetAttribute('SystemHash', '0' * 64); $xml.Save($marker)
        Assert ((PfbJson @('status', (Exe $moved))).hostOutdated) 'The outdated host is not reported'
        Pfb 0 @('restore', (Exe $moved))
        AssertTree $moved $before 'Restore after moving left differences'
        Assert ((Get-Item (Join-Path $moved 'winmm.dll')).IsReadOnly) 'The read-only attribute is lost'
        Set-ItemProperty (Join-Path $moved 'winmm.dll') IsReadOnly $false
    }

    Test 'updating keeps settings, and a failed update keeps the installation' {
        $root = NewGame 'update'; $exe = Exe $root; $before = Tree $root; $ini = Join-Path $root 'FontHook.ini'
        Pfb 0 @('install', $exe, '--placement', 'dll')
        Add-Content -LiteralPath $ini -Value 'FontCharSpacing=7'
        $installed = Tree $root; $record = HashOf (Marker $root)
        Pfb 1 @('install', $exe, (Join-Path $root 'no such patch.dll'))
        AssertTree $root $installed 'The failed update changed the installation'
        Assert ((HashOf (Marker $root)) -eq $record) 'The failed update changed the record'
        Pfb 0 @('install', $exe)
        Assert ((PfbJson @('status', $exe)).placement -eq 'dll') 'The update changed the placement'
        Assert ([IO.File]::ReadAllText($ini).Contains('FontCharSpacing=7')) 'The update lost the font settings'
        Pfb 0 @('restore', $exe)
        AssertTree $root $before 'Restore after an update left differences'
    }

    Test 'the 1.4 commands still work' {
        $root = NewGame 'old syntax'; $before = Tree $root; $out = Join-Path $testRoot 'packages'
        Pfb 0 @('build', (Exe $root), (Patch $root), 'version.dll', $out, '--early', '--placement', 'patch', '--original', 'bak')
        $package = @(Get-ChildItem $out)[0].FullName
        Pfb 0 @('install', $package)
        Assert (Test-Path $package) 'A package outside the game was deleted'
        Assert (Test-Path ((Patch $root) + '.bak')) 'No .bak'
        Pfb 0 @('restore', (Marker $root))
        AssertTree $root $before 'Restore left differences'
    }

    Test 'records from before 1.2' {
        foreach ($format in '', '2') {
            $root = NewGame "legacy$format"; $exe = Exe $root; $before = Tree $root
            $backup = NewFolder (Join-Path $root 'WinmmProxyMaker-backups\20240101-000000-abcdef01')
            $original = HashOf (Join-Path $root 'winmm.dll')
            Copy-Item (Join-Path $root 'winmm.dll') (Join-Path $backup $(if ($format) { '0.bin' } else { 'winmm.dll' }))
            WriteText (Join-Path $root 'winmm.dll') 'installed font'; WriteText (Join-Path $root 'version.dll') 'installed proxy'
            $font = HashOf (Join-Path $root 'winmm.dll'); $proxy = HashOf (Join-Path $root 'version.dll')
            $record = if ($format) {
                "<Installation Format='2' Game='$exe' SourcePatch='$(Patch $root)' Backup='$backup' State='complete' Version='1.1'>" +
                "<File Target='$root\winmm.dll' BackupFile='0.bin' Existed='true' Retired='false' InstalledHash='$font' OriginalHash='$original'/>" +
                "<File Target='$root\version.dll' BackupFile='1.bin' Existed='false' Retired='false' InstalledHash='$proxy'/></Installation>"
            } else {
                "<Installation Game='$exe' Backup='$backup' State='complete'><File Name='winmm.dll' InstalledHash='$font' Existed='true' OriginalHash='$original'/>" +
                "<File Name='version.dll' InstalledHash='$proxy' Existed='false'/></Installation>"
            }
            $marker = Join-Path $root 'WinmmProxyMaker-install.xml'
            WriteText $marker $record
            Assert ((PfbJson @('status', $exe)).reason -match 'older') 'An old installation is not explained'
            Pfb 0 @('install', $exe, (Patch $root))
            Assert (!(Test-Path $marker) -and (Test-Path (Marker $root))) 'The old record was not replaced'
            Pfb 0 @('restore', $exe)
            AssertTree $root $before 'Restore after updating left differences'
        }
    }

    $number = 0
    foreach ($program in $LegacyCli) {
        $number++
        Test "update from release $number" {
            $copy = NewFolder (Join-Path $testRoot "legacy-tool-$number")
            Copy-Item -Path "$program*" -Destination $copy
            $legacy = Join-Path $copy (Split-Path $program -Leaf)
            $root = NewGame "from release $number"; $exe = Exe $root; $before = Tree $root; $out = Join-Path $testRoot "legacy-packages-$number"
            $placement = 'translation'
            $r = Run $legacy @('build', $exe, (Patch $root), 'version.dll', $out, '--placement', $placement)
            if ($r.Code -ne 0 -and "$($r.Out)$($r.Err)".Contains('root')) { # 1.2 knows only root and dll
                $placement = 'dll'
                $r = Run $legacy @('build', $exe, (Patch $root), 'version.dll', $out, '--placement', $placement)
            }
            Assert ($r.Code -eq 0) "The old version did not build: $($r.Out)$($r.Err)"
            $r = Run $legacy @('install', @(Get-ChildItem $out)[0].FullName)
            Assert ($r.Code -eq 0) "The old version did not install: $($r.Out)$($r.Err)"
            $run = Run $exe @('--expect-font'); Assert ($run.Code -eq 0) "The old installation failed with $($run.Code)"
            $s = PfbJson @('status', $exe)
            Assert ($s.loaded -and $s.placement -eq $placement -and $s.host -eq 'version.dll') "The old installation is not understood: $($s.reason)"
            Pfb 0 @('install', $exe)
            $run = Run $exe @('--expect-font'); Assert ($run.Code -eq 0) "The updated installation failed with $($run.Code)"
            Assert ((PfbJson @('status', $exe)).loaded) 'The updated installation is not confirmed'
            Pfb 0 @('restore', $exe)
            AssertTree $root $before 'Restore left differences'
        }
    }
    if (!$LegacyCli) { Skip 'update from release' 'no -LegacyCli given' }

    if (([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        Test 'an administrator prepares the log for games started normally' {
            $root = NewGame 'elevated'; $exe = Exe $root; $before = Tree $root
            Pfb 0 @('install', $exe)
            $log = Join-Path $root 'version.dll.proxy.log'
            $rules = (Get-Acl -LiteralPath $log).GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])
            Assert ($rules | Where-Object { $_.IdentityReference.Value -eq 'S-1-5-32-545' -and !$_.IsInherited -and $_.FileSystemRights.HasFlag([Security.AccessControl.FileSystemRights]::Modify) }) 'Users may not write the log'
            $state = PfbJson @('status', $exe)
            Assert (!$state.loaded -and $state.reason -like 'Start the game once*') "The empty log counts as a result: $($state.reason)"
            Pfb 0 @('restore', $exe)
            Assert ((Tree $root) -eq $before) 'Restoring left something behind'
        }
    } else { Skip 'an administrator prepares the log for games started normally' 'needs an administrator' }

    Test 'load log' {
        $read = $integration.GetMethod('ReadLoadResult', $static)
        $judge = { param($log) $p = [object[]]@([string]$log, 'p.dll', $null); $ok = $read.Invoke($null, $p); "$ok|$($p[2])" }
        Assert ((& $judge "pid=1 host=version.dll payload=p.dll load_error=0 font_error=0`r`n") -like 'True*') '1.4 line refused'
        Assert ((& $judge "2026-01-01T00:00:00Z pid=1 host=version.dll mode=entry payload=p.dll load_error=0 font_error=0 more=1`r`n") -like 'True*') 'New line refused'
        Assert ((& $judge "pid=1 payload=p.dll load_error=0 font_error=0`r`npid=1 payload=p.dll load_error=126 font_error=0`r`n") -like 'False*126*') 'The last line does not count'
        Assert ((& $judge "pid=1 payload=p.dll load_error=0 font_error=5`r`n") -like 'False*SimpleFontHook*5*') 'Font error not explained'
        Assert ((& $judge "pid=1 payload=other.dll load_error=0 font_error=0`r`n") -like 'False*') 'Another payload accepted'
        Assert ((& $judge "pid=1 payload=p.dll load_error=0`r`n") -like 'False*') 'Incomplete line accepted'
        Assert ((& $judge "pid=1 payload=p.dll load_error=0 font_error=0`r`npid=1 fatal=export_not_found export=Foo error=127`r`n") -like 'False*export=Foo*') 'A crash after loading is not reported'
        foreach ($code in 127, 193, 1114, 4294967295) { Assert ((& $judge "pid=1 payload=p.dll load_error=$code font_error=0`r`n") -like "False*$code*") "Code $code" }
    }

    # What the menu in the game can save and a preset cannot name: weight 500, scale 1149, line spacing, an English FontNameA.
    $menuIni = (@('[FontHook]', 'EnableFontHook=1', 'EnableFaceNameReplace=1', 'FontNameW=微軟正黑體', 'FontNameA=Microsoft JhengHei', 'EnableFontWeight=1', 'FontWeight=500',
        'EnableFontCharSpacing=1', 'FontCharSpacing=40', 'EnableCharsetReplace=1', 'ForcedCharset=129', 'EnableFontHeightScale=1', 'FontHeightScale1000=1149',
        'EnableFontLineSpacing=1', 'FontLineSpacing=12', 'PickerHotkeyVK=119', 'PickerHotkeyModifiers=0', 'PickerShowOnStartup=0', 'PickerRequireGameWindow=1') -join "`r`n") + "`r`n"

    Test 'a preset reads and writes each font setting by itself' {
        $presetType = $assembly.GetType('WinmmProxyMaker.FontPreset'); $file = Join-Path $testRoot 'preset.ini'
        $read = { param([string]$ini) WriteText $file $ini; $presetType.GetMethod('FromIni').Invoke($null, [object[]]@([string]$file)) }
        $get = { param($preset, [string]$names) @($names -split ' ' | ForEach-Object { $presetType.GetField($_).GetValue($preset) }) -join ' ' }
        $set = { param($preset, [string]$name, $value) $presetType.GetField($name).SetValue($preset, $value) }
        $apply = { param($preset, [string]$ini) $utf8.GetString([byte[]]$presetType.GetMethod('Apply').Invoke($preset, [object[]]@(, $utf8.GetBytes($ini)))) }
        $changed = { param([string]$a, [string]$b) @(Compare-Object ($a -split "`r`n") ($b -split "`r`n") | Where-Object SideIndicator -eq '=>' | ForEach-Object InputObject | Sort-Object) -join ' ' }
        $all = 'OverrideFont Face Height Width Spacing Charset Bold Vk Modifiers'

        $p = & $read $menuIni
        Assert ((& $get $p $all) -ceq 'True 微軟正黑體 115 100 40 129 False 119 0') "The menu's settings were read as $(& $get $p $all)"
        Assert ((& $apply $p $menuIni) -ceq $menuIni) 'Writing back what was read changed the file'
        & $set $p 'Width' 90
        Assert ((& $changed $menuIni (& $apply $p $menuIni)) -ceq 'EnableFontWidthScale=1 FontWidthScale1000=900') 'One setting changed others'
        & $set $p 'Width' 100; & $set $p 'Bold' $true
        Assert ((& $changed $menuIni (& $apply $p $menuIni)) -ceq 'FontWeight=700') 'Bold was not written'

        $p = & $read $menuIni; & $set $p 'OverrideFont' $false
        $off = & $apply $p $menuIni
        Assert ($off -cnotmatch 'Enable\w+=1') 'Off left a replacement switched on'
        Assert ($off.Contains('FontNameW=微軟正黑體') -and $off.Contains('PickerHotkeyVK=119')) 'Off lost the font name or the hotkey'
        Assert ((& $get (& $read $off) 'OverrideFont Face Vk Modifiers') -ceq 'False 微軟正黑體 119 0') 'Off is not read as off'
        & $set $p 'OverrideFont' $true
        Assert ((& $get (& $read (& $apply $p $off)) $all) -ceq 'True 微軟正黑體 115 100 40 129 False 119 0') 'On again is not complete'

        # Into the file of another game. 0 is a character set of its own (ANSI); -1 means none.
        $p = & $read $menuIni
        foreach ($charset in 0, 1, 129, 255) {
            & $set $p 'Charset' $charset
            $other = & $apply $p ''
            Assert ($other.Contains("ForcedCharset=$charset`r`n") -and (& $get (& $read $other) 'Charset') -ceq "$charset") "Character set $charset did not reach another game"
        }
        & $set $p 'Charset' (-1)
        Assert ((& $get (& $read (& $apply $p $menuIni)) 'Charset') -ceq '-1') 'The character set was not switched off'

        # Only the size changes: the menu leaves the font switch off and its placeholder name in the file.
        $size = "[FontHook]`r`nEnableFontHook=1`r`nEnableFaceNameReplace=0`r`nFontNameW=galgame`r`nEnableFontHeightScale=1`r`nFontHeightScale1000=1200`r`nPickerHotkeyVK=121`r`nPickerHotkeyModifiers=3`r`nPickerShowOnStartup=0`r`nPickerRequireGameWindow=1`r`n"
        $p = & $read $size
        Assert ((& $get $p $all) -ceq 'True  120 100 0 -1 False 121 3') "Only a size was read as $(& $get $p $all)"
        Assert ((& $apply $p $size) -ceq $size) 'A size without a font did not survive'
        foreach ($case in @(
            @('EnableFontHook=0 EnableFaceNameReplace=1 FontNameW=Arial', 'False Arial 100 100 0 -1 False 45 0'),
            @('EnableFontHook=1 EnableFaceNameReplace=1 FontNameW=', 'False Microsoft_YaHei 100 100 0 -1 False 45 0'),
            @('EnableFontHook=1 FontNameW=Arial', 'False Arial 100 100 0 -1 False 45 0'),
            @('EnableFontHook=1 EnableFaceNameReplace=1 FontNameW=Arial EnableFontHeightScale=1 FontHeightScale1000=9000 EnableFontWidthScale=1 FontWidthScale1000=x EnableFontCharSpacing=1 FontCharSpacing=-99 EnableCharsetReplace=1 EnableFontWeight=1 FontWeight=900 PickerHotkeyVK=700 PickerHotkeyModifiers=5',
                'True Arial 200 100 -20 1 True 45 5'))) {
            $got = (& $get (& $read ("[FontHook]`r`n" + ($case[0] -replace ' ', "`r`n"))) $all) -replace 'Microsoft YaHei', 'Microsoft_YaHei'
            Assert ($got -ceq $case[1]) "$($case[0]) was read as $got"
        }

        # Only the settings that count are written; the rest of the file stays.
        $fields = $assembly.GetType('WinmmProxyMaker.FontFields')
        $only = { param([string]$names, [string]$name, $value) $new = [Activator]::CreateInstance($presetType, $true); if ($name) { & $set $new $name $value }
            $presetType.GetMethod('With').Invoke($new, [object[]]@([Enum]::Parse($fields, $names))) }
        $hook = "[FontHook]`r`nEnableFontHook=1`r`nFontNameW=Arial`r`n" # enough for some engines
        Assert ((& $changed $hook (& $apply (& $only 'None') $hook)) -ceq 'PickerRequireGameWindow=1 PickerShowOnStartup=0') 'A preset without settings changed some'
        Assert ((& $apply (& $only 'Hotkey') $menuIni) -ceq $menuIni.Replace('VK=119', 'VK=121').Replace('Modifiers=0', 'Modifiers=3')) 'The hotkey changed more than itself'
        Assert ((& $apply (& $only 'Height' 'Height' 150) $menuIni) -ceq $menuIni.Replace('1149', '1500')) 'The height changed more than itself'
        Assert ((& $apply (& $only 'Height' 'Height' 150) $off) -ceq $off) 'A height switched the replacement on'
        Assert ((& $get (& $read (& $apply (& $only 'Replace' 'OverrideFont' $true) $off)) 'OverrideFont Face Vk') -ceq 'True 微軟正黑體 119') 'Switching on lost the font of the file'
        $xml = $presetType.GetMethod('Xml').Invoke((& $only 'Height, Hotkey' 'Height' 150), $null)
        $fromXml = { $presetType.GetMethod('Read').Invoke($null, [object[]]@($xml)) }
        Assert ("$(& $get (& $fromXml) 'Fields')" -ceq 'Height, Hotkey') 'The fields are not kept in a package'
        $xml.Attribute('Fields').Remove()
        Assert ("$(& $get (& $fromXml) 'Fields')" -ceq 'All') 'Without a list of fields every setting has to count'
    }

    Test 'the last copy of the patch is kept' {
        $root = NewGame 'last copy'; $exe = Exe $root; $before = Tree $root; $outside = Join-Path $testRoot 'downloaded.dll'
        $kept = { @(Get-ChildItem (Join-Path $root '.WinmmProxyMaker\backups') -Recurse -Filter 'patch-*.dll') }
        Copy-Item -LiteralPath (Patch $root) -Destination $outside
        $hash = HashOf $outside
        Pfb 0 @('install', $exe, $outside)
        Pfb 0 @('restore', $exe)
        Assert ((& $kept).Count -eq 0) 'A copy was kept although the source is still there'
        Pfb 0 @('install', $exe, $outside)
        Remove-Item -LiteralPath $outside
        Pfb 0 @('restore', $exe)
        AssertTree $root $before 'Restore left differences'
        Assert ((& $kept).Count -eq 1 -and (HashOf (& $kept)[0].FullName) -eq $hash) 'The last copy of the patch was deleted'
        Pfb 0 @('install', $exe)
        Pfb 0 @('restore', $exe)
        Assert ((& $kept).Count -eq 1) 'A copy was kept although the original returned'
    }

    Test 'an update leaves FontHook.ini alone, and a preset changes only what it names' {
        $root = NewGame 'kept settings'; $exe = Exe $root; $ini = Join-Path $root 'FontHook.ini'; $preset = Join-Path $testRoot 'preset.xml'
        Pfb 0 @('install', $exe)
        [IO.File]::WriteAllText($ini, $menuIni, $utf8)
        Pfb 0 @('install', $exe)
        Assert ([IO.File]::ReadAllText($ini) -ceq $menuIni) 'An update without a preset changed the settings'
        WriteText $preset '<FontPreset OverrideFont="true" Face="微軟正黑體" Height="130" Width="100" Spacing="40" Charset="129" Bold="false" Vk="119" Modifiers="0"/>'
        Pfb 0 @('install', $exe, '--preset', $preset)
        Assert ([IO.File]::ReadAllText($ini) -ceq $menuIni.Replace('1149', '1300')) 'A preset changed more than it names'
        # Not touched since the installation, as recorded: the next update has to keep that as well.
        WriteText $preset '<FontPreset OverrideFont="false" Face="微軟正黑體" Height="130" Width="100" Spacing="40" Charset="129" Bold="false" Vk="119" Modifiers="0"/>'
        Pfb 0 @('install', $exe, '--preset', $preset)
        $off = [IO.File]::ReadAllText($ini)
        Assert ($off -cnotmatch 'Enable\w+=1' -and $off.Contains('FontWeight=500')) 'Switching the replacement off did not reach the file'
        Pfb 0 @('install', $exe)
        Assert ([IO.File]::ReadAllText($ini) -ceq $off) 'The update forgot that the replacement is off'
        Pfb 0 @('restore', $exe)
    }

    Test 'FontHook.ini encodings and odd files' {
        $presetType = $assembly.GetType('WinmmProxyMaker.FontPreset')
        $preset = [Activator]::CreateInstance($presetType, $true)
        $presetType.GetField('OverrideFont').SetValue($preset, $true); $presetType.GetField('Face').SetValue($preset, '微軟正黑體')
        # Byte arrays travel as Latin-1 strings here; PowerShell would unroll arrays.
        $configure = { param([string]$s) $latin.GetString([byte[]]$integration.GetMethod('Configure', $static).Invoke($null, [object[]]@(, $latin.GetBytes($s)))) }
        $apply = { param([string]$s) $latin.GetString([byte[]]$presetType.GetMethod('Apply').Invoke($preset, [object[]]@(, $latin.GetBytes($s)))) }
        $face = $latin.GetString($utf8.GetBytes('FontNameW=微軟正黑體'))
        $check = {
            param([string]$name, [string]$ini)
            $once = & $configure $ini; $applied = & $apply $ini
            Assert ((& $configure $once) -ceq $once) "$name is not stable"
            Assert ((& $apply $applied) -ceq $applied) "$name is not stable after a preset"
            Assert (($once -split "`r?`n") -ccontains 'PickerShowOnStartup=0') "$name has no PickerShowOnStartup"
            Assert (($applied -split "`r?`n") -ccontains $face) "$name has no font after a preset"
            $once
        }
        $text = "[FontHook]`r`nFontNameW=思源黑體`r`nPickerShowOnStartup=1`r`n"
        foreach ($wide in [Text.Encoding]::Unicode, [Text.Encoding]::BigEndianUnicode) {
            foreach ($mark in $latin.GetString($wide.GetPreamble()), '') {
                $result = & $check $wide.WebName ($mark + $latin.GetString($wide.GetBytes($text)))
                Assert ($utf8.GetString($latin.GetBytes($result)).Contains('FontNameW=思源黑體')) "$($wide.WebName) lost the font name"
            }
        }
        # GBK, Big5 and Shift-JIS bytes, some with 5B, 5C, 5D or 7C as the second byte. Like SimpleFontHook, the tool reads
        # such a file in the system code page. It has to become UTF-8 as a whole, or the names written into it are garbled.
        $system = [Text.Encoding]::GetEncoding(0)
        foreach ($hex in 'CEA2C8EDD1C5BADA', 'A55CB77EA5BF', '835C8366835B8E6E', '815B837C815D') {
            $raw = -join (0..($hex.Length / 2 - 1) | ForEach-Object { [char][Convert]::ToInt32($hex.Substring($_ * 2, 2), 16) })
            $ini = "; $raw`r`n[FontHook]`r`nFontNameW=$raw`r`nPickerShowOnStartup=1`r`n[$raw]`r`nother=$raw"
            $result = $utf8.GetString($latin.GetBytes((& $check $hex $ini))) -split "`r`n"
            foreach ($line in $system.GetString($latin.GetBytes($ini)) -split "`r`n") { Assert ($line -like 'PickerShowOnStartup*' -or $result -ccontains $line) "Text in the system code page changed: $hex, $line" }
        }
        $result = & $check 'duplicates' "[FontHook]`n`n  pickershowonstartup = 1`n;PickerShowOnStartup=1`n[Other]`nPickerShowOnStartup=1"
        Assert ($result -ceq "[FontHook]`n`nPickerShowOnStartup=0`n;PickerShowOnStartup=1`nPickerRequireGameWindow=1`n[Other]`nPickerShowOnStartup=0`n") "Duplicates: $result"
        foreach ($odd in '', '=', 'no section', '[FontHook', 'FontNameW', '[FontHook]', "a=b`r[FontHook]`rc=d", "`0`0`0") { & $check "'$odd'" $odd }
        $default = $latin.GetString([byte[]]$integration.GetMethod('Configure', $static).Invoke($null, [object[]]@($null)))
        Assert ($default.Contains('EnableFontHook=1')) 'No default configuration'
        $file = Join-Path $testRoot 'gbk.ini'
        [IO.File]::WriteAllBytes($file, $latin.GetBytes("[FontHook]`r`nFontNameW=" + [char]0xB7 + [char]0x73 + "`r`nPickerHotkeyVK=120"))
        $read = $presetType.GetMethod('FromIni').Invoke($null, [object[]]@([string]$file))
        Assert ($presetType.GetField('Vk').GetValue($read) -eq 120) 'The preset was not read'
        Assert ($presetType.GetField('Face').GetValue($read) -ceq $system.GetString([byte[]](0xB7, 0x73))) 'A font name in the system code page was not read'
        # Numbers as atoi reads them, and key names as they are written.
        WriteText $file "[FontHook]`r`nEnableFontHook=1 ; on`r`nEnableFontHeightScale=+1x`r`nFontHeightScale1000=1200%`r`nEnableFontWeight=yes`r`nFontWeight=700`r`nFontNameW=Arial`r`nenablefacenamereplace=1`r`nPickerHotkeyVK=99999999999"
        $read = $presetType.GetMethod('FromIni').Invoke($null, [object[]]@([string]$file))
        $values = @('OverrideFont', 'Face', 'Height', 'Bold', 'Vk' | ForEach-Object { $presetType.GetField($_).GetValue($read) }) -join '|'
        Assert ($values -ceq 'True||120|False|45') "Numbers with text behind them were read as $values"
    }

    Test 'preferences fall back to the user profile' {
        $portable = Join-Path $tool '.WinmmProxyMaker'
        if (Test-Path $portable) { Remove-Item $portable -Recurse -Force }
        WriteText $portable 'a file here makes the folder unusable'
        try {
            $root = NewGame 'preferences'
            Pfb 0 @('install', (Exe $root))
            Assert (Test-Path (Join-Path $testRoot 'local\PatchFontBridge\preferences.xml')) 'No fallback file'
            Assert ((Pfb 0 @('list')).Out.Contains((Exe $root))) 'The fallback is not read'
        } finally { Remove-Item $portable -Force }
    }
} catch { $script:failed += 'setup'; "FAIL setup`n$($_.Exception.Message)`n$($_.InvocationInfo.PositionMessage)" }
finally {
    foreach ($process in $script:started) { Stop-Hold $process }
    Restore-Console
    if ($KeepArtifacts) { "Artifacts retained: $testRoot" }
    else {
        # Junctions first, so nothing outside is followed.
        Get-ChildItem $testRoot -Recurse -Force | Where-Object { $_.PSIsContainer -and ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } | ForEach-Object { [IO.Directory]::Delete($_.FullName) }
        Remove-TestDirectory $testRoot
    }
}
"$($script:passed) passed, $($script:failed.Count) failed, $($script:skipped.Count) skipped"
if ($script:failed.Count) { exit 1 }

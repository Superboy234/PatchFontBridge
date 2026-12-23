<#
Drives the real PatchFontBridge.exe through reflection: game switching, races, every state, installing,
starting and restoring a fixture game, both languages, both themes and 96/144/192 DPI. All windows live on
a separate, invisible desktop, so nothing appears on the screen and no focus is taken.

  -OutputDirectory  Where the rendered pages go (default: PFB_TEST_RESULTS\gui, or the temporary work directory).
  -Screenshots      Also regenerate assets\screenshots.
  -FixtureDirectory Keeps the compiled fixtures there and reuses them, which saves most of the time of a rerun.
  -Only             Run a single group: session, form, install, states, looks, input, screenshots.
#>
param([string]$WorkDirectory=[IO.Path]::GetTempPath(),[string]$OutputDirectory,[string]$FixtureDirectory,[string]$Only='',[switch]$Screenshots,[switch]$KeepArtifacts)
$ErrorActionPreference='Stop'
$tool=Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$work=Join-Path ([IO.Path]::GetFullPath($WorkDirectory)) ('pfb-gui-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $work | Out-Null
if(!$OutputDirectory){$OutputDirectory=if($env:PFB_TEST_RESULTS){Join-Path $env:PFB_TEST_RESULTS 'gui'}else{Join-Path $work 'renders'}}
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
try {
    # Fixtures: a 64-bit and a 32-bit game, one without a usable entry, and three different patches.
    $vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $vs=(& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath).Trim()
    $devCmd=Join-Path $vs 'Common7\Tools\VsDevCmd.bat'
    $obj=if($FixtureDirectory){[IO.Path]::GetFullPath($FixtureDirectory)}else{Join-Path $work 'obj'}
    New-Item -ItemType Directory -Force -Path $obj | Out-Null
    Copy-Item (Join-Path $PSScriptRoot 'fixture-*.cpp') $obj
    foreach($arch in 'x64','x86') {
        if(Test-Path -LiteralPath (Join-Path $obj "patch-$arch-2.dll")){continue}
        $lines=@('@echo off','cd /d "%~dp0"',"call `"$devCmd`" -arch=$arch -host_arch=x64 >nul 2>nul",'if errorlevel 1 exit /b 1',
            "cl /nologo /O1 /MT fixture-game.cpp /Fe:game-$arch.exe /link /SUBSYSTEM:WINDOWS version.lib user32.lib || exit /b 1",
            "cl /nologo /LD /O1 /MT /DMARK=\`"first-$arch\`" fixture-patch.cpp /Fe:patch-$arch-1.dll || exit /b 1",
            "cl /nologo /LD /O1 /MT /DMARK=\`"second-$arch\`" fixture-patch.cpp /Fe:patch-$arch-2.dll || exit /b 1")
        if($arch -eq 'x64'){$lines+='cl /nologo /O1 /MT /DNO_HOST fixture-game.cpp /Fe:game-nohost.exe /link /SUBSYSTEM:WINDOWS kernel32.lib || exit /b 1'}
        $cmd=Join-Path $obj "build-$arch.cmd"
        [IO.File]::WriteAllText($cmd,($lines -join "`r`n"),[Text.Encoding]::Default)
        # Merged inside cmd: PowerShell 5.1 would treat the first stderr line as a terminating error.
        $output=& $env:COMSPEC /d /s /c "`"$cmd`" 2>&1"
        if($LASTEXITCODE -ne 0){$output;throw "Fixture compilation failed ($arch)"}
    }

    # The driver sits next to a copy of the tool, so preferences are written there and not in the repository.
    $bin=Join-Path $work 'bin';New-Item -ItemType Directory -Path $bin | Out-Null
    Copy-Item (Join-Path $tool 'PatchFontBridge.exe') $bin
    Copy-Item (Join-Path $tool 'src\app.config') (Join-Path $bin 'GuiDriver.exe.config')
    $csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $csc /nologo /codepage:65001 /target:exe /platform:x64 "/out:$bin\GuiDriver.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.Linq.dll (Join-Path $PSScriptRoot 'GuiDriver.cs')
    if($LASTEXITCODE -ne 0){throw 'Driver compilation failed'}

    $shots=if($Screenshots){Join-Path $tool 'assets\screenshots'}else{'-'}
    $group=if($Only){$Only}else{'all'}
    & (Join-Path $bin 'GuiDriver.exe') $obj (Join-Path $work 'games') $OutputDirectory $shots $group
    if($LASTEXITCODE -ne 0){throw "GUI checks failed (exit code $LASTEXITCODE)"}
} finally {
    if($KeepArtifacts){"Artifacts: $work"}
    elseif((Split-Path $work -Leaf).StartsWith('pfb-gui-')){
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
}

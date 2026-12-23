<#
.SYNOPSIS
Tests the bundled SimpleFontHook DLLs with small native programs.
.DESCRIPTION
Runs on Windows PowerShell 5.1 and PowerShell 7. Needs the Visual C++ x86/x64
tools. Test windows are created outside the visible desktop and never activated.
Exits with code 1 when a check fails.
.PARAMETER FallbackHotkey
Also test the fallback keys. This takes the Insert key from other programs for
some seconds.
#>
param(
 [ValidateSet('x86','x64')][string[]]$Architecture=@('x86','x64'),
 [switch]$FallbackHotkey,
 [switch]$KeepArtifacts
)
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'common.ps1')
$testRoot=New-TestDirectory ([IO.Path]::GetTempPath())
$script:passed=0;$script:failed=0;$script:skipped=0
$key=0x87;$modifiers=7 # Ctrl+Alt+Shift+F24: no keyboard sends it by accident.
$utf8=New-Object Text.UTF8Encoding($false)

function Check([string]$Name,[bool]$Condition,[string]$Detail='') {
 if($Condition){$script:passed++;"PASS $Name"}
 else{$script:failed++;"FAIL $Name $Detail"}
}
function Skip([string]$Name){$script:skipped++;"SKIP $Name"}

function Invoke-Fixture([string]$File,[string[]]$Arguments,[int]$TimeoutSeconds=180) {
 $result=Invoke-Program $File $Arguments $TimeoutSeconds (Split-Path $File -Parent)
 $values=@{}
 foreach($line in ($result.Output -split "`r?`n")){$at=$line.IndexOf('=');if($at -gt 0){$values[$line.Substring(0,$at)]=$line.Substring($at+1)}}
 $code=if($result.TimedOut){'timeout'}else{$result.ExitCode}
 [pscustomobject]@{Code=$code;Text=($result.Output -replace "`r?`n",' ');Values=$values;Seconds=$result.Seconds}
}
function New-Ini([hashtable]$Changes) {
 $ini=[ordered]@{FontNameW='';EnableFontHook='0';EnableFaceNameReplace='0';PickerShowOnStartup='0';PickerRequireGameWindow='1';PickerHotkeyVK="$key";PickerHotkeyModifiers="$modifiers"}
 foreach($name in $Changes.Keys){$ini[$name]=$Changes[$name]}
 "[FontHook]`r`n"+((@($ini.Keys|ForEach-Object{$_+'='+$ini[$_]})) -join "`r`n")+"`r`n"
}
function Get-Trace([string]$Folder) {
 $file=Join-Path $Folder 'FontHook.trace.log'
 if(Test-Path -LiteralPath $file){[IO.File]::ReadAllText($file)}else{''}
}

Add-Type -Namespace SfhTest -Name Native -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("imagehlp.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
public static extern uint MapFileAndCheckSumW(string file,out uint header,out uint actual);
'@

function Test-File([string]$Arch,[string]$Dll) {
 $bytes=[IO.File]::ReadAllBytes($Dll);$pe=[BitConverter]::ToInt32($bytes,0x3c)
 $machine=[BitConverter]::ToUInt16($bytes,$pe+4);$count=[BitConverter]::ToUInt16($bytes,$pe+6)
 $table=$pe+24+[BitConverter]::ToUInt16($bytes,$pe+20)
 $sections=@(for($i=0;$i -lt $count;$i++){[Text.Encoding]::ASCII.GetString($bytes,$table+40*$i,8).TrimEnd([char]0)})
 $flags=[BitConverter]::ToUInt16($bytes,$pe+24+70)
 $expected=if($Arch -eq 'x86'){0x14c}else{0x8664}
 Check "$Arch file: architecture" ($machine -eq $expected)
 Check "$Arch file: not packed" (($sections -contains '.text') -and !($sections -match 'UPX')) ($sections -join ',')
 Check "$Arch file: ASLR and DEP" (($flags -band 0x140) -eq 0x140) ('0x{0:x}' -f $flags)
 $header=[uint32]0;$actual=[uint32]0
 [void][SfhTest.Native]::MapFileAndCheckSumW($Dll,[ref]$header,[ref]$actual)
 Check "$Arch file: PE checksum" ($header -ne 0 -and $header -eq $actual) "$header/$actual"
 $version=[Diagnostics.FileVersionInfo]::GetVersionInfo($Dll)
 Check "$Arch file: version information" ($version.FileDescription -eq 'SimpleFontHook 2.9 (PatchFontBridge build)' -and $version.OriginalFilename -eq 'winmm.dll') $version.FileDescription
 $ascii=[Text.Encoding]::ASCII.GetString($bytes)
 Check "$Arch file: no Visual C++ runtime dependency" (!($ascii -match '(?i)(vcruntime|msvcp)\d+\.dll'))
}

function Test-Architecture([string]$Arch) {
 $folder=Join-Path $testRoot $Arch
 $game=Join-Path $folder 'game';$plain=Join-Path $folder 'plain';$other=Join-Path $folder 'other'
 New-Item -ItemType Directory -Path $game,$plain,$other | Out-Null
 $dll=Join-Path $repoRoot ('SimpleFontHook\'+$(if($Arch -eq 'x86'){'x32'}else{'x64'})+'\winmm.dll')
 Test-File $Arch $dll
 Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'fixture.cpp') -Destination $folder
 $commands=@"
@echo off
call "%PFB_VSDEVCMD%" -arch=$Arch -host_arch=x64 >nul
if errorlevel 1 exit /b 1
cl /nologo /utf-8 /W4 /WX /O1 /MT /EHsc fixture.cpp /Fe:fixture.exe /link winmm.lib gdi32.lib user32.lib
if errorlevel 1 exit /b 1
cl /nologo /utf-8 /W4 /WX /O1 /MT /EHsc /DNO_IMPORT fixture.cpp /Fe:dynamic.exe /link winmm.lib gdi32.lib user32.lib
exit /b %errorlevel%
"@
 [IO.File]::WriteAllText((Join-Path $folder 'build.cmd'),$commands,[Text.Encoding]::ASCII)
 $result=Invoke-Program $env:COMSPEC @('/d','/c','.\build.cmd') 900 $folder
 if($result.TimedOut -or $result.ExitCode -ne 0){throw ("Fixture compilation failed: "+$result.Output)}
 Copy-Item -LiteralPath (Join-Path $folder 'fixture.exe') -Destination $plain
 Copy-Item -LiteralPath (Join-Path $folder 'fixture.exe'),(Join-Path $folder 'dynamic.exe'),$dll -Destination $game
 Copy-Item -LiteralPath $dll -Destination $other
 $exe=Join-Path $game 'fixture.exe';$dynamic=Join-Path $game 'dynamic.exe';$plainExe=Join-Path $plain 'fixture.exe'
 $iniPath=Join-Path $game 'FontHook.ini'
 $apis='CreateFontIndirectW','CreateFontIndirectA','CreateFontW','CreateFontA'

 # Exports.
 [IO.File]::WriteAllText($iniPath,(New-Ini @{}),$utf8)
 $r=Invoke-Fixture $dynamic @('exports')
 Check "$Arch exports: $($r.Values.system) names and ordinals of the system DLL" ($r.Code -eq 0) $r.Text

 # Font replacement: the same pixels as the target font without the hook.
 $source='Arial';$target='Courier New'
 $sourceHash=(Invoke-Fixture $plainExe @('fonts',$source)).Values;$targetHash=(Invoke-Fixture $plainExe @('fonts',$target)).Values
 if(!$sourceHash.CreateFontW -or $sourceHash.CreateFontW -eq $targetHash.CreateFontW){throw 'The test fonts are not usable on this computer'}
 $r=Invoke-Fixture $exe @('fonts',$source)
 foreach($api in $apis){Check "$Arch fonts: $api unchanged when disabled" ($r.Values[$api] -and $r.Values[$api] -eq $sourceHash[$api]) $r.Text}
 $on=@{FontNameW=$target;EnableFontHook='1';EnableFaceNameReplace='1'}
 [IO.File]::WriteAllText($iniPath,(New-Ini $on),$utf8)
 $r=Invoke-Fixture $exe @('fonts',$source)
 foreach($api in $apis){Check "$Arch fonts: $api replaced" ($r.Values[$api] -and $r.Values[$api] -eq $targetHash[$api]) $r.Text}
 Check "$Arch hooks: committed" ((Get-Trace $game).Contains('[HookHealth] transaction_result=0 '))

 # A name that the system code page cannot hold must also work through the ANSI functions.
 $local=[string][char]0x5fae+[char]0x8f6f+[char]0x96c5+[char]0x9ed1 # Microsoft YaHei
 $localHash=(Invoke-Fixture $plainExe @('fonts',$local)).Values
 $english=(Invoke-Fixture $plainExe @('fonts','Microsoft YaHei')).Values
 if($localHash.CreateFontW -eq $english.CreateFontW -and $english.CreateFontW -ne (Invoke-Fixture $plainExe @('fonts','No Such Font 4711')).Values.CreateFontW){
  [IO.File]::WriteAllText($iniPath,(New-Ini @{FontNameW=$local;EnableFontHook='1';EnableFaceNameReplace='1'}),$utf8)
  $r=Invoke-Fixture $exe @('fonts',$source)
  foreach($api in $apis){Check "$Arch fonts: $api replaced, localized name" ($r.Values[$api] -eq $localHash.CreateFontW) $r.Text}
 }else{Skip "$Arch fonts: localized name (font not available)"}

 # Configuration encodings, with a non-ASCII comment and spaces around the equals sign.
 $text='; '+[char]0x5b57+[char]0x9ad4+"`r`n"+((New-Ini $on) -replace '=',' = ')
 $encodings=[ordered]@{
  'UTF-8 without BOM'=$utf8;'UTF-8 with BOM'=(New-Object Text.UTF8Encoding($true))
  'UTF-16 LE'=[Text.Encoding]::Unicode;'UTF-16 BE'=[Text.Encoding]::BigEndianUnicode
 }
 foreach($name in $encodings.Keys){
  [IO.File]::WriteAllText($iniPath,$text,$encodings[$name]);$r=Invoke-Fixture $exe @('fonts',$source)
  Check "$Arch configuration: $name" ($r.Values.CreateFontW -eq $targetHash.CreateFontW) $r.Text
 }
 $ansi=[byte[]](@(0x3b,0x20,0xa6,0x72,0xc5,0xe9,0x0d,0x0a)+[Text.Encoding]::ASCII.GetBytes((New-Ini $on)))
 [IO.File]::WriteAllBytes($iniPath,$ansi);$r=Invoke-Fixture $exe @('fonts',$source)
 Check "$Arch configuration: system code page" ($r.Values.CreateFontW -eq $targetHash.CreateFontW) $r.Text
 [IO.File]::WriteAllText($iniPath,((New-Ini @{}) -replace 'FontNameW=\r\n',''),$utf8);$r=Invoke-Fixture $exe @('exit')
 Check "$Arch configuration: accepted without FontNameW" ($r.Code -eq 0 -and (Get-Trace $game).Contains("vk=$key modifiers=$modifiers")) $r.Text

 # Picker: hidden start, configured hotkey, bound to the game window; one instance per process.
 [IO.File]::WriteAllText($iniPath,(New-Ini @{}),$utf8)
 $r=Invoke-Fixture $exe @('picker',"$key","$modifiers",(Join-Path $other 'winmm.dll')) 300;$trace=Get-Trace $game
 Check "$Arch picker: process ends normally" ($r.Code -eq 0) ("code $($r.Code) "+$r.Text)
 Check "$Arch picker: no hotkey before the game window" ($r.Values.before_window -eq '0')
 Check "$Arch picker: configured hotkey registered" ($r.Values.registered -eq '1' -and $trace.Contains("[Picker] Registered configured hotkey vk=$key modifiers=$modifiers"))
 Check "$Arch picker: hidden with PickerShowOnStartup=0" ($r.Values.picker_visible -eq '0' -and $r.Values.picker_visible_at_end -eq '0') $r.Text
 Check "$Arch picker: closing the window only hides it" ($r.Values.survives_close -eq '1')
 Check "$Arch picker: hotkey released without a game window" ($r.Values.released -eq '1')
 Check "$Arch picker: hotkey registered again" ($r.Values.registered_again -eq '1')
 Check "$Arch second copy: forwards winmm only" ($r.Values.second_forwards -eq '1' -and $r.Values.picker_windows -eq '1' -and [regex]::Matches($trace,'process attach').Count -eq 1) $r.Text

 if($FallbackHotkey){
  # Occupy the configured key from this process.
  Add-Type -Namespace SfhTest -Name Hotkey -MemberDefinition '[System.Runtime.InteropServices.DllImport("user32.dll",SetLastError=true)] public static extern bool RegisterHotKey(System.IntPtr w,int id,uint m,uint k); [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool UnregisterHotKey(System.IntPtr w,int id);' -ErrorAction SilentlyContinue
  if(![SfhTest.Hotkey]::RegisterHotKey([IntPtr]::Zero,1,$modifiers,$key)){throw 'Test hotkey is in use'}
  try{[IO.File]::WriteAllText($iniPath,(New-Ini @{PickerRequireGameWindow='0'}),$utf8);$r=Invoke-Fixture $exe @('wait','8000')}
  finally{[void][SfhTest.Hotkey]::UnregisterHotKey([IntPtr]::Zero,1)}
  $trace=Get-Trace $game
  Check "$Arch picker: fallback key when the hotkey is taken" ($r.Code -eq 0 -and $trace.Contains('[Picker] Configured hotkey failed') -and $trace -match 'Registered toggle hotkey') ($trace -split "`n"|Select-String 'Picker'|Out-String)
 }

 # Life cycle.
 [IO.File]::WriteAllText($iniPath,(New-Ini $on),$utf8);$slowest=0;$codes=@()
 for($i=0;$i -lt 5;$i++){$r=Invoke-Fixture $exe @('exit');$codes+=$r.Code;$slowest=[Math]::Max($slowest,$r.Seconds)}
 Check "$Arch exit: immediate exit, slowest $([Math]::Round($slowest,1)) s" (($codes -join ',') -eq '0,0,0,0,0' -and $slowest -lt 15) ($codes -join ',')
 $r=Invoke-Fixture $exe @('exit',('--type='+('x'*6000)))
 Check "$Arch exit: long command line" ($r.Code -eq 0) "code $($r.Code)"
 $r=Invoke-Fixture $dynamic @('unload')
 Check "$Arch unload: hooks survive FreeLibrary" ($r.Code -eq 0 -and $r.Values.still_loaded -eq '1' -and $r.Values.font_after_unload -eq '1') ("code $($r.Code) "+$r.Text)
}

try {
 $vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
 $vsPath=(& $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath).Trim()
 $env:PFB_VSDEVCMD=Join-Path $vsPath 'Common7\Tools\VsDevCmd.bat';$env:VSCMD_SKIP_SENDTELEMETRY='1'
 foreach($arch in $Architecture){Test-Architecture $arch}
}catch{
 $script:failed++;"FAIL $($_.Exception.Message)";$_.ScriptStackTrace
}finally{
 if($KeepArtifacts){"Artifacts retained: $testRoot"}else{Remove-TestDirectory $testRoot}
 Restore-Console
}
"SFH: $($script:passed) passed, $($script:failed) failed, $($script:skipped) skipped"
if($script:failed){exit 1}
exit 0

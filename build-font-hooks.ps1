<#
.SYNOPSIS
Builds the bundled SimpleFontHook DLLs (x86 and x64) from vendor\SimpleFontHook.
.DESCRIPTION
Needs Visual Studio 2022 or later, or its Build Tools, with the C++ x86/x64 tools
and a Windows SDK. The DLLs are the unmodified linker output; nothing packs them.
.PARAMETER SkipToolBuild
Do not run build.ps1 afterwards.
#>
param([switch]$SkipToolBuild)
$ErrorActionPreference='Stop'
$source=Join-Path $PSScriptRoot 'vendor\SimpleFontHook'
$vswhere=Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if(!(Test-Path -LiteralPath $vswhere)){throw 'Visual Studio or its Build Tools are required.'}
$query=@('-latest','-products','*','-requires','Microsoft.VisualStudio.Component.VC.Tools.x86.x64')
$vsPath=[string](& $vswhere @query -property installationPath)
$version=[string](& $vswhere @query -property installationVersion)
if(!$vsPath){throw 'The Visual C++ x86/x64 build tools are not installed.'}
$toolset=if([int]($version.Split('.')[0]) -ge 18){'v145'}else{'v143'}
$msbuild=Join-Path $vsPath 'MSBuild\Current\Bin\MSBuild.exe'
foreach($target in @(@{Platform='Win32';Name='x86';Output='x32'},@{Platform='x64';Name='x64';Output='x64'})){
 $work=Join-Path $PSScriptRoot ('obj\sfh\'+$target.Name)
 # The trailing slash is required; a backslash would escape the closing quote.
 & $msbuild (Join-Path $source 'SimpleFontHook\SimpleFontHook.vcxproj') /nologo /nr:false /v:minimal /t:Rebuild `
  /p:Configuration=Release "/p:Platform=$($target.Platform)" "/p:PlatformToolset=$toolset" `
  "/p:SolutionDir=$source/" "/p:IntDir=$work/" "/p:OutDir=$work/bin/"
 if($LASTEXITCODE -ne 0){throw "Native build failed: $($target.Name)"}
 $output=Join-Path $PSScriptRoot ('SimpleFontHook\'+$target.Output)
 New-Item -ItemType Directory -Force $output | Out-Null
 Copy-Item -LiteralPath (Join-Path $work 'bin\winmm.dll') -Destination (Join-Path $output 'winmm.dll') -Force
 $file=Get-Item -LiteralPath (Join-Path $output 'winmm.dll')
 '{0}: {1} bytes, SHA-256 {2}' -f $target.Name,$file.Length,(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
}
if(!$SkipToolBuild){& (Join-Path $PSScriptRoot 'build.ps1')}

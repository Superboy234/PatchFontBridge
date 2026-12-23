# Builds the generic forwarding proxy templates: prebuilt\x86\proxy.dll and prebuilt\x64\proxy.dll.
# Needs the MSVC x86/x64 tools and a Windows SDK (Visual Studio 2022 or later, or its Build Tools).
param(
    [string]$OutputDirectory,
    [string]$WorkDirectory = [IO.Path]::GetTempPath(),
    [switch]$KeepArtifacts
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$source = Join-Path $root 'src\native'
$release = !$OutputDirectory
if ($release) { $OutputDirectory = Join-Path $root 'prebuilt' }

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (!(Test-Path -LiteralPath $vswhere)) { throw 'Visual Studio Build Tools were not found.' }
$installation = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$installation) { throw 'The MSVC x86/x64 build tools are not installed.' }
$devCmd = Join-Path $installation.Trim() 'Common7\Tools\VsDevCmd.bat'

$work = Join-Path ([IO.Path]::GetFullPath($WorkDirectory)) ('pfb-templates-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    foreach ($arch in @('x86', 'x64')) {
        $build = Join-Path $work $arch
        New-Item -ItemType Directory -Path $build | Out-Null
        # Building from a copy keeps folder names out of the batch file, whose encoding depends on the system.
        Get-ChildItem -LiteralPath $source -File | Copy-Item -Destination $build
        $assembler = if ($arch -eq 'x86') { 'ml /coff' } else { 'ml64' }
        $linkOptions = if ($arch -eq 'x86') { '/MACHINE:X86 /SAFESEH:NO' } else { '/MACHINE:X64 /HIGHENTROPYVA /CETCOMPAT' }
        # /Brepro replaces time stamps with content hashes, so the same toolset gives the same bytes.
        $commands = @"
@echo off
set VSCMD_SKIP_SENDTELEMETRY=1
call "$devCmd" -arch=$arch -host_arch=x64 >nul
if errorlevel 1 exit /b 1
>toolset.txt echo %VCToolsVersion%
$assembler /nologo /c /Fostubs.obj stubs-$arch.asm
if errorlevel 1 exit /b 1
cl /nologo /c /O1 /Oi /Gy /GS- /GR- /Zl /W4 /WX /utf-8 /Brepro /Foproxy.obj proxy.cpp
if errorlevel 1 exit /b 1
rc /nologo /fo proxy.res proxy.rc
if errorlevel 1 exit /b 1
link /nologo /DLL /OUT:proxy.dll /DEF:proxy.def /ENTRY:DllMain /NODEFAULTLIB /SUBSYSTEM:WINDOWS /DYNAMICBASE /NXCOMPAT /INCREMENTAL:NO /OPT:REF /OPT:ICF /MANIFEST:NO /RELEASE /Brepro $linkOptions stubs.obj proxy.obj proxy.res kernel32.lib
exit /b %errorlevel%
"@
        [IO.File]::WriteAllText((Join-Path $build 'build.cmd'), $commands, [Text.Encoding]::Default)
        Push-Location $build
        try {
            & $env:COMSPEC /d /c .\build.cmd
            if ($LASTEXITCODE -ne 0) { throw "Building the $arch template failed." }
        } finally { Pop-Location }

        $destination = Join-Path $OutputDirectory $arch
        New-Item -ItemType Directory -Force -Path $destination | Out-Null
        $target = Join-Path $destination 'proxy.dll'
        Copy-Item -LiteralPath (Join-Path $build 'proxy.dll') -Destination $target -Force
        $hash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant()
        "$arch proxy.dll $((Get-Item -LiteralPath $target).Length) bytes sha256=$hash"
        $toolset = [IO.File]::ReadAllText((Join-Path $build 'toolset.txt')).Trim()
    }
    if ($release) { & (Join-Path $PSScriptRoot 'update-build-inputs.ps1') -TemplateToolset $toolset }
} finally {
    if ($KeepArtifacts) { "Build intermediates: $work" } else { Remove-Item -LiteralPath $work -Recurse -Force }
}

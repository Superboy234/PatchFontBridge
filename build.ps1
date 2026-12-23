# Builds PatchFontBridge.exe and PatchFontBridge.Cli.exe with the C# 5 compiler that ships with Windows.
# Works in Windows PowerShell 5.1 and PowerShell 7, from any current directory. Keep this file ASCII only.
$ErrorActionPreference = 'Stop'

# csc.exe writes a random module id and the current time into every build. Replacing both with values derived
# from the contents makes the same sources produce the same bytes.
function Set-StableIdentity([string]$Path) {
    $bytes = [IO.File]::ReadAllBytes($Path)
    $u16 = { param($at) [int][BitConverter]::ToUInt16($bytes, $at) }
    $u32 = { param($at) [int][BitConverter]::ToUInt32($bytes, $at) }
    $pe = & $u32 0x3c
    $optional = $pe + 24
    if ((& $u32 $pe) -ne 0x4550 -or (& $u16 $optional) -ne 0x10b) { throw "Unexpected PE layout: $Path" }
    $sections = $optional + (& $u16 ($pe + 20))
    $sectionCount = & $u16 ($pe + 6)
    $offset = {
        param($rva)
        for ($i = 0; $i -lt $sectionCount; $i++) {
            $header = $sections + 40 * $i
            $start = & $u32 ($header + 12)
            if ($rva -ge $start -and $rva -lt $start + (& $u32 ($header + 16))) { return $rva - $start + (& $u32 ($header + 20)) }
        }
        throw "RVA outside the file: $Path"
    }
    $cli = & $offset (& $u32 ($optional + 96 + 14 * 8))
    $metadata = & $offset (& $u32 ($cli + 8))
    $stream = $metadata + 16 + (& $u32 ($metadata + 12)) + 4
    $guid = 0
    for ($i = & $u16 ($stream - 2); $i -gt 0; $i--) {
        $end = [Array]::IndexOf($bytes, [byte]0, $stream + 8)
        $name = [Text.Encoding]::ASCII.GetString($bytes, $stream + 8, $end - $stream - 8)
        if ($name -eq '#GUID') { $guid = $metadata + (& $u32 $stream) }
        $stream += 8 + (($name.Length + 4) -band -4)
    }
    if (!$guid) { throw "No module id found: $Path" }

    # The compiler also uses the module id as text when it needs a <PrivateImplementationDetails> class.
    $old = New-Object byte[] 16
    [Array]::Copy($bytes, $guid, $old, 0, 16)
    $latin1 = [Text.Encoding]::GetEncoding(28591)
    $idText = (New-Object Guid (,$old)).ToString('D').ToUpperInvariant()
    $places = @([regex]::Matches($latin1.GetString($bytes), $idText) | ForEach-Object { $_.Index })
    [Array]::Clear($bytes, $guid, 16)
    foreach ($at in $places) { [Array]::Clear($bytes, $at, 36) }
    [Array]::Copy([BitConverter]::GetBytes([uint32]1767225600), 0, $bytes, $pe + 8, 4) # 2026-01-01 UTC

    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = $sha.ComputeHash($bytes) } finally { $sha.Dispose() }
    $new = New-Object byte[] 16
    [Array]::Copy($hash, $new, 16)
    $new[7] = ($new[7] -band 0x0f) -bor 0x40
    $new[8] = ($new[8] -band 0x3f) -bor 0x80
    [Array]::Copy($new, 0, $bytes, $guid, 16)
    $newText = $latin1.GetBytes((New-Object Guid (,$new)).ToString('D').ToUpperInvariant())
    foreach ($at in $places) { [Array]::Copy($newText, 0, $bytes, $at, 36) }
    [IO.File]::WriteAllBytes($Path, $bytes)
}

$compiler = @('Framework64', 'Framework') | ForEach-Object { Join-Path $env:WINDIR "Microsoft.NET\$_\v4.0.30319\csc.exe" } |
    Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (!$compiler) { throw 'csc.exe of .NET Framework 4.x was not found. Enable .NET Framework 4.8 in Windows Features.' }

# The compiler gets paths relative to this folder, so the folder's own name never reaches its command line. PowerShell
# gets full ones: 5.1 does not find relative paths when the current folder has brackets in its name.
$root = $PSScriptRoot.TrimEnd('\')
$previousEncoding = $null
Push-Location -LiteralPath $root
try {
    if (!(Test-Path -LiteralPath "$root\assets\WinmmProxyMaker.ico")) { & "$root\make-icon.ps1" }
    $resources = @(
        'SimpleFontHook\x32\winmm.dll,sfh.x86'
        'SimpleFontHook\x64\winmm.dll,sfh.x64'
        'assets\WinmmProxyMaker.ico,app.icon'
        'assets\icon-preview.png,app.logo'
    )
    if (Test-Path -LiteralPath "$root\src\proxy.cpp.in") { $resources += 'src\proxy.cpp.in,proxy.cpp' }
    foreach ($arch in @('x86', 'x64')) {
        $proxies = @(Get-ChildItem -LiteralPath "$root\prebuilt\$arch" -Filter '*.dll' -ErrorAction SilentlyContinue | ForEach-Object { $_.Name })
        if (!$proxies) { throw "No proxy template in prebuilt\$arch. See the developer section of README.md." }
        [Array]::Sort($proxies, [StringComparer]::Ordinal)
        $resources += $proxies | ForEach-Object { "prebuilt\$arch\$_,proxy.$arch.$_" }
    }
    foreach ($file in @($resources | ForEach-Object { $_.Split(',')[0] }) + @('src\app.manifest', 'src\app.config')) {
        if (!(Test-Path -LiteralPath "$root\$file")) { throw "Missing build input: $file. See the developer section of README.md." }
    }

    $sources = @(Get-ChildItem -LiteralPath "$root\src" -Recurse -Filter '*.cs' | Where-Object { $_.Extension -eq '.cs' } |
        ForEach-Object { $_.FullName.Substring($root.Length + 1) })
    [Array]::Sort($sources, [StringComparer]::Ordinal)

    $options = @('/nologo', '/platform:anycpu', '/optimize+', '/codepage:65001', '/warn:4', '/warnaserror+')
    # Fields of src\Contracts.cs that no module assigns yet stay warnings. Remove once all of them are used.
    $options += '/warnaserror-:649'
    $options += @('System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Xml.Linq.dll') | ForEach-Object { "/reference:$_" }
    $options += @('/win32manifest:src\app.manifest', '/win32icon:assets\WinmmProxyMaker.ico')
    $options += $resources | ForEach-Object { "/resource:$_" }
    try {
        $before = [Console]::OutputEncoding
        [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false)
        $previousEncoding = $before
        $options += '/utf8output'
    } catch [IO.IOException] { } # No console attached: the compiler's default encoding is the one we decode with.

    $shown = @()
    foreach ($target in @(@('winexe', 'PatchFontBridge.exe'), @('exe', 'PatchFontBridge.Cli.exe'))) {
        $kind, $name = $target
        $path = "$root\$name"
        if (Test-Path -LiteralPath $path) {
            try { [IO.File]::Open($path, 'Open', 'ReadWrite', 'None').Dispose() }
            catch { throw "$name is in use. Close PatchFontBridge and build again." }
        }
        $messages = & $compiler "/target:$kind" "/out:$name" @options @sources
        $code = $LASTEXITCODE
        # Both programs share their sources, so repeat a message only when it is new.
        $messages | Where-Object { $shown -notcontains $_ } | ForEach-Object { Write-Host $_ }
        $shown += $messages
        if ($code -ne 0) { throw "csc.exe failed for $name (exit code $code). The compiler messages are above." }
        Set-StableIdentity $path
        [IO.File]::Copy("$root\src\app.config", "$path.config", $true)
        $version = [Reflection.AssemblyName]::GetAssemblyName($path).Version
        Write-Host ('Built {0} {1} ({2:N0} bytes, {3} resources)' -f $name, $version, (Get-Item -LiteralPath $path).Length, $resources.Count)
    }
} finally {
    if ($previousEncoding) { [Console]::OutputEncoding = $previousEncoding }
    Pop-Location
}

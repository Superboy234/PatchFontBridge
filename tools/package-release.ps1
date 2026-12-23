# Creates the release files in releases\: PatchFontBridge-<version>-win.zip, SHA256SUMS.txt and release-notes.md.
# The same commit gives the same zip: names are sorted and every entry carries the time of the commit.
#
#   tools\package-release.ps1                 build, package and check
#   tools\package-release.ps1 -SkipBuild      package the programs that are already built
#   tools\package-release.ps1 -Tag v1.5.0     also require the tag to match the version in src\AppInfo.cs
param([switch]$SkipBuild, [string]$Tag, [string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$resolver = $ExecutionContext.SessionState.Path
$OutputDirectory = if ($OutputDirectory) { $resolver.GetUnresolvedProviderPathFromPSPath($OutputDirectory) } else { Join-Path $root 'releases' }

if ($PSVersionTable.PSEdition -eq 'Core') {
    # .NET and .NET Framework compress differently; always use the latter so that the zip does not depend on the shell.
    $arguments = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath, '-OutputDirectory', $OutputDirectory)
    if ($SkipBuild) { $arguments += '-SkipBuild' }
    if ($Tag) { $arguments += @('-Tag', $Tag) }
    & (Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe') @arguments
    exit $LASTEXITCODE
}
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$utf8 = New-Object Text.UTF8Encoding($false)
function Get-Sha([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Invoke-Git([string[]]$Arguments) {
    $text = & git -C $root @Arguments
    if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') failed. Package from a git checkout." }
    "$text".Trim()
}

$version = [regex]::Match([IO.File]::ReadAllText((Join-Path $root 'src\AppInfo.cs')), 'const string Version\s*=\s*"([^"]+)"').Groups[1].Value
if (!$version) { throw 'src\AppInfo.cs has no Version constant.' }
if ($Tag -and $Tag -ne "v$version") { throw "Tag $Tag does not match version $version in src\AppInfo.cs; expected v$version." }
$changelog = [IO.File]::ReadAllText((Join-Path $root 'CHANGELOG.md')).Replace("`r`n", "`n")
$notes = [regex]::Match($changelog, "(?ms)^## $([regex]::Escape($version))(?:[^\d\n][^\n]*)?\n(.*?)(?=^## |\z)").Groups[1].Value.Trim()
if (!$notes) { throw "CHANGELOG.md has no text for version $version." }

if (!$SkipBuild) { & (Join-Path $root 'build.ps1') }
$commit = Invoke-Git @('rev-parse', 'HEAD')
$time = (New-Object DateTime(1970, 1, 1, 0, 0, 0, 0, 'Utc')).AddSeconds([long](Invoke-Git @('show', '-s', '--format=%ct', 'HEAD')))
if (Invoke-Git @('status', '--porcelain', '--untracked-files=no')) {
    if ($Tag) { throw 'Tracked files differ from the commit; a tagged release must be built from a clean checkout.' }
    Write-Warning 'Tracked files differ from the commit; this package is for testing only.'
    $commit += ' + local changes'
}
foreach ($name in @('PatchFontBridge.exe', 'PatchFontBridge.Cli.exe')) {
    $path = Join-Path $root $name
    if (!(Test-Path -LiteralPath $path)) { throw "$name is missing. Run without -SkipBuild." }
    if ((Get-Item -LiteralPath $path).VersionInfo.FileVersion -ne "$version.0") { throw "$name is not version $version. Run without -SkipBuild." }
}

$inputs = @(Get-ChildItem -LiteralPath (Join-Path $root 'SimpleFontHook'), (Join-Path $root 'prebuilt') -Recurse -Filter '*.dll' |
    ForEach-Object { $_.FullName.Substring($root.Length + 1).Replace('\', '/') } | Where-Object { $_ -match '^(SimpleFontHook/x(32|64)|prebuilt/x(86|64))/[^/]+\.dll$' })
[Array]::Sort($inputs, [StringComparer]::Ordinal)
# BUILD_INPUTS.json: hashes, version and commit come from this package, notes about the binaries' origin from the repository.
$record = [ordered]@{ version = $version; commit = $commit; date = $time.ToString('yyyy-MM-dd') }
$origin = [IO.File]::ReadAllText((Join-Path $root 'BUILD_INPUTS.json')) | ConvertFrom-Json
foreach ($property in $origin.PSObject.Properties) { if ($property.Value -is [string] -and !$record.Contains($property.Name)) { $record[$property.Name] = $property.Value } }
$record.binaries = @($inputs | ForEach-Object { [ordered]@{ path = $_; sha256 = Get-Sha (Join-Path $root $_) } })
$buildInputs = ($record | ConvertTo-Json -Depth 4) + "`r`n"

$start = @"
PatchFontBridge $version

1. 完整解壓縮，雙擊 PatchFontBridge.exe。
2. 關閉遊戲，選擇遊戲 EXE，確認自動找到的漢化補丁 DLL。
3. 按「檢查並安裝…」，看過會變動的檔案後按「安裝」。
4. 啟動一次遊戲，工具會顯示漢化和 SimpleFontHook 有沒有載入。

不需要準備 SimpleFontHook DLL，不需要安裝 C++ Build Tools。
需要 Windows 10／11 與 .NET Framework 4.8。
首次使用可先保留原字型，確認漢化正常後再替換字型。
還原：關閉遊戲後按「還原…」。

詳細說明見 README.md。

----

1. Extract everything, then open PatchFontBridge.exe.
2. Close the game. Choose the game EXE and check the localization patch DLL that was found.
3. Choose "Review and install...", read the list of changes, then choose "Install".
4. Start the game once. The tool then shows whether the patch and SimpleFontHook were loaded.

No separate SimpleFontHook DLL and no C++ Build Tools are needed.
Requires Windows 10/11 and .NET Framework 4.8.
To undo, close the game and choose "Restore...".

See README.en.md for details.
"@.Replace("`r`n", "`n").Replace("`n", "`r`n") + "`r`n"

# Name in the package -> file in the repository, or the bytes themselves.
$entries = @{
    '開始使用.txt' = [byte[]]((New-Object Text.UTF8Encoding($true)).GetPreamble() + $utf8.GetBytes($start))
    'BUILD_INPUTS.json' = $utf8.GetBytes($buildInputs)
}
foreach ($name in @('PatchFontBridge.exe', 'PatchFontBridge.exe.config', 'PatchFontBridge.Cli.exe', 'PatchFontBridge.Cli.exe.config', 'LICENSE', 'README.md', 'README.en.md', 'THIRD_PARTY_NOTICES.md')) {
    $entries[$name] = Join-Path $root $name
}
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root 'licenses') -File) { $entries["licenses/$($file.Name)"] = $file.FullName }
# Links in the README files to something that is not in the package lead to this commit on GitHub.
foreach ($name in @('README.md', 'README.en.md')) {
    $text = [regex]::Replace([IO.File]::ReadAllText($entries[$name]), '\]\((?!https?:|#)([^)#]+)', {
        param($match)
        $target = $match.Groups[1].Value
        if ($entries.ContainsKey($target)) { return $match.Value }
        if (!(Test-Path -LiteralPath (Join-Path $root $target))) { throw "$name links to $target, which does not exist." }
        $kind = if ($target -like '*.png') { 'raw' } else { 'blob' }
        "](https://github.com/Superboy234/PatchFontBridge/$kind/$($commit.Substring(0, 40))/$target"
    })
    $entries[$name] = $utf8.GetBytes($text)
}
$names = @($entries.Keys)
[Array]::Sort($names, [StringComparer]::Ordinal)

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$folder = "PatchFontBridge-$version-win"
$zip = Join-Path $OutputDirectory "$folder.zip"
$sums = Join-Path $OutputDirectory 'SHA256SUMS.txt'
$notesFile = Join-Path $OutputDirectory 'release-notes.md'
foreach ($path in @($zip, $sums, $notesFile)) { if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path } }
$expected = @{}
$stream = [IO.File]::Create($zip)
try {
    # Without an explicit encoding, non-ASCII names are stored as UTF-8 and marked as such. With one they are not marked.
    $archive = New-Object IO.Compression.ZipArchive($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
    foreach ($name in $names) {
        $content = $entries[$name]
        if ($content -is [string]) { $content = [IO.File]::ReadAllBytes($content) }
        $entry = $archive.CreateEntry("$folder/$name", [IO.Compression.CompressionLevel]::Optimal)
        $entry.LastWriteTime = New-Object DateTimeOffset($time)
        $target = $entry.Open()
        try { $target.Write($content, 0, $content.Length) } finally { $target.Dispose() }
        $sha = [Security.Cryptography.SHA256]::Create()
        $expected[$name] = [BitConverter]::ToString($sha.ComputeHash($content)).Replace('-', '').ToLowerInvariant()
        $sha.Dispose()
    }
    $archive.Dispose()
} finally { $stream.Dispose() }

# Check what a user gets: extract the zip into a folder with a space and Chinese characters and run the tool there.
$passed = $false
$check = Join-Path ([IO.Path]::GetTempPath()) ('pfb 發行檢查 ' + [Guid]::NewGuid().ToString('N'))
try {
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $check)
    $extracted = @(Get-ChildItem -LiteralPath $check -Recurse -File)
    if ($extracted.Count -ne $names.Count) { throw "The zip holds $($extracted.Count) files, expected $($names.Count)." }
    foreach ($name in $names) {
        $file = Join-Path (Join-Path $check $folder) $name.Replace('/', '\')
        if (!(Test-Path -LiteralPath $file) -or (Get-Sha $file) -ne $expected[$name]) { throw "The zip holds a different $name." }
    }
    $cli = Join-Path (Join-Path $check $folder) 'PatchFontBridge.Cli.exe'
    foreach ($probe in @(@('System32', 'x64'), @('SysWOW64', 'x86'))) {
        $output = & $cli analyze (Join-Path $env:WINDIR "$($probe[0])\cmd.exe")
        if ($LASTEXITCODE -ne 0 -or "$output" -notmatch "\b$($probe[1])\b") { throw "The packaged command line tool failed with exit code ${LASTEXITCODE}: $output" }
    }
    $passed = $true
} finally {
    if (!$passed) { Remove-Item -LiteralPath $zip }
    if (Test-Path -LiteralPath $check) { try { Remove-Item -LiteralPath $check -Recurse -Force } catch { Write-Warning "Not removed: $check" } }
}

$sum = Get-Sha $zip
[IO.File]::WriteAllText($sums, "$sum  $folder.zip`n", $utf8)
[IO.File]::WriteAllText($notesFile, "$notes`n", $utf8)
Write-Host "$sum  $folder.zip ($('{0:N0}' -f (Get-Item -LiteralPath $zip).Length) bytes, $($names.Count) files, commit $commit)"

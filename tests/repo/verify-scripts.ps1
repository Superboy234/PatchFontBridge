# Static checks of the repository's own scripts, sources and workflows. ASCII only.
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$problems = New-Object Collections.Generic.List[string]
$strictUtf8 = New-Object Text.UTF8Encoding($false, $true)
$files = @(Get-ChildItem -LiteralPath $root -Force | Where-Object { @('.git', 'releases', 'test-results', 'bin', 'obj') -notcontains $_.Name } |
    ForEach-Object { if ($_.PSIsContainer) { Get-ChildItem -LiteralPath $_.FullName -Recurse -File -Force } else { $_ } })
function Get-Name($File) { $File.FullName.Substring($root.Length + 1).Replace('\', '/') }

$scripts = @($files | Where-Object { $_.Extension -eq '.ps1' })
foreach ($file in $scripts) {
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    if (!$bom -and @($bytes | Where-Object { $_ -gt 127 }).Count) {
        # Windows PowerShell 5.1 reads such a file in the system code page; on some systems it then fails to parse.
        $problems.Add("$(Get-Name $file): has non-ASCII characters but no UTF-8 BOM")
    }
    $tokens = $null; $errors = $null
    [Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref]$tokens, [ref]$errors) | Out-Null
    foreach ($e in $errors) { $problems.Add("$(Get-Name $file):$($e.Extent.StartLineNumber): $($e.Message)") }
}

$texts = @($files | Where-Object { @('.cs', '.cpp', '.h', '.in', '.asm', '.def', '.md', '.json', '.yml', '.xml', '.config', '.manifest') -contains $_.Extension -and (Get-Name $_) -notlike 'vendor/*' })
foreach ($file in $texts) {
    try { $strictUtf8.GetString([IO.File]::ReadAllBytes($file.FullName)) | Out-Null } catch { $problems.Add("$(Get-Name $file): is not UTF-8") }
}
foreach ($file in $files | Where-Object { @('.cmd', '.bat') -contains $_.Extension }) {
    if (@([IO.File]::ReadAllBytes($file.FullName) | Where-Object { $_ -gt 127 }).Count) { $problems.Add("$(Get-Name $file): batch files must be ASCII, cmd.exe reads them in the OEM code page") }
}

$workflows = @($files | Where-Object { (Get-Name $_) -like '.github/workflows/*.yml' })
foreach ($file in $workflows) {
    $number = 0
    foreach ($line in [IO.File]::ReadAllLines($file.FullName)) {
        $number++
        if ($line -match '^\s*-?\s*uses:\s*(\S+)' -and $Matches[1] -notmatch '^\./' -and $Matches[1] -notmatch '@[0-9a-f]{40}$') {
            $problems.Add("$(Get-Name $file):${number}: pin $($Matches[1]) to a full commit SHA")
        }
    }
}

$appInfo = [IO.File]::ReadAllText((Join-Path $root 'src\AppInfo.cs'))
$version = [regex]::Match($appInfo, 'const string Version\s*=\s*"([^"]+)"').Groups[1].Value
if (!$version) { $problems.Add('src/AppInfo.cs: no Version constant') }
foreach ($name in @('AssemblyVersion', 'AssemblyFileVersion')) {
    $value = [regex]::Match($appInfo, "$name\(`"([^`"]+)`"\)").Groups[1].Value
    if ($value -ne "$version.0") { $problems.Add("src/AppInfo.cs: $name is $value, expected $version.0") }
}
if ([IO.File]::ReadAllText((Join-Path $root 'CHANGELOG.md')) -notmatch "(?m)^## $([regex]::Escape($version))(\D|$)") { $problems.Add("CHANGELOG.md: no section for version $version") }

$recorded = @{}
foreach ($binary in ([IO.File]::ReadAllText((Join-Path $root 'BUILD_INPUTS.json')) | ConvertFrom-Json).binaries) { $recorded[$binary.path] = $binary.sha256 }
$binaries = @($files | Where-Object { (Get-Name $_) -match '^(SimpleFontHook/x(32|64)|prebuilt/x(86|64))/[^/]+\.dll$' })
foreach ($file in $binaries) {
    $name = Get-Name $file
    if ($recorded[$name] -ne (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash) { $problems.Add("BUILD_INPUTS.json: no or wrong SHA-256 for $name; update it together with the DLL") }
    $recorded.Remove($name)
}
foreach ($name in $recorded.Keys) { $problems.Add("BUILD_INPUTS.json: lists $name, which does not exist") }

if ($problems.Count) { $problems | ForEach-Object { "FAIL $_" }; exit 1 }
"PASS $($scripts.Count) scripts, $($texts.Count) text files, $($workflows.Count) workflows, $($binaries.Count) recorded DLLs, version $version"

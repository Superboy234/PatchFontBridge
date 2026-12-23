# build.ps1 must work from any folder, whatever its name, in both PowerShells, and give the same bytes each time. ASCII only.
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'common.ps1')
$work = New-TestDirectory ([IO.Path]::GetTempPath())
try {
    # Spaces, brackets (wildcards to PowerShell), a comma (a separator to csc.exe), and Chinese, Japanese and Korean letters.
    $copy = Join-Path $work ('a [b], ' + -join [char[]]@(0x6F22, 0x5316, 0x3042, 0xD55C))
    # Copy-Item would read the brackets in the destination as a wildcard.
    foreach ($item in @('src', 'assets', 'SimpleFontHook', 'prebuilt', 'build.ps1')) {
        foreach ($file in Get-ChildItem -LiteralPath (Join-Path $repoRoot $item) -Recurse -File) {
            $target = Join-Path $copy $file.FullName.Substring($repoRoot.Length + 1)
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
            [IO.File]::Copy($file.FullName, $target)
        }
    }
    $shells = @((Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'))
    $core = Get-Command pwsh.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($core) { $shells += $core.Source } else { 'SKIP PowerShell 7 is not installed' }

    $expected = $null
    foreach ($shell in $shells) {
        $name = [IO.Path]::GetFileNameWithoutExtension($shell)
        Assert-Success $shell @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $copy 'build.ps1')) "build.ps1 failed under $name" 600
        $built = @('PatchFontBridge.exe', 'PatchFontBridge.Cli.exe') | ForEach-Object {
            (Get-FileHash -LiteralPath (Join-Path $copy $_)).Hash
            Remove-Item -LiteralPath (Join-Path $copy $_)
        }
        if (!$expected) { $expected = $built } elseif ("$built" -ne "$expected") { throw "Two builds of the same sources differ: $expected / $built" }
        "PASS build from a folder with an unusual name, $name"
    }

    # A build that fails must say so and name the reason.
    [IO.File]::WriteAllText((Join-Path $copy 'src\Broken.cs'), 'class Broken { int Unfinished( }')
    Assert-Rejected $shells[0] @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $copy 'build.ps1')) 'A compiler error must fail the build'
    Remove-Item -LiteralPath (Join-Path $copy 'src\Broken.cs')
    'PASS compiler errors fail the build'
} finally {
    Restore-Console
    Remove-TestDirectory $work
}

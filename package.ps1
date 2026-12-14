# Use explicit manifests so that a release never includes local logs or fixtures.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = $PSScriptRoot
$outDir = Join-Path $root 'dist'
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$program = Join-Path $root 'build\PwaAffinity.exe'
$version = (Get-Item -LiteralPath $program).VersionInfo.FileVersion
if ($version -notmatch '^(\d+\.\d+\.\d+)\.0$') { throw 'Unexpected file version.' }
$tag = "PwaAffinity-v$($Matches[1])"

function Write-PwaArchive([string]$fileName, [string[]]$entries, [string]$prefix) {
    $destination = Join-Path $outDir $fileName
    $stream = [System.IO.File]::Open($destination, [System.IO.FileMode]::Create)
    try {
        $zip = [System.IO.Compression.ZipArchive]::new($stream, [System.IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            foreach ($relative in $entries) {
                $file = Join-Path $root $relative
                $item = Get-Item -LiteralPath $file -Force
                if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Unexpected link: $relative" }
                $archiveName = $prefix + ($relative -replace '^build/', '')
                [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file, $archiveName) | Out-Null
            }
        } finally { $zip.Dispose() }
    } finally { $stream.Dispose() }
    return $destination
}

$repo = @(
    '.github/workflows/windows.yml', '.gitignore', '.gitattributes', 'LICENSE',
    'README.md', 'build.ps1', 'package.ps1', 'docs/preview.png',
    'src/Common.cs', 'src/Topology.cs', 'src/Discovery.cs', 'src/Manager.cs', 'src/Setup.cs',
    'src/Target.cs', 'src/Watcher.cs', 'src/app.manifest',
    'tests/Checks.cs', 'tests/Installer.cs', 'tests/Integration.cs', 'tests/Preview.cs', 'tests/Stub.cs'
)
$source = Write-PwaArchive "$tag-source.zip" $repo 'PwaAffinity/'
$player = Write-PwaArchive "$tag-win-x64.zip" @('build/PwaAffinity.exe','README.md','LICENSE','docs/preview.png') ''
$hashes = foreach ($file in @($player,$source,$program)) {
    $digest = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    $digest + '  ' + [System.IO.Path]::GetFileName($file)
}
[System.IO.File]::WriteAllLines((Join-Path $outDir "$tag-SHA256SUMS.txt"),[string[]]$hashes,[System.Text.Encoding]::ASCII)
Write-Output "Packaged $tag in dist/"

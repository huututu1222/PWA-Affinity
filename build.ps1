# Windows PowerShell 5.1 or PowerShell 7 on x64 Windows
[CmdletBinding()]
param([switch]$Test, [switch]$Preview, [switch]$Package, [switch]$Integration, [switch]$SetupTest, [switch]$BuildFixtures)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Install .NET Framework 4.8 on x64 Windows.' }

function Invoke-PwaCompile([string]$Name, [string[]]$Sources, [string[]]$Options) {
    $arguments = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/warnaserror+',
        '/r:Microsoft.CSharp.dll','/r:System.Management.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll',
        "/out:build\$Name.exe") + $Options + $Sources
    & $compiler @arguments
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed: $Name" }
}
function Invoke-PwaTest([string]$Name) {
    & ".\build\$Name.exe"
    if ($LASTEXITCODE -ne 0) { throw "Test failure: $Name" }
}
Push-Location -LiteralPath $PSScriptRoot
try {
    New-Item -ItemType Directory -Path build -Force | Out-Null
    $common = @('src\Common.cs','src\Topology.cs')
    $worker = $common + @('src\Target.cs','src\Watcher.cs')
    $manager = $common + @('src\Discovery.cs','src\Setup.cs','src\Manager.cs')
    $manifest = '/win32manifest:src\app.manifest'
    $embedded = '/resource:build\PwaAffinity.Worker.exe,Worker'
    Invoke-PwaCompile 'PwaAffinity.Worker' $worker @('/target:winexe',$manifest)
    Invoke-PwaCompile 'PwaAffinity' $manager @('/target:winexe',$embedded,$manifest)
    if ($Test) {
        Invoke-PwaCompile 'Checks' ($worker + @('src\Discovery.cs','tests\Checks.cs')) @('/main:Checks')
        Invoke-PwaTest 'Checks'
    }
    if ($Preview) {
        Invoke-PwaCompile 'Preview' ($manager + 'tests\Preview.cs') @('/main:Preview',$embedded,$manifest)
        Invoke-PwaTest 'Preview'
    }
    if ($SetupTest -or $BuildFixtures) {
        Invoke-PwaCompile 'InstallChecks' ($common + @('src\Setup.cs','tests\Installer.cs')) @('/main:Installer','/define:INSTALLER_TEST',$embedded)
        if ($SetupTest) { Invoke-PwaTest 'InstallChecks' }
    }
    if ($Integration -or $BuildFixtures) {
        New-Item -ItemType Directory -Path 'build\lab' -Force | Out-Null
        Invoke-PwaCompile 'lab\LabWatcher' $worker @('/target:winexe','/define:LAB')
        Invoke-PwaCompile 'lab\ArenaStub' @('tests\Stub.cs') @('/target:winexe')
        Copy-Item -LiteralPath 'build\lab\ArenaStub.exe' -Destination 'build\lab\GameStub.exe' -Force
        Invoke-PwaCompile 'lab\Integration' ($common + 'tests\Integration.cs') @('/define:LAB')
        if ($Integration) { Invoke-PwaTest 'lab\Integration' }
    }
    if ($Package) { & (Join-Path $PSScriptRoot 'package.ps1') }
    Write-Output ('Built PwaAffinity.exe / SHA256 ' + (Get-FileHash -LiteralPath 'build\PwaAffinity.exe').Hash)
} finally { Pop-Location }

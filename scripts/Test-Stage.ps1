[CmdletBinding()]
param([string]$OutputDirectory = 'artifacts/test')
. (Join-Path $PSScriptRoot 'Release-Common.ps1')
$root = Split-Path -Parent $PSScriptRoot
$acceptance = Join-Path $root 'tests/DwgHealthAnalyzer.Acceptance/bin/Release/net10.0-windows/DwgHealthAnalyzer.Acceptance.exe'
$worker = Join-Path $root 'src/DwgHealthAnalyzer.App/bin/Release/net10.0-windows/worker/DwgHealthAnalyzer.Worker.exe'
$output = [IO.Path]::GetFullPath($OutputDirectory)
$fixtures = Join-Path $output 'fixtures'
New-Item -ItemType Directory -Force -Path $output | Out-Null
& $acceptance --synthetic $fixtures
if ($LASTEXITCODE -ne 0) { throw 'Synthetic fixture generation failed.' }
& $acceptance $worker (Join-Path $fixtures 'fixture.dwg') (Join-Path $fixtures 'dependency.dwg') |
    Tee-Object -FilePath (Join-Path $output 'acceptance.log')
if ($LASTEXITCODE -ne 0) { throw 'Acceptance checks failed.' }
& $acceptance --formats $worker (Join-Path $fixtures 'formats') |
    Tee-Object -FilePath (Join-Path $output 'formats.log')
if ($LASTEXITCODE -ne 0) { throw 'DWG format matrix checks failed.' }
& (Join-Path $PSScriptRoot 'Test-ReleasePolicy.ps1') |
    Tee-Object -FilePath (Join-Path $output 'release-policy.log')
& (Join-Path $PSScriptRoot 'Test-ReleaseResume.ps1') -OutputDirectory (Join-Path $output 'release-simulation') |
    Tee-Object -FilePath (Join-Path $output 'release-resume.log')

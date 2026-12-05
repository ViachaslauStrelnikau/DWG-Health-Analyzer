[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Zip,
    [Parameter(Mandatory)][string]$Drawing,
    [Parameter(Mandatory)][string]$Dependency,
    [ValidateSet('AC1015','AC1018','AC1021','AC1024','AC1027','AC1032')][string]$Format = 'AC1032',
    [string]$OutputDirectory = 'artifacts/smoke'
)
. (Join-Path $PSScriptRoot 'Release-Common.ps1')
$zipPath = (Resolve-Path -LiteralPath $Zip).Path
$drawingPath = (Resolve-Path -LiteralPath $Drawing).Path
$dependencyPath = (Resolve-Path -LiteralPath $Dependency).Path
Assert-ZipChecksum $zipPath "$zipPath.sha256"
$output = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $output | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $output)
$root = Join-Path $output 'DwgHealthAnalyzer'
$manifest = Get-Content -LiteralPath (Join-Path $root 'manifest.json') -Raw | ConvertFrom-Json
if ((Get-PortableAssetName $manifest.tag) -cne [IO.Path]::GetFileName($zipPath) -or
    (Get-ReleaseVersion $manifest.tag) -cne $manifest.version -or $manifest.rid -cne 'win-x64') {
    throw 'Manifest does not match the ZIP name and target.'
}
if (@(Get-ChildItem -LiteralPath $output -Force).Count -ne 1 -or
    @(Get-ChildItem -LiteralPath $root -Recurse -File -Filter '*.dwg').Count -ne 0) {
    throw 'Unexpected content in the portable distribution.'
}
$app = Join-Path $root 'DwgHealthAnalyzer.exe'
$worker = Join-Path $root 'worker/DwgHealthAnalyzer.Worker.exe'
foreach ($exe in @($app, $worker)) {
    $exeDir = Split-Path -Parent $exe
    $runtimeFile = [IO.Path]::ChangeExtension($exe, '.runtimeconfig.json')
    $runtimeConfig = Get-Content -LiteralPath $runtimeFile -Raw | ConvertFrom-Json
    if (!(Test-Path -LiteralPath $exe -PathType Leaf) -or
        !(Test-Path -LiteralPath (Join-Path $exeDir 'coreclr.dll') -PathType Leaf) -or
        !(Test-Path -LiteralPath (Join-Path $exeDir 'hostfxr.dll') -PathType Leaf) -or
        !$runtimeConfig.runtimeOptions.includedFrameworks) {
        throw "Missing bundled runtime for $exe."
    }
    if ((Get-Item -LiteralPath $exe).VersionInfo.ProductVersion -cne $manifest.version) {
        throw "Version does not match manifest: $exe"
    }
}
$hashBefore = (Get-FileHash -LiteralPath $drawingPath, $dependencyPath -Algorithm SHA256).Hash
$reports = Join-Path $output 'reports'
New-Item -ItemType Directory -Path $reports | Out-Null
# Deliberately point the normal .NET lookup variables outside the package.
$priorRoot = $env:DOTNET_ROOT
$priorRoot64 = $env:DOTNET_ROOT_X64
$env:DOTNET_ROOT = Join-Path $output 'absent-dotnet'
$env:DOTNET_ROOT_X64 = $env:DOTNET_ROOT
try {
    $process = Start-Process -FilePath $app -ArgumentList @('--smoke', ('"{0}"' -f $drawingPath),
        ('"{0}"' -f $reports)) -WorkingDirectory $output -WindowStyle Hidden -PassThru
    try {
        if (!$process.WaitForExit(60000)) {
            $process.Kill()
            throw 'Portable WPF smoke timed out.'
        }
        if ($process.ExitCode -ne 0) { throw "Portable WPF smoke failed ($($process.ExitCode))." }
    }
    finally { $process.Dispose() }
}
finally {
    $env:DOTNET_ROOT = $priorRoot
    $env:DOTNET_ROOT_X64 = $priorRoot64
}
$result = Get-Content -LiteralPath (Join-Path $reports 'smoke.json') -Raw | ConvertFrom-Json
$html = Get-Content -LiteralPath (Join-Path $reports 'smoke.html') -Raw
if ($result.analyzerVersion -cne $manifest.version -or $result.readerVersion -cne $manifest.reader -or
    $result.rulesetVersion -cne $manifest.ruleset -or $result.drawing.format -cne $Format -or
    $result.drawing.formatName -notlike 'DWG AutoCAD *' -or
    $result.drawing.modelEntities -ne 2 -or $result.drawing.paperEntities -ne 1 -or
    $result.drawing.xrefRecords -ne 1 -or
    @($result.findings).Count -ne 14 -or $html -notmatch '<!doctype html>' -or
    $html -notmatch 'REF-001' -or $result.xrefs[0].localStatus -cne 'found') {
    throw 'Portable output metrics, versions or report content did not match the synthetic fixture.'
}
$hashAfter = (Get-FileHash -LiteralPath $drawingPath, $dependencyPath -Algorithm SHA256).Hash
if (Compare-Object $hashBefore $hashAfter -SyncWindow 0) { throw 'The smoke inputs changed.' }
Write-Output "PASS portable WPF, worker, HTML, JSON and SHA-256 ($($manifest.tag), $Format)"

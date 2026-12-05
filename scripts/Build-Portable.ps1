[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Tag,
    [string]$OutputDirectory = 'artifacts/release',
    [string]$Commit = ''
)
. (Join-Path $PSScriptRoot 'Release-Common.ps1')
$version = Get-ReleaseVersion $Tag
$name = Get-PortableAssetName $Tag
$root = Split-Path -Parent $PSScriptRoot
$destination = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $destination | Out-Null
if (!$Commit) {
    $Commit = git -C $root rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve Git commit.' }
}
if ($Commit -cnotmatch '\A[0-9a-f]{40}\z') { throw 'Invalid commit SHA.' }

$zip = Join-Path $destination $name
$hashFile = "$zip.sha256"
if ((Test-Path -LiteralPath $zip) -or (Test-Path -LiteralPath $hashFile)) {
    throw 'The output directory already contains this ZIP or checksum.'
}
$work = Join-Path $destination ("work-" + [guid]::NewGuid().ToString('N'))
$staging = Join-Path $work 'DwgHealthAnalyzer'
$workerOutput = Join-Path $staging 'worker'
New-Item -ItemType Directory -Path $workerOutput -Force | Out-Null
$appProject = Join-Path $root 'src/DwgHealthAnalyzer.App/DwgHealthAnalyzer.App.csproj'
$workerProject = Join-Path $root 'src/DwgHealthAnalyzer.Worker/DwgHealthAnalyzer.Worker.csproj'
$properties = @("-p:Version=$version", "-p:InformationalVersion=$version",
    '-p:IncludeSourceRevisionInInformationalVersion=false', '-p:PublishTrimmed=false',
    '-p:PublishSingleFile=false', '-p:PublishAot=false', '-p:SelfContained=true', '-p:DebugType=None')
foreach ($project in @($appProject, $workerProject)) {
    Invoke-Dotnet @('restore', $project, '--locked-mode', '-r', 'win-x64', '-m:1', '-p:SelfContained=true')
    $output = if ($project -eq $appProject) { $staging } else { $workerOutput }
    Invoke-Dotnet (@('publish', $project, '--no-restore', '-c', 'Release', '-r', 'win-x64',
        '--self-contained', 'true', '-o', $output, '-m:1') + $properties)
}

Copy-Item -LiteralPath (Join-Path $root 'README.md'), (Join-Path $root 'THIRD-PARTY-NOTICES.txt') -Destination $staging
$docsOutput = Join-Path $staging 'docs'
New-Item -ItemType Directory -Path $docsOutput | Out-Null
foreach ($file in @('parser-capabilities.md', 'implementation-status.md', 'release.md')) {
    Copy-Item -LiteralPath (Join-Path $root "docs/$file") -Destination $docsOutput
}
$ruleOutput = Join-Path $staging 'rules'
New-Item -ItemType Directory -Path $ruleOutput | Out-Null
foreach ($file in @('p0-profile.json', 'p0-recommendations.ru.json')) {
    Copy-Item -LiteralPath (Join-Path $root "rules/$file") -Destination $ruleOutput
}

$runtime = (Get-Content -LiteralPath (Join-Path $staging 'DwgHealthAnalyzer.runtimeconfig.json') -Raw |
    ConvertFrom-Json).runtimeOptions.includedFrameworks
$assets = Get-Content -LiteralPath (Join-Path (Split-Path -Parent $appProject) 'obj/project.assets.json') -Raw | ConvertFrom-Json
$licenseOutput = Join-Path $staging 'licenses'
New-Item -ItemType Directory -Path $licenseOutput | Out-Null
foreach ($framework in $runtime) {
    $package = $framework.name.ToLowerInvariant() + '.runtime.win-x64'
    $packageSource = $assets.packageFolders.PSObject.Properties.Name | ForEach-Object {
        Join-Path $_ "$package/$($framework.version)"
    } | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
    if (!$packageSource) { throw "Runtime package for $($framework.name) is missing." }
    $notices = @(Get-ChildItem -LiteralPath $packageSource -File | Where-Object {
        $_.Name -match '(?i)^license(?:\.txt)?$|^third.?party.?notices\.txt$'
    })
    if ($notices.Count -eq 0) { throw "Missing runtime notices for $($framework.name)." }
    foreach ($notice in $notices) {
        Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $licenseOutput "$($framework.name)-$($notice.Name)")
    }
}

[xml]$packages = Get-Content -LiteralPath (Join-Path $root 'Directory.Packages.props') -Raw
$reader = @($packages.Project.ItemGroup.PackageVersion | Where-Object { $_.Include -eq 'ACadSharp' })
if ($reader.Count -ne 1 -or $reader[0].Version -notmatch '\A\[([0-9]+\.[0-9]+\.[0-9]+)\]\z') {
    throw 'The ACadSharp version must be pinned.'
}
$readerVersion = $Matches[1]
$rulesetLine = Select-String -LiteralPath (Join-Path $root 'src/DwgHealthAnalyzer.Core/RuleEngine.cs') -Pattern 'const string Version = "([0-9]+\.[0-9]+\.[0-9]+)"'
if (@($rulesetLine).Count -ne 1) { throw 'Cannot identify the ruleset version.' }
[ordered]@{
    version = $version
    tag = $Tag
    commit = $Commit
    reader = $readerVersion
    ruleset = $rulesetLine.Matches[0].Groups[1].Value
    rid = 'win-x64'
    runtime = @($runtime)
} | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $staging 'manifest.json') -Encoding utf8

Add-Type -AssemblyName System.IO.Compression.FileSystem
$temporaryZip = Join-Path $work 'portable.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($staging, $temporaryZip, [IO.Compression.CompressionLevel]::Optimal, $true)
[IO.File]::Move($temporaryZip, $zip)
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $name" | Set-Content -LiteralPath $hashFile -Encoding ascii
Write-Output "ZIP: $zip"
Write-Output "SHA-256: $hash"

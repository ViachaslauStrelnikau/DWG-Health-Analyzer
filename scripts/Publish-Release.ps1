[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$Repository,
    [Parameter(Mandatory)][string]$RunId,
    [Parameter(Mandatory)][string]$Commit
)
. (Join-Path $PSScriptRoot 'Release-Common.ps1')
. (Join-Path $PSScriptRoot 'Release-Policy.ps1')
$version = Get-ReleaseVersion $Tag
$isPrerelease = ($version.Split('+')[0]).Contains('-')
if ($Repository -cnotmatch '\A[\w.-]+/[\w.-]+\z' -or
    $RunId -cnotmatch '\A[0-9]+\z' -or $Commit -cnotmatch '\A[0-9a-f]{40}\z') {
    throw 'Invalid release provenance.'
}

$root = (Resolve-Path -LiteralPath $Directory).Path
$name = Get-PortableAssetName $Tag
$zip = Join-Path $root $name
$hash = "$zip.sha256"
Assert-ZipChecksum $zip $hash
$manifest = Read-PortableManifest $zip
if ($manifest.version -cne $version -or $manifest.tag -cne $Tag -or
    $manifest.commit -cne $Commit -or $manifest.rid -cne 'win-x64') {
    throw 'Portable ZIP provenance does not match the verified commit and tag.'
}
$marker = "<!-- dwg-release:$($Repository):$($RunId):$Commit -->"
$expected = foreach ($path in @($zip, $hash)) {
    [pscustomobject]@{
        Name = [IO.Path]::GetFileName($path)
        Path = $path
        Digest = 'sha256:' + (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        Size = (Get-Item -LiteralPath $path).Length
    }
}

function Invoke-Gh([string[]]$Arguments) {
    $output = & gh @Arguments
    if ($LASTEXITCODE -ne 0) { throw "gh $($Arguments[0]) failed ($LASTEXITCODE)." }
    return $output
}

function Find-TagRelease {
    $response = Invoke-Gh @('api', "repos/$Repository/releases?per_page=100", '--paginate', '--slurp')
    $pages = ConvertFrom-Json -InputObject ($response -join [Environment]::NewLine) -NoEnumerate
    $matches = @(foreach ($page in $pages) {
        foreach ($release in $page) {
            if ($release.tag_name -ceq $Tag) { $release }
        }
    })
    if ($matches.Count -gt 1) { throw 'Multiple GitHub releases exist for this tag.' }
    if ($matches.Count -eq 1) { return $matches[0] }
    return $null
}

$encodedTag = [uri]::EscapeDataString($Tag)
$remoteCommit = Invoke-Gh @('api', "repos/$Repository/commits/$encodedTag", '--jq', '.sha')
if ($remoteCommit -cne $Commit) { throw 'GitHub tag does not resolve to the checked commit.' }

$release = Find-TagRelease
if ((Get-DraftAction $release $marker $isPrerelease) -ceq 'create') {
    $notes = $marker
    if ($isPrerelease) {
        $notes += [Environment]::NewLine + [Environment]::NewLine +
            "Предварительная версия для Windows 11 x64 и DWG от AC1015 до AC1032. " +
            "Полнота исходных ссылок, пригодность записей к очистке и все пользовательские классы не подтверждены."
    }
    $options = @('release','create',$Tag,'--repo',$Repository,'--verify-tag','--generate-notes',
        '--draft','--notes',$notes,'--title',"DWG Health Analyzer $Tag")
    if ($isPrerelease) { $options += @('--prerelease','--latest=false') }
    Invoke-Gh ($options + @($zip, $hash)) | Write-Output
}
$release = Find-TagRelease
if ((Get-DraftAction $release $marker $isPrerelease) -cne 'resume') { throw 'Expected an owned draft.' }

if (@($release.assets | Where-Object { $_.name -cnotin $expected.Name }).Count -ne 0) {
    throw 'Unexpected asset in the owned draft.'
}
foreach ($file in $expected) {
    $asset = $release.assets | Where-Object { $_.name -ceq $file.Name } | Select-Object -First 1
    $state = Get-AssetState $asset $file.Digest $file.Size
    if ($state -ceq 'starter') {
        # GitHub can leave a zero-byte starter asset after an interrupted upload.
        $current = Find-TagRelease
        if ((Get-DraftAction $current $marker $isPrerelease) -cne 'resume' -or
            !($current.assets | Where-Object { $_.id -eq $asset.id -and $_.state -ceq 'starter' })) {
            throw 'The interrupted asset changed while preparing a retry.'
        }
        Invoke-Gh @('api', '--method','DELETE',"repos/$Repository/releases/assets/$($asset.id)") | Out-Null
        $state = 'missing'
    }
    if ($state -ceq 'missing') {
        Invoke-Gh @('release','upload',$Tag,$file.Path,'--repo',$Repository) | Write-Output
    }
}

$verified = Find-TagRelease
if ((Get-DraftAction $verified $marker $isPrerelease) -cne 'resume' -or @($verified.assets).Count -ne 2) {
    throw 'The draft does not contain exactly two assets.'
}
foreach ($file in $expected) {
    $asset = $verified.assets | Where-Object { $_.name -ceq $file.Name } | Select-Object -First 1
    if ((Get-AssetState $asset $file.Digest $file.Size) -cne 'verified') {
        throw "Uploaded asset did not verify: $($file.Name)"
    }
}

$latest = if ($isPrerelease) { '--latest=false' } else { '--latest=true' }
Invoke-Gh @('release','edit',$Tag,'--repo',$Repository,'--draft=false',$latest) | Write-Output

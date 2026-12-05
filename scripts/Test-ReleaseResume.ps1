param([Parameter(Mandatory)][string]$OutputDirectory)
. (Join-Path $PSScriptRoot 'Release-Common.ps1')
$dir = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $dir | Out-Null
$tag = 'v0.5.0-preview.1'
$repository = 'fixture/repository'
$commit = '0123456789abcdef0123456789abcdef01234567'
$filename = Get-PortableAssetName $tag
$zip = Join-Path $dir $filename
$package = Join-Path $dir 'DwgHealthAnalyzer'
New-Item -ItemType Directory -Path $package | Out-Null
@{tag = $tag; version = (Get-ReleaseVersion $tag); commit = $commit; rid = 'win-x64'} |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $package 'manifest.json')
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($package, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)
$checksum = (Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant()
Set-Content -LiteralPath "$zip.sha256" -Value "$checksum  $filename" -Encoding ascii

# A scoped stand-in for gh. No API requests or changes to a repository.
$simulation = [pscustomobject]@{ Release = $null; Created = 0; Deleted = 0; Uploaded = 0; Published = 0 }
function New-UploadedAsset([string]$Path) {
    return [pscustomobject]@{
        id = 1
        name = [IO.Path]::GetFileName($Path)
        state = 'uploaded'
        digest = 'sha256:' + (Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant()
        size = (Get-Item -LiteralPath $Path).Length
    }
}
function gh {
    $global:LASTEXITCODE = 0
    switch ($args[0]) {
        'api' {
            if ($args[1] -eq '--method') {
                if ($args[2] -ne 'DELETE' -or ($args[3] -notlike '*/assets/2') -or !$simulation.Release.draft) {
                    throw 'Unexpected simulated deletion.'
                }
                $simulation.Deleted++
                $simulation.Release.assets = @($simulation.Release.assets | Where-Object id -ne 2)
                return
            }
            if ($args[1] -like '*/commits/*') { return $commit }
            if ($null -eq $simulation.Release) { return '[[]]' }
            return ConvertTo-Json -InputObject (, @($simulation.Release)) -Depth 10 -Compress
        }
        'release' {
            switch ($args[1]) {
                'create' {
                    $simulation.Created++
                    $notesIndex = [array]::IndexOf($args, '--notes')
                    $simulation.Release = [pscustomobject]@{
                        tag_name = $tag
                        draft = $true
                        prerelease = $true
                        body = $args[$notesIndex + 1]
                        assets = @(
                            (New-UploadedAsset $zip),
                            [pscustomobject]@{ id = 2; state = 'starter'; name = "$filename.sha256" }
                        )
                    }
                    $global:LASTEXITCODE = 1
                    return
                }
                'upload' {
                    if (!$simulation.Release.draft) { throw 'Upload into a published release.' }
                    $simulation.Uploaded++
                    $simulation.Release.assets += New-UploadedAsset $args[3]
                    return
                }
                'edit' {
                    if ($args -cnotcontains '--latest=false' -or $args -cnotcontains '--draft=false' -or
                        !$simulation.Release.draft -or @($simulation.Release.assets).Count -ne 2) {
                        throw 'Unverified or incorrect simulated publication.'
                    }
                    $simulation.Published++
                    $simulation.Release.draft = $false
                    return
                }
            }
        }
    }
    throw "Unexpected gh call: $args"
}

$parameters = @{ Tag = $tag; Directory = $dir; Repository = $repository; RunId = '123'; Commit = $commit }
$publish = Join-Path $PSScriptRoot 'Publish-Release.ps1'
try {
    & $publish @parameters
    throw 'Expected an interrupted upload.'
}
catch {
    if ($_.Exception.Message -cne 'gh release failed (1).') { throw }
}
if ($simulation.Created -ne 1 -or $simulation.Published -ne 0 -or !$simulation.Release.draft) {
    throw 'The simulated interrupted upload did not leave an owned draft.'
}
& $publish @parameters
if ($simulation.Created -ne 1 -or $simulation.Deleted -ne 1 -or
    $simulation.Uploaded -ne 1 -or $simulation.Published -ne 1 -or $simulation.Release.draft) {
    throw 'The retry failed to reuse the verified asset, replace only the starter and publish once.'
}
try {
    & $publish @parameters
    throw 'Expected rejection of an already published release.'
}
catch {
    if ($_.Exception.Message -cne 'The tag already has a published release.') { throw }
}
Write-Output 'PASS interrupted upload leaves a draft; retry resumes once and published assets stay untouched.'

. (Join-Path $PSScriptRoot 'Release-Common.ps1')
. (Join-Path $PSScriptRoot 'Release-Policy.ps1')

function Assert([bool]$Condition, [string]$Name) {
    if (!$Condition) { throw "Failed: $Name" }
    Write-Output "PASS $Name"
}

foreach ($tag in @('v0.5.0-preview.1', 'v1.0.0', 'v1.2.3-1a.0+build.03')) {
    Assert ((Get-ReleaseVersion $tag) -ceq $tag.Substring(1)) "SemVer $tag"
}
foreach ($tag in @('1.0.0', 'v1.01.0', 'v1.0', 'v1.0.0-01', 'v1.0.0-beta..1', 'v1.0.0+', ('v1.0.0' + [char]10))) {
    $rejected = $false
    try { [void](Get-ReleaseVersion $tag) } catch { $rejected = $true }
    Assert $rejected 'invalid SemVer'
}
$marker = '<!-- dwg-release:repo:run:sha -->'
$draft = [pscustomobject]@{draft = $true; prerelease = $true; body = "$marker notes"}
Assert ((Get-DraftAction $null $marker $true) -ceq 'create') 'first release creates draft'
Assert ((Get-DraftAction $draft $marker $true) -ceq 'resume') 'an interrupted owned draft can resume'
$missing = Get-AssetState $null 'sha256:expected' 123
$starter = Get-AssetState ([pscustomobject]@{ state = 'starter' }) 'sha256:expected' 123
$verifiedAsset = [pscustomobject]@{ state = 'uploaded'; digest = 'sha256:expected'; size = 123; name = 'portable.zip' }
$existing = Get-AssetState $verifiedAsset 'sha256:expected' 123
Assert ($missing -ceq 'missing' -and $starter -ceq 'starter' -and $existing -ceq 'verified') 'resume with missing, interrupted and already verified assets'

foreach ($case in @('foreign', 'published', 'invalid_digest')) {
    $rejected = $false
    try {
        switch ($case) {
            'foreign' { [void](Get-DraftAction $draft '<!-- another run -->' $true) }
            'published' {
                $draft.draft = $false
                [void](Get-DraftAction $draft $marker $true)
            }
            'invalid_digest' { [void](Get-AssetState $verifiedAsset 'sha256:different' 123) }
        }
    }
    catch { $rejected = $true }
    Assert $rejected "release gate rejects $case"
}

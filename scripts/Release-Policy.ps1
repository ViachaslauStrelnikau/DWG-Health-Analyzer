function Get-DraftAction($Release, [string]$Marker, [bool]$Prerelease) {
    if ($null -eq $Release) { return 'create' }
    if (!$Release.draft) { throw 'The tag already has a published release.' }
    if (![string]$Release.body -or !$Release.body.Contains($Marker) -or
        [bool]$Release.prerelease -ne $Prerelease) {
        throw 'The draft does not belong to this workflow run.'
    }
    return 'resume'
}

function Get-AssetState($Asset, [string]$Digest, [long]$Length) {
    if ($null -eq $Asset) { return 'missing' }
    if ($Asset.state -ceq 'starter') { return 'starter' }
    if ($Asset.state -ceq 'uploaded' -and $Asset.digest -ceq $Digest -and $Asset.size -eq $Length) {
        return 'verified'
    }
    throw "A draft asset has unexpected content: $($Asset.name)"
}

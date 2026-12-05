Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-ReleaseVersion([string]$Tag) {
    $number = '(?:0|[1-9][0-9]*)'
    $pre = '(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)'
    $meta = '[0-9A-Za-z-]+'
    if ($Tag -cnotmatch "\Av$number\.$number\.$number(?:-$pre(?:\.$pre)*)?(?:\+$meta(?:\.$meta)*)?\z") {
        throw "Expected a v-prefixed SemVer tag: $Tag"
    }
    return $Tag.Substring(1)
}

function Get-PortableAssetName([string]$Tag) {
    [void](Get-ReleaseVersion $Tag)
    return "DwgHealthAnalyzer-$Tag-win-x64-portable.zip"
}

function Assert-ZipChecksum([string]$Zip, [string]$Checksum) {
    $fileName = [IO.Path]::GetFileName($Zip)
    $line = (Get-Content -LiteralPath $Checksum -Raw).TrimEnd()
    $pattern = '\A([0-9a-f]{64})  ' + [regex]::Escape($fileName) + '\z'
    if ($line -cnotmatch $pattern) { throw 'Malformed checksum sidecar.' }
    $expected = $Matches[1]
    if ((Get-FileHash -LiteralPath $Zip -Algorithm SHA256).Hash -ine $expected) {
        throw 'Portable ZIP SHA-256 mismatch.'
    }
}

function Read-PortableManifest([string]$Zip) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($Zip)
    try {
        $entries = @($archive.Entries | Where-Object FullName -ceq 'DwgHealthAnalyzer/manifest.json')
        if ($entries.Count -ne 1 -or $entries[0].Length -gt 16384) { throw 'Invalid portable manifest.' }
        $reader = [IO.StreamReader]::new($entries[0].Open())
        try { return ConvertFrom-Json -InputObject ($reader.ReadToEnd()) }
        finally { $reader.Dispose() }
    }
    finally { $archive.Dispose() }
}

function Invoke-Dotnet([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments[0]) failed ($LASTEXITCODE)." }
}

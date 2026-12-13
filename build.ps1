#Requires -Version 7.0
param([string]$PackageSource, [string]$Tag, [switch]$PortableOnly)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $version = ([xml](Get-Content -Raw 'Pult\Pult.csproj')).Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+$' -or ($Tag -and $Tag -cne "v$version")) {
        throw "Expected tag v$version, got $Tag"
    }
    $out = Join-Path $PSScriptRoot "artifacts\stage\$version\PULT"
    $release = Join-Path $PSScriptRoot "artifacts\release\$version"
    $null = New-Item -ItemType Directory -Force -Path $release
    $sourceArgs = @()
    if ($PackageSource) { $sourceArgs = @('--source', $PackageSource) }
    $expected = '809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A'
    if ((Get-FileHash 'Pult\Vendor\PresentMon.exe').Hash -ne $expected) {
        throw 'PresentMon checksum mismatch'
    }
    dotnet publish Pult\Pult.csproj -m:1 -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:UseSharedCompilation=false @sourceArgs -o $out
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
    Copy-Item -LiteralPath 'README.md' -Destination $out
    $null = New-Item -ItemType Directory -Force -Path "$out\docs"
    Copy-Item -LiteralPath 'docs\editor.png' -Destination "$out\docs"
    # Only pack known files. A previous publish directory may contain local data.
    $files = @('Pult.exe','README.md','docs\editor.png','Vendor\PresentMon.exe','Vendor\PresentMon-LICENSE.txt',
        'Vendor\NET-LICENSE.txt','Vendor\NET-THIRD-PARTY-NOTICES.txt','Vendor\Desktop-LICENSE.txt')
    if ((Get-FileHash -LiteralPath "$out\Vendor\PresentMon.exe").Hash -ne $expected) {
        throw 'Unexpected published copy of PresentMon'
    }
    $archive = Join-Path $release "PULT-$version-win-x64-Portable.zip"
    $stream = [System.IO.File]::Create($archive)
    try {
        $zip = [System.IO.Compression.ZipArchive]::new($stream, 'Create')
        try {
            foreach ($file in $files) {
                $entry = 'PULT/' + $file.Replace('\','/')
                $null = [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $zip, (Join-Path $out $file), $entry, 'Fastest')
            }
        } finally { $zip.Dispose() }
    } finally { $stream.Dispose() }
    $packages = @($archive)
    if (!$PortableOnly) {
        $compiler = & .\installer\Get-InnoSetup.ps1
        & $compiler /Q "/DProductVersion=$version" "/O$release" 'installer\PULT.iss'
        if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed' }
        $packages += Join-Path $release "PULT-$version-win-x64-Setup.exe"
    }
    $checksums = foreach ($path in $packages) {
        $item = Get-FileHash -LiteralPath $path
        '{0}  {1}' -f $item.Hash.ToLowerInvariant(), (Split-Path $path -Leaf)
    }
    $checksums | Set-Content -LiteralPath "$release\SHA256SUMS.txt" -Encoding ascii
    $checksums
    Write-Host "Release output: $release"
}
finally { Pop-Location }

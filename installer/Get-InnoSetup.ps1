#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$version = '6.7.4'
$expected = 'A549929319F9120716677C685535CA4671E4B937B5FDC87E2585F32D8EB30E8C'
$tools = Join-Path (Split-Path $PSScriptRoot) 'artifacts\tools'
$dir = Join-Path $tools "inno-$version"
$setup = Join-Path $tools "innosetup-$version.exe"
$compiler = Join-Path $dir 'ISCC.exe'
if (Test-Path -LiteralPath $compiler -PathType Leaf) { return $compiler }

$null = New-Item -ItemType Directory -Force -Path $tools
if (!(Test-Path -LiteralPath $setup -PathType Leaf) -or (Get-FileHash -LiteralPath $setup).Hash -ne $expected) {
    $tag = 'is-' + $version.Replace('.', '_')
    $url = "https://github.com/jrsoftware/issrc/releases/download/$tag/innosetup-$version.exe"
    Invoke-WebRequest -Uri $url -OutFile $setup -TimeoutSec 120
}
if ((Get-FileHash -LiteralPath $setup).Hash -ne $expected) { throw 'Inno Setup SHA-256 mismatch' }
$signature = Get-AuthenticodeSignature -LiteralPath $setup
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'Pyrsys B\.V\.') {
    throw 'Inno Setup publisher verification failed'
}
$argsList = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CURRENTUSER', '/PORTABLE=1',
    '/NOICONS', "/DIR=""$dir""")
$process = Start-Process -FilePath $setup -WindowStyle Hidden -ArgumentList $argsList -Wait -PassThru
if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $compiler)) {
    throw "Failed to unpack Inno Setup ($($process.ExitCode))"
}
return $compiler

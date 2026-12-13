#Requires -Version 7.0
param([switch]$Launch)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$version = ([xml](Get-Content -Raw -LiteralPath "$root\Pult\Pult.csproj")).Project.PropertyGroup.Version
$release = "$root\artifacts\release\$version"
$setup = "$release\PULT-$version-win-x64-Setup.exe"
$portable = "$release\PULT-$version-win-x64-Portable.zip"
$staging = "$root\artifacts\stage\$version\PULT"
$registry = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{AAB2F8C0-1E2A-4C3B-8468-6C3D7F3E2AE4}_is1'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'PULT.lnk'
$startup = Join-Path ([Environment]::GetFolderPath('Startup')) 'PULT.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'PULT.lnk'
foreach ($item in @($registry,$link,$startup,$desktop)) {
    if (Test-Path -LiteralPath $item) { throw "Existing PULT installation or shortcut, test skipped: $item" }
}
if ($Launch -and (Get-Process -Name Pult -ErrorAction SilentlyContinue)) { throw 'Close PULT before testing launch' }
if ($Launch -and (Test-Path -LiteralPath "$env:LOCALAPPDATA\Pult\settings.json")) {
    throw 'Use a clean account to test application launch without touching existing user settings'
}
$checksums = @(Get-Content -LiteralPath "$release\SHA256SUMS.txt")
if ($checksums.Count -ne 2) { throw 'Missing checksums' }
foreach ($package in @($setup,$portable)) {
    if ($checksums -notcontains "$((Get-FileHash -LiteralPath $package).Hash)  $(Split-Path $package -Leaf)") {
        throw "Package hash mismatch: $package"
    }
}
$files = @(Get-ChildItem -LiteralPath $staging -File -Recurse)
$archive = [System.IO.Compression.ZipFile]::OpenRead($portable)
try {
    if ($archive.Entries.Count -ne $files.Count) { throw 'Unexpected portable package contents' }
    foreach ($file in $files) {
        $relative = [IO.Path]::GetRelativePath($staging,$file.FullName).Replace('\','/')
        $stream = $archive.GetEntry("PULT/$relative").Open()
        try {
            if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
                throw "Portable file mismatch: $relative"
            }
        } finally { $stream.Dispose() }
    }
    Write-Host 'Portable package OK'
} finally { $archive.Dispose() }
$target = Join-Path $root "artifacts\test-$([guid]::NewGuid().ToString('N'))"
$uninstall = Join-Path $target 'unins000.exe'
function Invoke-PultSetup([string]$Path, [string[]]$ExtraOptions) {
    $options = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/LANG=ru') + $ExtraOptions
    $p = Start-Process -FilePath $Path -ArgumentList $options -WindowStyle Hidden -PassThru -Wait
    if ($p.ExitCode -ne 0) { throw "Setup failed ($($p.ExitCode))" }
}
try {
    foreach ($phase in @('Install', 'Reinstall')) {
        Invoke-PultSetup $setup @("/DIR=""$target""",'/MERGETASKS=!desktopicon,!startup','/NOCLOSEAPPLICATIONS')
        $entry = Get-ItemProperty -LiteralPath $registry
        if ($entry.DisplayVersion -ne $version -or $entry.InstallLocation.TrimEnd('\') -ne $target) {
            throw 'Unexpected installation metadata'
        }
        foreach ($file in $files) {
            $name = [IO.Path]::GetRelativePath($staging, $file.FullName)
            if ((Get-FileHash -LiteralPath "$target\$name").Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
                throw "Installed file mismatch: $name"
            }
        }
        if (!(Test-Path -LiteralPath $link) -or (Test-Path -LiteralPath $startup) -or (Test-Path -LiteralPath $desktop)) {
            throw 'Unexpected shortcuts'
        }
        Write-Host "$phase OK"
    }
    # Exercise the installed executable as a separate worker, without elevation or capture.
    $id = [guid]::NewGuid().ToString('N')
    $pipe = [IO.Pipes.NamedPipeServerStream]::new("Pult.Frames.$id",'InOut',1,'Byte','Asynchronous,CurrentUserOnly')
    $timeout = [Threading.CancellationTokenSource]::new(20000)
    try {
        $worker = Start-Process -FilePath "$target\Pult.exe" -ArgumentList @('--frame-worker',$id,$PID) -WindowStyle Hidden -PassThru
        $null = $pipe.WaitForConnectionAsync($timeout.Token).GetAwaiter().GetResult()
        $pipe.WriteByte(0)
        $header = [byte[]]::new(4)
        $null = $pipe.ReadExactlyAsync($header,0,4,$timeout.Token).AsTask().GetAwaiter().GetResult()
        $length = [BitConverter]::ToInt32($header,0)
        if ($length -lt 1 -or $length -gt 2048) { throw 'Invalid worker response size' }
        $data = [byte[]]::new($length)
        $null = $pipe.ReadExactlyAsync($data,0,$length,$timeout.Token).AsTask().GetAwaiter().GetResult()
        $reply = [Text.Encoding]::UTF8.GetString($data) | ConvertFrom-Json
        if (!$reply.Status -or $null -ne $reply.Data) { throw 'Unexpected worker response' }
    } finally { $pipe.Dispose(); $timeout.Dispose() }
    if (!$worker.WaitForExit(8000) -or $worker.ExitCode -ne 0) { throw 'FPS worker did not exit cleanly' }
    Write-Host 'Installed FPS worker launch, IPC and exit OK'
    if ($Launch) {
        $p = Start-Process -FilePath "$target\Pult.exe" -WindowStyle Hidden -PassThru
        $null = $p.WaitForInputIdle(15000)
        Start-Sleep -Seconds 3
        $p.Refresh()
        if ($p.HasExited -or !$p.MainWindowHandle -or !$p.Responding) { throw 'Editor did not start' }
        if (!$p.CloseMainWindow() -or !$p.WaitForExit(12000) -or $p.ExitCode -ne 0) { throw 'Editor did not exit cleanly' }
        Write-Host 'Installed editor launch and exit OK'
    }
}
finally {
    if (Test-Path -LiteralPath $uninstall -PathType Leaf) {
        Invoke-PultSetup $uninstall @()
        for ($i=0; $i -lt 50 -and (Test-Path -LiteralPath $target); $i++) { Start-Sleep -Milliseconds 100 }
    }
}
foreach ($item in @($registry,$link,$startup,$desktop,$target)) {
    if (Test-Path -LiteralPath $item) { throw "Uninstall left an item: $item" }
}
Write-Host 'Uninstall OK'

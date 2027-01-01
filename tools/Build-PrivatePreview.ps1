#requires -Version 7.4
# Run from PowerShell 7.4+ on Windows x64. No publishing, firmware access or GUI launch.
[CmdletBinding()]
param([switch]$Release)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$id = $(if ($Release) { 'release-' } else { 'preview-' }) + [Guid]::NewGuid().ToString('N')
$work = Join-Path 'D:\BuildWork\Mean-Hamster\HamsterWeazle' $id
$temp = Join-Path 'D:\BuildWork\Temp' ('HamsterWeazle-' + $id)
if (!(Test-Path -LiteralPath 'D:\BuildWork' -PathType Container)) { throw 'D:\BuildWork is required.' }
foreach ($path in $work,$temp) {
    $parent = [IO.DirectoryInfo]::new($path)
    while ($null -ne $parent) {
        if ($parent.Exists -and ($parent.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Unexpected link $parent" }
        $parent = $parent.Parent
    }
    New-Item -ItemType Directory -Path $path | Out-Null
}
Write-Output "Working directory $work"
Write-Output "Temporary directory $temp"
$env:TEMP = $env:TMP = $temp
$env:DOTNET_CLI_HOME = "$work\dotnet"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:UseSharedCompilation = 'false'
$env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
$env:NUGET_PACKAGES = "$work\packages"
$env:NUGET_HTTP_CACHE_PATH = "$work\http"
$env:NUGET_PLUGINS_CACHE_PATH = "$work\plugins"
$env:NUGET_SCRATCH = "$temp\NuGet"
$env:PYTHONDONTWRITEBYTECODE = '1'
$env:GH_NO_UPDATE_NOTIFIER = '1'
$env:GH_PROMPT_DISABLED = '1'
$env:HAMSTERWEAZLE_SMOKE_EVIDENCE_DIR = "$work\evidence"
$env:HAMSTERWEAZLE_SMOKE_LIVE_UPDATES = '0'
$env:HAMSTERWEAZLE_FAT12_FIXTURE = ''
$dist = "$work\Windows"
$src = "$work\src"
$stableZip = "$work\stable.zip"
$devZip = Join-Path $root 'PrivateInputs\Greaseweazle\greaseweazle-1.24.dev23+g623f6d369-win64.zip'
$stableHash = 'f409ae2411506eacecd60915c361c7bfa7293795e3e488fad4927ddd7d146464'
$devHash = '8f7b1bd251ed420d377efa8615479cee5049f5e6cb54705e5b05068781239f69'
if (!(Test-Path -LiteralPath $devZip)) {
    $devZip = "$work\development.zip"
    # GitHub CLI needs read access. This artifact can expire.
    gh api repos/keirf/greaseweazle/actions/artifacts/17017677777/zip > $devZip
    if ($LASTEXITCODE) { throw 'Restore the pinned CI ZIP in PrivateInputs\Greaseweazle. See PREVIEW.md.' }
}
if ((Get-FileHash -LiteralPath $devZip).Hash -ne $devHash) { throw 'Development archive mismatch.' }
$localStable = Join-Path $root 'PrivateInputs\Greaseweazle\greaseweazle-1.23-win64.zip'
if (Test-Path -LiteralPath $localStable) {
    $stableZip = $localStable
} else {
    curl.exe -fsSL --retry 2 --max-time 300 'https://github.com/keirf/greaseweazle/releases/download/v1.23/greaseweazle-1.23-win64.zip' -o $stableZip
    if ($LASTEXITCODE) { throw 'Stable archive download failed.' }
}
if ((Get-FileHash -LiteralPath $stableZip).Hash -ne $stableHash) { throw 'Stable archive mismatch.' }
$inputs = git -C $root ls-files -- Core Mac HamsterWeazle SharedUI 'Stage/diskdefs*.cfg' tests LICENSE
if ($LASTEXITCODE -or !$inputs) { throw 'Cannot enumerate maintained source.' }
foreach ($file in $inputs) {
    $to = Join-Path $src $file
    [IO.Directory]::CreateDirectory((Split-Path $to -Parent)) | Out-Null
    Copy-Item -LiteralPath (Join-Path $root $file) -Destination $to
}
Push-Location $src
try {
    foreach ($project in 'Mac\HamsterWeazle.csproj','tests\ImageToolsSmoke\ImageToolsSmoke.csproj','tests\DmkRoutingSmoke\DmkRoutingSmoke.csproj') {
        dotnet build $project -c Release --nologo -v:q -p:NuGetAudit=false
        if ($LASTEXITCODE) { throw "Build failed for $project" }
    }
    dotnet publish 'HamsterWeazle\HamsterWeazle.csproj' -c Release -r win-x64 --self-contained false -o $dist --nologo -p:NuGetAudit=false
    if ($LASTEXITCODE) { throw 'Windows publish failed.' }
    Expand-Archive -LiteralPath $stableZip -DestinationPath "$work\stable"
    Copy-Item -LiteralPath "$work\stable\greaseweazle-1.23" -Destination "$dist\greaseweazle" -Recurse
    Expand-Archive -LiteralPath $devZip -DestinationPath "$dist\gw-preview"
    $env:HAMSTERWEAZLE_GW_STABLE = "$dist\greaseweazle\gw.exe"
    $env:HAMSTERWEAZLE_GW_PREVIEW = "$dist\gw-preview\gw.exe"
    foreach ($file in 'LICENSE','PREVIEW.md','HamsterWeazle\Assets\Fonts\DSEG-LICENSE.txt') {
        Copy-Item -LiteralPath (Join-Path $root $file) -Destination $dist
    }
    foreach ($file in 'HamsterWeazle.exe','greaseweazle\gw.exe','gw-preview\gw.exe') {
        $reader = [IO.BinaryReader]::new([IO.File]::OpenRead((Join-Path $dist $file)))
        try {
            $reader.BaseStream.Position = 0x3c
            $reader.BaseStream.Position = $reader.ReadUInt32() + 4
            if ($reader.ReadUInt16() -ne 0x8664) { throw "Wrong platform for $file" }
        } finally { $reader.Dispose() }
    }
    foreach ($test in 'ImageToolsSmoke','DmkRoutingSmoke') {
        $app = Get-ChildItem -LiteralPath "tests\$test\bin\Release" -Recurse -File -Filter "$test.exe"
        if ($app.Count -ne 1) { throw "Missing or ambiguous $test program" }
        & $app.FullName | Tee-Object -FilePath "$work\$test.log"
        if ($LASTEXITCODE) { throw "$test failed" }
    }
    $files = Get-ChildItem -LiteralPath $dist -File -Recurse | Sort-Object FullName
    $files | ForEach-Object { (Get-FileHash -LiteralPath $_.FullName).Hash + '  ' + [IO.Path]::GetRelativePath($dist, $_.FullName) } |
        Set-Content -LiteralPath "$work\SHA256SUMS.txt" -Encoding utf8
    if ($Release) {
        # Preserve the tested single-file updater contract. Both gw distributions
        # are fixtures only and must stay outside the public download.
        $releaseDir = New-Item -Type Directory -Path "$work\public"
        $exe = Join-Path $releaseDir.FullName 'HamsterWeazle-Windows.exe'
        Copy-Item -LiteralPath "$dist\HamsterWeazle.exe" -Destination $exe
        if ((Get-FileHash $exe).Hash -ne (Get-FileHash "$dist\HamsterWeazle.exe").Hash) { throw 'Release copy mismatch' }
        Get-FileHash -LiteralPath $exe | Format-List
    } else { Write-Output "Private Windows build passed in $dist" }
} finally { Pop-Location }

# Windows x64, PowerShell 7+, .NET SDK 10. Run from a trusted checkout.
[CmdletBinding()]
param([switch]$Test,[switch]$Offline,[switch]$NetworkTests,[switch]$PrepareOnly)
$ErrorActionPreference='Stop'
$env:DOTNET_NOLOGO='1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='1'
Push-Location $PSScriptRoot
try {
    $env:DOTNET_CLI_HOME=Join-Path $PWD '.cache/dotnet'
    $env:NUGET_PACKAGES=Join-Path $PWD '.cache/nuget'
    New-Item -ItemType Directory -Force -Path .cache,vendor | Out-Null
    function Install-EngineFile($FileName,$Hash,$Url,$ZipHash) {
        $dest = "vendor/$FileName"
        if ((Test-Path -LiteralPath $dest) -and (Get-FileHash $dest).Hash -eq $Hash) {return}
        if ($Offline) {throw "Missing or unexpected file in offline build: $dest"}
        $zip = ".cache/$($Url.Split('/')[-1])"
        if (!(Test-Path $zip) -or (Get-FileHash $zip).Hash -ne $ZipHash) {
            Invoke-WebRequest -Uri $Url -OutFile $zip
        }
        if ((Get-FileHash $zip).Hash -ne $ZipHash) {throw "Unexpected archive SHA256: $zip"}
        $read = [IO.Compression.ZipFile]::OpenRead((Join-Path $PWD $zip))
        try {
            $entry = @($read.Entries | Where-Object Name -eq $FileName)
            if ($entry.Count -ne 1) {throw "Expected exactly one $FileName"}
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry[0],(Join-Path $PWD $dest),$true)
        } finally {$read.Dispose()}
        if ((Get-FileHash $dest).Hash -ne $Hash) {throw "Unexpected SHA256: $dest"}
    }
    Install-EngineFile 'sing-box.exe' 'A6537F3611A5B3859569D4669CC25668D6989D90B2345782E8B94754A7FD168C' 'https://github.com/SagerNet/sing-box/releases/download/v1.14.12/sing-box-1.14.12-windows-amd64.zip' '9AC21F14AA2B5E7C9F93109959403FCDBCE16932AF774E134C34F0EE0DA89A47'
    Install-EngineFile 'ciadpi.exe' 'EB53CEEEB981CC6735AC24BB1E51E725280B86630E80FDF19DDC4EE4A5B54EF4' 'https://github.com/hufrea/byedpi/releases/download/v0.17.3/byedpi-17.3-x86_64-w64.zip' '70D2C94147193CB915F9C6EB5144B8D404DACBCFA90BDA2383B6B211AFAFA456'
    Install-EngineFile 'xray.exe' 'AE822A90C80378365C4656B6606B3F226D36AA7CD4C1255C37FB8F031FCAB3EB' 'https://github.com/XTLS/Xray-core/releases/download/v26.12.22/Xray-windows-64.zip' '911102B2E68F91E38C44A54081657C25C586A1F4119A809B68E24C2E382A369D'
    # Extract only the pinned runtime files. Never distribute or execute service scripts.
    $zapretHash = 'D684DD566FF286A4C4FC5615E06455058859F01E98142E2853468A9509AC3D70'
    $zapretName = 'zapret-discord-youtube-2.0.0'
    $bundle = Join-Path $PWD ".cache/$zapretName.zip"
    if (!(Test-Path -LiteralPath $bundle) -or (Get-FileHash -LiteralPath $bundle).Hash -ne $zapretHash) {
        if ($Offline) {throw 'Expected verified zapret 2.0.0 archive in .cache'}
        Invoke-WebRequest "https://github.com/Flowseal/zapret-discord-youtube/releases/download/2.0.0/$zapretName.zip" -OutFile $bundle
    }
    if ((Get-FileHash -LiteralPath $bundle).Hash -ne $zapretHash) {throw 'Unexpected zapret ZIP hash'}
    $read = [IO.Compression.ZipFile]::OpenRead($bundle)
    try {
        # Read data from the SHA-256 pinned archive. Never invoke a batch file.
        & ./tools/Build-Strategies.ps1 -Archive $read -OutputPath (Join-Path $PWD '.cache/strategies.json')
        $zapretFiles = foreach ($line in (Get-Content vendor/zapret.sha256)) {
            if ($line -cnotmatch '^([0-9A-F]{64})  ((bin|lua|lists)/[\w-]+\.(exe|sys|dll|lua|bin|txt))$') {throw 'Invalid zapret manifest entry'}
            $hash,$file = $Matches[1],$Matches[2]
            $dest = Join-Path $PWD "vendor/zapret/$file"
            if (!(Test-Path -LiteralPath $dest) -or (Get-FileHash -LiteralPath $dest).Hash -ne $hash) {
                [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest)) | Out-Null
                $entry = $read.GetEntry("$zapretName/$file")
                if (!$entry) {throw "Missing $file"}
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$dest,$true)
                if ((Get-FileHash -LiteralPath $dest).Hash -ne $hash) {throw "Invalid hash for $file"}
            }
            "engine/zapret/$file"
        }
    } finally { $read.Dispose() }
    if ($PrepareOnly) {return}
    # NuGet.Config names no package source on purpose, so the only one is given here.
    if (!$Offline) {
        foreach ($project in 'src/Moonlithe.csproj','tests/Moonlithe.Tests.csproj') {
            dotnet restore $project --source https://api.nuget.org/v3/index.json
            if ($LASTEXITCODE) {throw 'Restore failed'}
        }
    }
    if ($Test -or $NetworkTests) {
        dotnet build tests/Moonlithe.Tests.csproj -c Release
        if ($LASTEXITCODE) {throw 'Build failed'}
        $tester = './tests/bin/Release/net10.0-windows/Moonlithe.Tests.exe'
        & $tester
        if ($LASTEXITCODE) {throw 'Unit tests failed'}
        & $tester --render
        if ($LASTEXITCODE) {throw 'WPF render failed'}
        if ($NetworkTests) {
            & $tester --network-only
            if ($LASTEXITCODE) {throw 'Network tests failed'}
        }
    }
    $version = ([xml](Get-Content -Raw src/Moonlithe.csproj)).Project.PropertyGroup.Version
    $edition = "Moonlithe-Ice-$version"
    $dist = "Release/$edition"
    dotnet publish src/Moonlithe.csproj -c Release --self-contained false -o $dist
    if ($LASTEXITCODE) { throw 'Publish failed' }
    $zip = "Release/$edition-win-x64.zip"
    # Package an explicit file list so a local config or .conf can never be distributed.
    $files = @('Moonlithe.exe','Moonlithe.dll','Moonlithe.deps.json','Moonlithe.runtimeconfig.json','README.md',
        'Microsoft.Web.WebView2.Core.dll','zxing.dll','engine/zxing.LICENSE','runtimes/win-x64/native/WebView2Loader.dll','engine/WebView2.LICENSE','engine/WebView2.NOTICE',
        'engine/sing-box.exe','engine/ciadpi.exe','engine/ByeDPI.LICENSE','engine/sing-box.LICENSE','engine/GPL-3.0.txt','engine/SOURCES.md',
        'server/README.md','server/setup.sh','engine/zapret.LICENSE','engine/led-ui.LICENSE','engine/xray.exe','engine/xray.LICENSE','engine/maps.LICENSE','engine/logos.LICENSE') + $zapretFiles
    $archive = [IO.Compression.ZipFile]::Open((Join-Path $PWD "$zip.tmp"),[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in $files) {
            $source = Join-Path $PWD "$dist/$file"
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$source,"$edition/$file",[IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally { $archive.Dispose() }
    Move-Item -LiteralPath "$zip.tmp" -Destination $zip -Force
    Get-FileHash $zip | Format-List
} finally {Pop-Location}

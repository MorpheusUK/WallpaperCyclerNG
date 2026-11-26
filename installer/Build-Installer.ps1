param([string]$SetupOutputDirectory)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$app = Join-Path $projectRoot 'WallpaperCycler.App'
$release = Join-Path $app 'bin\Release\net9.0-windows10.0.19041.0\win-x64'
$publish = Join-Path $release 'shared-publish'
$compiler = 'C:\Program Files\Inno Setup 7\ISCC.exe'

dotnet publish $app -c Release -r win-x64 --self-contained false -p:WindowsAppSDKSelfContained=false -o $publish
if ($LASTEXITCODE -ne 0) { throw 'Release publish failed.' }

$assets = Get-Content -LiteralPath (Join-Path $app 'obj\project.assets.json') -Raw | ConvertFrom-Json
$notices = Join-Path $publish 'ThirdPartyLicences'
New-Item -ItemType Directory -Path $notices -Force | Out-Null
$packageRoots = $assets.packageFolders.PSObject.Properties.Name
$packages = $assets.libraries.PSObject.Properties | ForEach-Object { $_.Value.path }
foreach ($package in ($packages | Where-Object { $_ } | Sort-Object -Unique)) {
    foreach ($root in $packageRoots) {
        $packagePath = Join-Path $root $package
        if (!(Test-Path -LiteralPath $packagePath -PathType Container)) { continue }
        $files = Get-ChildItem -LiteralPath $packagePath -File |
            Where-Object Name -Match '^(licen[cs]e|third[- ]?party[- ]?notices)(\..+)?$'
        if ($files) {
            $destination = Join-Path $notices ($package -replace '/', '-')
            New-Item -ItemType Directory -Path $destination -Force | Out-Null
            $files | Copy-Item -Destination $destination
        }
        break
    }
}

$compilerArgs = @('/DUseCustomSetupIcon')
if ($SetupOutputDirectory) { $compilerArgs += "/O$SetupOutputDirectory" }
& $compiler @compilerArgs (Join-Path $PSScriptRoot 'WallpaperCycler.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed.' }

$exe = Join-Path $publish 'WallpaperCycler.App.exe'
$version = (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion
$sourceZip = Join-Path $release "installer\WallpaperCyclerNG-$version-source.zip"
$staging = Join-Path ([IO.Path]::GetTempPath()) ("WallpaperCyclerSource-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging | Out-Null
try {
    $sourceFiles = 'LICENSE', 'README.md', 'design.md', 'PLAN.md', 'WallpaperCycler.sln', '.gitignore'
    foreach ($name in $sourceFiles) {
        Copy-Item -LiteralPath (Join-Path $projectRoot $name) -Destination $staging
    }
    foreach ($name in 'WallpaperCycler.App', 'WallpaperCycler.Core', 'WallpaperCycler.Tests', 'installer') {
        $sourceDir = Join-Path $projectRoot $name
        $destination = Join-Path $staging $name
        New-Item -ItemType Directory -Path $destination | Out-Null
        Get-ChildItem -LiteralPath $sourceDir -File |
            Where-Object Extension -In '.cs', '.csproj', '.xaml', '.ico', '.png', '.bmp', '.iss', '.ps1' |
            Copy-Item -Destination $destination
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path -LiteralPath $sourceZip) { Remove-Item -LiteralPath $sourceZip }
    [IO.Compression.ZipFile]::CreateFromDirectory($staging, $sourceZip)
}
finally {
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    $resolvedStaging = (Resolve-Path -LiteralPath $staging).Path
    if ($resolvedStaging.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -and
        [IO.Path]::GetFileName($resolvedStaging).StartsWith('WallpaperCyclerSource-')) {
        Remove-Item -LiteralPath $resolvedStaging -Recurse
    }
}

$ErrorActionPreference = 'Stop'
try {
    # The x64 registration is shared across registry views.
    $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey(
        [Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64)
    $key = $base.OpenSubKey('SOFTWARE\dotnet\Setup\InstalledVersions\x64')
    $location = if ($key) { $key.GetValue('InstallLocation') }
    if (-not $location) { $location = Join-Path $env:ProgramW6432 'dotnet' }
    $hostPath = Join-Path $location 'dotnet.exe'
    $runtimes = if (Test-Path -LiteralPath $hostPath) { & $hostPath --list-runtimes }
    $desktop = $runtimes -match '^Microsoft\.WindowsDesktop\.App 9\.0\.\d+ \['
    $core = $runtimes -match '^Microsoft\.NETCore\.App 9\.0\.\d+ \['

    $framework = Get-AppxPackage -Name Microsoft.WindowsAppRuntime.1.8 -PackageTypeFilter Framework |
        Where-Object { $_.Architecture -eq 'X64' -and [version]$_.Version -ge [version]'8000.994.2142.0' -and
            $_.PublisherId -eq '8wekyb3d8bbwe' -and $_.Status -eq 'Ok' }
    $missing = 0
    if (-not ($desktop -and $core)) { $missing += 1 }
    if (-not $framework) { $missing += 2 }
    exit $missing
}
catch {
    exit 4
}

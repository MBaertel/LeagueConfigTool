# Builds the self-contained single-file exe into .\publish\leaguecfg.exe
$ErrorActionPreference = 'Stop'
dotnet test "$PSScriptRoot\leaguecfg.slnx" -c Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet publish "$PSScriptRoot\src\LeagueCfg\LeagueCfg.csproj" -c Release -o "$PSScriptRoot\publish"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Get-Item "$PSScriptRoot\publish\leaguecfg.exe" | Select-Object Name, Length, @{n='Version';e={$_.VersionInfo.FileVersion}}

param([string]$TrafficAssemblyPath)
$ErrorActionPreference = 'Stop'
if (Get-Process Cities2 -ErrorAction SilentlyContinue) { throw 'Close Cities: Skylines II before deployment.' }
if (!$TrafficAssemblyPath) {
    $data = [Environment]::GetEnvironmentVariable('CSII_USERDATAPATH', 'User')
    $TrafficAssemblyPath = Get-ChildItem -LiteralPath (Join-Path $data '.cache\Mods\pdx_mods') -Directory -Filter '80095_*' |
        ForEach-Object { Get-Item -LiteralPath (Join-Path $_.FullName 'Traffic.dll') -ErrorAction SilentlyContinue } |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (!$TrafficAssemblyPath -or !(Test-Path -LiteralPath $TrafficAssemblyPath)) { throw 'Traffic.dll not found. Install and enable Traffic first.' }
dotnet build (Join-Path $PSScriptRoot 'Code\AutoLaneBalance.csproj') -c Release "-p:TrafficAssemblyPath=$TrafficAssemblyPath" -p:NuGetAudit=false --tl:off -m:1
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

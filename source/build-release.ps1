param(
    [Parameter(Mandatory)][string]$BepInExCoreDirectory,
    [Parameter(Mandatory)][string]$MinHookZip,
    [Parameter(Mandatory)][string]$SafetyHookZip
)

$ErrorActionPreference = 'Stop'
$core = (Resolve-Path -LiteralPath $BepInExCoreDirectory).Path
$minHook = (Resolve-Path -LiteralPath $MinHookZip).Path
$safetyHook = (Resolve-Path -LiteralPath $SafetyHookZip).Path
$economy = Join-Path $PSScriptRoot 'artifacts/native/MCStartMod.Economy.dll'

function Build-Project([string]$Project, [string[]]$Options = @()) {
    dotnet build (Join-Path $PSScriptRoot $Project) -c Release @Options
    if ($LASTEXITCODE) { throw "Build failed for $Project ($LASTEXITCODE)." }
}

Build-Project 'FSeriesRacks/src/FSeriesRacks.csproj' @('-p:InGameTargetFramework=net6.0')
Build-Project 'MarketAdvisor/src/Runtime/MarketAdvisor.Runtime.csproj' @('-p:InGameTargetFramework=net6.0')
Build-Project 'MarketAdvisor/src/Desktop/MarketAdvisor.Desktop.csproj'
Build-Project 'MCStartMod/src/MCStartMod.ProcurementPanel/MCStartMod.ProcurementPanel.csproj'

foreach ($feature in 'MCStart', 'AutoProcurement', 'FSeriesRacks', 'MarketAdvisor') {
    $output = Join-Path $PSScriptRoot "Plugins/bin/$feature"
    Build-Project 'Plugins/StandalonePlugin.csproj' @("-p:ModFeature=$feature", "-p:BepInExCoreDir=$core", '-o', $output)
}

python (Join-Path $PSScriptRoot 'MCStartMod/tools/build_native.py') $safetyHook $economy
if ($LASTEXITCODE) { throw "Native economy adapter build failed ($LASTEXITCODE)." }
python (Join-Path $PSScriptRoot 'package.py') $minHook $economy (Join-Path $PSScriptRoot 'artifacts/releases')
if ($LASTEXITCODE) { throw "Release packaging failed ($LASTEXITCODE)." }

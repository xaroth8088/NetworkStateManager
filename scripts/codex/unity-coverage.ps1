[CmdletBinding()]
param(
    [int] $McpPort,
    [string] $UnityEditor = $env:UNITY_EDITOR
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$runPath = Join-Path $projectRoot ('CodeCoverage/runs/' + [guid]::NewGuid().ToString('N'))

# A unique directory prevents earlier source revisions and manual recordings from
# contributing to this run. Both supported suites contribute to the same report.
New-Item -ItemType Directory -Path $runPath | Out-Null
& python (Join-Path $PSScriptRoot 'check-usage-example.py')
if ($LASTEXITCODE -ne 0) { throw 'Usage guide and compiled fixture differ.' }
& python (Join-Path $PSScriptRoot 'verification_sources.py') $projectRoot (Join-Path $runPath 'sources.json')
if ($LASTEXITCODE -ne 0) { throw 'Cannot fingerprint verification inputs.' }
$options = @{ ProjectPath = $projectRoot; UnityEditor = $UnityEditor; CoveragePath = $runPath }
if ($McpPort -gt 0) { $options.McpPort = $McpPort }
foreach ($mode in @('editmode', 'playmode')) {
    $assembly = if ($mode -eq 'editmode') { 'NetworkStateManager.Tests' } else { 'NetworkStateManager.PlayModeTests' }
    & (Join-Path $PSScriptRoot 'unity-test.ps1') $mode @options -AssemblyNames $assembly
    $resultName = if ($McpPort -gt 0) { "$mode-mcp-results.json" } else { "$mode-results.xml" }
    Copy-Item -LiteralPath (Join-Path $projectRoot "Logs/codex-tests/$resultName") -Destination (Join-Path $runPath $resultName)
}
& python (Join-Path $PSScriptRoot 'coverage-report.py') $runPath --project $projectRoot
if ($LASTEXITCODE -ne 0) { throw 'Coverage evidence is missing or invalid.' }
Write-Host "Coverage evidence: $runPath"

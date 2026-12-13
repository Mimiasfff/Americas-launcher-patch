[CmdletBinding()]
param(
    [string]$Source = (Split-Path $PSScriptRoot -Parent),
    [switch]$Undo,
    [switch]$Check
)
$ErrorActionPreference = 'Stop'
$patch = Join-Path $PSScriptRoot 'GTA-VI.patch'
if (!(Test-Path -LiteralPath (Join-Path $Source 'src\AmericasLauncher\Services\DiscordRpcService.cs'))) {
    throw 'Select the Americas Launcher repository root.'
}
$direction = @()
if ($Undo) { $direction = @('--reverse') }
git -C "$Source" apply --check @direction "$patch"
if ($LASTEXITCODE -ne 0) { throw 'The patch does not match this source state. Nothing was changed.' }
if ($Check) { Write-Output 'Compatible source state.'; return }
git -C "$Source" apply @direction "$patch"
if ($LASTEXITCODE -ne 0) { throw 'Could not apply the patch.' }
Write-Output 'Source updated. Existing executables are unchanged.'

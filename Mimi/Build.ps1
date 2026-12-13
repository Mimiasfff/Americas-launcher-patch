[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Original,
    [string]$Version = '3.2.1',
    [string]$Dotnet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$out = Join-Path $PSScriptRoot 'publish'
$launcher = Join-Path $repo 'src\AmericasLauncher\AmericasLauncher.csproj'
$service = Join-Path $repo 'src\AmericasLauncher\Services\DiscordRpcService.cs'
if (!(Select-String -LiteralPath $service -SimpleMatch 'class GameActivityPipe' -Quiet)) {
    throw 'Apply the source patch before building.'
}
$Original = (Resolve-Path -LiteralPath $Original).Path
if ((Get-Item -LiteralPath $Original).VersionInfo.ProductVersion.Split('+')[0] -ne $Version) {
    throw 'Check the supplied version against the original launcher.'
}
function Invoke-DotnetBuildStep {
    & $Dotnet @args
    if ($LASTEXITCODE -ne 0) { throw 'Build step failed.' }
}
$single = @('-c','Release','-r','win-x64','--self-contained','true','-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true','-p:DebugType=none')
Invoke-DotnetBuildStep run --project "$PSScriptRoot\Tests" -c Release
Invoke-DotnetBuildStep publish "$launcher" @single "-p:Version=$Version" -o "$out\launcher"
New-Item -ItemType Directory -Force "$PSScriptRoot\Patcher\obj" | Out-Null
Invoke-DotnetBuildStep run -c Release --project "$PSScriptRoot\MakeDelta" -- "$Original" "$out\launcher\AmericasLauncher.exe" "$PSScriptRoot\Patcher\obj\launcher.delta"
& "$PSScriptRoot\PackSource.ps1"
Invoke-DotnetBuildStep publish "$PSScriptRoot\Patcher\Patcher.csproj" @single "-p:EnableCompressionInSingleFile=true" -o "$out\patcher"
Write-Output "New builds are in $out"

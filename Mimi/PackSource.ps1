$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$root = Split-Path $PSScriptRoot -Parent
$files = @('LICENSE','Mimi\Build.ps1','Mimi\PackSource.ps1','Mimi\SourcePatch.ps1','Mimi\GTA-VI.patch','Mimi\Dotnet-Notices.txt','Mimi\Dotnet-License.txt')
$files += Get-ChildItem -LiteralPath "$root\src","$root\release-notes","$PSScriptRoot\Patcher","$PSScriptRoot\MakeDelta","$PSScriptRoot\Tests" -File -Recurse |
    Where-Object { $_.FullName -notmatch '\\(obj|bin|publish)\\' -and $_.Extension -in '.md','.cs','.csproj','.xaml','.ico','.png','.jpg','.json','.txt' } |
    ForEach-Object { $_.FullName.Substring($root.Length + 1) }
$dir = New-Item -ItemType Directory -Force "$PSScriptRoot\Patcher\obj"
$zip = [IO.Compression.ZipArchive]::new([IO.File]::Create("$dir\source.zip"), [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files) {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,"$root\$file",$file.Replace('\','/')) | Out-Null
    }
} finally { $zip.Dispose() }

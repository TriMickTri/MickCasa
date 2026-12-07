$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
$stage = Join-Path $tempRoot ('mickcasa-portable-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null

try {
    $bundle = Join-Path $stage 'MickCasa Family Drive'
    $app = Join-Path $bundle 'MickCasa'
    $photos = Join-Path $bundle 'Family Photos'
    New-Item -ItemType Directory -Path $app, $photos | Out-Null
    dotnet publish (Join-Path $repository 'src\MickCasa.App\MickCasa.App.csproj') -c Release -r win-x64 --self-contained true -o $app -p:DebugType=none -p:DebugSymbols=false
    if ($LASTEXITCODE -ne 0) { throw 'MickCasa publish failed.' }

    New-Item -ItemType File -Path (Join-Path $app 'mickcasa-portable') | Out-Null
    Set-Content -Encoding ASCII -LiteralPath (Join-Path $bundle 'Open MickCasa.cmd') -Value @(
        '@echo off'
        'start "" /d "%~dp0MickCasa" "%~dp0MickCasa\MickCasa.App.exe"'
    )
    Set-Content -Encoding ASCII -LiteralPath (Join-Path $bundle 'Start Here.txt') -Value @(
        'MickCasa Family Drive'
        ''
        'Keep the Family Photos and MickCasa folders next to Open MickCasa.cmd.'
        'Copy your photos and folders into Family Photos before opening MickCasa.'
        'Double-click Open MickCasa.cmd. The first launch indexes Family Photos.'
        'Wait for the scan to finish and close MickCasa before ejecting the drive.'
        'The scan and thumbnail catalog travels with the drive in MickCasa\Data.'
        ''
        'Open MickCasa.cmd on any compatible 64-bit Windows PC. No installer is needed.'
        'Keep a separate backup of the original photos.'
    )
    Set-Content -Encoding ASCII -LiteralPath (Join-Path $photos 'Put photos here.txt') -Value 'Copy the family photo folders here before first launch.'

    $output = Join-Path $repository 'artifacts\portable'
    New-Item -ItemType Directory -Path $output -Force | Out-Null
    $archive = Join-Path $stage 'MickCasa-Family-Drive-win-x64.zip'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($bundle, $archive, [IO.Compression.CompressionLevel]::Optimal, $true)
    Move-Item -LiteralPath $archive -Destination (Join-Path $output 'MickCasa-Family-Drive-win-x64.zip') -Force
    Get-Item -LiteralPath (Join-Path $output 'MickCasa-Family-Drive-win-x64.zip')
}
finally {
    $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
    if ($resolvedStage.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolvedStage -Recurse -Force
    }
}

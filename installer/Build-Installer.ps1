param(
    [Parameter(Mandatory)]
    [string]$Compiler
)

$ErrorActionPreference = 'Stop'
$compilerPath = (Resolve-Path -LiteralPath $Compiler).Path
$project = Join-Path $PSScriptRoot '..\src\MickCasa.App\MickCasa.App.csproj'
$setup = Join-Path $PSScriptRoot 'MickCasa.iss'
$stagingPath = Join-Path ([IO.Path]::GetTempPath()) ('mickcasa-publish-' + [Guid]::NewGuid().ToString('N'))
$staging = New-Item -ItemType Directory -Path $stagingPath

try {
    dotnet publish $project -c Release -r win-x64 --self-contained true -o $staging.FullName
    if ($LASTEXITCODE -ne 0) { throw 'MickCasa publish failed.' }

    $assembly = Join-Path $staging.FullName 'MickCasa.App.dll'
    $version = ([Diagnostics.FileVersionInfo]::GetVersionInfo($assembly).ProductVersion -split '\+', 2)[0]
    & $compilerPath "/DPayloadDir=$($staging.FullName)" "/DAppVersion=$version" $setup
    if ($LASTEXITCODE -ne 0) { throw 'MickCasa installer compilation failed.' }
}
finally {
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if ($staging.FullName.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $staging.FullName -Recurse -Force
    }
}

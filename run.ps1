$ErrorActionPreference = 'Stop'
$appRoot = $PSScriptRoot
dotnet run --project (Join-Path $appRoot 'src\PsychroPrint\PsychroPrint.csproj') --configuration Debug

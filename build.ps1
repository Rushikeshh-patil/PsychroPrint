param(
    [switch]$SkipVerification
)

$ErrorActionPreference = 'Stop'
$appRoot = $PSScriptRoot
$project = Join-Path $appRoot 'src\PsychroPrint\PsychroPrint.csproj'
$verification = Join-Path $appRoot 'tests\PsychroPrint.Verification\PsychroPrint.Verification.csproj'
$config = Join-Path $appRoot 'NuGet.Config'
$publishDir = Join-Path $appRoot 'dist\PsychroPrint'
$zipPath = Join-Path $appRoot 'dist\PsychroPrint-win-x64.zip'
$samplePdf = Join-Path $appRoot 'output\pdf\PsychroPrint_Sample_11x17.pdf'

dotnet restore $verification --configfile $config
if ($LASTEXITCODE -ne 0) { throw 'Verification-project restore failed.' }

if (-not $SkipVerification) {
    dotnet run --project $verification --configuration Release --no-restore -- $samplePdf
    if ($LASTEXITCODE -ne 0) { throw 'PsychroPrint verification failed.' }
}

dotnet restore $project --runtime win-x64 --configfile $config
if ($LASTEXITCODE -ne 0) { throw 'Runtime-specific app restore failed.' }

dotnet publish $project `
    --configuration Release `
    --runtime win-x64 `
    --self-contained true `
    --no-restore `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=embedded `
    --output $publishDir
if ($LASTEXITCODE -ne 0) { throw 'Self-contained app publish failed.' }

Copy-Item -LiteralPath (Join-Path $appRoot 'README.md') -Destination $publishDir -Force
Copy-Item -LiteralPath (Join-Path $appRoot 'THIRD_PARTY_NOTICES.md') -Destination $publishDir -Force

if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}
Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zipPath -CompressionLevel Optimal

Write-Host "Built portable app: $publishDir"
Write-Host "Packaged ZIP: $zipPath"

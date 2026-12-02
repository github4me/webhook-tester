# Builds WebhookTester.exe for Windows x64: one file, no .NET install needed, cloudflared inside.
# Output: artifacts\publish\win-x64\WebhookTester.exe

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\WebhookTester.App\WebhookTester.App.csproj'
$output = Join-Path $root 'artifacts\publish\win-x64'

if (Test-Path $output) {
    Remove-Item -Recurse -Force $output
}

dotnet publish $project `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -o $output

if ($LASTEXITCODE -ne 0) {
    throw 'Publish failed.'
}

# The graphics packages ship large debug symbol files that the app does not need.
Get-ChildItem $output -Filter *.pdb | Remove-Item -Force

Get-ChildItem $output | ForEach-Object { '{0}  {1:N1} MB' -f $_.Name, ($_.Length / 1MB) }

param(
    [Parameter(Mandatory = $true)]
    [string]$Version,

    [Parameter(Mandatory = $false)]
    [string]$SourceDir = (Get-Location).Path,

    [Parameter(Mandatory = $false)]
    [string]$OutputDir = (Join-Path (Get-Location).Path 'dist')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$stageApp = Join-Path $OutputDir '_stage_app'
$stageModels = Join-Path $OutputDir '_stage_models'

if (Test-Path $stageApp) { Remove-Item -Recurse -Force $stageApp }
if (Test-Path $stageModels) { Remove-Item -Recurse -Force $stageModels }

New-Item -ItemType Directory -Path $stageApp -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $stageApp 'bin\models') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $stageModels 'bin\models') -Force | Out-Null

$appFiles = @(
    'YmmiaV2.exe',
    'YmmiaV2.dll',
    'YmmiaV2.deps.json',
    'YmmiaV2.runtimeconfig.json',
    'DirectML.dll',
    'onnxruntime.dll',
    'onnxruntime_providers_shared.dll',
    'README.md'
)

foreach ($f in $appFiles) {
    $srcFile = Join-Path $SourceDir $f
    if (-not (Test-Path $srcFile)) {
        throw "Required file missing: $srcFile"
    }
    Copy-Item $srcFile (Join-Path $stageApp $f) -Force
}

Copy-Item (Join-Path $SourceDir 'bin\configs') (Join-Path $stageApp 'bin\configs') -Recurse -Force
Copy-Item (Join-Path $SourceDir 'bin\patterns') (Join-Path $stageApp 'bin\patterns') -Recurse -Force
Copy-Item (Join-Path $SourceDir 'bin\labels') (Join-Path $stageApp 'bin\labels') -Recurse -Force
Copy-Item (Join-Path $SourceDir 'bin\*.cfg') (Join-Path $stageApp 'bin\') -Force
"Extract Aimmy-CN-models-$Version.zip into the root folder so .onnx files are placed here.`r`n" | Set-Content (Join-Path $stageApp 'bin\models\README.txt') -Encoding UTF8

$onnxFiles = Get-ChildItem (Join-Path $SourceDir 'bin\models\*.onnx') -ErrorAction SilentlyContinue
if (-not $onnxFiles) {
    throw "No .onnx model files found under $(Join-Path $SourceDir 'bin\models')"
}
Copy-Item (Join-Path $SourceDir 'bin\models\*.onnx') (Join-Path $stageModels 'bin\models\') -Force

$appZip = Join-Path $OutputDir "Aimmy-CN-$Version-win-x64.zip"
$modelsZip = Join-Path $OutputDir "Aimmy-CN-models-$Version.zip"
if (Test-Path $appZip) { Remove-Item -Force $appZip }
if (Test-Path $modelsZip) { Remove-Item -Force $modelsZip }

[System.IO.Compression.ZipFile]::CreateFromDirectory($stageApp, $appZip)
[System.IO.Compression.ZipFile]::CreateFromDirectory($stageModels, $modelsZip)

$sum1 = (Get-FileHash $appZip -Algorithm SHA256).Hash.ToLower()
$sum2 = (Get-FileHash $modelsZip -Algorithm SHA256).Hash.ToLower()
@(
    "$sum1  Aimmy-CN-$Version-win-x64.zip",
    "$sum2  Aimmy-CN-models-$Version.zip"
) | Set-Content (Join-Path $OutputDir 'SHA256SUMS.txt') -Encoding UTF8

Remove-Item -Recurse -Force $stageApp, $stageModels
Write-Output "Packaged $appZip and $modelsZip with SHA256SUMS.txt"

param(
    [Parameter(Mandatory = $false)]
    [string]$Version = 'latest',

    [Parameter(Mandatory = $false)]
    [string]$InstallDir = (Join-Path (Get-Location).Path 'Aimmy-CN'),

    [Parameter(Mandatory = $false)]
    [switch]$SkipModels,

    [Parameter(Mandatory = $false)]
    [string]$Repo = 'delightfrank/cs2-development'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$headers = @{ 'User-Agent' = 'cs2-development-installer' }
$apiUrl = if ($Version -eq 'latest') {
    "https://api.github.com/repos/$Repo/releases/latest"
} else {
    "https://api.github.com/repos/$Repo/releases/tags/$Version"
}

Write-Output "Querying release metadata from $apiUrl ..."
$release = Invoke-RestMethod -Uri $apiUrl -Headers $headers
$tag = $release.tag_name
if (-not $tag) {
    throw "Could not resolve release tag from $apiUrl"
}

$appAssetName = "Aimmy-CN-$tag-win-x64.zip"
$modelsAssetName = "Aimmy-CN-models-$tag.zip"
$sumsAssetName = 'SHA256SUMS.txt'

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("aimmy-cn-install-" + [System.Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

try {
    $assetsToFetch = @($appAssetName, $sumsAssetName)
    if (-not $SkipModels) {
        $assetsToFetch += $modelsAssetName
    }

    foreach ($name in $assetsToFetch) {
        $asset = $release.assets | Where-Object { $_.name -eq $name } | Select-Object -First 1
        if (-not $asset) {
            throw "Release $tag is missing expected asset: $name"
        }
        $dest = Join-Path $tempDir $name
        Write-Output "Downloading $name ..."
        Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $dest -Headers $headers
    }

    $expectedSums = @{}
    foreach ($line in (Get-Content (Join-Path $tempDir $sumsAssetName))) {
        if ($line -match '^([0-9a-fA-F]{64})\s+(.+)$') {
            $expectedSums[$matches[2].Trim()] = $matches[1].ToLower()
        }
    }

    foreach ($zipName in @($appAssetName, $modelsAssetName)) {
        if ($zipName -eq $modelsAssetName -and $SkipModels) { continue }
        $zipPath = Join-Path $tempDir $zipName
        if (-not $expectedSums.ContainsKey($zipName)) {
            throw "SHA256SUMS.txt does not contain checksum for $zipName"
        }
        $actualHash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLower()
        if ($actualHash -ne $expectedSums[$zipName]) {
            throw "SHA256 mismatch for $zipName (expected $($expectedSums[$zipName]), got $actualHash)"
        }
        Write-Output "Verified SHA256 for $zipName"
    }

    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
    $extractZips = @($appAssetName)
    if (-not $SkipModels) {
        $extractZips += $modelsAssetName
    }

    foreach ($zipName in $extractZips) {
        $zipPath = Join-Path $tempDir $zipName
        Write-Output "Extracting $zipName to $InstallDir ..."
        $archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
        try {
            foreach ($entry in $archive.Entries) {
                $targetPath = Join-Path $InstallDir $entry.FullName
                if ([string]::IsNullOrEmpty($entry.Name)) {
                    New-Item -ItemType Directory -Path $targetPath -Force | Out-Null
                } else {
                    $parentDir = Split-Path -Parent $targetPath
                    if (-not (Test-Path $parentDir)) {
                        New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
                    }
                    [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $targetPath, $true)
                }
            }
        } finally {
            $archive.Dispose()
        }
    }

    Write-Output "Installation complete: $InstallDir (version $tag)"
} finally {
    if (Test-Path $tempDir) {
        Remove-Item -Recurse -Force $tempDir
    }
}

# Builds one Yak package containing both builds of the plugin:
#   dist/manifest.yml, dist/icon.png, dist/net48/*.rhp, dist/net7.0/*.rhp
# Rhino 8 loads the folder that matches the runtime it is running on.
# Run from the repository root after `dotnet build -c Release`.

param([string]$Configuration = "Release")
$ErrorActionPreference = "Stop"

# Errors and yak output are also written as GitHub annotations so they are visible in the
# run summary (and through the API) without opening the raw log.
function Write-Annotation([string]$level, [string]$title, [string]$text) {
    $escaped = $text -replace '%', '%25' -replace "`r", '' -replace "`n", '%0A'
    Write-Host "::$level title=$title::$escaped"
}

trap {
    Write-Annotation "error" "package-yak" ($_ | Out-String)
    exit 1
}

$bin = "RhinoUserTextDatabase/bin/$Configuration"
$dist = "dist"
$frameworks = @("net48", "net7.0")

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory $dist | Out-Null

Copy-Item "$bin/net7.0/manifest.yml" $dist
Copy-Item "$bin/net7.0/icon.png" $dist

foreach ($tfm in $frameworks) {
    $target = New-Item -ItemType Directory "$dist/$tfm"
    Copy-Item "$bin/$tfm/RhinoUserTextDatabase.rhp" $target
    if (Test-Path "$bin/$tfm/RhinoUserTextDatabase.deps.json") {
        Copy-Item "$bin/$tfm/RhinoUserTextDatabase.deps.json" $target
    }
}

# Pinned, versioned Yak CLI (the old /latest/ download is deprecated and cannot read
# multi-framework packages). See https://developer.rhino3d.com/guides/yak/yak-cli-reference/
$yakVersion = "0.15.1"
if (-not (Test-Path "yak.exe")) {
    Invoke-WebRequest -Uri "https://files.mcneel.com/yak/tools/$yakVersion/win-x64/yak.exe" -OutFile "yak.exe"
}

Push-Location $dist
try {
    $output = & ..\yak.exe build --platform any 2>&1 | Out-String
    Write-Host $output
    if ($LASTEXITCODE -ne 0) { throw "yak build failed ($LASTEXITCODE):`n$output" }
    Write-Annotation "notice" "yak build" $output
}
finally { Pop-Location }

# List the package contents in the run summary so it can be checked without downloading it.
$root = (Resolve-Path $dist).Path
Get-ChildItem $dist -Recurse -File | ForEach-Object {
    Write-Host "::notice title=Package file::$($_.FullName.Substring($root.Length + 1)) ($($_.Length) bytes)"
}

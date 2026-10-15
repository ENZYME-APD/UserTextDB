# Builds one Yak package containing both builds of the plugin:
#   dist/manifest.yml, dist/icon.png, dist/net48/*.rhp, dist/net7.0/*.rhp
# Rhino 8 loads the folder that matches the runtime it is running on.
# Run from the repository root after `dotnet build -c Release`.

param([string]$Configuration = "Release")
$ErrorActionPreference = "Stop"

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

if (-not (Test-Path "yak.exe")) {
    Invoke-WebRequest -Uri "https://files.mcneel.com/yak/tools/latest/yak.exe" -OutFile "yak.exe"
}

Push-Location $dist
try {
    & ..\yak.exe build
    if ($LASTEXITCODE -ne 0) { throw "yak build failed ($LASTEXITCODE)" }
}
finally { Pop-Location }

# List the package contents in the run summary so it can be checked without downloading it.
$root = (Resolve-Path $dist).Path
Get-ChildItem $dist -Recurse -File | ForEach-Object {
    Write-Host "::notice title=Package file::$($_.FullName.Substring($root.Length + 1)) ($($_.Length) bytes)"
}

param(
    [string]$Configuration = "Release",
    [switch]$Configure
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root "native\ResGuard.Hook"
$build = Join-Path $root "native\build"
$artifacts = Join-Path $root "artifacts\native"

if ($Configure -or -not (Test-Path (Join-Path $build "CMakeCache.txt"))) {
    cmake -S $source -B $build -G "Visual Studio 17 2022" -A x64
}

cmake --build $build --config $Configuration
if ($LASTEXITCODE -ne 0) {
    throw "Native build failed with exit code $LASTEXITCODE."
}

New-Item -ItemType Directory -Force $artifacts | Out-Null
Copy-Item (Join-Path $build "$Configuration\ResGuard.Hook.dll") (Join-Path $artifacts "ResGuard.Hook.dll") -Force
Copy-Item (Join-Path $build "$Configuration\ResGuard.HookTest.exe") (Join-Path $artifacts "ResGuard.HookTest.exe") -Force
Copy-Item (Join-Path $build "$Configuration\ResGuard.Bench.dll") (Join-Path $artifacts "ResGuard.Bench.dll") -Force
Copy-Item (Join-Path $build "$Configuration\ResGuard.VulkanLayer.dll") (Join-Path $artifacts "ResGuard.VulkanLayer.dll") -Force
Copy-Item (Join-Path $root "native\ResGuard.Hook\vulkan_layer\ResGuardLayer.json") (Join-Path $artifacts "ResGuardLayer.json") -Force
Write-Host "Native artifacts: $artifacts"

param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root "artifacts\publish"
$native = Join-Path $root "artifacts\native"
$selfContained = if ($FrameworkDependent) { "false" } else { "true" }

Remove-Item $output -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $output | Out-Null

$targets = @(
    @{ Name = "Gui"; Project = "src\ResGuard.Gui\ResGuard.Gui.csproj" },
    @{ Name = "Cli"; Project = "src\ResGuard.Cli\ResGuard.Cli.csproj" }
)

foreach ($target in $targets) {
    $destination = Join-Path $output $target.Name
    dotnet publish (Join-Path $root $target.Project) `
        -c $Configuration `
        -r $Runtime `
        --self-contained $selfContained `
        -o $destination
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for $($target.Name)."
    }

    Copy-Item (Join-Path $root "presets.json") $destination -Force
    if (Test-Path $native) {
        Get-ChildItem $native -File | Copy-Item -Destination $destination -Force
    }
}

Copy-Item (Join-Path $root "README.md") $output -Force
Copy-Item (Join-Path $root "LICENSE") $output -Force
Copy-Item (Join-Path $root "docs") (Join-Path $output "docs") -Recurse -Force

Write-Host "Portable build: $output"
Write-Host "  Gui: $(Join-Path $output 'Gui\ResGuard.Gui.exe')"
Write-Host "  Cli: $(Join-Path $output 'Cli\resguard.exe')"

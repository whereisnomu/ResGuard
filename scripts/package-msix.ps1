param(
    [string]$Version = "1.0.0.0",
    [string]$Publisher = "CN=whereisnomu",
    [string]$PfxPath,
    [string]$PfxPassword
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root "artifacts\publish\Gui"
$layout = Join-Path $root "artifacts\msix\layout"
$output = Join-Path $root "artifacts\msix\ResGuard.msix"

if (-not (Test-Path (Join-Path $publish "ResGuard.Gui.exe"))) {
    throw "Run scripts\publish.ps1 first: $publish is missing ResGuard.Gui.exe."
}

$makeappx = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter makeappx.exe -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\' } |
    Sort-Object FullName -Descending |
    Select-Object -First 1 -ExpandProperty FullName
if (-not $makeappx) {
    throw "makeappx.exe was not found in the Windows SDK."
}

Remove-Item $layout -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $layout | Out-Null
Copy-Item (Join-Path $publish "*") $layout -Recurse -Force
New-Item -ItemType Directory -Force (Join-Path $layout "Assets") | Out-Null

Add-Type -AssemblyName System.Drawing
function New-Logo([string]$path, [int]$width, [int]$height, [bool]$wide) {
    $bitmap = New-Object System.Drawing.Bitmap $width, $height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = "AntiAlias"
    $graphics.TextRenderingHint = "AntiAlias"
    $rectangle = New-Object System.Drawing.Rectangle 0, 0, $width, $height
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush `
        $rectangle, ([System.Drawing.Color]::FromArgb(45, 108, 223)), ([System.Drawing.Color]::FromArgb(16, 32, 64)), 45
    $graphics.FillRectangle($brush, $rectangle)

    $fontSize = if ($wide) { $height * 0.42 } else { [Math]::Min($width, $height) * 0.55 }
    $font = New-Object System.Drawing.Font "Segoe UI", $fontSize, ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
    $format = New-Object System.Drawing.StringFormat
    $format.Alignment = "Center"
    $format.LineAlignment = "Center"
    $text = if ($wide) { "ResGuard" } else { "R" }
    $graphics.DrawString(
        $text,
        $font,
        [System.Drawing.Brushes]::White,
        (New-Object System.Drawing.RectangleF 0, 0, $width, $height),
        $format)

    $graphics.Dispose()
    $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
}

$assets = Join-Path $layout "Assets"
New-Logo (Join-Path $assets "Square44x44Logo.png") 44 44 $false
New-Logo (Join-Path $assets "Square150x150Logo.png") 150 150 $false
New-Logo (Join-Path $assets "StoreLogo.png") 50 50 $false
New-Logo (Join-Path $assets "Wide310x150Logo.png") 310 150 $true

$manifest = @"
<?xml version="1.0" encoding="utf-8"?>
<Package
    xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
    xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
    xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
    IgnorableNamespaces="uap rescap">
  <Identity Name="whereisnomu.ResGuard" Publisher="$Publisher" Version="$Version" ProcessorArchitecture="x64" />
  <Properties>
    <DisplayName>ResGuard</DisplayName>
    <PublisherDisplayName>whereisnomu</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
  </Properties>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>
  <Resources>
    <Resource Language="ru-RU" />
    <Resource Language="en-US" />
  </Resources>
  <Applications>
    <Application Id="ResGuard" Executable="ResGuard.Gui.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements DisplayName="ResGuard" Description="Ограничение ресурсов приложений"
                          BackgroundColor="transparent"
                          Square150x150Logo="Assets\Square150x150Logo.png"
                          Square44x44Logo="Assets\Square44x44Logo.png">
        <uap:DefaultTile Wide310x150Logo="Assets\Wide310x150Logo.png" />
      </uap:VisualElements>
    </Application>
  </Applications>
  <Capabilities>
    <rescap:Capability Name="runFullTrust" />
  </Capabilities>
</Package>
"@

$manifestPath = Join-Path $layout "AppxManifest.xml"
[System.IO.File]::WriteAllText($manifestPath, $manifest, (New-Object System.Text.UTF8Encoding($false)))

& $makeappx pack /d $layout /p $output /o
if ($LASTEXITCODE -ne 0) {
    throw "makeappx failed with exit code $LASTEXITCODE."
}

if ($PfxPath) {
    if (-not $PfxPassword) {
        throw "-PfxPassword is required together with -PfxPath."
    }

    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
        Where-Object { $_.FullName -match '\\x64\\' } |
        Sort-Object FullName -Descending |
        Select-Object -First 1 -ExpandProperty FullName
    if (-not $signtool) {
        throw "signtool.exe was not found in the Windows SDK."
    }

    & $signtool sign /fd SHA256 /f $PfxPath /p $PfxPassword $output
    if ($LASTEXITCODE -ne 0) {
        throw "signtool failed with exit code $LASTEXITCODE."
    }
}

Write-Host "MSIX: $output"
Write-Host "Signed: $([bool]$PfxPath)"

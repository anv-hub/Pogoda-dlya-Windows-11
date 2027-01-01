param([switch]$Autostart)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw 'Requires .NET Framework 4.8 x64.'
}
$exe = Join-Path $dist 'YanWeather.exe'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Device.dll /reference:System.Web.Extensions.dll "/out:$exe" (Join-Path $root 'YanWeather.cs')
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
$test = Start-Process -FilePath $exe -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
if ($test.ExitCode -ne 0) { throw 'Weather icon mapping tests failed' }
Write-Host 'Weather icon mapping tests passed.'
$zip = Join-Path $dist 'cities15000.zip'
if (-not (Test-Path -LiteralPath (Join-Path $dist 'cities15000.txt'))) {
    Invoke-WebRequest -Uri 'https://download.geonames.org/export/dump/cities15000.zip' -OutFile $zip
    Expand-Archive -LiteralPath $zip -DestinationPath $dist -Force
}
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination $dist -Force
'City data: GeoNames (https://www.geonames.org/), CC BY; weather: Open-Meteo (https://open-meteo.com/), CC BY 4.0.' | Set-Content -LiteralPath (Join-Path $dist 'Attribution.txt') -Encoding utf8
if ($Autostart) {
    $startup = [Environment]::GetFolderPath('Startup')
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut((Join-Path $startup 'YanWeather.lnk'))
    $shortcut.TargetPath = $exe
    $shortcut.WorkingDirectory = $dist
    $shortcut.Description = 'Yan Weather'
    $shortcut.Save()
}
Write-Host "Built $exe"

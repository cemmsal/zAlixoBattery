<#
  zAlixoBattery kurulum paketi hazırlar.

  WDK'nın kurulu olduğu (veya "wdksetup.exe /layout" ile indirildiği) klasördeki
  WDTF x64 MSI dosyalarını, ihtiyaç duydukları .cab dosyalarıyla birlikte
  dist\zAlixoBattery\WDTF\<derleme>\ altına kopyalar ve zip'ler.

  Birden fazla Windows sürümü için: farklı WDK'larla tekrar çalıştırın;
  her derleme kendi klasörüne eklenir (ör. WDTF\19041 ve WDTF\26100).

  Kullanım:
    powershell -ExecutionPolicy Bypass -File paket-hazirla.ps1
    powershell -ExecutionPolicy Bypass -File paket-hazirla.ps1 -Kaynak "D:\WDK-layout"
#>
param(
    [string]$Kaynak = "${env:ProgramFiles(x86)}\Windows Kits\10",
    [string]$Cikti = "$PSScriptRoot\dist"
)
$ErrorActionPreference = 'Stop'

$exe = Join-Path $PSScriptRoot 'bin\zAlixoBattery.exe'
if (-not (Test-Path $exe)) { throw "Önce build.cmd ile derleyin: $exe bulunamadı." }
if (-not (Test-Path $Kaynak)) { throw "Kaynak klasör yok: $Kaynak (WDK kurulu mu? -Kaynak ile klasörü verin)" }

$paket = Join-Path $Cikti 'zAlixoBattery'
New-Item -ItemType Directory -Force $paket | Out-Null
Copy-Item $exe $paket -Force

$inst = New-Object -ComObject WindowsInstaller.Installer
function Invoke-Com($obj, $name, $flags, $argv) { $obj.GetType().InvokeMember($name, $flags, $null, $obj, $argv) }

function Get-MsiRows($path, $sql) {
    $db = Invoke-Com $inst 'OpenDatabase' 'InvokeMethod' @($path, 0)
    $view = Invoke-Com $db 'OpenView' 'InvokeMethod' @($sql)
    Invoke-Com $view 'Execute' 'InvokeMethod' $null | Out-Null
    $rows = @()
    while ($true) {
        $rec = Invoke-Com $view 'Fetch' 'InvokeMethod' $null
        if ($null -eq $rec) { break }
        $rows += Invoke-Com $rec 'StringData' 'GetProperty' @(1)
    }
    Invoke-Com $view 'Close' 'InvokeMethod' $null | Out-Null
    return $rows
}

$msis = Get-ChildItem -Path $Kaynak -Recurse -Filter *.msi -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match 'WDTF' -and $_.Name -match 'x64' }
if (-not $msis) { throw "WDTF x64 MSI bulunamadı: $Kaynak" }

$eklenen = 0
foreach ($m in $msis) {
    $ver = (Get-MsiRows $m.FullName "SELECT ``Value`` FROM ``Property`` WHERE ``Property``='ProductVersion'") | Select-Object -First 1
    if ($ver -notmatch '10\.\d+\.(\d{5})') { Write-Warning "Sürüm okunamadı, atlandı: $($m.Name) ($ver)"; continue }
    $build = $Matches[1]
    $hedef = Join-Path $paket "WDTF\$build"
    New-Item -ItemType Directory -Force $hedef | Out-Null
    Copy-Item $m.FullName $hedef -Force

    # MSI'ın Media tablosundaki harici .cab dosyaları ('#' ile başlayanlar MSI'ın içindedir)
    foreach ($cab in (Get-MsiRows $m.FullName "SELECT ``Cabinet`` FROM ``Media``")) {
        if ([string]::IsNullOrEmpty($cab) -or $cab.StartsWith('#')) { continue }
        $src = Join-Path $m.DirectoryName $cab
        if (Test-Path $src) { Copy-Item $src $hedef -Force }
        else { Write-Warning "$($m.Name) için gereken $cab bulunamadı; bu MSI kurulamayabilir." }
    }
    Write-Host "Eklendi: WDTF\$build\$($m.Name)"
    $eklenen++
}
if ($eklenen -eq 0) { throw "Hiç WDTF MSI eklenemedi." }

$zip = Join-Path $Cikti 'zAlixoBattery-Kurulum.zip'
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path $paket -DestinationPath $zip
Write-Host ""
Write-Host "Hazır: $zip"
Write-Host "Diğer bilgisayarda: zip'i açın, zAlixoBattery.exe'yi çalıştırın, 'Tek tıkla kur'a basın."

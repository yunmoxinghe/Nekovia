# test/gowinrt PoC deployment check. READ-ONLY: this script only inspects the
# experiment package; it never touches the production family 8B8CC4F4.ClashUWP.
# Usage: powershell -ExecutionPolicy Bypass -File gowinrt-poc-check.ps1
$ErrorActionPreference = 'Stop'

$expName = 'NekoviaGoWinrt.Experiment'
$pkg = Get-AppxPackage -Name $expName
if ($null -eq $pkg) {
    Write-Error "Experiment package '$expName' is not installed. Deploy the unsigned-package+test-cert build first."
    exit 1
}

Write-Host "== package =="
Write-Host ("Name            : {0}" -f $pkg.Name)
Write-Host ("Version         : {0}" -f $pkg.Version)
Write-Host ("PFN             : {0}" -f $pkg.PackageFamilyName)
Write-Host ("InstallLocation : {0}" -f $pkg.InstallLocation)
Write-Host ("Status          : {0}" -f $pkg.Status)
Write-Host ("SignatureKind   : {0}" -f $pkg.SignatureKind)

Write-Host "== payload files =="
$root = $pkg.InstallLocation
foreach ($f in @('nekovia_govpn.dll', 'clash_bridge.dll', 'Nekovia.dll', 'Nekovia.exe', 'Country.mmdb', 'AppxManifest.xml')) {
    $p = Join-Path $root $f
    if (Test-Path -LiteralPath $p) {
        $len = (Get-Item -LiteralPath $p).Length
        Write-Host ("  [OK] {0} ({1:N0} bytes)" -f $f, $len)
    }
    else {
        Write-Host ("  [MISSING] {0}" -f $f)
    }
}

Write-Host "== manifest inProcessServer =="
$xmlPath = Join-Path $root 'AppxManifest.xml'
[xml]$m = Get-Content -LiteralPath $xmlPath -Raw
$id = $m.Package.Identity
Write-Host ("Identity : {0} {1} / {2}" -f $id.Name, $id.Version, $id.Publisher)
foreach ($ext in $m.Package.Extensions.Extension) {
    if ($ext.Category -eq 'windows.activatableClass.inProcessServer') {
        Write-Host ("inProcessServer Path = {0}" -f $ext.InProcessServer.Path)
        foreach ($cls in $ext.InProcessServer.ActivatableClass) {
            Write-Host ("  ActivatableClass = {0} ({1})" -f $cls.ActivatableClassId, $cls.ThreadingModel)
        }
    }
}

Write-Host "== local logs (tail) =="
$local = $pkg.InstallLocation -replace '\\Package', ''
# LocalState lives under %LOCALAPPDATA%\Packages\<PFN>\LocalState
$localState = Join-Path $env:LOCALAPPDATA ("Packages\{0}\LocalState" -f $pkg.PackageFamilyName)
foreach ($log in @('logs\plugin.log', 'logs\app.log')) {
    $p = Join-Path $localState $log
    if (Test-Path -LiteralPath $p) {
        Write-Host ("--- {0} (last 15 lines) ---" -f $log)
        Get-Content -LiteralPath $p -Tail 15 | ForEach-Object { Write-Host ("  " + $_) }
    }
    else {
        Write-Host ("  [no log] {0}" -f $log)
    }
}

Write-Host "== done =="

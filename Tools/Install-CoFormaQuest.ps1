<#
  .\Tools\Install-CoFormaQuest.ps1 -Apk .\CoForma.apk
  Reuse one build. Run again after swapping the cable if only one USB port is available.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Apk,
    [string]$Adb = 'E:\Unity\6000.6.8f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe',
    [string]$Serial
)
$ErrorActionPreference = 'Stop'
$package = 'com.UnityTechnologies.com.unity.template.urpblank'
$file = Get-Item -LiteralPath $Apk
if ($file.Extension -ne '.apk') { throw 'Select the APK created by Unity Build.' }
if (!(Test-Path -LiteralPath $Adb)) { $Adb = (Get-Command adb.exe).Source }
$hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
$devices = @(& $Adb devices -l | ForEach-Object {
    if ($_ -match '^(\S+)\s+device\s+.*model:Quest_3S?\s') { $Matches[1] }
} | Where-Object { !$Serial -or $_ -eq $Serial })
if (!$devices.Count) { throw 'No authorized Quest 3 or 3S detected. Check USB debugging and the headset authorization prompt.' }
function Get-CoFormaInstalledHash([string]$Device) {
    $base = & $Adb -s $Device shell pm path $package | Select-Object -First 1
    if ($base -match '^package:(/data/app/[a-zA-Z0-9/._=~-]+/base\.apk)$') {
        $result = & $Adb -s $Device shell sha256sum $Matches[1]
        if ($result -match '^([a-fA-F0-9]{64})\s') { return $Matches[1] }
    }
}
foreach ($device in $devices) {
    if ((Get-CoFormaInstalledHash $device) -ne $hash) {
        Write-Host "Installing $($file.Name) on $device"
        & $Adb -s $device install -r $file.FullName
        if ($LASTEXITCODE -ne 0) { throw "Installation failed on $device" }
        if ((Get-CoFormaInstalledHash $device) -ne $hash) { throw "APK verification failed on $device" }
    }
    Write-Host "Verified $device  $hash"
}

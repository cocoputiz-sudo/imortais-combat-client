param([Parameter(Mandatory=$true)][string]$AppDir)
$ErrorActionPreference = 'Stop'
$version = '2.6.1'
$expected = '809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a'
$destination = Join-Path $AppDir 'APO'
$license = Join-Path $PSScriptRoot '../docs/licenses/PresentMon.LICENSE.txt'
$staged = Join-Path $destination 'PresentMon.exe'
$temporary = "$staged.download"
New-Item -Path $destination -ItemType Directory -Force | Out-Null

if (!(Test-Path -LiteralPath $staged) -or
    (Get-FileHash -LiteralPath $staged -Algorithm SHA256).Hash -ne $expected) {
    try {
        $url = "https://github.com/GameTechDev/PresentMon/releases/download/v$version/PresentMon-$version-x64.exe"
        Invoke-WebRequest -Uri $url -OutFile $temporary -UseBasicParsing -TimeoutSec 120
        if ((Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash -ne $expected) {
            throw 'O SHA-256 do PresentMon não corresponde ao artefato oficial.'
        }
        Move-Item -LiteralPath $temporary -Destination $staged -Force
    } finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
    }
}
Copy-Item -LiteralPath $license -Destination $destination -Force

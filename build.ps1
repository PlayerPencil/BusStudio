[CmdletBinding()]
param([string]$DotNet='dotnet',[switch]$Frontend,[string]$Destination="$PSScriptRoot\release\BusStudio")
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    & ./skills/Sync.ps1
    if($Frontend){
        $stage=Join-Path $env:LOCALAPPDATA "BusStudio\Build\$([guid]::NewGuid())"
        New-Item -ItemType Directory "$stage\frontend" | Out-Null
        Copy-Item frontend/src,frontend/index.html,frontend/package*.json,frontend/vite.config.js,frontend/tsconfig.json "$stage\frontend" -Recurse
        Push-Location "$stage\frontend"
        try {
            npm.cmd ci --no-fund --no-audit
            if($LASTEXITCODE){throw "npm ci failed"}
            npm.cmd run build
            if($LASTEXITCODE){throw "frontend build failed"}
        } finally { Pop-Location }
        Copy-Item "$stage\web\*" web -Recurse -Force
        if((Resolve-Path -LiteralPath $stage).Path.StartsWith((Join-Path $env:LOCALAPPDATA 'BusStudio\Build\'))){
            Remove-Item -LiteralPath $stage -Recurse -Force
        }
    }
    if(Test-Path "$Destination\runtime.json"){throw "Refusing to overwrite an exported product"}
    & $DotNet publish BusStudio.csproj -c Release -r win-x64 --self-contained true -o $Destination
    if($LASTEXITCODE){throw "publish failed"}
    $app=Join-Path $Destination 'BusStudio.exe'
    foreach($arg in '--self-test','--smoke'){
        $proc=Start-Process -FilePath $app -WindowStyle Hidden -ArgumentList $arg -PassThru
        if(!$proc.WaitForExit(60000) -or $proc.ExitCode -ne 0){throw "Failed: $arg"}
    }
    & ./skills/Sync.ps1 -SyncInstalled
    Write-Host "PASS $app"
} finally {Pop-Location}

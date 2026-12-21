#requires -Version 7.4
param([string]$DotNet='dotnet',[string]$Work=[IO.Path]::GetTempPath())
$ErrorActionPreference='Stop'
$dir=(New-Item -ItemType Directory -Path (Join-Path $Work ([Guid]::NewGuid().ToString()))).FullName
Write-Host "Temporary update fixtures: $dir"
$key=[Security.Cryptography.ECDsa]::Create()
$key.KeySize=256
$previous=$env:BUSSTUDIO_SIGNING_KEY
try {
    $env:BUSSTUDIO_SIGNING_KEY=[Convert]::ToBase64String($key.ExportPkcs8PrivateKey())
    @{publicKey=[Convert]::ToBase64String($key.ExportSubjectPublicKeyInfo());repository=''} | ConvertTo-Json | Set-Content "$dir\update-trust.json"
    New-Item -Type Directory "$dir\pkg\web" | Out-Null
    foreach($name in 'BusStudio.exe','BusStudio.dll','studio.mode','web\index.html') {
        'fixture' | Set-Content "$dir\pkg\$name"
    }
    & "$PSScriptRoot\Sign.ps1" -Source "$dir\pkg" -Version 1.0.1 -Output "$dir\signed" | Out-Null
    '{"version":1,"id":"demo","title":"new","columns":2,"signals":[{"name":"v","unit":"V","offset":0,"type":"u16le","scale":1}]}' | Set-Content "$dir\example.json"
    & "$PSScriptRoot\Sign.ps1" -Source "$dir\example.json" -Version 1.0.1 -Output "$dir\device" -ProductId demo | Out-Null
}
finally{
    $env:BUSSTUDIO_SIGNING_KEY=$previous
    $key.Dispose()
}
Copy-Item "$PSScriptRoot\Checks.cs.txt" "$dir\Program.cs"
Copy-Item "$PSScriptRoot\..\Host\Models.cs" $dir
Copy-Item "$PSScriptRoot\StudioUpdates.cs" $dir
'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0-windows</TargetFramework><UseWindowsForms>true</UseWindowsForms><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>' | Set-Content "$dir\Tests.csproj"
& $DotNet run --project "$dir\Tests.csproj" -p:NuGetAudit=false -c Release -- "$dir"
if($LASTEXITCODE){throw 'Update tests failed'}

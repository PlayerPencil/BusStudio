#requires -Version 7.0
param([switch]$Review,[switch]$Install,[switch]$SyncInstalled)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$source="$PSScriptRoot/busstudio-device"
$target="$HOME/.codex/skills/busstudio-device"
$manifest="$PSScriptRoot/contract.json"
function Get-TextDigest($file){
    $bytes=[Text.Encoding]::UTF8.GetBytes([IO.File]::ReadAllText($file).Replace("`r",""))
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
}
$version=([xml](Get-Content "$root/BusStudio.csproj" -Raw)).Project.PropertyGroup.Version
$contract=[ordered]@{version=$version}
foreach($name in 'Host/DeviceSdk.cs','Host/Pages.cs','Host/Models.cs','Host/Commands.cs','Host/Session.cs','Program.cs','frontend/src/protocolRuntime.js','frontend/src/protocolHost.ts','frontend/src/DevicePage.vue','frontend/src/App.vue'){
    $contract[$name]=Get-TextDigest "$root/$name"
}
foreach($file in Get-ChildItem "$root/examples/sdk-meter" -File){
    if((Get-TextDigest $file.FullName) -ne (Get-TextDigest "$source/references/meter/$($file.Name)")){throw "Skill 示例过期 $file"}
}
$json=$contract | ConvertTo-Json
if($Review){Set-Content $manifest $json -Encoding utf8NoBOM}
if((Get-Content $manifest -Raw).Trim().Replace("`r","") -ne $json.Replace("`r","")){
    throw '请核对设备 SDK、Skill 文档及示例，验证后运行 ./skills/Sync.ps1 -Review'
}
if(!$Install -and !($SyncInstalled -and (Test-Path "$target/.installed.json"))){return}
$prior=if(Test-Path "$target/.installed.json"){Get-Content "$target/.installed.json" -Raw | ConvertFrom-Json -AsHashtable}else{@{}}
$files=@{}
foreach($file in Get-ChildItem $source -Recurse -File){
    $key=[IO.Path]::GetRelativePath($source,$file.FullName)
    $files[$key]=Get-TextDigest $file.FullName
    if(Test-Path -LiteralPath "$target/$key"){
        $hash=Get-TextDigest "$target/$key"
        if($hash -ne $files[$key] -and $hash -ne $prior[$key]){throw "保留本地修改，请合并后重试 $target/$key"}
    }
}
foreach($key in $files.Keys){
    $path="$target/$key"
    if(!(Test-Path -LiteralPath $path) -or (Get-TextDigest $path) -ne $files[$key]){
        [IO.Directory]::CreateDirectory((Split-Path $path)) | Out-Null
        Copy-Item -LiteralPath "$source/$key" -Destination $path
    }
}
$files | ConvertTo-Json | Set-Content "$target/.installed.json" -Encoding utf8NoBOM
Write-Host "Skill verified $target"

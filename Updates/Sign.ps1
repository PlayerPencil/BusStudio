#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$Output,
    [ValidatePattern('^[a-zA-Z0-9_-]{1,64}$')][string]$ProductId='BusStudio',
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$MinEngine='0.2.0'
)
$ErrorActionPreference='Stop'
if (!$env:BUSSTUDIO_SIGNING_KEY) { throw 'Missing BUSSTUDIO_SIGNING_KEY (base64 PKCS#8)' }
$key=[Security.Cryptography.ECDsa]::Create()
try {
    $consumed=0
    $key.ImportPkcs8PrivateKey([Convert]::FromBase64String($env:BUSSTUDIO_SIGNING_KEY), [ref]$consumed)
    $path=(Resolve-Path -LiteralPath $Source).Path
    if(Test-Path -LiteralPath $Output){ throw 'Use a new output directory' }
    $dir=(New-Item -Type Directory -Path $Output).FullName
    if($ProductId -ceq 'BusStudio'){
        $kind='studio'
        if ($dir.StartsWith($path.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase)) {throw 'Output must be outside the publish directory'}
        foreach($name in @('BusStudio.exe','BusStudio.dll','studio.mode','web/index.html')){
            if(!(Test-Path -LiteralPath (Join-Path $path $name) -PathType Leaf)){throw "Missing $name"}
        }
        foreach($name in @('runtime.json','update-trust.json')){
            if(Test-Path -LiteralPath (Join-Path $path $name)){throw "Do not redistribute $name"}
        }
        $asset=Join-Path $dir 'studio.bus'
        [IO.Compression.ZipFile]::CreateFromDirectory($path,$asset)
    } else {
        $kind='profile'
        $asset=Join-Path $dir 'profile.json'
        $json=[IO.File]::ReadAllText($path)
        $template=$json | ConvertFrom-Json
        if (!$template.signals -or $template.productId -or !$template.id) {throw 'Provide just the matching device template with its id'}
        [IO.File]::WriteAllText($asset,$json)
    }
    $manifest=[ordered]@{productId=$ProductId; kind=$kind; version=$Version; minEngine=$MinEngine; sha256=(Get-FileHash -LiteralPath $asset -Algorithm SHA256).Hash}
    $data=[Text.Encoding]::UTF8.GetBytes(($manifest | ConvertTo-Json -Compress))
    [IO.File]::WriteAllBytes((Join-Path $dir 'release.json'),$data)
    [IO.File]::WriteAllBytes((Join-Path $dir 'release.sig'),$key.SignData($data,[Security.Cryptography.HashAlgorithmName]::SHA256))
    Write-Output ('Public key: '+[Convert]::ToBase64String($key.ExportSubjectPublicKeyInfo()))
}
finally { $key.Dispose() }

param([Parameter(Mandatory)][string]$Exe,[Parameter(Mandatory)][string]$Entry)
$ErrorActionPreference='Stop'
$exePath=(Resolve-Path -LiteralPath $Exe).Path
$file=(Resolve-Path -LiteralPath $Entry).Path
$before=$env:BUSSTUDIO_CAPTURE
try{
    $env:BUSSTUDIO_CAPTURE=(New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ("BusStudio-"+[guid]::NewGuid()))).FullName
    foreach($mode in '--check-profile','--preview-profile'){
        $proc=Start-Process -FilePath $exePath -ArgumentList ($mode+' "'+$file+'"') -PassThru -WindowStyle Hidden
        if(!$proc.WaitForExit(45000)){
            $proc.Kill()
            throw "验证超时，请检查 WebView2 和 .NET 10，优先使用自包含发行版"
        }
        if($proc.ExitCode -ne 0){throw "验证失败 $mode"}
    }
    Get-Item "$env:BUSSTUDIO_CAPTURE/profile.png","$env:BUSSTUDIO_CAPTURE/profile-dark.png" | Select-Object -ExpandProperty FullName
}finally{$env:BUSSTUDIO_CAPTURE=$before}

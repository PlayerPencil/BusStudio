#requires -Version 7.4
param([string]$DotNet='dotnet',[string]$Work=[IO.Path]::GetTempPath())
$ErrorActionPreference='Stop'
$test=Join-Path $Work ('rtu-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $test | Out-Null
Copy-Item "$PSScriptRoot/*.cs" $test
Copy-Item "$PSScriptRoot/Loopback.cs.txt" "$test/Program.cs"
'<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup><PackageReference Include="System.IO.Ports" Version="10.0.0"/></ItemGroup>
</Project>' | Set-Content "$test/Test.csproj"
& $DotNet run --project "$test/Test.csproj" -c Release -p:NuGetAudit=false
if($LASTEXITCODE){throw 'Transport regression failed'}

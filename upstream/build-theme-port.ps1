param([string]$Dotnet = 'dotnet', [ValidateSet('Release')][string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
$projectDir = Join-Path $PSScriptRoot 'Plain Craft Launcher 2'
# Preserve the upstream file lists, resources and imports, while using SDK WPF
# tasks so a portable .NET SDK can build this .NET Framework 4.8 application.
[xml]$original = Get-Content -LiteralPath (Join-Path $projectDir 'Plain Craft Launcher 2.vbproj') -Raw
$groups = @($original.Project.ItemGroup | ForEach-Object { $_.OuterXml -replace ' xmlns="http://schemas.microsoft.com/developer/msbuild/2003"', '' }) -join "`n"
$head = @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net48</TargetFramework>
    <UseWPF>true</UseWPF>
    <OutputType>WinExe</OutputType>
    <RootNamespace>PCL</RootNamespace>
    <AssemblyName>Plain Craft Launcher 2</AssemblyName>
    <MyType>Custom</MyType>
    <EnableDefaultItems>false</EnableDefaultItems>
    <GenerateAssemblyInfo>false</GenerateAssemblyInfo>
    <OptionExplicit>On</OptionExplicit>
    <OptionStrict>Off</OptionStrict>
    <OptionInfer>On</OptionInfer>
    <OptionCompare>Binary</OptionCompare>
    <NoWarn>41999,42016,42017,42018,42019,42020,42021,42022,42032,42036,42314</NoWarn>
    <Prefer32Bit>false</Prefer32Bit>
    <DefineConstants>RELEASE</DefineConstants>
    <DefineDebug>false</DefineDebug>
    <DefineTrace>false</DefineTrace>
    <ApplicationManifest>app.manifest</ApplicationManifest>
    <ApplicationIcon>Images\icon.ico</ApplicationIcon>
    <AutoGenerateBindingRedirects>true</AutoGenerateBindingRedirects>
    <GenerateResourceUsePreserializedResources>true</GenerateResourceUsePreserializedResources>
    <OutputPath>bin\ThemePort\</OutputPath>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NETFramework.ReferenceAssemblies.net48" Version="1.0.3" PrivateAssets="all" />
    <PackageReference Include="System.Resources.Extensions" Version="4.7.1" />
    <PackageReference Include="System.Runtime.CompilerServices.Unsafe" Version="4.7.1" />
  </ItemGroup>
'@
$generated = Join-Path $projectDir 'PCL.ThemePort.vbproj'
Set-Content -LiteralPath $generated -Value ($head + "`n" + $groups + "`n</Project>") -Encoding utf8
$nugetRoot = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
& $Dotnet restore $generated --nologo
if ($LASTEXITCODE -ne 0) { throw "Restore failed: $LASTEXITCODE" }
$referenceRoot = Join-Path $nugetRoot 'microsoft.netframework.referenceassemblies.net48\1.0.3\build'
& $Dotnet build $generated --configuration $Configuration --no-restore --nologo -v:minimal "-p:TargetFrameworkRootPath=$referenceRoot"
if ($LASTEXITCODE -ne 0) { throw "Build failed: $LASTEXITCODE" }

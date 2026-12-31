# Builds the app with the compiler that Windows already has. It downloads nothing.
#   .\build.ps1          -> "<name>.exe", the real one, which asks for administrator
#   .\build.ps1 -Demo    -> build\demo.exe, with simulated hardware and the tests
param([switch]$Demo, [string]$Out)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot; $src = Join-Path $root 'src'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$ico = Join-Path $src 'app.ico'
$name = [regex]::Match([IO.File]::ReadAllText((Join-Path $src 'App.cs')), 'const string Name = "([^"]+)"').Groups[1].Value
if (-not (Test-Path $ico)) { throw 'src\app.ico is missing' }
if (-not $Out) { $Out = Join-Path $root $(if ($Demo) { 'build\demo.exe' } else { "$name.exe" }) }
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
$opts = @('/nologo','/target:winexe','/platform:x64','/optimize+','/warn:4','/codepage:65001',"/out:$Out","/win32icon:$ico",
  "/win32manifest:$(Join-Path $src $(if ($Demo) { 'demo.manifest' } else { 'app.manifest' }))",
  "/resource:$(Join-Path $src 'Window.xaml'),Window.xaml","/resource:$(Join-Path $src 'Optimize.xaml'),Optimize.xaml","/resource:$ico,app.ico","/lib:$fx\WPF")
if ($Demo) { $opts += '/define:DEMO' }
foreach ($r in 'System.dll','System.Core.dll','System.Xaml.dll','System.Management.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Runtime.Serialization.dll','System.Xml.dll','WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll','UIAutomationTypes.dll','UIAutomationProvider.dll','Microsoft.CSharp.dll') { $opts += "/reference:$r" }
& (Join-Path $fx 'csc.exe') $opts (Get-ChildItem $src -Filter *.cs | ForEach-Object FullName)
if ($LASTEXITCODE -ne 0) { throw "The build failed ($LASTEXITCODE)" }
"Done: $Out"

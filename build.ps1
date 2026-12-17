param([switch]$Test,[switch]$Check)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $csc)) { throw 'Requires 64-bit Windows and .NET Framework 4.8.' }
[System.IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'build')) | Out-Null
& $csc /nologo /optimize+ /target:exe /r:System.Drawing.dll /out:build\IconMaker.exe src\IconMaker.cs
if ($LASTEXITCODE) { throw 'Icon compilation failed' }
& .\build\IconMaker.exe build\TrayRecall.ico build\TrayRecall.png
if ($LASTEXITCODE) { throw 'Icon generation failed' }
$references = @('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Management.dll','System.Web.Extensions.dll','Microsoft.CSharp.dll','System.Xml.dll','System.Xaml.dll','System.Security.dll')
$references += @('PresentationCore','PresentationFramework','WindowsBase','UIAutomationClient','UIAutomationTypes') | ForEach-Object { Join-Path $framework "WPF\$_.dll" }
$flags = @('/nologo','/optimize+','/platform:x64','/codepage:65001','/win32icon:build\TrayRecall.ico','/win32manifest:src\app.manifest','/resource:build\TrayRecall.ico,TrayRecall.ico','/resource:build\TrayRecall.png,TrayRecall.png')
$flags += $references | ForEach-Object { "/r:$_" }
$flags += Get-ChildItem -LiteralPath .\src -File | Where-Object { $_.Extension -in '.xaml','.js','.json' } | ForEach-Object { "/resource:src\$($_.Name),$($_.Name)" }
$files = (Get-ChildItem -LiteralPath .\src -Filter '*.cs' | Where-Object Name -ne 'IconMaker.cs').FullName
if ($Test) {
    & $csc @flags /target:exe /main:TrayRecall.Tests /out:build\Checks.exe $files tests\*.cs
    if ($LASTEXITCODE) { throw 'Test compilation failed' }
    & .\build\Checks.exe
    if ($LASTEXITCODE) { throw 'Tests failed' }
} elseif ($Check) {
    & $csc @flags /target:library /out:build\Check.dll $files
    if ($LASTEXITCODE) { throw 'Code check failed' }
} else {
    & $csc @flags /target:winexe /main:TrayRecall.Program /out:build\TrayRecall.exe $files
    if ($LASTEXITCODE) { throw 'Build failed' }
    Copy-Item -LiteralPath .\build\TrayRecall.exe -Destination .\TrayRecall.exe -Force
    Get-Item -LiteralPath .\TrayRecall.exe | Select-Object FullName,Length
}


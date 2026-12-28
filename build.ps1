param([switch]$Test)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs = @("WindowsBase","PresentationCore","PresentationFramework") | ForEach-Object { "/reference:$framework\WPF\$_.dll" }
$opts = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll','/reference:System.Xaml.dll','/win32icon:echotap.ico')
New-Item -ItemType Directory -Path bin -Force | Out-Null
if ($Test) {
    & "$framework\csc.exe" @opts @refs /target:exe /main:EchoTap.Checks /out:bin\Checks.exe Audio.cs Desktop.cs EchoTap.cs Playback.cs Checks.cs
    if ($LASTEXITCODE) { throw 'Test build failed' }
    & .\bin\Checks.exe
    if ($LASTEXITCODE) { throw 'Tests failed' }
}
& "$framework\csc.exe" @opts @refs /target:winexe /out:bin\EchoTap.exe Audio.cs Desktop.cs EchoTap.cs Playback.cs
if ($LASTEXITCODE) { throw 'Build failed' }


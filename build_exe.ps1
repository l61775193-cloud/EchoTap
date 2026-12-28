$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$python = ".\.venv\Scripts\python.exe"
if (!(Test-Path $python)) {
    py -3.13 -m venv .venv
    if ($LASTEXITCODE) { throw "Could not create environment" }
}
& $python -m pip install -r requirements.txt pyinstaller
if ($LASTEXITCODE) { throw "Dependency installation failed" }
& $python orb.py
if ($LASTEXITCODE) { throw "Icon generation failed" }
& $python -m unittest discover
if ($LASTEXITCODE) { throw "Tests failed" }
& $python -m PyInstaller --noconfirm --clean EchoTap.spec
if ($LASTEXITCODE) { throw "Build failed" }

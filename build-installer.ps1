# Gera dist\NexoPC.exe e dist\NexoPC-Setup.exe (instalador com o app).
# Uso:  powershell -ExecutionPolicy Bypass -File build-installer.ps1 [-Preview]
param([switch]$Preview)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$FW = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
if (-not (Test-Path "$FW\csc.exe")) { $FW = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319" }
$W = "$env:WINDIR\System32\WinMetadata"
$dist = Join-Path $PSScriptRoot "dist"
$obj = Join-Path $PSScriptRoot "dist\obj"
New-Item -ItemType Directory -Force $obj | Out-Null
# Extensão do YouTube Music: lista fechada, para o config.js (senha deste PC) nunca ir no instalador.
$extArgs = @("manifest.json", "background.js", "content.js", "page.js", "pasta-errada.html", "COMO INSTALAR.txt", "icons/icon16.png", "icons/icon48.png", "icons/icon128.png") |
  ForEach-Object { "/resource:extensao-ytmusic\$($_.Replace('/', '\')),extensao-ytmusic/$_" }

function Csc([string[]]$a) { & "$FW\csc.exe" /nologo /optimize+ @a; if ($LASTEXITCODE -ne 0) { throw "Falha na compilação" } }
$appArgs = @("/target:winexe", "/resource:index.html,NexoPC.index.html", "/resource:manual.html,NexoPC.manual.html",
  "/reference:System.Windows.Forms.dll", "/reference:System.Drawing.dll", "/reference:System.Web.Extensions.dll",
  "/reference:$W\Windows.Media.winmd", "/reference:$W\Windows.Foundation.winmd", "/reference:$W\Windows.Storage.winmd",
  "/reference:$FW\System.Runtime.dll", "Program.cs", "QrCode.cs", "AppWindow.cs")

# 1) App (primeiro sem ícone, para ele mesmo desenhar o ícone; depois com o ícone)
Csc (@("/out:$obj\NexoPC.exe") + $appArgs)
& "$obj\NexoPC.exe" --export-icon "$obj\app.ico" | Out-Null
Start-Sleep -Milliseconds 300
Csc (@("/out:$dist\NexoPC.exe", "/win32icon:$obj\app.ico") + $appArgs)

# 2) Instalador (leva o app dentro). A versão vem só de Program.cs.
$found = Select-String -Path "Program.cs" -Pattern 'public const string Version = "(\d+\.\d+\.\d+)"' | Select-Object -First 1
if (-not $found) { throw "Versão não encontrada em Program.cs" }
Set-Content "$obj\Version.cs" -Encoding utf8 "namespace NexoPCSetup { static class Build { public const string Version = `"$($found.Matches[0].Groups[1].Value)`"; } }"
$setupArgs = @("/target:winexe", "/win32icon:$obj\app.ico",
  "/reference:System.Windows.Forms.dll", "/reference:System.Drawing.dll",
  "/resource:$dist\NexoPC.exe,NexoPC.exe", "installer\Setup.cs", "$obj\Version.cs")
if ($Preview) { Csc (@("/out:$obj\SetupPreview.exe") + $setupArgs) }
Csc (@("/out:$dist\NexoPC-Setup.exe", "/win32manifest:installer\setup.manifest") + $setupArgs + $extArgs)
Get-ChildItem $dist -File | Select-Object Name, @{n="KB";e={[int]($_.Length/1024)}}

@echo off
rem Compila o NexoPC.exe usando o compilador C# que ja vem no Windows 10 (.NET Framework 4).
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist "%FW%\csc.exe" set FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319
rem Metadados do Windows (WinRT): usados para ler a midia em reproducao ("Tocando agora").
set WINMD=%WINDIR%\System32\WinMetadata

"%FW%\csc.exe" /nologo /target:winexe /optimize+ /out:NexoPC.exe ^
  /resource:index.html,NexoPC.index.html ^
  /resource:manual.html,NexoPC.manual.html ^
  /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll ^
  /reference:"%WINMD%\Windows.Media.winmd" /reference:"%WINMD%\Windows.Foundation.winmd" ^
  /reference:"%WINMD%\Windows.Storage.winmd" /reference:"%FW%\System.Runtime.dll" ^
  Program.cs QrCode.cs AppWindow.cs

if errorlevel 1 (
  echo.
  echo Falha na compilacao.
  pause
  exit /b 1
)
echo NexoPC.exe gerado com sucesso.

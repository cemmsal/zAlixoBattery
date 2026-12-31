@echo off
rem zAlixoBattery derleme - Windows'ta hazir gelen .NET Framework 4 derleyicisi
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
cd /d "%~dp0"
if not exist bin mkdir bin
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 ^
  /out:bin\zAlixoBattery.exe /win32manifest:src\app.manifest /win32icon:src\zalixo.ico /resource:src\zalixo.ico,zalixo.ico ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:Microsoft.CSharp.dll /r:System.Core.dll ^
  src\Program.cs

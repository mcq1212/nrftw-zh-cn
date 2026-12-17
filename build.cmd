@echo off
setlocal
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize+ /platform:x64 /r:System.Web.Extensions.dll /out:NRFTW-ZH.exe Patch.cs
exit /b %errorlevel%

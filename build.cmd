@echo off
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Could not find the built-in .NET Framework C# compiler on this PC.
    exit /b 1
)

"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 ^
  /win32manifest:"%~dp0app.manifest" ^
  /out:"%~dp0EpisodeOrganizer.exe" ^
  /reference:System.dll ^
  /reference:System.Core.dll ^
  /reference:System.Drawing.dll ^
  /reference:System.Windows.Forms.dll ^
  /reference:System.Xml.dll ^
  "%~dp0src\*.cs"
if errorlevel 1 exit /b 1

echo Built "%~dp0EpisodeOrganizer.exe"
endlocal

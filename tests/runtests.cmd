@echo off
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Could not find the built-in .NET Framework C# compiler on this PC.
    exit /b 1
)

set "SRC=%~dp0..\src"
"%CSC%" /nologo /target:exe /optimize+ /codepage:65001 ^
  /out:"%~dp0TestRunner.exe" ^
  /reference:System.dll ^
  /reference:System.Core.dll ^
  /reference:System.Xml.dll ^
  "%~dp0TestRunner.cs" ^
  "%SRC%\Models.cs" ^
  "%SRC%\PathUtil.cs" ^
  "%SRC%\Planner.cs" ^
  "%SRC%\Executor.cs" ^
  "%SRC%\JournalStore.cs"
if errorlevel 1 exit /b 1

"%~dp0TestRunner.exe"
exit /b %errorlevel%

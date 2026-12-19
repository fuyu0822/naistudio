@echo off
setlocal
pushd "%~dp0"
set "FX=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
set "CSC=%FX%\csc.exe"
if not exist "%CSC%" goto missing
if not exist bin mkdir bin
set "CORE=/nologo /platform:x64 /codepage:65001 /optimize+ /target:winexe /lib:%FX%\WPF /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:System.Xaml.dll /r:System.Net.Http.dll /r:System.IO.Compression.dll"
"%CSC%" /nologo /platform:x64 /out:bin\IconMaker.exe src\Icon.cs || goto failed
bin\IconMaker.exe bin\Logo.ico || goto failed
set "APP=%CORE% /win32icon:bin\Logo.ico /resource:bin\Logo.ico,Logo.ico /resource:src\Main.xaml,Main.xaml"
set "FILES=src\App.cs src\Api.cs src\Native.cs src\Store.cs src\Dialogs.cs src\TextCopy.cs src\Library.cs src\Reference.cs src\Artists.cs"
"%CSC%" %APP% /out:bin\NAIStudio.exe %FILES% || goto failed
if /i "%~1"=="app" goto success
"%CSC%" %CORE% /win32icon:bin\Logo.ico /resource:bin\NAIStudio.exe,NAIStudio.exe /resource:bin\Logo.ico,Logo.ico /out:bin\NAIStudio-Setup-x64.exe src\Setup.cs || goto failed
echo Built: "%CD%\bin\NAIStudio-Setup-x64.exe"
if /i not "%~1"=="test" goto success
"%CSC%" %APP% /target:exe /main:NAIStudio.Tests /out:bin\Checks.exe %FILES% src\Setup.cs tests\Tests.cs || goto failed
bin\Checks.exe "%~2" || goto failed
:success
echo Build succeeded.
popd
if "%~1"=="" pause
exit /b 0
:missing
echo Windows x64 with .NET Framework 4.8 is required.
:failed
echo Build failed.
popd
if "%~1"=="" pause
exit /b 1

@echo off
rem Builds RigBeam.exe and Tests.exe with the C# compiler that is part of Windows. Nothing needs to be installed.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set REFS=/r:System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Xml.dll
if not exist build mkdir build
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /win32icon:assets\RigBeam.ico /win32manifest:src\app.manifest /out:build\RigBeam.exe %REFS% src\*.cs
if errorlevel 1 goto failed
"%CSC%" /nologo /out:build\Tests.exe %REFS% tests\Tests.cs src\RcuProtocol.cs src\RcuTransport.cs src\FollowLogic.cs src\Config.cs src\Hamlib.cs src\OmniRig.cs src\Engine.cs src\Updater.cs src\Version.cs
if errorlevel 1 goto failed
"%CSC%" /nologo /out:build\FakeOmniRig.exe tests\FakeOmniRig.cs
if errorlevel 1 goto failed
copy /y src\RigBeam.exe.config build >nul
xcopy /y /i /q third-party\hamlib build\hamlib >nul
echo Built build\RigBeam.exe
if not defined CI pause
exit /b 0
:failed
echo Build failed
if not defined CI pause
exit /b 1

@echo off
setlocal
cd /d "%~dp0\.."
set "compiler=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%compiler%" exit /b 1
if not exist dist\preview mkdir dist\preview
set "opts=/nologo /resource:assets\campus-night.png,campus.png /platform:x64 /optimize+ /codepage:65001 /r:System.Web.Extensions.dll /r:System.Security.dll /r:Microsoft.CSharp.dll /r:System.ServiceProcess.dll"
"%compiler%" %opts% /target:exe /define:UI_PREVIEW /main:UiTest /win32icon:assets\star.ico /win32manifest:src\app.manifest /out:dist\preview\UiTest.exe src\*.cs tests\UiTest.cs || exit /b 1
pushd dist\preview
UiTest.exe 125
set "result=%errorlevel%"
popd
exit /b %result%

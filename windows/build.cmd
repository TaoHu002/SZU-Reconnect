@echo off
setlocal
cd /d "%~dp0"
set "compiler=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%compiler%" (
    echo .NET Framework 4.x x64 compiler is missing.
    exit /b 1
)
if not exist dist mkdir dist
set "opts=/nologo /resource:assets\campus-night.png,campus.png /platform:x64 /optimize+ /codepage:65001 /r:System.Web.Extensions.dll /r:System.Security.dll /r:Microsoft.CSharp.dll /r:System.ServiceProcess.dll"
set "source=src\Campus.cs src\PortalTransport.cs src\RetryState.cs src\Adapter.cs src\NetworkProfile.cs src\Setup.cs src\SetupLayout.cs src\Controls.cs src\Theme.cs src\Sidebar.cs src\Health.cs src\Monitor.cs src\StaleSession.cs src\GuardState.cs src\Recovery.cs src\Journal.cs src\HistoryView.cs src\Upgrade.cs src\Installation.cs src\Maintenance.cs src\StateFile.cs src\Diagnostics.cs src\Activity.cs src\Overview.cs src\RemoteCheck.cs src\HistoryTable.cs src\Timeline.cs src\Dashboard.cs src\Dialogs.cs"
"%compiler%" %opts% /target:exe /main:SelfTest /out:dist\SelfTest.exe %source% tests\SelfTest.cs tests\NetworkTests.cs tests\ScenarioTests.cs tests\RemoteTests.cs tests\RecoveryTests.cs tests\TransportTests.cs tests\OutageTests.cs tests\GuardTests.cs tests\MaintenanceTests.cs || exit /b 1
dist\SelfTest.exe || exit /b 1
"%compiler%" %opts% /target:winexe /win32icon:assets\star.ico /win32manifest:src\app.manifest /out:dist\SZUReconnect.exe %source% || exit /b 1
echo Built dist\SZUReconnect.exe

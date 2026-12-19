@echo off
rem Compile Quotax.exe avec le compilateur fourni par Windows. Rien a installer.
setlocal
set NET=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
cd /d "%~dp0"
"%NET%\csc.exe" /nologo /codepage:65001 /optimize /target:winexe /out:Quotax.exe ^
 /win32icon:app\icon.ico /win32manifest:app\app.manifest /resource:app\theme.xaml,theme.xaml ^
 /r:"%NET%\WPF\PresentationFramework.dll" /r:"%NET%\WPF\PresentationCore.dll" /r:"%NET%\WPF\WindowsBase.dll" ^
 /r:"%NET%\WPF\UIAutomationProvider.dll" /r:"%NET%\WPF\UIAutomationTypes.dll" ^
 /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xaml.dll /r:System.Web.Extensions.dll /r:System.Core.dll /r:Microsoft.CSharp.dll app\MultiClaude.cs app\Island.cs app\Menus.cs app\Page.cs app\Flow.cs app\Trend.cs app\Version.cs app\Tray.cs app\Looks.cs app\Keys.cs app\Screens.cs app\Welcome.cs app\Badges.cs
if errorlevel 1 (pause & exit /b 1)
echo Quotax.exe est pret.

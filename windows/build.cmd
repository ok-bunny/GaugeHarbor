@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%fx%\csc.exe" set "fx=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
set "scratch=%TEMP%\GaugeHarbor-build-%RANDOM%-%RANDOM%"
mkdir "%scratch%" || exit /b 1
set "output=..\dist\windows"
if not exist "%output%" mkdir "%output%"
set "compiler=%fx%\csc.exe"
set "options=/nologo /codepage:65001 /utf8output /optimize+ /platform:anycpu /warnaserror+ /langversion:5"
set "refs=/lib:%fx%\WPF /r:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Management.dll,System.Web.Extensions.dll,System.Numerics.dll"
set "resources=/resource:Styles.xaml,Styles.xaml /resource:Main.xaml,Main.xaml /resource:Widget.xaml,Widget.xaml"
"%compiler%" %options% /target:exe /out:"%scratch%\Icon.exe" /r:System.Drawing.dll tools\Icon.cs || goto failed
"%scratch%\Icon.exe" "..\app\Resources\GaugeHarbor.png" "%scratch%" || goto failed
"%compiler%" %options% %refs% %resources% /resource:"%scratch%\logo.png",logo.png /win32icon:"%scratch%\app.ico" /win32manifest:app.manifest /target:winexe /out:"%scratch%\GaugeHarbor.exe" *.cs || goto failed
if /i "%~1"=="test" (
  "%compiler%" %options% %refs% %resources% /resource:"%scratch%\logo.png",logo.png /win32manifest:app.manifest /target:exe /main:GaugeHarbor.Checks /out:"%scratch%\Checks.exe" *.cs tests\Checks.cs || goto failed
  "%scratch%\Checks.exe" "%~2" || goto failed
)
copy /y "%scratch%\GaugeHarbor.exe" "%output%\GaugeHarbor.exe" >nul || goto failed
echo Built dist\windows\GaugeHarbor.exe
set "result=0"
goto finish
:failed
set "result=1"
:finish
rmdir /s /q "%scratch%"
popd
exit /b %result%

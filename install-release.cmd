@echo off
setlocal
cd /d "%~dp0"
if not exist "SurfPlay-release-signed.apk" (
  echo ERROR: SurfPlay-release-signed.apk was not found.
  echo Run build-release.cmd first and install ONLY the signed APK it creates.
  pause
  exit /b 1
)
echo This installs the signed update over the existing SurfPlay app without uninstalling it.
echo Your app data should remain intact when the installed app has the same signing key.
echo If Android reports a signature mismatch, STOP. Do NOT uninstall the old app if you need its data.
echo.
adb devices
echo.
adb install -r "SurfPlay-release-signed.apk"
echo.
echo If installation fails, copy the exact Failure line and send it for diagnosis.
pause

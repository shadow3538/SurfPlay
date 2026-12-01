@echo off
setlocal
cd /d "%~dp0"
echo ================================================
echo SurfPlay Release Build - Clean Android restore
echo ================================================

echo.
if "%SURFPLAY_KEYSTORE_PATH%"=="" (
  echo ERROR: SURFPLAY_KEYSTORE_PATH is not set.
  echo Set it to the full path of your PRIVATE surfplay.keystore file.
  goto failed
)
if not exist "%SURFPLAY_KEYSTORE_PATH%" (
  echo ERROR: keystore not found: %SURFPLAY_KEYSTORE_PATH%
  goto failed
)
if "%SURFPLAY_KS_PASS%"=="" (
  echo ERROR: SURFPLAY_KS_PASS is not set. Do not put the password in source files.
  goto failed
)

if exist bin rmdir /s /q bin
if exist obj rmdir /s /q obj

echo.
echo Clearing NuGet caches to repair incomplete AndroidX resources...
dotnet nuget locals all --clear
if errorlevel 1 goto failed

echo.
echo Restoring NuGet packages...
dotnet restore SurfPlay.csproj
if errorlevel 1 goto failed

echo.
echo Publishing Android Release APK...
dotnet publish SurfPlay.csproj -f net10.0-android -c Release -p:AndroidPackageFormat=apk --no-restore
if errorlevel 1 goto failed

echo.
set "OUT=%~dp0SurfPlay-release-signed.apk"
if exist "%OUT%" del /q "%OUT%"
for /r bin %%f in (*-Signed.apk) do copy /y "%%f" "%OUT%" >nul
if not exist "%OUT%" (
  echo.
  echo ERROR: the build finished but NO "-Signed.apk" was produced, so the signing step did not run.
  echo Do NOT install com.personal.surfplay.apk - it is unsigned and Android rejects it at the last moment.
  echo Check SURFPLAY_KEYSTORE_PATH and SURFPLAY_KS_PASS, then build with -c Release.
  goto failed
)
echo ================================================
echo INSTALL THIS FILE ONLY:
echo   %OUT%
echo (all other .apk files in bin\ are unsigned or Debug - ignore them)
echo If the phone says "App not installed": STOP and send the exact error. Do NOT uninstall SurfPlay if you need its data.
echo ================================================
pause
exit /b 0

:failed
echo.
echo BUILD FAILED. Copy the FIRST error above and send it for diagnosis.
pause
exit /b 1

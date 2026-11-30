@echo off
rem Builds the phone app (release\Ferrite Hosting.apk) and the PC app ("Ferrite Hosting.exe").
rem Needs: .NET 8 SDK, Node.js, Android Studio (its Android SDK + JDK). Put your Firebase config in firebase-config.json first.
setlocal
cd /d "%~dp0"
set "MAIN=%~dp0.."
if not defined JAVA_HOME set "JAVA_HOME=C:\Program Files\Android\Android Studio\jbr"
if not exist "%JAVA_HOME%\bin\java.exe" set "JAVA_HOME=C:\Program Files\Android\Android Studio\jbr"
if not defined ANDROID_HOME set "ANDROID_HOME=%LOCALAPPDATA%\Android\Sdk"

echo === Phone app ===
pushd mobile
if not exist node_modules call npm install --no-audit --no-fund || goto :fail
call node build.mjs || goto :fail
call npx cap sync android || goto :fail
pushd android
call .\gradlew.bat assembleRelease --no-daemon --console=plain -q || goto :fail
popd
popd
if not exist "%MAIN%\release" mkdir "%MAIN%\release"
copy /y "mobile\android\app\build\outputs\apk\release\app-release.apk" "%MAIN%\release\Ferrite Hosting.apk" >nul || goto :fail

echo === PC app ===
dotnet publish -c Release -o "bin\publish" || goto :fail
rem The running app can't be overwritten, but it can be renamed; the new one is used next start.
for %%f in ("%MAIN%\Ferrite Hosting.old*.exe") do del /q "%%~f" 2>nul
if exist "%MAIN%\Ferrite Hosting.exe" ren "%MAIN%\Ferrite Hosting.exe" "Ferrite Hosting.old-%RANDOM%.exe"
copy /y "bin\publish\MinecraftServerHosting.exe" "%MAIN%\Ferrite Hosting.exe" >nul || goto :fail
del /q "%MAIN%\OrbiCube Hosting.exe" "%MAIN%\OrbiCube Hosting.old.exe" "%MAIN%\release\OrbiCube Hosting.apk" 2>nul
del /q "%MAIN%\Orbicube.exe" "%MAIN%\Orbicube.old.exe" "%MAIN%\release\Orbicube.apk" 2>nul
del /q "%MAIN%\Minecraft Server Hosting.exe" "%MAIN%\release\MC-Hosting-Remote.apk" 2>nul
for %%f in ("%MAIN%\Ferrite Hosting.old*.exe") do del /q "%%~f" 2>nul

echo.
echo Done: release\Ferrite Hosting.apk and "Ferrite Hosting.exe" are updated.
exit /b 0
:fail
echo.
echo BUILD FAILED - see the messages above.
exit /b 1

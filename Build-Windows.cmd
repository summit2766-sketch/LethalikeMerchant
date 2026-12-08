@echo off
setlocal
set "project=%~dp0"
set "editor=%ProgramFiles%\Unity\Hub\Editor\6000.0.79f1\Editor\Unity.exe"
if not exist "%editor%" (
    echo Open Game in Unity Hub with Unity 6000.0.79f1 and select Dungeon Merchant - Build Windows.
    exit /b 1
)
if not exist "%project%Builds" mkdir "%project%Builds"
for %%I in ("%project%.") do set "projectRoot=%%~fI"
start "" /wait "%editor%" -batchmode -nographics -quit -projectPath "%projectRoot%" -executeMethod MakeBuild.Windows -logFile "%project%Builds\Windows-build.log"
if errorlevel 1 (
    echo Build failed. See Builds\Windows-build.log.
    exit /b 1
)
if not exist "%project%Builds\Windows\DungeonMerchant.exe" exit /b 1
echo Built %project%Builds\Windows\DungeonMerchant.exe

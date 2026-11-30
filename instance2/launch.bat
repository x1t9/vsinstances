@echo off
if not exist "%~dp0Code.exe" (
  echo Portable VS Code files are missing. Open VS Launcher to repair this instance.
  exit /b 1
)
if not exist "%~dp0data\user-data" mkdir "%~dp0data\user-data"
if not exist "%~dp0data\extensions" mkdir "%~dp0data\extensions"
start "" "%~dp0Code.exe" --user-data-dir "%~dp0data\user-data" --extensions-dir "%~dp0data\extensions" --new-window %*

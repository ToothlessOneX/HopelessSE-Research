@echo off
rem ---------------------------------------------------------------------------
rem  PlanetSculpt, launched on Windows.
rem
rem  Double-clicking planetsculpt.py works, but if python is missing or numpy is
rem  not installed the console window closes before you can read why. This
rem  keeps it open and says what to do.
rem
rem  Drop a folder of six face PNGs onto this file to open that world.
rem ---------------------------------------------------------------------------
cd /d "%~dp0"

if not exist "%~dp0planetsculpt.py" (
    echo.
    echo Could not find planetsculpt.py next to this launcher.
    echo If you opened a ZIP file directly in Windows Explorer, extract the
    echo entire folder first before running %~nx0.
    echo.
    pause
    exit /b 1
)

set "PY="
py -3 -c "import sys" >nul 2>nul && set "PY=py -3"
if not defined PY python -c "import sys" >nul 2>nul && set "PY=python"

if not defined PY (
    echo.
    echo Python 3 was not found.
    echo.
    echo Install it from https://www.python.org/downloads/windows/ and tick
    echo "Add python.exe to PATH" on the first screen of the installer.
    echo INSTALL.txt in this folder has the whole thing written out.
    echo.
    pause
    exit /b 1
)

%PY% -c "import tkinter" >nul 2>nul
if errorlevel 1 (
    echo.
    echo tkinter is not available for that Python installation.
    echo Reinstall Python from python.org with tcl/tk enabled.
    echo.
    pause
    exit /b 1
)

%PY% -c "import numpy" >nul 2>nul
if errorlevel 1 (
    echo.
    echo numpy is not installed for that python. Run:
    echo.
    echo     %PY% -m pip install numpy
    echo.
    pause
    exit /b 1
)

%PY% -B planetsculpt.py %*
if errorlevel 1 (
    echo.
    echo PlanetSculpt stopped with an error. The lines above say why.
    pause
)

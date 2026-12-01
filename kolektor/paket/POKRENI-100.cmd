@echo off
chcp 65001 >nul
title LUSTRE MUSIC COLLECTOR - 100 pesama
set FOLDER=C:\LustreKolektor
if exist "%LOCALAPPDATA%\Programs\LustreKolektor\folder.txt" set /p FOLDER=<"%LOCALAPPDATA%\Programs\LustreKolektor\folder.txt"
if exist "%~dp0folder.txt" set /p FOLDER=<"%~dp0folder.txt"
echo LUSTRE MUSIC COLLECTOR: puni %FOLDER%\Test do 100 pesama.
echo Moze trajati sat ili dva. Zaustavljanje: Ctrl+C; sledece pokretanje nastavlja.
echo VAZNO: pokrecite samo kad je kafic zatvoren (radio moze da kasni sa pretapanjem).
echo.
"%~dp0LustreKolektor.exe" --folder "%FOLDER%" --cilj 100
echo.
start "" "%FOLDER%\Test"
start "" notepad "%FOLDER%\izvestaj.txt"
pause

@echo off
chcp 65001 >nul
title LUSTRE MUSIC COLLECTOR - proba (20 pesama)
set FOLDER=C:\LustreKolektor
if exist "%LOCALAPPDATA%\Programs\LustreKolektor\folder.txt" set /p FOLDER=<"%LOCALAPPDATA%\Programs\LustreKolektor\folder.txt"
if exist "%~dp0folder.txt" set /p FOLDER=<"%~dp0folder.txt"
echo LUSTRE MUSIC COLLECTOR - proba: 20 pesama u %FOLDER%\Test
echo Radio se ne menja. Zaustavljanje: Ctrl+C (sve dodato ostaje sacuvano).
echo VAZNO: pokrecite samo kad je kafic zatvoren (radio moze da kasni sa pretapanjem).
echo.
"%~dp0LustreKolektor.exe" --folder "%FOLDER%" --cilj 20
echo.
echo Gotovo. Otvaram folder sa muzikom i izvestaj...
start "" "%FOLDER%\Test"
start "" notepad "%FOLDER%\izvestaj.txt"
pause

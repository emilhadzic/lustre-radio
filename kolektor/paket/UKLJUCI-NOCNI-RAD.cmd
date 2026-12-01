@echo off
chcp 65001 >nul
title LUSTRE MUSIC COLLECTOR - ukljuci nocni rad
rem Koliko pesama kolektor puni (mozete promeniti broj):
set CILJ=1000
set FOLDER=C:\LustreKolektor
if exist "%LOCALAPPDATA%\Programs\LustreKolektor\folder.txt" set /p FOLDER=<"%LOCALAPPDATA%\Programs\LustreKolektor\folder.txt"
if exist "%~dp0folder.txt" set /p FOLDER=<"%~dp0folder.txt"
set CILJ_FOLDER=%LOCALAPPDATA%\Programs\LustreKolektor
echo Kopiram kolektor u %CILJ_FOLDER% ...
if not exist "%CILJ_FOLDER%" mkdir "%CILJ_FOLDER%"
copy /Y "%~dp0LustreKolektor.exe" "%CILJ_FOLDER%\" >nul || goto greska
copy /Y "%~dp0UPUTSTVO.txt" "%CILJ_FOLDER%\" >nul
if exist "%~dp0folder.txt" copy /Y "%~dp0folder.txt" "%CILJ_FOLDER%\" >nul
echo Zakazujem rad svake noci u 04:00 (najvise 2,5 sata, cilj %CILJ% pesama) ...
schtasks /Create /F /TN "LUSTRE Kolektor" /SC DAILY /ST 04:00 /TR "\"%CILJ_FOLDER%\LustreKolektor.exe\" --folder %FOLDER% --cilj %CILJ% --minuta 150" || goto greska
echo.
echo GOTOVO. Kolektor ce svake noci u 04:00 sam dopunjavati %FOLDER%\Test
echo do %CILJ% pesama. Izvestaj svake noci: %FOLDER%\izvestaj.txt
echo Iskljucivanje: ISKLJUCI-NOCNI-RAD.cmd
pause
exit /b 0
:greska
echo.
echo GRESKA: nocni rad nije ukljucen. Posaljite ovu poruku Claude-u.
pause
exit /b 1

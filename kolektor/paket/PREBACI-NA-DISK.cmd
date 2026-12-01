@echo off
chcp 65001 >nul
setlocal
title LUSTRE MUSIC COLLECTOR - prebaci na drugi disk
set STARI=C:\LustreKolektor
if exist "%LOCALAPPDATA%\Programs\LustreKolektor\folder.txt" set /p STARI=<"%LOCALAPPDATA%\Programs\LustreKolektor\folder.txt"
if exist "%~dp0folder.txt" set /p STARI=<"%~dp0folder.txt"
echo Sada kolektor koristi: %STARI%
echo.
echo Diskovi na ovom racunaru:
powershell -NoProfile -Command "Get-PSDrive -PSProvider FileSystem | Where-Object { $_.Used -ne $null } | Format-Table @{n='Slovo';e={$_.Name}}, @{n='Slobodno (GB)';e={[math]::Round($_.Free/1GB)}}, @{n='Naziv';e={$_.Description}} -AutoSize"
set /p DISK=Upisite slovo eksternog diska (npr. E) i pritisnite Enter: 
set DISK=%DISK::=%
set DISK=%DISK: =%
set DISK=%DISK:\=%
if "%DISK%"=="" goto greska
if not exist "%DISK%:\" (
  echo Disk %DISK%: ne postoji ili nije prikljucen.
  goto greska
)
set NOVI=%DISK%:\LustreKolektor
if /I "%NOVI%"=="%STARI%" (
  echo Kolektor vec koristi %NOVI%.
  goto kraj
)
echo.
echo Premestam %STARI%  ->  %NOVI%  (pesme, evidencija, baza kolektora)...
if exist "%STARI%" (
  robocopy "%STARI%" "%NOVI%" /E /MOVE /R:2 /W:2 /NFL /NDL /NJH /NJS /NP
  if errorlevel 8 goto greska
) else (
  mkdir "%NOVI%" 2>nul
)
>"%~dp0folder.txt" echo %NOVI%
if exist "%LOCALAPPDATA%\Programs\LustreKolektor\LustreKolektor.exe" copy /Y "%~dp0folder.txt" "%LOCALAPPDATA%\Programs\LustreKolektor\" >nul
echo.
echo GOTOVO. Kolektor od sada koristi %NOVI%
echo.
echo JOS DVA KORAKA:
echo  1. Pokrenite UKLJUCI-NOCNI-RAD.cmd ponovo (da nocni rad puni novi disk).
echo  2. U radiju: admin panel - Folderi sa muzikom - uklonite %STARI%\Test,
echo     pa "Dodaj folder" - %NOVI%\Test
goto kraj
:greska
echo.
echo Nista nije promenjeno. Proverite disk i pokusajte ponovo.
:kraj
pause

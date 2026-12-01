@echo off
chcp 65001 >nul
title LUSTRE MUSIC COLLECTOR - proba (20 pesama)
echo LUSTRE MUSIC COLLECTOR - proba: 20 pesama u C:\LustreKolektor\Test
echo Radio se ne menja. Zaustavljanje: Ctrl+C (sve dodato ostaje sacuvano).
echo VAZNO: pokrecite samo kad je kafic zatvoren (radio moze da kasni sa pretapanjem).
echo.
"%~dp0LustreKolektor.exe" --folder C:\LustreKolektor --cilj 20
echo.
echo Gotovo. Otvaram folder sa muzikom i izvestaj...
start "" "C:\LustreKolektor\Test"
start "" notepad "C:\LustreKolektor\izvestaj.txt"
pause

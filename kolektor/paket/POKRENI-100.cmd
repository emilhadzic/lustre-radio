@echo off
chcp 65001 >nul
title LUSTRE MUSIC COLLECTOR - 100 pesama
echo LUSTRE MUSIC COLLECTOR: puni C:\LustreKolektor\Test do 100 pesama.
echo Moze trajati sat ili dva. Zaustavljanje: Ctrl+C; sledece pokretanje nastavlja.
echo VAZNO: pokrecite samo kad je kafic zatvoren (radio moze da kasni sa pretapanjem).
echo.
"%~dp0LustreKolektor.exe" --folder C:\LustreKolektor --cilj 100
echo.
start "" "C:\LustreKolektor\Test"
start "" notepad "C:\LustreKolektor\izvestaj.txt"
pause

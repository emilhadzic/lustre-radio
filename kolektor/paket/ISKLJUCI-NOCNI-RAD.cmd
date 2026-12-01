@echo off
chcp 65001 >nul
title LUSTRE MUSIC COLLECTOR - iskljuci nocni rad
schtasks /Delete /F /TN "LUSTRE Kolektor"
echo.
echo Nocni rad je iskljucen. Muzika u C:\LustreKolektor\Test ostaje.
pause

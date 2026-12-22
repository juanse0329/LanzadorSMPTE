@echo off
chcp 65001 >nul
cd /d "%~dp0"
title Lanzador SMPTE
if exist .venv\listo.txt goto run
echo Preparando por primera vez. Necesita internet...
py -3 -m venv .venv || python -m venv .venv || goto nopy
.venv\Scripts\python -m pip install numpy sounddevice || goto fail
echo ok> .venv\listo.txt
:run
.venv\Scripts\python app.py
pause
exit /b
:nopy
echo No encuentro Python. Instalalo desde python.org y marca "Add to PATH".
pause
exit /b
:fail
echo No se pudo instalar. Revisa el internet y vuelve a abrir este archivo.
pause

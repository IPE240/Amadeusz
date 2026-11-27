@echo off
REM Amadeusz (LokalneAI) - instalacja. Uruchom zwyklym dwuklikiem na koncie osoby, ktora bedzie uzywac Amadeusza
REM (nie "Uruchom jako administrator"). Program trafia do C:\Program Files\Amadeusz - w trakcie Windows zapyta
REM o zgode administratora (okienko UAC). Parametry przekazywane do instaluj.ps1, np.:
REM   instaluj.bat -SerwerModelu http://serwer-ai:11434
REM   instaluj.bat -Model qwen3.5:4b-q4_K_M        (bez pytania o modele; kilka po przecinku)
REM   instaluj.bat -BezPytan                       (model zalecany, folder C:\Program Files\Amadeusz)
REM   instaluj.bat -Folder "D:\Programy\Amadeusz"  (inny folder programu)
REM   bez parametrow: instalator zaproponuje folder i pokaze liste modeli do wyboru
REM
REM -ExecutionPolicy Bypass dotyczy tylko tego jednego uruchomienia naszego instaluj.ps1: domyslna zasada Windows
REM (Restricted) nie uruchomi zadnego pliku .ps1. Zanim rozpakujesz paczke, sprawdz sume zipa (CZYTAJ.txt) -
REM instaluj.ps1 sprawdza potem kazdy plik paczki wedlug MANIFEST.json.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0instaluj.ps1" %*
if errorlevel 1 (
    echo.
    echo Instalacja nie powiodla sie albo zostala przerwana - opis wyzej.
)
pause

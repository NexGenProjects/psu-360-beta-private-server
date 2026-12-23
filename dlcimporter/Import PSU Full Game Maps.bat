@echo off
rem Copies the Xbox 360 full game's (and the AOTI add-on's) maps that this game lacks into DATA\Scene and DATA\Scene2 (about 3.2 GB; the game's own files are never replaced).
rem Needs the full game in DLC Importer\Full Game Files To Import\PSU XBOX 360 Files To Import\PSU Original\XEX. Added 2026-12-21.
echo Importing the Phantasy Star Universe full game's maps. This takes a few minutes; close the game first.
"%~dp0DLC Importer.exe" xbox360-full
echo.
echo And the Ambition of the Illuminus add-on's maps and music (from its zip in PSU AOTI Files To Import; the first time takes it out of the zip).
"%~dp0DLC Importer.exe" aoti-360
echo.
pause

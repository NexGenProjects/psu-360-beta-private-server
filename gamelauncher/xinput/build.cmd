@echo off
rem Builds xinput1_4.dll (the Game Launcher's controller remap) with Visual Studio 2019's C compiler, x64.
setlocal
cd /d "%~dp0"
call "C:\Program Files (x86)\Microsoft Visual Studio\2019\Community\VC\Auxiliary\Build\vcvars64.bat" >nul || call "C:\Program Files (x86)\Microsoft Visual Studio\2019\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul
if not exist out mkdir out
cl /nologo /O2 /W3 /MT /LD xinput_remap.c /Foout\ /Feout\xinput1_4.dll /link /DEF:xinput1_4.def /NODEFAULTLIB:xinput.lib kernel32.lib

@echo off
start "" pythonw -I "%~dp0flowchart\serve.py"
timeout /t 1 /nobreak >nul
start "" http://127.0.0.1:8765

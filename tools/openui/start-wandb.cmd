@echo off
setlocal
cd /d "%~dp0"
set "USERPROFILE=%CD%\.venv"
set "DATABASE="
set "OPENUI_HOST=http://127.0.0.1:7878"
set "OPENUI_CORS_ORIGINS=http://127.0.0.1:7878"
set "WANDB_MODE=disabled"
set "PYTHONUTF8=1"
".venv\Scripts\python.exe" -m uvicorn openui.server:app --host 127.0.0.1 --port 7878 --no-access-log

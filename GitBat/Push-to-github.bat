@echo off
setlocal enabledelayedexpansion

echo ===========================================
echo   Professional Git Deployer for Aliz
echo ===========================================

:: گرفتن اطلاعات
set /p "repoUrl=Enter your GitHub URL: "
set /p "projectPath=Enter your project folder path: "
set /p "token=Enter your GitHub PAT: "

:: حذف https:// اگر کاربر وارد کرده باشد
set repoUrl=%repoUrl:https://=%
set repoUrl=%repoUrl:http://=%

:: رفتن به مسیر پروژه
cd /d "%projectPath%"
if %errorlevel% neq 0 (
    echo [ERROR] Invalid project path!
    pause
    exit /b
)

:: تشخیص شاخه فعلی
for /f "tokens=*" %%i in ('git branch --show-current') do set branch=%%i

echo [INFO] Current branch: %branch%

:: ست کردن ریموت با توکن
git remote set-url origin https://%token%@%repoUrl%.git

echo [INFO] Staging files...
git add .

set /p "commitMsg=Enter commit message: "
git commit -m "%commitMsg%" 2>nul

echo [INFO] Pushing to GitHub...
git push -u origin %branch%

:: حذف توکن بعد از پوش
git remote set-url origin https://%repoUrl%.git

echo ===========================================
echo   Deployment Finished Successfully!
echo ===========================================
pause

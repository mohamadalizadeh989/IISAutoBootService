@echo off
setlocal EnableDelayedExpansion

:: GitHub Clone Script (Plain Text Token Input)

:: Get the GitHub repo URL
set /p GITHUB_URL=Enter the GitHub repository URL (e.g. https://github.com/user/repo.git): 

:: Extract repo path from URL
set "REPO_PATH=%GITHUB_URL:https://github.com/=%"
set "REPO_PATH=%REPO_PATH:http://github.com/=%"

:: Ask if private
set /p USE_TOKEN=Is this a private repository? (yes/no): 

:: If private, prompt for token in visible input
if /I "%USE_TOKEN%"=="yes" (
    echo.
    set /p GITHUB_TOKEN=Please paste your GitHub personal access token: 
    set "CLONE_URL=https://x-access-token:!GITHUB_TOKEN!@github.com/!REPO_PATH!"
) else (
    set "CLONE_URL=%GITHUB_URL%"
)

:: Now ask for destination
echo.
set /p DESTINATION_PATH=Enter the full path where you want to clone the repository: 

:: Clone the repo
echo.
echo Cloning repository from: !CLONE_URL!
git clone "!CLONE_URL!" "!DESTINATION_PATH!"
if %ERRORLEVEL% NEQ 0 (
    echo.
    echo ❌ Error: Failed to clone the repository.
    echo Check the URL, token, or repository access permissions.
    pause
    exit /b 1
)

echo.
echo ✅ Repository cloned successfully to: !DESTINATION_PATH!
pause

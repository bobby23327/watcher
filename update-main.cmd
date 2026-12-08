@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "repo_root=%~dp0"
set "main_ref=refs/heads/main"
set "origin_main_ref=refs/remotes/origin/main"

call :update_main
set "update_exit_code=%errorlevel%"
if not "%update_exit_code%"=="0" echo Update stopped. See the output above. 1>&2
pause
exit /b %update_exit_code%

:update_main
pushd "%repo_root%" || exit /b 1
call :sync_main
set "update_exit_code=%errorlevel%"
popd
exit /b %update_exit_code%

:sync_main
call :require_main || exit /b 1
git fetch --no-tags origin "%main_ref%:%origin_main_ref%" || exit /b 1
call :require_main || exit /b 1
git merge-tree --write-tree --quiet HEAD "%origin_main_ref%"
if errorlevel 2 exit /b %errorlevel%
if errorlevel 1 (
    echo Committed changes conflict between local main and origin/main. 1>&2
    exit /b 1
)
git merge --ff --no-edit --no-autostash --no-overwrite-ignore "%origin_main_ref%"
exit /b %errorlevel%

:require_main
set "checked_out_ref="
for /f "delims=" %%R in ('git symbolic-ref --quiet HEAD') do set "checked_out_ref=%%R"
setlocal EnableDelayedExpansion
if "!checked_out_ref!"=="!main_ref!" (
    endlocal
    exit /b 0
)
endlocal
echo Check out the local main branch before running this script. 1>&2
exit /b 1

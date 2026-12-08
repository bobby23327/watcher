@echo off
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" || exit /b 1

set "vb_python=%VOICEBENCH_PYTHON%"
set "vb_python_args="
if defined vb_python goto check_python
for %%P in ("%~dp0.venv\Scripts\python.exe" "%USERPROFILE%\.voicebench-v07\venv\Scripts\python.exe") do if exist "%%~P" (
    set "vb_python=%%~P"
    goto check_python
)

py -3 -c "import sys; raise SystemExit(sys.version_info < (3, 10))" >nul 2>&1
if not errorlevel 1 (
    set "vb_python=py"
    set "vb_python_args=-3"
    goto run
)
set "vb_python=python"

:check_python
"%vb_python%" -c "import sys; raise SystemExit(sys.version_info < (3, 10))" >nul 2>&1
if errorlevel 1 (
    echo Voicebench requires a working Python 3.10 or later. 1>&2
    echo Install Python or set VOICEBENCH_PYTHON to the full path of python.exe. 1>&2
    set "vb_exit=1"
    goto failed
)

:run
set "NO_PROXY=localhost,127.0.0.1,::1,%NO_PROXY%"
if /i "%~1"=="--legacy" goto legacy
"%vb_python%" %vb_python_args% -X utf8 -m voicebench.quick %*
goto result

:legacy
"%vb_python%" %vb_python_args% -X utf8 -m voicebench.server %2 %3 %4 %5 %6 %7 %8 %9

:result
set "vb_exit=%errorlevel%"
if "%vb_exit%"=="0" goto done

:failed
if "%~1"=="" pause

:done
popd
exit /b %vb_exit%

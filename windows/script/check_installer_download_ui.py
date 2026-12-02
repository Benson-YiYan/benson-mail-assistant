"""Compile a disposable Setup and verify its real dependency progress page."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time

from pywinauto import Desktop


SYNTHETIC_HELPER = r"""
param($Mode, $Components, $ResultFile, $MinimumDotnet, $MinimumWinUI, $ProgressFile, $CancelFile)
$ErrorActionPreference = 'Stop'
function Write-Result([string[]]$Lines) {
    [IO.File]::WriteAllLines($ResultFile + '.tmp', @('[Prerequisites]') + $Lines, [Text.Encoding]::Unicode)
    [IO.File]::Move($ResultFile + '.tmp', $ResultFile)
}
if ($Mode -eq 'Detect') {
    Write-Result @('Status=detected', 'DotNet=0', 'WinUI=1')
    exit 0
}
if ($Mode -ne 'Install' -or $Components -ne 'dotnet') { exit 2 }
$fixture = $env:BENSON_RUNTIME_PROGRESS_FIXTURE
$nextSample = Join-Path $fixture 'advance-progress'
$clock = [Diagnostics.Stopwatch]::StartNew()
[IO.File]::WriteAllText($ProgressFile, "${PID}|download|dotnet|1048576|4194304`n", [Text.Encoding]::ASCII)
$advanced = $false
while ($clock.ElapsedMilliseconds -lt 40000) {
    if ([IO.File]::Exists($CancelFile)) {
        [IO.File]::WriteAllText((Join-Path $fixture 'cancel-observed'), 'cancelled')
        Write-Result @('Status=cancelled')
        exit 1
    }
    if (!$advanced -and [IO.File]::Exists($nextSample)) {
        try {
            [IO.File]::WriteAllText($ProgressFile, "${PID}|download|dotnet|2097152|4194304`n", [Text.Encoding]::ASCII)
            $advanced = $true
        } catch [IO.IOException] { }
    }
    Start-Sleep -Milliseconds 100
}
Write-Result @('Status=failed', 'Error=Timed out waiting for Setup to cancel the test download')
exit 1
"""


def wait_for(predicate, description, timeout=15):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        value = predicate()
        if value:
            return value
        time.sleep(0.1)
    raise AssertionError(f"Timed out waiting for {description}")


def wizard_window():
    windows = Desktop(backend="win32").windows(class_name="TWizardForm", visible_only=True)
    return next((window for window in windows if "Email Assistant" in window.window_text()), None)


def progress_is(wizard, expected_percent):
    for bar in wizard.descendants(class_name="TNewProgressBar"):
        if not bar.is_visible():
            continue
        position = bar.send_message_timeout(0x0408, timeout=0.5)  # PBM_GETPOS
        maximum = bar.send_message_timeout(0x0407, timeout=0.5)  # PBM_GETRANGE, high limit
        if isinstance(position, int) and isinstance(maximum, int) and maximum > 0:
            if round(100 * position / maximum) == expected_percent:
                return True
    return False


def check_download_ui(fixture, tiny, evidence):
    windows = Path(__file__).resolve().parents[1]
    compiler_dir = Path(os.environ.get("RUNNER_TEMP", tempfile.gettempdir()))
    compiler = compiler_dir / "BensonMail-Inno-7.1.0" / "ISCC.exe"
    version = "200001010000"
    installer = fixture / "installer"
    installer.mkdir()
    (fixture / "assets").mkdir()
    for name in ("BensonMail.iss", "installed.json"):
        shutil.copyfile(windows / "installer" / name, installer / name)
    shutil.copyfile(windows / "assets" / "mail.ico", fixture / "assets" / "mail.ico")
    (installer / "prerequisites.ps1").write_text(SYNTHETIC_HELPER, encoding="ascii")
    with (evidence / "installer-download-compiler.log").open("wb") as output:
        subprocess.run(
            [str(compiler), f"/DAppVersion={version}", f"/DPackageDir={tiny}",
             "/DMinimumDotnet=8.0.32", str(installer / "BensonMail.iss")],
            cwd=installer, stdout=output, stderr=subprocess.STDOUT, check=True, timeout=45,
        )

    target = fixture / "BensonMail"
    setup = fixture / "dist" / f"BensonMail-Windows-x64-Setup-{version}.exe"
    log = evidence / "installer-download-ui.log"
    process = subprocess.Popen(
        [str(setup), "/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SP-",
         "/LANG=english", "/INSTALLDEPENDENCIES=1", f"/DIR={target}", f"/LOG={log}"],
        env={**os.environ, "BENSON_RUNTIME_PROGRESS_FIXTURE": str(fixture)},
    )
    try:
        wizard = wait_for(wizard_window, "the Setup window")
        wait_for(lambda: progress_is(wizard, 25), "one-quarter download progress")
        (fixture / "advance-progress").touch()
        wait_for(lambda: progress_is(wizard, 50), "halfway download progress")
        assert wizard.is_enabled(), "Setup window became disabled during dependency download"
        cancel = next(
            button for button in wizard.descendants(class_name="TNewButton")
            if button.is_visible() and button.is_enabled() and button.window_text() == "Cancel download"
        )
        wizard.set_focus()
        wizard.capture_as_image().save(evidence / "installer-download-halfway.png")
        cancel.click_input()
        wait_for((fixture / "cancel-observed").exists, "the helper receiving the cancellation")
        assert process.wait(timeout=15) != 0, "Cancelled dependency installation unexpectedly succeeded"
        assert not target.exists(), "Cancelling dependency download still created the installation directory"
    finally:
        if process.poll() is None:
            process.terminate()
            process.wait(timeout=10)


def main():
    tiny, evidence = (Path(path).resolve() for path in sys.argv[1:3])
    result = {"ok": False}
    try:
        with tempfile.TemporaryDirectory(prefix="BensonMail-download-ui-") as directory:
            check_download_ui(Path(directory), tiny, evidence)
        result.update(ok=True, progress_percent=[25, 50], cancel_received=True, app_installed=False)
    except Exception as error:
        result["error"] = repr(error)
        raise
    finally:
        (evidence / "installer-download-ui-result.json").write_text(json.dumps(result, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()

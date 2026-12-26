"""Run selected native CtxDrop review cases on a private Windows desktop.

An owned portable test copy supplies all app state. A Windows Job Object bounds
the full process tree. No fallback to the runner's visible desktop is allowed.
This check does not qualify installation, Settings, or Narrator on Windows 11.
"""
import argparse
import ctypes as c
from ctypes import wintypes as w
import os
from pathlib import Path
import shutil
import sys
import tempfile
import xml.etree.ElementTree as ET


def contain_this_process():
    class Basic(c.Structure):
        _fields_ = [
            ("process_time", c.c_int64), ("job_time", c.c_int64),
            ("flags", w.DWORD), ("min_ws", c.c_size_t), ("max_ws", c.c_size_t),
            ("process_limit", w.DWORD), ("affinity", c.c_size_t),
            ("priority", w.DWORD), ("scheduling", w.DWORD),
        ]

    class Extended(c.Structure):
        _fields_ = [
            ("basic", Basic), ("io_counters", c.c_uint64 * 6),
            ("process_memory", c.c_size_t), ("job_memory", c.c_size_t),
            ("peak_process", c.c_size_t), ("peak_job", c.c_size_t),
        ]

    kernel = c.WinDLL("kernel32", use_last_error=True)
    kernel.CreateJobObjectW.argtypes = [c.c_void_p, w.LPCWSTR]
    kernel.CreateJobObjectW.restype = w.HANDLE
    kernel.SetInformationJobObject.argtypes = [w.HANDLE, c.c_int, c.c_void_p, w.DWORD]
    kernel.SetInformationJobObject.restype = w.BOOL
    kernel.GetCurrentProcess.restype = w.HANDLE
    kernel.AssignProcessToJobObject.argtypes = [w.HANDLE, w.HANDLE]
    kernel.AssignProcessToJobObject.restype = w.BOOL
    handle = kernel.CreateJobObjectW(None, None)
    if not handle:
        raise c.WinError(c.get_last_error())
    limits = Extended()
    limits.basic.flags = 0x2000  # JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE; no breakaway.
    if not kernel.SetInformationJobObject(handle, 9, c.byref(limits), c.sizeof(limits)):
        raise c.WinError(c.get_last_error())
    if not kernel.AssignProcessToJobObject(handle, kernel.GetCurrentProcess()):
        raise c.WinError(c.get_last_error())
    # Do not CloseHandle here: the wrapper belongs to the job too. Windows
    # closes this non-inheritable handle at process exit, killing any remainder.


def require_all_cases(report, legacy_four=False, zip_selection=False):
    root = ET.parse(report).getroot()
    counters = root.find("./{*}ResultSummary/{*}Counters")
    results = root.findall("./{*}Results/{*}UnitTestResult")
    count = (4 if legacy_four else 7) + (2 if zip_selection else 0)
    if counters is None or any(counters.get(key) != str(count) for key in ("total", "executed", "passed")):
        raise RuntimeError(f"Expected exactly {count} executed and passed native desktop cases.")
    if any(counters.get(key) != "0" for key in ("failed", "notExecuted", "error", "timeout")):
        raise RuntimeError("Native batch review had a failure, skip, or timeout.")
    cases = {r.get("testName", "").rsplit("(", 1)[-1] for r in results}
    expected = {'chooseFolder: False, policy: "normal")', 'chooseFolder: True, policy: "normal")',
                'chooseFolder: False, policy: "skip")', 'chooseFolder: False, policy: "keep")'}
    if not legacy_four:
        expected.update({'mode: "later")', 'mode: "retry")', 'mode: "locked")'})
    if zip_selection:
        expected.update({'execute: False)', 'execute: True)'})
    if (len(results) != count or cases != expected
            or any(r.get("outcome") != "Passed" for r in results)):
        raise RuntimeError(f"All expected native batch review variants must pass: {cases}")


def require_drive_cases(report):
    root = ET.parse(report).getroot()
    counters = root.find("./{*}ResultSummary/{*}Counters")
    results = root.findall("./{*}Results/{*}UnitTestResult")
    if counters is None or any(counters.get(key) != "2" for key in ("total", "executed", "passed")):
        raise RuntimeError("Expected exactly two executed and passed drive-inspection cases.")
    if any(counters.get(key) != "0" for key in ("failed", "notExecuted", "error", "timeout")):
        raise RuntimeError("Drive inspection had a failure, skip, or timeout.")
    expected = {
        "CtxDrop.Tests.DriveInfoFormTests.Explicit_cancel_restores_controls_and_discards_late_results(escape: False)",
        "CtxDrop.Tests.DriveInfoFormTests.Explicit_cancel_restores_controls_and_discards_late_results(escape: True)",
    }
    if (len(results) != 2 or {r.get("testName") for r in results} != expected
            or any(r.get("outcome") != "Passed" for r in results)):
        raise RuntimeError("Both exact drive-inspection cancel variants must pass.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--harness", type=Path, required=True)
    parser.add_argument("--test-dir", type=Path, required=True)
    parser.add_argument("--legacy-four", action="store_true", help="Exact historical baseline before recovery cases existed")
    parser.add_argument("--zip-selection", action="store_true", help="Also require the two real ZIP review cases")
    parser.add_argument("--drive-inspection", action="store_true",
                        help="Run only the two synthetic drive-inspection cancel variants")
    parser.add_argument("--coverage-output", type=Path, help="Retain actual off-screen Cobertura after all required cases pass")
    parser.add_argument("--collector-dir", type=Path, help="Pinned coverlet.collector build directory")
    args = parser.parse_args()
    if args.drive_inspection and (args.legacy_four or args.zip_selection or args.coverage_output):
        parser.error("drive inspection is a separate synthetic gate")
    if args.coverage_output and (not args.collector_dir or not (args.collector_dir / "coverlet.collector.dll").is_file()):
        parser.error("coverage requires the restored coverlet.collector directory")
    if os.name != "nt":
        parser.error("this check requires a Windows runner")
    source = args.test_dir.resolve(strict=True)
    if not (source / "CtxDrop.Tests.dll").is_file():
        parser.error("--test-dir must hold the built test assembly")
    harness = args.harness.resolve(strict=True)
    if not (harness / "offscreen_win32.py").is_file():
        parser.error("--harness must hold the pinned off-screen helper")
    sys.path.insert(0, str(harness))
    from offscreen_win32 import TestDesktop

    dotnet = shutil.which("dotnet.exe")
    if dotnet is None:
        raise RuntimeError("dotnet.exe not found")
    contain_this_process()
    scratch_parent = os.environ.get("RUNNER_TEMP") or tempfile.gettempdir()
    with tempfile.TemporaryDirectory(prefix="ctxdrop-native-batch-", dir=scratch_parent) as area:
        root = Path(area)
        app, temp, reports = root / "app", root / "temp", root / "reports"
        temp.mkdir()
        reports.mkdir()
        # Copy test dependencies, not config or previous result data.
        ignore = shutil.ignore_patterns("config.json*", "queue.json*", "runs.json*", "*.log",
                                        "Backups", "test-backups", "temp", "tools", "TestResults",
                                        "CtxDrop.portable", "*.trx", "*.partial*")
        shutil.copytree(source, app, ignore=ignore)
        (app / "CtxDrop.portable").touch(exist_ok=False)
        os.environ.update(CTXDROP_OFFSCREEN_NATIVE_TESTS="1", TEMP=str(temp), TMP=str(temp),
                          DOTNET_PROCESSOR_COUNT="2")
        report = reports / "batch-review.trx"
        coverage = ['/Collect:XPlat Code Coverage', '/TestAdapterPath:' + str(args.collector_dir.resolve())] if args.coverage_output else []
        test_filter = ("FullyQualifiedName~DriveInfoFormTests.Explicit_cancel_restores_controls_and_discards_late_results"
                       if args.drive_inspection else "FullyQualifiedName~BatchOutputReviewNativeTests")
        if not args.drive_inspection and not args.zip_selection:
            test_filter += "&FullyQualifiedName!~Zip_selection_members_are_reviewed_without_persistent_retry"
        with TestDesktop() as desktop:
            proc = desktop.start(dotnet, "vstest", app / "CtxDrop.Tests.dll",
                                 "/TestCaseFilter:" + test_filter,
                                 "/Logger:trx;LogFileName=batch-review.trx",
                                 "/ResultsDirectory:" + str(reports), *coverage, cwd=app)
            status = desktop.wait(proc, 95000)
        if status:
            raise RuntimeError(f"Native review vstest failed (exit {status}).")
        if args.drive_inspection:
            require_drive_cases(report)
            print("Native drive inspection proof: both synthetic cancel variants passed; 0 skipped.")
            return
        require_all_cases(report, args.legacy_four, args.zip_selection)
        if args.coverage_output:
            files = list(reports.glob("*/coverage.cobertura.xml"))
            if len(files) != 1 or not files[0].is_file():
                raise RuntimeError("Expected exactly one native coverage report.")
            with args.coverage_output.open("xb") as output:
                output.write(files[0].read_bytes())
        print(f"Native desktop proof: all {(4 if args.legacy_four else 7) + (2 if args.zip_selection else 0)} cases passed; 0 skipped.")


if __name__ == "__main__":
    main()

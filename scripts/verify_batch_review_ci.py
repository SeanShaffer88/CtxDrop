"""Run only the native CtxDrop batch-review cases on a private Windows desktop.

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


def require_all_cases(report):
    root = ET.parse(report).getroot()
    counters = root.find("./{*}ResultSummary/{*}Counters")
    results = root.findall("./{*}Results/{*}UnitTestResult")
    if counters is None or any(counters.get(key) != "4" for key in ("total", "executed", "passed")):
        raise RuntimeError("Expected exactly four executed and passed native batch review cases.")
    if any(counters.get(key) != "0" for key in ("failed", "notExecuted", "error", "timeout")):
        raise RuntimeError("Native batch review had a failure, skip, or timeout.")
    cases = {r.get("testName", "").rsplit("(", 1)[-1] for r in results}
    expected = {'chooseFolder: False, policy: "normal")', 'chooseFolder: True, policy: "normal")',
                'chooseFolder: False, policy: "skip")', 'chooseFolder: False, policy: "keep")'}
    if (len(results) != 4 or cases != expected
            or any(r.get("outcome") != "Passed" for r in results)):
        raise RuntimeError(f"All expected native batch review variants must pass: {cases}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--harness", type=Path, required=True)
    parser.add_argument("--test-dir", type=Path, required=True)
    args = parser.parse_args()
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
        with TestDesktop() as desktop:
            proc = desktop.start(dotnet, "vstest", app / "CtxDrop.Tests.dll",
                                 "/TestCaseFilter:FullyQualifiedName~BatchOutputReviewNativeTests",
                                 "/Logger:trx;LogFileName=batch-review.trx",
                                 "/ResultsDirectory:" + str(reports), cwd=app)
            status = desktop.wait(proc, 95000)
        if status:
            raise RuntimeError(f"Native batch review vstest failed (exit {status}).")
        require_all_cases(report)
        print("Native batch review: all four desktop cases passed; 0 skipped.")


if __name__ == "__main__":
    main()

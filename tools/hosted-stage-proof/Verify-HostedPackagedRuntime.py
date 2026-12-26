"""Exact CtxDrop staged CLI/MCP checks on a disposable hosted runner; no installation."""
from pathlib import Path,PurePosixPath
import hashlib,json,os,subprocess,sys,zipfile,stat,ctypes
if (os.name != "nt" or os.environ.get("GITHUB_ACTIONS") != "true"
        or os.environ.get("RUNNER_ENVIRONMENT") != "github-hosted"
        or os.environ.get("GITHUB_REPOSITORY") != "SeanShaffer88/CtxDrop"
        or os.environ.get("GITHUB_EVENT_NAME") != "push"
        or not os.environ.get("GITHUB_REF", "").startswith("refs/heads/evidence/ctxdrop-stage-")):
    raise SystemExit("Hosted isolated proof only")
if "GH_TOKEN" in os.environ or "GITHUB_TOKEN" in os.environ:
    raise SystemExit("Remove GitHub authentication before package execution")
ROOT=(Path(os.environ["RUNNER_TEMP"])/"ctxdrop-exact-stage-proof").resolve()
source=ROOT/"verified"
proof=json.loads((ROOT/"download-proof.json").read_text(encoding="utf-8-sig"))
VERSION,REV=proof["version"],proof["source"]
if proof["nativeSettingsVerified"] is not False:
    raise SystemExit("This is not a Windows Settings qualification")
approved={f["name"]:f["sha256"] for f in proof["files"]}
def digest(path):
    with path.open("rb") as f:return hashlib.file_digest(f,"sha256").hexdigest()
def require(value,reason):
    if not value:raise RuntimeError(reason)
def read_json(z,n):
    info=z.getinfo(n);require(info.file_size<=4*1024*1024,"manifest too large")
    return json.loads(z.read(info).decode("utf-8-sig"))
def safe_extract(package,dest,kind=None):
    require(digest(package)==approved[package.name],"package hash differs")
    require(not dest.exists(),"scratch exists")
    dest.mkdir()
    with zipfile.ZipFile(package) as z:
        infos=z.infolist();require(0<len(infos)<=5000,"unexpected archive count")
        files={};folded=set();expanded=0
        for info in infos:
            name=info.filename
            parts=PurePosixPath(name).parts
            require(all(x not in ("",".","..") for x in name.rstrip("/").split("/")),"noncanonical archive member")
            require(not name.startswith("/") and "\\" not in name and ":" not in name and parts and all(x not in ("",".","..") and not x.endswith(("."," ")) for x in parts),"unsafe archive name")
            require(not stat.S_ISLNK(info.external_attr>>16) and not info.external_attr & 0x400,"linked/reparse member")
            if info.is_dir():continue
            require(name.casefold() not in folded,"duplicate member")
            folded.add(name.casefold());files[name]=info
            expanded+=info.file_size
            require(info.file_size<=1024**3 and expanded<=2*1024**3,"archive budget exceeded")
        if kind:
            manifest=[n for n in files if n.endswith("/BUILD-MANIFEST.json")]
            require(len(manifest)==1,"one build manifest")
            data=read_json(z,manifest[0])
            require(data["revision"]==REV and data["version"]==VERSION and data["runtime"]=="win-x64" and data["kind"]==kind and data["dirty"] is False,"manifest source identity mismatch")
            prefix=manifest[0].removesuffix("BUILD-MANIFEST.json")
            inventory=prefix+"FILE-HASHES.json";records=read_json(z,inventory)
            by_name={prefix+r["path"]:r for r in records}
            require(len(by_name)==len(records) and set(by_name)==set(files)-{inventory},"payload inventory differs")
        else:by_name={}
        for name,info in files.items():
            target=dest.joinpath(*PurePosixPath(name).parts)
            require(target.resolve().is_relative_to(dest.resolve()),"member escapes destination")
            target.parent.mkdir(parents=True,exist_ok=True)
            h=hashlib.sha256();n=0
            with z.open(info) as src,target.open("xb") as out:
                while chunk:=src.read(65536):
                    n+=len(chunk)
                    require(n<=info.file_size,"expanded member exceeds size")
                    h.update(chunk);out.write(chunk)
            require(n==info.file_size,"short member")
            if name in by_name:
                rec=by_name[name];require(n==rec["bytes"] and h.hexdigest()==rec["sha256"],"payload hash mismatch")
        print(f"{package.name}: {len(files)} verified files")
    return dest
def run(exe,args,cwd,stdin=None,timeout=60):
    return subprocess.run([str(exe),*map(str,args)],input=stdin,cwd=cwd,capture_output=True,timeout=timeout,creationflags=subprocess.CREATE_NO_WINDOW)
def response(result):
    require(result.returncode==0,f"entry point failed ({result.returncode})")
    return json.loads(result.stdout.decode("utf-8-sig"))
def request(id,method,params=None):
    v={"jsonrpc":"2.0","method":method}
    if id is not None:v["id"]=id
    if params is not None:v["params"]=params
    return v
def mcp(exe,cwd,method,name=None,args=None):
    req=[request("init","initialize",{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"stage-test","version":"1"}}),request(None,"notifications/initialized")]
    req.append(request("proof",method,{"name":name,"arguments":args} if name else {}))
    res=run(exe,["mcp"],cwd,("\n".join(json.dumps(x) for x in req)+"\n").encode(),60)
    require(res.returncode==0,f"MCP process failed: {res.returncode}")
    # Every protocol result retained verbatim for independent diagnosis.
    raw_dir=ROOT/"runtime-proof-r4"/"mcp-raw"
    raw_dir.mkdir(exist_ok=True)
    label=f"{len(list(raw_dir.glob('*.stdout'))):02d}"
    (raw_dir/(label+".stdout")).write_bytes(res.stdout)
    (raw_dir/(label+".stderr")).write_bytes(res.stderr)
    rows=[json.loads(x) for x in res.stdout.decode("utf-8-sig").splitlines() if x.strip()]
    require(any(x.get("id")=="init" and "result" in x for x in rows),"initialize missing")
    got=[x for x in rows if x.get("id")=="proof"]
    require(len(got)==1 and "result" in got[0],"MCP response absent")
    return got[0]["result"]

work=ROOT/"runtime-proof-r4"
require(not work.exists(),"runtime proof scratch exists")
work.mkdir()
app=safe_extract(source/f"CtxDrop-{VERSION}-win-x64.zip",work/"desktop","desktop")/f"CtxDrop-{VERSION}-win-x64"
bundle=safe_extract(source/f"CtxDrop-{VERSION}-mcp.mcpb",work/"bundle")
exe=bundle/"server"/"CtxDrop.exe";require(digest(exe)==proof["exeSha256"],"MCP binary disagrees with MSI payload")
(exe.parent/"CtxDrop.portable").touch(exist_ok=True)
cli=app/"cli"/"ctxdrop-cli.exe";require(cli.exists(),"CLI missing")
(cli.parent/"CtxDrop.portable").touch(exist_ok=True)
fixture=work/"fixture";fixture.mkdir();original=fixture/"report.txt";original.write_text("literal < and & text\n",encoding="utf-8")
output=fixture/"report.html";output.write_text("preserve existing",encoding="utf-8")
before={p.name:digest(p) for p in (original,output)}
data=response(run(cli,["version","--json"],cli.parent));require(data.get("version","").split("+",1)[0]==VERSION,"CLI version mismatch")
data=response(run(cli,["plan","text.txt.html","--json",original],cli.parent));require(data.get("action")=="text.txt.html" and data.get("accepted_count")==1,"CLI plan did not accept exactly the synthetic input");require(set(p.name for p in fixture.iterdir())==set(before) and all(digest(fixture/n)==h for n,h in before.items()),"CLI planning changed files")
# Exact runtime's read-only fixed-drive command. The runner's drive only; no enumeration.
import re
drive=os.environ.get("SystemDrive","")
require(re.fullmatch(r"[A-Za-z]:",drive),"Unexpected hosted SystemDrive")
system_root=Path(os.environ["SystemRoot"]).resolve()
require(system_root.drive.casefold()==drive.casefold(),"SystemRoot does not match hosted SystemDrive")
powershell=system_root/"System32"/"WindowsPowerShell"/"v1.0"/"powershell.exe"
oracle_script=("$d=[IO.DriveInfo]::new($env:SystemDrive+'\\');"
    "if($d.DriveType -ne 'Fixed' -or !$d.IsReady){exit 8};"
    "[ordered]@{file_system=$d.DriveFormat;capacity_bytes=$d.TotalSize;"
    "free_bytes=$d.TotalFreeSpace;available_bytes=$d.AvailableFreeSpace}|ConvertTo-Json -Compress")
def oracle():
    return response(run(powershell,["-NoLogo","-NoProfile","-NonInteractive","-Command",oracle_script],work))
first=oracle()
drive_payload=response(run(cli,["drive-info",drive+"\\","--json"],cli.parent))
last=oracle()
require(drive_payload.get("schema")=="ctxdrop.fixed-drive-info/1" and drive_payload.get("drive","").upper()==drive.upper(),"Packaged drive identity differs")
require(first["file_system"]==last["file_system"]==drive_payload["file_system"] and first["capacity_bytes"]==last["capacity_bytes"]==drive_payload["capacity_bytes"],"Packaged filesystem or capacity differs")
for field in ("free_bytes","available_bytes"):
    require(min(first[field],last[field])-32*1024**2<=drive_payload[field]<=max(first[field],last[field])+32*1024**2,"Packaged free space oracle mismatch")
args={"action":"text.txt.html","paths":[str(original)],"output_dir":str(fixture)}
listed=mcp(exe,exe.parent,"tools/list");require(any(t["name"]=="ctxdrop_run_action" for t in listed["tools"]),"MCP tools/list absent")
plan=mcp(exe,exe.parent,"tools/call","ctxdrop_plan_action",args);require(not plan.get("isError",True),"MCP plan refused")
require(set(p.name for p in fixture.iterdir())==set(before),"MCP plan changed files")
result=mcp(exe,exe.parent,"tools/call","ctxdrop_run_action",dict(args,include_output_manifest=True))
require(not result.get("isError",True),"MCP run refused")
data=result["structuredContent"];created=Path(data["outputs"][0])
require(created.resolve()==(fixture/"report_2.html").resolve(),"output did not keep both")
entry=data["output_manifest"]["entries"][0]
require(entry["sha256"]==digest(created) and entry["bytes"]==created.stat().st_size and entry["status"]=="measured","manifest not actual output")
require(all(digest(fixture/name)==value for name,value in before.items()),"synthetic input/existing output changed")
require("literal &lt; and &amp; text" in created.read_text(encoding="utf-8-sig"),"HTML escape mismatch")
# New desktop-only ZIP path must not become an automation action.
selection=work/"zip-ui-only-fixture"
selection.mkdir()
input_zip=selection/"selection.zip"
with zipfile.ZipFile(input_zip,"x",compression=zipfile.ZIP_STORED) as z:
    z.writestr("alpha.txt","first chosen")
    z.writestr("nested/chosen.txt","second chosen")
    z.writestr("omega.txt","not chosen")
selection_hash=digest(input_zip)
action_id="archive.zip.browse"
# The exact standalone Program.cs uses Console.Out. .NET 10 ConsolePal derives
# it from GetConsoleOutputCP, with Windows ANSI CP for a zero/absent console:
# https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Console/src/System/ConsolePal.Windows.cs
# https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/Common/src/System/Text/EncodingHelper.Windows.cs
# Measure an equivalent detached console-subsystem process using the same
# CREATE_NO_WINDOW and redirected pipes as the CLI; parent CP is diagnostic only.
oem=ctypes.windll.kernel32.GetOEMCP()
console=ctypes.windll.kernel32.GetConsoleOutputCP()
probe_code="import ctypes,json; k=ctypes.windll.kernel32; print(json.dumps(dict(console=k.GetConsoleOutputCP(),oem=k.GetOEMCP(),ansi=k.GetACP())))"
probe=response(run(Path(sys.executable),["-c",probe_code],work))
require(probe["oem"]==oem,"Child OEM codepage differs from parent")
child_console=probe["console"]
ansi=probe["ansi"]
cp=child_console or ansi
require(cp in (437,1252,65001),f"Unsupported measured catalog codepage: {probe}")
encoding="utf-8-sig" if cp==65001 else f"cp{cp}"
print(f"Observed parent console={console}, OEM={oem}; no-window child console={child_console}, ANSI={ansi}; catalog encoding={encoding}")
catalog_result=run(cli,["actions","--json",input_zip],cli.parent)
require(catalog_result.returncode==0,"CLI catalog failed")
(work/"cli-catalog-raw.bin").write_bytes(catalog_result.stdout)
cli_actions=json.loads(catalog_result.stdout.decode(encoding,errors="strict"))
require(cli_actions.get("discovered_count")==1 and cli_actions.get("truncated") is False and cli_actions.get("problems")==[] and isinstance(cli_actions.get("actions"),list) and any(a.get("id")=="archive.extract" for a in cli_actions["actions"]),"Invalid CLI catalog response")
require(not any(a.get("id")==action_id for a in cli_actions["actions"]),"CLI advertised UI-only ZIP action")
for command in ("plan","run"):
    refused=run(cli,[command,action_id,"--json",input_zip],cli.parent)
    (work/("cli-"+command+"-refusal-raw.bin")).write_bytes(refused.stdout)
    err=json.loads(refused.stdout.decode("utf-8-sig"))
    require(refused.returncode==2 and err.get("ok") is False and err["error"]["code"]=="ui_only_action","CLI did not explicitly reject UI-only ZIP "+command)
mcp_action_list=mcp(exe,exe.parent,"tools/call","ctxdrop_list_actions",{"paths":[str(input_zip)]})
require(not mcp_action_list["isError"] and mcp_action_list["structuredContent"].get("discovered_count")==1 and mcp_action_list["structuredContent"].get("problems")==[] and any(a.get("id")=="archive.extract" for a in mcp_action_list["structuredContent"]["actions"]) and not any(a.get("id")==action_id for a in mcp_action_list["structuredContent"]["actions"]),"MCP catalog incorrect or advertised UI-only ZIP action")
for method in ("ctxdrop_plan_action","ctxdrop_run_action"):
    denied=mcp(exe,exe.parent,"tools/call",method,{"action":action_id,"paths":[str(input_zip)],"output_dir":str(selection)})
    error=denied["structuredContent"]
    require(denied["isError"] and error.get("ok") is False and error["error"]["code"]=="ui_only_action","MCP did not explicitly reject UI-only ZIP "+method)
require(set(x.name for x in selection.iterdir())=={"selection.zip"} and digest(input_zip)==selection_hash,"UI-only refusals mutated the ZIP or output directory")

# Optional standalone archive: use the exact same original synthetic fixture
# and digest-pinned FFmpeg installer as the stage's hosted consumer test.
# No trained model, user data, additional network destination or installer UI.
module_zip=source/f"CtxDrop-BackgroundRemoval-{VERSION}-win-x64.zip"
module=safe_extract(module_zip,work/"module","background-removal")/f"CtxDrop-BackgroundRemoval-{VERSION}-win-x64"
module_exe=module/"CtxDrop.BackgroundRemoval.exe"
require(module_exe.is_file(),"Optional module entry point missing")
module_fixture=work/"module-fixture"
fixture_script=ROOT/"new-background-test-fixture.ps1"
pwsh=Path(os.environ["ProgramFiles"])/"PowerShell"/"7"/"pwsh.exe"
require(fixture_script.is_file() and pwsh.is_file(),"Original fixture creator not available")
generated=run(pwsh,["-NoLogo","-NoProfile","-NonInteractive","-File",fixture_script,"-Destination",module_fixture],work,timeout=60)
require(generated.returncode==0 and module_fixture.is_dir(),"Original fixture creation failed")
model=module_fixture/"channel-average.onnx";image=module_fixture/"gradient.ppm"
model_sha="493658d0e0a736a0d7d0eb548bc4e618a07824b43099e402c6d181dc96497e4b"
image_sha="20f20aa54a93ea69b946831729f4e2bf52ee1ac37868e2acc7894f79e38c6b37"
require(digest(model)==model_sha and digest(image)==image_sha,"Original deterministic fixture byte mismatch")
tools_dir=cli.parent/"tools"
require(cli.parent.is_relative_to(work) and (cli.parent/"CtxDrop.portable").is_file() and not tools_dir.exists(),"FFmpeg must install only into fresh owned portable scratch")
ffmpeg_archive_sha="b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd"
ffmpeg_url="https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip"
install=response(run(cli,["ffmpeg","install","--force","--json"],cli.parent,timeout=180))
ffmpeg=tools_dir/"ffmpeg.exe"
require(install.get("ok") is True and install.get("downloaded") is True and install.get("version")=="9.1" and Path(install["path"]).resolve()==ffmpeg.resolve(),"Pinned FFmpeg did not install into owned scratch")
require((tools_dir/"ffmpeg.version").read_text(encoding="utf-8-sig").splitlines()==["9.1",ffmpeg_url,ffmpeg_archive_sha],"FFmpeg installer marker pin mismatch")
# Independently derive the hashes from the same exact official essentials
# archive that the product installs. The local 9.1 directory was a different
# binary distribution; no local file/hash is substituted for the reviewed pin.
import urllib.request, urllib.parse
archive_size=119_467_219
allowed_hosts={"github.com","release-assets.githubusercontent.com","objects.githubusercontent.com"}
def allowed_https(url):
    parsed=urllib.parse.urlsplit(url)
    return parsed.scheme=="https" and parsed.hostname in allowed_hosts and parsed.port in (None,443) and parsed.username is None and parsed.password is None
class GitHubReleaseRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        require(allowed_https(newurl),"Unexpected release archive redirect")
        return super().redirect_request(req,fp,code,msg,headers,newurl)
pin_archive=work/"ffmpeg-9.1-pinned-independent.zip"
require(allowed_https(ffmpeg_url) and not pin_archive.exists(),"Independent pinned archive request invalid")
opener=urllib.request.build_opener(GitHubReleaseRedirect())
request_pinned=urllib.request.Request(ffmpeg_url,headers={"User-Agent":"CtxDrop-stage-exact-proof/1"})
received=0; hasher=hashlib.sha256()
with opener.open(request_pinned,timeout=30) as stream,pin_archive.open("xb") as output:
    require(allowed_https(stream.geturl()) and stream.status==200,"Pinned archive response invalid")
    while chunk:=stream.read(65536):
        received+=len(chunk)
        require(received<=archive_size,"Pinned archive exceeds exact byte limit")
        hasher.update(chunk)
        output.write(chunk)
require(received==archive_size and hasher.hexdigest()==ffmpeg_archive_sha and digest(pin_archive)==ffmpeg_archive_sha,"Independent archive provenance mismatch")
def pinned_member_hash(z,name):
    path=f"ffmpeg-9.1-essentials_build/bin/{name}"
    entries=[i for i in z.infolist() if i.filename.casefold()==path.casefold()]
    require(len(entries)==1,"Missing or duplicate pinned executable member")
    info=entries[0]
    require(info.filename==path and not info.is_dir() and 0<info.file_size<=512*1024**2 and not info.external_attr & 0x400 and stat.S_IFMT(info.external_attr>>16) in (0,stat.S_IFREG),"Pinned executable is not an ordinary member")
    size=0; hasher=hashlib.sha256()
    with z.open(info) as member:
        while chunk:=member.read(65536):
            size+=len(chunk)
            require(size<=info.file_size,"Pinned executable expanded beyond expected member size")
            hasher.update(chunk)
    require(size==info.file_size,"Pinned executable member short read")
    return hasher.hexdigest()
with zipfile.ZipFile(pin_archive) as z:
    ffmpeg_sha=pinned_member_hash(z,"ffmpeg.exe")
    ffprobe_sha=pinned_member_hash(z,"ffprobe.exe")
require(digest(ffmpeg)==ffmpeg_sha and digest(tools_dir/"ffprobe.exe")==ffprobe_sha,"Installed FFmpeg/ffprobe differ from independent exact pinned archive members")
out=work/"mask-result.png"
module_args=["--input",image,"--output",out,"--model",model,"--model-sha256",model_sha,"--ffmpeg",ffmpeg,"--work-dir",work]
result=run(module_exe,module_args,module,timeout=120)
module_result=response(result)
require(module_result=={"ok":True,"schema":"ctxdrop.background-removal/1","width":320,"height":320} and out.exists(),"Exact optional module failed original synthetic fixture or dimensions")
header=out.read_bytes()[:24]
require(header[:8]==b"\x89PNG\r\n\x1a\n" and header[12:16]==b"IHDR" and int.from_bytes(header[16:20],"big")==320 and int.from_bytes(header[20:24],"big")==320,"Optional module output not 320x320 PNG")
alpha=work/"alpha.u8"
result=run(ffmpeg,["-v","error","-nostdin","-protocol_whitelist","file,pipe","-i",out,"-vf","alphaextract","-frames:v","1","-pix_fmt","gray","-f","rawvideo",alpha],work,timeout=30)
require(result.returncode==0 and alpha.stat().st_size==320*320,"Synthetic alpha decode geometry differs")
pixels=alpha.read_bytes()
require(min(pixels)==0 and max(pixels)==255 and len(set(pixels))>=100,"Degenerate synthetic alpha")
saved=digest(out)
repeat=run(module_exe,module_args,module,timeout=120)
refusal=json.loads(repeat.stdout.decode("utf-8-sig"))
require(repeat.returncode==2 and refusal.get("ok") is False and refusal.get("code")=="bad_arguments" and digest(out)==saved,"Existing output not preserved")
require(digest(model)==model_sha and digest(image)==image_sha,"Original synthetic fixture changed")
require(not list(work.glob("background-*")),"Owned background staging remained")
print("Exact standalone optional-module synthetic runtime passed; not segmentation quality.")
# Never imply full packaged tray, actual hardware, MSI/PAF lifecycle or installed application proof.
report={"status":"passed","revision":REV,"version":VERSION,
        "stage_run_id":proof["stageRun"],"archive_sha256":proof["archiveSha256"],
        "expected_setup_sha256":proof["expectedSetupSha256"],
        "bundle_sha256":digest(source/f"CtxDrop-{VERSION}-mcp.mcpb"),
        "desktop_sha256":digest(source/f"CtxDrop-{VERSION}-win-x64.zip"),
        "exe_sha256":digest(exe),"cli_plan":"passed","hosted_fixed_system_drive":"passed (bounded before-after .NET oracle; no enumeration)",
        "zip_ui_only_cli_mcp_exclusion":"passed (catalog/list and explicit plan/run refusal, no mutations)",
        "cli_catalog_encoding":encoding,"cli_oem_codepage":oem,"cli_console_codepage":console,"cli_child_console_codepage":child_console,"cli_ansi_codepage":ansi,"cli_catalog_raw_sha256":digest(work/"cli-catalog-raw.bin"),
        "mcp_initialize_list_plan_run":"passed","output_manifest_matches":True,
        "source_and_existing_output_unchanged":True,"native_settings_verified":False,
        "optional_module":{"status":"passed","zip_sha256":digest(module_zip),"exe_sha256":digest(module_exe),
            "model_sha256":model_sha,"input_sha256":image_sha,"ffmpeg_archive_sha256":ffmpeg_archive_sha,
            "ffmpeg_archive_url":ffmpeg_url,"ffmpeg_archive_bytes":archive_size,"ffmpeg_archive_independently_verified":True,"ffmpeg_exe_sha256":ffmpeg_sha,"ffprobe_exe_sha256":ffprobe_sha,"output_sha256":saved,"alpha_sha256":digest(alpha),
            "alpha_bytes":len(pixels),"alpha_min":min(pixels),"alpha_max":max(pixels),
            "alpha_distinct":len(set(pixels)),"overwrite_refusal":True,"input_unchanged":True,"owned_cleanup":True,
            "qualification":"Original synthetic tensor contract only, not segmentation quality"},
        "qualification_scope":"Hosted Windows CLI/MCP and original synthetic standalone optional-module runtime; MSI/PAF lifecycle and packaged tray not exercised"}
(ROOT/"runtime-proof.json").write_text(json.dumps(report,indent=2),encoding="utf-8")
print(json.dumps(report,indent=2))

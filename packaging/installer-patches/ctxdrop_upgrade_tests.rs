// Original CtxDrop tests, MIT. Only a private fixture and MemoryRegistry are mutated.
use super::*;
use crate::{pack_archive, MemoryRegistry};
use std::time::{SystemTime, UNIX_EPOCH};

struct Fixture(PathBuf);
impl Fixture {
    fn new() -> Self {
        let parent = std::env::var_os("CTXDROP_INSTALLER_TEST_ROOT").expect("explicit owned test root required");
        let path = PathBuf::from(parent).join(format!("guard-{}-{}", std::process::id(), SystemTime::now().duration_since(UNIX_EPOCH).unwrap().as_nanos()));
        fs::create_dir(&path).unwrap();
        Self(path)
    }
}
impl Drop for Fixture { fn drop(&mut self) { let _ = fs::remove_dir_all(&self.0); } }

fn run(root: &Path, version: &str, bytes: &[u8], cancel: Option<&AtomicBool>, free_space: u64) -> io::Result<InstallReport> {
    let cfg = InstallerConfig { program_name: "CtxDrop Owned Guard Fixture".into(), exe_name: "fixture.bin".into(), version: version.into(), ..InstallerConfig::default() };
    let opts = InstallOptions { custom_dir: Some(root.join("installed")), desktop_shortcut: false, start_menu_shortcut: false, associate_files: false, ..InstallOptions::default() };
    let blob = pack_archive(&[("fixture.bin".into(), bytes.to_vec())]);
    let mut registry = MemoryRegistry::default();
    let mut log = InstallLog::new(None);
    perform_install_full(&cfg, &opts, &blob, root, root, &root.join("absent-stub.exe"), InstallCtx { registry: Some(&mut registry), cancel, free_space: Some(free_space), ..InstallCtx::default() }, &mut log)
}

#[test]
fn ctxdrop_actual_upgrade_guard_and_failure_preserve_bytes() {
    let fixture = Fixture::new();
    for version in ["0.23.0-beta.1", "0.23.0-beta.2", "0.23.0-rc.1", "0.23.0"] {
        run(&fixture.0, version, version.as_bytes(), None, u64::MAX).unwrap();
        assert_eq!(fs::read(fixture.0.join("installed/fixture.bin")).unwrap(), version.as_bytes());
        let record = fs::read_to_string(fixture.0.join("installed/install.json")).unwrap();
        assert_eq!(crate::parse_install_json(&record).unwrap().version.as_deref(), Some(version));
    }
    let prior = fs::read(fixture.0.join("installed/fixture.bin")).unwrap();
    let record = fs::read(fixture.0.join("installed/install.json")).unwrap();
    for rejected in ["0.23.0-beta.2", "0.23.0-rc.1"] {
        let error = run(&fixture.0, rejected, b"must not replace", None, u64::MAX).unwrap_err();
        assert_eq!(error.kind(), io::ErrorKind::AlreadyExists);
        assert_eq!(fs::read(fixture.0.join("installed/fixture.bin")).unwrap(), prior);
        assert_eq!(fs::read(fixture.0.join("installed/install.json")).unwrap(), record);
    }
    let cancel = AtomicBool::new(true);
    let error = run(&fixture.0, "0.23.1", b"cancelled", Some(&cancel), u64::MAX).unwrap_err();
    assert_eq!(error.to_string(), ERR_CANCELLED);
    assert_eq!(fs::read(fixture.0.join("installed/fixture.bin")).unwrap(), prior);
    assert_eq!(fs::read(fixture.0.join("installed/install.json")).unwrap(), record);
    assert_eq!(run(&fixture.0, "0.23.1", b"no disk space", None, 0).unwrap_err().kind(), io::ErrorKind::StorageFull);
    assert_eq!(fs::read(fixture.0.join("installed/fixture.bin")).unwrap(), prior);
}

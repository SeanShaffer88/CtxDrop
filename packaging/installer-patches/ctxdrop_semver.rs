// Original CtxDrop addition, MIT. SemVer 2.0.0 precedence; no external crate.
use std::cmp::Ordering;

fn numeric(value: &str) -> bool {
    !value.is_empty() && value.bytes().all(|b| b.is_ascii_digit())
}
fn canonical_number(value: &str) -> bool {
    numeric(value) && (value.len() == 1 || !value.starts_with('0'))
}
fn identifiers(value: &str, prerelease: bool) -> bool {
    value.split('.').all(|part| {
        !part.is_empty()
            && part.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-')
            && (!prerelease || !numeric(part) || canonical_number(part))
    })
}
fn parse(value: &str) -> Option<([&str; 3], Option<&str>)> {
    // Installer inputs are bounded already; this keeps the extra parser bounded too.
    if value.len() > 4096 { return None; }
    let (version, build) = value.split_once('+').map_or((value, None), |(v, b)| (v, Some(b)));
    if build.is_some_and(|b| !identifiers(b, false)) { return None; }
    let (core, pre) = version.split_once('-').map_or((version, None), |(v, p)| (v, Some(p)));
    if pre.is_some_and(|p| !identifiers(p, true)) { return None; }
    let mut parts = core.split('.');
    let core = [parts.next()?, parts.next()?, parts.next()?];
    if parts.next().is_some() || !core.iter().all(|n| canonical_number(n)) { return None; }
    Some((core, pre))
}
fn number_cmp(a: &str, b: &str) -> Ordering {
    // Decimal length avoids overflow without weakening arbitrary-precision ordering.
    a.len().cmp(&b.len()).then_with(|| a.cmp(b))
}
pub(super) fn compare(a: &str, b: &str) -> Option<Ordering> {
    let (a_core, a_pre) = parse(a.trim())?;
    let (b_core, b_pre) = parse(b.trim())?;
    for (a, b) in a_core.into_iter().zip(b_core) {
        let order = number_cmp(a, b);
        if order != Ordering::Equal { return Some(order); }
    }
    match (a_pre, b_pre) {
        (None, None) => Some(Ordering::Equal),
        (None, Some(_)) => Some(Ordering::Greater),
        (Some(_), None) => Some(Ordering::Less),
        (Some(a), Some(b)) => {
            let mut a = a.split('.');
            let mut b = b.split('.');
            loop {
                let order = match (a.next(), b.next()) {
                    (None, None) => return Some(Ordering::Equal),
                    (Some(_), None) => Ordering::Greater,
                    (None, Some(_)) => Ordering::Less,
                    (Some(x), Some(y)) => match (numeric(x), numeric(y)) {
                        (true, true) => number_cmp(x, y),
                        (true, false) => Ordering::Less,
                        (false, true) => Ordering::Greater,
                        (false, false) => x.cmp(y),
                    },
                };
                if order != Ordering::Equal { return Some(order); }
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn ctxdrop_semver_order_and_reverse() {
        let ordered = ["1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta",
            "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0", "1.0.1", "1.1.0", "2.0.0"];
        for (i, a) in ordered.iter().enumerate() {
            for (j, b) in ordered.iter().enumerate() {
                assert_eq!(crate::compare_versions(a, b), i.cmp(&j), "{a} versus {b}");
            }
        }
        assert_eq!(compare("1.0.0-9", "1.0.0-A"), Some(Ordering::Less));
        assert_eq!(compare("1.0.0-A", "1.0.0-a"), Some(Ordering::Less));
        assert_eq!(compare("1.0.0+001", "1.0.0+other"), Some(Ordering::Equal));
        let huge = "9".repeat(100);
        assert_eq!(compare(&format!("{huge}.0.0"), "2.0.0"), Some(Ordering::Greater));
        assert_eq!(compare(&format!("1.0.0-beta.{huge}"), "1.0.0-beta.2"), Some(Ordering::Greater));
    }
    #[test]
    fn ctxdrop_unwind_runtime_is_real() {
        assert!(std::panic::catch_unwind(|| panic!("owned unwind probe")).is_err());
    }
    #[test]
    fn ctxdrop_invalid_and_legacy() {
        for invalid in ["1.0", "01.0.0", "1.0.0-01", "1.0.0-", "1.0.0+", "1.0.0+a+b", "1.0.0-ä", "1.0.0-a..b"] {
            assert_eq!(compare(invalid, "1.0.0"), None);
            let _ = crate::compare_versions(invalid, "1.0.0");
        }
        assert_eq!(crate::compare_versions("1.9", "1.10"), Ordering::Less);
        assert_eq!(crate::compare_versions("2.0", "2.0.0"), Ordering::Equal);
        let long = "1".repeat(5000);
        assert_eq!(compare(&long, "1.0.0"), None);
        let _ = crate::compare_versions(&long, "1.0.0");
    }
}

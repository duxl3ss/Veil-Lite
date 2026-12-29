use std::collections::{HashMap, HashSet};
use std::net::IpAddr;
use std::path::Path;
const KINDS: [&str; 2] = ["geosite", "geoip"];
const MAX_DAT: u64 = 256 << 20;

fn refs(text: &str) -> Vec<(String, bool, String)> {
    let mut out = Vec::new();
    let lower = text.to_ascii_lowercase();
    for kind in KINDS {
        let pat = format!("\"{kind}:");
        let mut rest = lower.as_str();
        while let Some(i) = rest.find(&pat) {
            rest = &rest[i + pat.len()..];
            let not = rest.starts_with('!');
            let name: String = rest[not as usize..].chars().take_while(|c| c.is_ascii_alphanumeric() || "._@!-".contains(*c)).collect();
            if !name.is_empty() && rest[not as usize + name.len()..].starts_with('"') {
                out.push((kind.to_string(), not, name.to_ascii_lowercase()));
            }
        }
    }
    out
}

struct Proto<'a> {
    b: &'a [u8],
    p: usize,
}

enum Field<'a> {
    Int(u64),
    Bytes(&'a [u8]),
}

impl<'a> Proto<'a> {
    fn new(b: &'a [u8]) -> Self {
        Proto { b, p: 0 }
    }

    fn varint(&mut self) -> Result<u64, String> {
        let mut r = 0u64;
        for shift in (0..64).step_by(7) {
            let x = *self.b.get(self.p).ok_or("bad .dat")?;
            self.p += 1;
            r |= u64::from(x & 0x7f) << shift;
            if x & 0x80 == 0 {
                return Ok(r);
            }
        }
        Err("bad varint".into())
    }

    fn next(&mut self) -> Result<Option<(u64, Field<'a>)>, String> {
        if self.p >= self.b.len() {
            return Ok(None);
        }
        let key = self.varint()?;
        let skip = |p: &mut Self, n: usize| -> Result<(), String> {
            p.p = p.p.checked_add(n).filter(|&e| e <= p.b.len()).ok_or("bad .dat")?;
            Ok(())
        };
        let f = match key & 7 {
            0 => Field::Int(self.varint()?),
            2 => {
                let n = usize::try_from(self.varint()?).map_err(|_| "bad .dat")?;
                let start = self.p;
                skip(self, n)?;
                Field::Bytes(&self.b[start..self.p])
            }
            1 => {
                skip(self, 8)?;
                return self.next();
            }
            5 => {
                skip(self, 4)?;
                return self.next();
            }
            _ => return Err("bad .dat".into()),
        };
        Ok(Some((key >> 3, f)))
    }

    fn fields(mut self) -> impl Iterator<Item = Result<(u64, Field<'a>), String>> {
        std::iter::from_fn(move || self.next().transpose())
    }
}

fn spec(r: &str) -> (&str, Option<&str>, bool) {
    match r.split_once('@') {
        Some((base, a)) if !a.is_empty() => (base, Some(a.trim_start_matches('!')), a.starts_with('!')),
        Some((base, _)) => (base, None, false),
        None => (r, None, false),
    }
}

fn sites(dat: &[u8], wanted: &HashSet<String>) -> Result<HashMap<String, Vec<String>>, String> {
    let mut by_base: HashMap<&str, Vec<&str>> = HashMap::new();
    for w in wanted {
        by_base.entry(spec(w).0).or_default().push(w);
    }
    let mut out = HashMap::new();
    for e in Proto::new(dat).fields() {
        let (1, Field::Bytes(e)) = e? else { continue };
        let mut code = None;
        let mut domains = Vec::new();
        for f in Proto::new(e).fields() {
            match f? {
                (1, Field::Bytes(v)) => {
                    let c = String::from_utf8_lossy(v).to_ascii_lowercase();
                    if !by_base.contains_key(c.as_str()) {
                        break;
                    }
                    code = Some(c);
                }
                (2, Field::Bytes(v)) => {
                    let (mut ty, mut value, mut attrs) = (0, String::new(), HashSet::new());
                    for g in Proto::new(v).fields() {
                        match g? {
                            (1, Field::Int(t)) => ty = t,
                            (2, Field::Bytes(s)) => value = String::from_utf8_lossy(s).into_owned(),
                            (3, Field::Bytes(a)) => {
                                if let Some(Ok((1, Field::Bytes(k)))) = Proto::new(a).fields().next() {
                                    attrs.insert(String::from_utf8_lossy(k).to_ascii_lowercase());
                                }
                            }
                            _ => {}
                        }
                    }
                    domains.push((ty, value, attrs));
                }
                _ => {}
            }
        }
        let Some(code) = code else { continue };
        for r in &by_base[code.as_str()] {
            let (_, attr, not) = spec(r);
            let lines = domains
                .iter()
                .filter(|(_, _, a)| attr.is_none_or(|x| a.contains(x) != not))
                .filter_map(|(t, v, _)| Some(format!("{}:{v}", ["keyword", "regexp", "domain", "full"].get(*t as usize)?)))
                .collect();
            out.insert(r.to_string(), lines);
        }
    }
    Ok(out)
}

fn ips(dat: &[u8], wanted: &HashSet<String>) -> Result<HashMap<String, Vec<String>>, String> {
    let mut out = HashMap::new();
    for e in Proto::new(dat).fields() {
        let (1, Field::Bytes(e)) = e? else { continue };
        let (mut code, mut cidrs, mut inverse) = (None, Vec::new(), false);
        for f in Proto::new(e).fields() {
            match f? {
                (1, Field::Bytes(v)) => {
                    let c = String::from_utf8_lossy(v).to_ascii_lowercase();
                    if !wanted.contains(&c) {
                        break;
                    }
                    code = Some(c);
                }
                (2, Field::Bytes(v)) => {
                    let (mut ip, mut prefix) = (None, None);
                    for g in Proto::new(v).fields() {
                        match g? {
                            (1, Field::Bytes(a)) => {
                                ip = <[u8; 4]>::try_from(a).map(IpAddr::from).or_else(|_| <[u8; 16]>::try_from(a).map(IpAddr::from)).ok()
                            }
                            (2, Field::Int(p)) => prefix = Some(p),
                            _ => {}
                        }
                    }
                    if let Some(ip) = ip {
                        cidrs.push(prefix.map_or(ip.to_string(), |p| format!("{ip}/{p}")));
                    }
                }
                (3, Field::Int(v)) => inverse = v != 0,
                _ => {}
            }
        }
        if let Some(c) = code.filter(|_| !inverse) {
            out.insert(c, cidrs);
        }
    }
    Ok(out)
}

/// Loads `geosite.dat` and `geoip.dat` (plus any `.list` files) from `dir`,
/// decoding only the category/country tags actually referenced by `user_rules`
/// and `profile_json`. Keeps startup fast and memory usage minimal.
pub fn load_dat_dir(dir: &Path, user_rules: &str, profile_json: &str) -> rv_core::geo::GeoData {
    let mut geo = rv_core::geo::load_dir(dir);
    let mut wanted_sites: HashSet<String> = HashSet::new();
    let mut wanted_ips: HashSet<String> = HashSet::new();

    for line in user_rules.lines() {
        let mut parts = line.split(',').map(str::trim);
        let Some(kind) = parts.next() else { continue };
        let Some(tag) = parts.next().filter(|s| !s.is_empty()) else { continue };
        let tag = tag.trim_start_matches('!').to_ascii_lowercase();
        if kind.eq_ignore_ascii_case("GEOSITE") {
            wanted_sites.insert(tag);
        } else if kind.eq_ignore_ascii_case("GEOIP") && tag != "private" {
            wanted_ips.insert(tag);
        }
    }
    for (kind, _, name) in refs(profile_json) {
        if kind == "geosite" {
            wanted_sites.insert(name);
        } else if kind == "geoip" && name != "private" {
            wanted_ips.insert(name);
        }
    }

    if !wanted_sites.is_empty() {
        let path = dir.join("geosite.dat");
        if let Ok(meta) = std::fs::metadata(&path)
            && meta.len() <= MAX_DAT
            && let Ok(dat) = std::fs::read(&path)
        {
            match sites(&dat, &wanted_sites) {
                Ok(map) => {
                    for (tag, list) in map {
                        geo.geosite.insert(tag, list);
                    }
                }
                Err(e) => tracing::warn!("geosite.dat parse error: {e}"),
            }
        }
    }

    if !wanted_ips.is_empty() {
        let path = dir.join("geoip.dat");
        if let Ok(meta) = std::fs::metadata(&path)
            && meta.len() <= MAX_DAT
            && let Ok(dat) = std::fs::read(&path)
        {
            match ips(&dat, &wanted_ips) {
                Ok(map) => {
                    for (tag, list) in map {
                        let cidrs = rv_core::geo::parse_cidrs(&list.join("\n"));
                        geo.geoip.insert(tag, cidrs);
                    }
                }
                Err(e) => tracing::warn!("geoip.dat parse error: {e}"),
            }
        }
    }

    geo
}

#[cfg(all(test, not(target_os = "android")))]
mod tests {
    use super::*;

    fn bytes(field: u64, v: &[u8]) -> Vec<u8> {
        let mut out = varint((field << 3) | 2);
        out.extend(varint(v.len() as u64));
        out.extend_from_slice(v);
        out
    }

    fn int(field: u64, v: u64) -> Vec<u8> {
        let mut out = varint(field << 3);
        out.extend(varint(v));
        out
    }

    fn varint(mut v: u64) -> Vec<u8> {
        let mut out = Vec::new();
        loop {
            let b = (v & 0x7f) as u8;
            v >>= 7;
            if v == 0 {
                out.push(b);
                return out;
            }
            out.push(b | 0x80);
        }
    }

    fn domain(ty: u64, value: &str, attr: Option<&str>) -> Vec<u8> {
        let mut d = int(1, ty);
        d.extend(bytes(2, value.as_bytes()));
        if let Some(a) = attr {
            d.extend(bytes(3, &bytes(1, a.as_bytes())));
        }
        bytes(2, &d)
    }

    fn site(code: &str, domains: &[Vec<u8>]) -> Vec<u8> {
        let mut s = bytes(1, code.as_bytes());
        for d in domains {
            s.extend(d);
        }
        bytes(1, &s)
    }

    #[test]
    fn sites_take_only_wanted_categories_with_attributes() {
        let mut dat =
            site("CHATGPT", &[domain(2, "openai.com", None), domain(3, "chatgpt.com", Some("ads")), domain(0, "oaistatic", None)]);
        dat.extend(site("other", &[domain(2, "example.com", None)]));
        let wanted: HashSet<String> = ["chatgpt", "chatgpt@ads", "chatgpt@!ads", "missing"].map(String::from).into();
        let got = sites(&dat, &wanted).unwrap();
        assert_eq!(got["chatgpt"], ["domain:openai.com", "full:chatgpt.com", "keyword:oaistatic"]);
        assert_eq!(got["chatgpt@ads"], ["full:chatgpt.com"]);
        assert_eq!(got["chatgpt@!ads"], ["domain:openai.com", "keyword:oaistatic"]);
        assert!(!got.contains_key("other") && !got.contains_key("missing"));
    }

    #[test]
    fn ips_skip_inverse_and_keep_prefixes() {
        let cidr = |ip: &[u8], p: u64| {
            let mut c = bytes(1, ip);
            c.extend(int(2, p));
            bytes(2, &c)
        };
        let mut ru = bytes(1, b"RU");
        ru.extend(cidr(&[10, 0, 0, 0], 8));
        ru.extend(cidr(&[0x20, 1, 0x0d, 0xb8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 32));
        let mut not = bytes(1, b"notru");
        not.extend(cidr(&[1, 1, 1, 1], 32));
        not.extend(int(3, 1));
        let mut dat = bytes(1, &ru);
        dat.extend(bytes(1, &not));
        let got = ips(&dat, &["ru", "notru"].map(String::from).into()).unwrap();
        assert_eq!(got["ru"], ["10.0.0.0/8", "2001:db8::/32"]);
        assert!(!got.contains_key("notru"));
    }

    #[test]
    fn broken_dat_is_an_error_not_a_panic() {
        assert!(sites(&[0x0a, 0x7f, 1, 2], &["x".to_string()].into()).is_err());
        assert!(sites(&[0x0a, 0xff], &["x".to_string()].into()).is_err());
    }

    #[test]
    fn local_references() {
        let r = refs(
            r#"{"DirectSites":["geosite:chatgpt","geosite:!cn","GEOSITE:Ads@ads","geosite:x y"],"DirectIp":["geoip:ru"]}"#,
        );
        assert!(r.contains(&("geosite".into(), false, "chatgpt".into())));
        assert!(r.contains(&("geosite".into(), true, "cn".into())));
        assert!(r.contains(&("geosite".into(), false, "ads@ads".into())));
        assert!(r.contains(&("geoip".into(), false, "ru".into())));
        assert!(!r.iter().any(|(_, _, n)| n == "x"));
    }
}

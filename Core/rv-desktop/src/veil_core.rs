use std::borrow::Cow;
use std::cell::RefCell;
use std::collections::{HashMap, HashSet};
use std::net::{IpAddr, SocketAddr};
use std::rc::Rc;
use std::sync::Arc;

use rv_core::engine::{Engine, Options, RoutingMode, SystemDns};
use rv_desktop::{geodat, owner, proxy, tun};
use rv_host::EngineHandler;
use serde::Deserialize;
use serde_json::{Value, json};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::{TcpListener, TcpStream};
use tokio::sync::{oneshot, watch};

const VERSION: &str = env!("CARGO_PKG_VERSION");

#[derive(Deserialize)]
struct RunConfig {
    #[serde(default)]
    socks_port: u16,
    #[serde(default)]
    http_port: u16,
    #[serde(default)]
    tun: TunConfig,
    #[serde(default)]
    control: ControlConfig,
    #[serde(default)]
    geo_dir: String,
    active: String,
    profiles: HashMap<String, Value>,
    #[serde(default)]
    shared_outbounds: Vec<Value>,
    #[serde(default)]
    shared_balancers: Vec<Value>,
    #[serde(default)]
    options: Value,
}

#[derive(Default)]
struct SharedConfig {
    outbounds: Vec<Value>,
    balancers: Vec<Value>,
}

fn is_structural_outbound(ob: &Value) -> bool {
    matches!(
        ob.get("protocol").and_then(Value::as_str),
        Some("freedom" | "blackhole" | "dns" | "loopback")
    )
}

/// Merge top-level `shared_outbounds` and `shared_balancers` into a single
/// profile without mutating the original or duplicating tags the profile
/// already defines (e.g. per-profile `chain-entry` / `yggdrasil` helpers).
fn merge_shared_profile<'a>(profile_val: &'a Value, shared: &SharedConfig) -> Cow<'a, Value> {
    if shared.outbounds.is_empty() && shared.balancers.is_empty() {
        return Cow::Borrowed(profile_val);
    }
    let Some(base_obj) = profile_val.as_object() else {
        return Cow::Borrowed(profile_val);
    };
    let mut merged = base_obj.clone();

    if !shared.outbounds.is_empty() {
        let mut outbounds = merged
            .get("outbounds")
            .and_then(Value::as_array)
            .cloned()
            .unwrap_or_default();
        let existing_tags: HashSet<String> = outbounds
            .iter()
            .filter_map(|o| o.get("tag").and_then(Value::as_str).map(str::to_string))
            .collect();
        let extra: Vec<Value> = shared
            .outbounds
            .iter()
            .filter(|o| match o.get("tag").and_then(Value::as_str) {
                Some(tag) => !existing_tags.contains(tag),
                None => true,
            })
            .cloned()
            .collect();
        if !extra.is_empty() {
            let mut insert_at = outbounds.len();
            while insert_at > 0 && is_structural_outbound(&outbounds[insert_at - 1]) {
                insert_at -= 1;
            }
            outbounds.splice(insert_at..insert_at, extra);
            merged.insert("outbounds".into(), Value::Array(outbounds));
        }
    }

    if !shared.balancers.is_empty() {
        let mut routing = merged
            .get("routing")
            .and_then(Value::as_object)
            .cloned()
            .unwrap_or_default();
        let mut balancers = routing
            .get("balancers")
            .and_then(Value::as_array)
            .cloned()
            .unwrap_or_default();
        let existing_tags: HashSet<String> = balancers
            .iter()
            .filter_map(|b| b.get("tag").and_then(Value::as_str).map(str::to_string))
            .collect();
        for b in &shared.balancers {
            let keep = match b.get("tag").and_then(Value::as_str) {
                Some(tag) => !existing_tags.contains(tag),
                None => true,
            };
            if keep {
                balancers.push(b.clone());
            }
        }
        routing.insert("balancers".into(), Value::Array(balancers));
        merged.insert("routing".into(), Value::Object(routing));
    }

    Cow::Owned(Value::Object(merged))
}

#[derive(Default, Deserialize)]
struct TunConfig {
    #[serde(default)]
    enabled: bool,
    #[serde(default = "default_mtu")]
    mtu: usize,
    #[serde(default)]
    ipv4_only: bool,
}

fn default_mtu() -> usize {
    1500
}

#[derive(Default, Deserialize)]
struct ControlConfig {
    #[serde(default)]
    listen: String,
    #[serde(default)]
    secret: String,
}

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    match args.first().map(String::as_str) {
        Some("version" | "--version" | "-v") => {
            println!("veil-core {VERSION} (Lite)");
        }
        Some("check") => {
            let Some(cfg_path) = flag_value(&args[1..], "-c") else {
                eprintln!("usage: veil-core check -c <config.json>");
                std::process::exit(2);
            };
            if let Err(e) = check_command(&cfg_path) {
                eprintln!("veil-core check error: {e}");
                std::process::exit(1);
            }
        }
        Some("run") => {
            let Some(cfg_path) = flag_value(&args[1..], "-c") else {
                eprintln!("usage: veil-core run -c <config.json>");
                std::process::exit(2);
            };
            if let Err(e) = run_command(&cfg_path) {
                eprintln!("veil-core error: {e}");
                std::process::exit(1);
            }
        }
        Some("mihomo" | "rule-set") => {
            let Some(path) = flag_value(&args[1..], "-c") else { std::process::exit(2) };
            let text = std::fs::read_to_string(path).unwrap_or_else(|e| {
                eprintln!("read rules: {e}");
                std::process::exit(1)
            });
            println!("{}", translate_rules(&text, args[0] == "rule-set", flag_value(&args[1..], "--behavior").as_deref()));
        }
        _ => {
            eprintln!(
                "usage:\n  veil-core version\n  veil-core check -c <config.json>\n  veil-core run -c <config.json>\n  veil-core mihomo|rule-set -c <rules.txt>"
            );
            std::process::exit(2);
        }
    }
}

fn flag_value(args: &[String], flag: &str) -> Option<String> {
    let mut i = 0;
    while i < args.len() {
        if args[i] == flag {
            return args.get(i + 1).cloned();
        }
        i += 1;
    }
    None
}

fn current_system_dns() -> Vec<SocketAddr> {
    tun::system_dns().into_iter().map(|ip| SocketAddr::new(ip, 53)).collect()
}

fn build_options(options: &Value, use_tun: bool, system_dns: SystemDns) -> Result<Options, String> {
    let text = |k: &str| options.get(k).and_then(Value::as_str).unwrap_or_default();
    let user_rules = rv_core::procroute::wrap(text("userRules"), text("processes"), text("processesMode"))?;
    let user_rules = rv_core::portroute::wrap(&user_rules, text("directPorts"))?;
    Ok(Options {
        user_rules,
        routing: RoutingMode::from_name(text("routingMode")).unwrap_or(RoutingMode::Custom),
        system_dns,
        fake_dns: !use_tun || options.get("fakeDns").and_then(Value::as_bool).unwrap_or(true),
        ipv4_only: options.get("ipv4Only").and_then(Value::as_bool).unwrap_or(false),
        owner: Some(owner::owner()),
        log_apps: false,
        sub_routing: None,
        dns: options
            .get("dns")
            .and_then(Value::as_array)
            .map(|a| a.iter().filter_map(|x| x.as_str().map(str::to_string)).collect())
            .unwrap_or_default(),
        ..Default::default()
    })
}

fn build_engine(
    profile_val: &Value,
    shared: &SharedConfig,
    options: &Value,
    use_tun: bool,
    geo_dir: &str,
    system_dns: SystemDns,
) -> Result<Rc<Engine>, String> {
    let effective = merge_shared_profile(profile_val, shared);
    let raw = serde_json::to_string(effective.as_ref()).map_err(|e| e.to_string())?;
    let profiles = rv_config::parse_subscription(&raw).map_err(|e| e.to_string())?;
    let mut profile = profiles.into_iter().next().ok_or_else(|| "profile JSON contained no valid outbound".to_string())?;
    rv_core::tune::Tune::from_json(&options["tune"])?.apply(&mut profile)?;
    // The local client controls DNS. A downloaded profile cannot change it.
    profile.dns = None;
    profile.observatory = None;
    let opts = build_options(options, use_tun, system_dns)?;
    let rules = match options.get("routingRules") {
        None => &[][..],
        Some(Value::Array(rules)) => rules.as_slice(),
        Some(_) => return Err("options.routingRules must be an array".into()),
    };
    let geo = if !geo_dir.is_empty() {
        let refs = format!("{raw}\n{}", json!(rules));
        geodat::load_dat_dir(std::path::Path::new(geo_dir), &opts.user_rules, &refs)
    } else {
        rv_core::geo::GeoData::default()
    };
    let protect = use_tun.then(tun::protect);
    let engine = Rc::new(Engine::new_with_user_rules(&profile, &geo, protect, &opts, rules).map_err(|e| e.to_string())?);
    Ok(engine)
}

fn validate_control(control: &ControlConfig) -> Result<(), String> {
    if !control.listen.is_empty() {
        if !control.listen.parse::<SocketAddr>().is_ok_and(|a| a.ip().is_loopback()) {
            return Err("control API must bind loopback".into());
        }
        if control.secret.trim().is_empty() {
            return Err("control API needs a secret".into());
        }
    }
    Ok(())
}

fn validate_run_config(cfg: &RunConfig) -> Result<Vec<String>, String> {
    validate_control(&cfg.control)?;
    let shared = SharedConfig {
        outbounds: cfg.shared_outbounds.clone(),
        balancers: cfg.shared_balancers.clone(),
    };
    let active_val = cfg.profiles.get(&cfg.active).ok_or_else(|| format!("active profile `{}` not found", cfg.active))?;
    let sys_dns = Arc::new(std::sync::Mutex::new(current_system_dns()));
    let _ = build_engine(active_val, &shared, &cfg.options, cfg.tun.enabled, &cfg.geo_dir, sys_dns.clone())?;
    let mut names: Vec<String> = cfg.profiles.keys().cloned().collect();
    names.sort();
    for name in &names {
        if name == &cfg.active {
            continue;
        }
        let Some(val) = cfg.profiles.get(name) else { continue };
        build_engine(val, &shared, &cfg.options, cfg.tun.enabled, &cfg.geo_dir, sys_dns.clone())
            .map_err(|e| format!("profile `{name}`: {e}"))?;
    }
    Ok(names)
}

fn check_command(cfg_path: &str) -> Result<(), String> {
    let raw = std::fs::read_to_string(cfg_path).map_err(|e| format!("read {cfg_path}: {e}"))?;
    let cfg: RunConfig = serde_json::from_str(&raw).map_err(|e| format!("parse config: {e}"))?;
    let active = cfg.active.clone();
    let rt = tokio::runtime::Builder::new_current_thread().enable_all().build().map_err(|e| e.to_string())?;
    let local = tokio::task::LocalSet::new();
    let profiles = local.block_on(&rt, async move { validate_run_config(&cfg) })?;
    println!("{}", json!({ "ok": true, "active": active, "profiles": profiles }));
    Ok(())
}

struct ControlState {
    secret: Rc<String>,
    handler: Rc<EngineHandler>,
    active: Rc<RefCell<String>>,
    profiles: Rc<HashMap<String, Value>>,
    shared: Rc<SharedConfig>,
    options: Rc<Value>,
    use_tun: bool,
    geo_dir: Rc<String>,
    system_dns: SystemDns,
    net_tx: Option<watch::Sender<u64>>,
}

fn run_command(cfg_path: &str) -> Result<(), String> {
    let raw = std::fs::read_to_string(cfg_path).map_err(|e| format!("read {cfg_path}: {e}"))?;
    let cfg: RunConfig = serde_json::from_str(&raw).map_err(|e| format!("parse config: {e}"))?;

    validate_control(&cfg.control)?;
    rv_net::set_system_servers(tun::system_dns);
    let rt = tokio::runtime::Builder::new_current_thread().enable_all().build().map_err(|e| e.to_string())?;
    let local = tokio::task::LocalSet::new();

    let mut configured_tun = false;
    let result = local.block_on(&rt, async {
        let shared = Rc::new(SharedConfig {
            outbounds: cfg.shared_outbounds,
            balancers: cfg.shared_balancers,
        });
        let active_val = cfg.profiles.get(&cfg.active).ok_or_else(|| format!("active profile `{}` not found", cfg.active))?;
        let geo_dir = Rc::new(cfg.geo_dir);
        let system_dns: SystemDns = Arc::new(std::sync::Mutex::new(current_system_dns()));
        let initial_engine = build_engine(active_val, &shared, &cfg.options, cfg.tun.enabled, &geo_dir, system_dns.clone())?;
        let handler = Rc::new(EngineHandler::new(initial_engine.clone()));

        let mut tun_task = None;
        let net_tx = if cfg.tun.enabled {
            let (stop_tx, stop_rx) = oneshot::channel();
            let (net_tx, net_rx) = watch::channel(0u64);
            let tun_cfg = tun::config(cfg.tun.mtu, false, cfg.tun.ipv4_only, net_rx).await?;
            configured_tun = true;
            // Refresh system_dns after tun::config snapshotted original physical DNS.
            if let Ok(mut guard) = system_dns.lock() {
                *guard = current_system_dns();
            }
            let direct: Vec<(IpAddr, u8)> = initial_engine.direct_nets().to_vec();
            tun::direct(&direct);
            let h = handler.clone();
            let (ready_tx, ready_rx) = oneshot::channel();
            let task = tokio::task::spawn_local(rv_tun::run(tun_cfg, h, stop_rx, |ready| {
                let _ = ready_tx.send(ready);
            }));
            // Report readiness only after the actual stack has bound its local sockets.
            ready_rx.await.map_err(|_| "TUN startup interrupted")?.map_err(|e| e.to_string())?;
            tun_task = Some((stop_tx, task));
            Some(net_tx)
        } else {
            None
        };

        drop(initial_engine);

        // Start local SOCKS5/HTTP listeners if requested.
        let mut ports_bound = Vec::new();
        for port in [cfg.socks_port, cfg.http_port] {
            if port > 0 && !ports_bound.contains(&port) {
                let listener = TcpListener::bind(("127.0.0.1", port)).await.map_err(|e| format!("bind 127.0.0.1:{port}: {e}"))?;
                ports_bound.push(port);
                let h = handler.clone();
                tokio::task::spawn_local(serve_proxy(h, listener));
                tracing::info!("listening mixed SOCKS5/HTTP on 127.0.0.1:{port}");
            }
        }

        // Start Clash-compatible Control HTTP API on loopback if configured.
        let state = Rc::new(ControlState {
            secret: Rc::new(cfg.control.secret),
            handler: handler.clone(),
            active: Rc::new(RefCell::new(cfg.active.clone())),
            profiles: Rc::new(cfg.profiles),
            shared,
            options: Rc::new(cfg.options),
            use_tun: cfg.tun.enabled,
            geo_dir: geo_dir.clone(),
            system_dns,
            net_tx,
        });
        if !cfg.control.listen.is_empty() {
            let addr: SocketAddr =
                cfg.control.listen.parse().map_err(|e| format!("invalid control listen `{}`: {e}", cfg.control.listen))?;
            if !addr.ip().is_loopback() {
                return Err(format!("control API must bind loopback, got {addr}"));
            }
            let listener = TcpListener::bind(addr).await.map_err(|e| format!("bind control {addr}: {e}"))?;
            tokio::task::spawn_local(serve_control(listener, state));
            tracing::info!("control API listening on {addr}");
        }

        // The Windows service signals this private console before closing its job.
        if let Some((stop, task)) = tun_task {
            tokio::select! {
                _ = tokio::signal::ctrl_c() => { let _ = stop.send(()); }
                _ = task => return Err("TUN stopped unexpectedly".into()),
            }
        } else {
            let _ = tokio::signal::ctrl_c().await;
        }
        Ok(())
    });
    if configured_tun {
        tun::down();
    }
    result
}

async fn serve_proxy(handler: Rc<EngineHandler>, listener: TcpListener) {
    let mut conns = tokio::task::JoinSet::new();
    loop {
        tokio::select! {
            accepted = listener.accept() => {
                let Ok((stream, src)) = accepted else { continue };
                let engine = handler.current();
                conns.spawn_local(async move {
                    if let Err(e) = proxy::handle(&engine, stream, src).await {
                        tracing::debug!("proxy conn: {e}");
                    }
                });
            }
            Some(_) = conns.join_next(), if !conns.is_empty() => {}
        }
    }
}

async fn serve_control(listener: TcpListener, state: Rc<ControlState>) {
    loop {
        let Ok((stream, _)) = listener.accept().await else { continue };
        let state = state.clone();
        tokio::task::spawn_local(async move {
            let _ = handle_control_conn(stream, &state).await;
        });
    }
}

fn handle_network_changed(state: &ControlState) {
    rv_net::forget_lookups();
    if let Ok(mut guard) = state.system_dns.lock() {
        *guard = current_system_dns();
    }
    state.handler.current().reset_pools();
    rv_core::pipe::cut_on_network_change();
    if let Some(tx) = &state.net_tx {
        tx.send_modify(|n| *n += 1);
    }
    tracing::info!("network changed: pools reset, DNS refreshed, live pipes cut");
}

async fn handle_control_conn(mut stream: TcpStream, state: &ControlState) -> std::io::Result<()> {
    let mut buf = Vec::with_capacity(2048);
    let mut tmp = [0u8; 2048];
    let head_end = loop {
        let n = stream.read(&mut tmp).await?;
        if n == 0 {
            return Ok(());
        }
        buf.extend_from_slice(&tmp[..n]);
        if let Some(pos) = buf.windows(4).position(|w| w == b"\r\n\r\n") {
            break pos + 4;
        }
        if buf.len() > 32 * 1024 {
            return Ok(());
        }
    };

    let head = String::from_utf8_lossy(&buf[..head_end]);
    let mut lines = head.split("\r\n");
    let req_line = lines.next().unwrap_or("");
    let mut parts = req_line.split_whitespace();
    let method = parts.next().unwrap_or("");
    let raw_path = parts.next().unwrap_or("/");
    let path = raw_path.split('?').next().unwrap_or("/");

    let mut content_len: usize = 0;
    let mut auth_ok = false;
    for line in lines {
        if let Some((k, v)) = line.split_once(':') {
            let k = k.trim();
            let v = v.trim();
            if k.eq_ignore_ascii_case("content-length") {
                content_len = v.parse().unwrap_or(0);
            } else if k.eq_ignore_ascii_case("authorization")
                && !state.secret.is_empty()
                && let Some(tok) = v.strip_prefix("Bearer ")
            {
                auth_ok = tok.trim() == state.secret.as_str();
            }
        }
    }

    if !auth_ok {
        return write_json(&mut stream, "401 Unauthorized", &json!({ "message": "Unauthorized" })).await;
    }

    let mut body = buf[head_end..].to_vec();
    while body.len() < content_len && body.len() < 64 * 1024 {
        let n = stream.read(&mut tmp).await?;
        if n == 0 {
            break;
        }
        body.extend_from_slice(&tmp[..n]);
    }
    body.truncate(content_len);

    match (method, path) {
        ("GET", "/version") => write_json(&mut stream, "200 OK", &json!({ "version": format!("veil-core {VERSION}") })).await,
        ("GET", "/health") => {
            let failing = state.handler.current().is_failing();
            write_json(
                &mut stream,
                "200 OK",
                &json!({
                    "ok": !failing,
                    "active": state.active.borrow().as_str(),
                }),
            )
            .await
        }
        ("POST", "/network-changed") => {
            handle_network_changed(state);
            write_json(&mut stream, "200 OK", &json!({ "ok": true })).await
        }
        ("PUT", "/proxies/proxy") => {
            let parsed: Value = serde_json::from_slice(&body).unwrap_or(Value::Null);
            let Some(target) = parsed.get("name").and_then(Value::as_str) else {
                return write_json(&mut stream, "400 Bad Request", &json!({ "message": "missing name" })).await;
            };
            let Some(prof) = state.profiles.get(target) else {
                return write_json(&mut stream, "404 Not Found", &json!({ "message": "unknown proxy" })).await;
            };
            match build_engine(prof, &state.shared, &state.options, state.use_tun, &state.geo_dir, state.system_dns.clone()) {
                Ok(new_engine) => {
                    if state.use_tun {
                        tun::direct(new_engine.direct_nets());
                    }
                    state.handler.swap(new_engine);
                    *state.active.borrow_mut() = target.to_string();
                    tracing::info!("hot-switched active profile to `{target}`");
                    stream.write_all(b"HTTP/1.1 204 No Content\r\nContent-Length: 0\r\nConnection: close\r\n\r\n").await
                }
                Err(e) => write_json(&mut stream, "500 Internal Server Error", &json!({ "message": e })).await,
            }
        }
        _ => write_json(&mut stream, "404 Not Found", &json!({ "message": "not found" })).await,
    }
}

async fn write_json(stream: &mut TcpStream, status: &str, value: &Value) -> std::io::Result<()> {
    let body = serde_json::to_vec(value).unwrap_or_else(|_| b"{}".to_vec());
    let header =
        format!("HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n", body.len());
    stream.write_all(header.as_bytes()).await?;
    stream.write_all(&body).await
}

fn translate_rules(text: &str, rule_set: bool, behavior: Option<&str>) -> Value {
    use rv_rules::mihomo;
    if rule_set {
        let (domains, ips) = mihomo::parse_rule_set(text, behavior);
        return json!({"domain": domains, "ip": ips.into_iter().map(|(ip,bits)| format!("{ip}/{bits}")).collect::<Vec<_>>()});
    }
    let targets = mihomo::Targets { direct: "direct".into(), reject: "block".into(), proxy: "proxy".into(), known: Vec::new() };
    let result = mihomo::translate(text, &targets);
    let sets: Vec<_> = result.rule_sets.iter().map(|r| json!({"key":r.key,"url":r.url,"behavior":r.behavior})).collect();
    json!({"routingRules":result.rules, "ruleSets":sets, "bypassApps":result.bypass_apps, "warnings":result.warnings})
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn translate_mihomo_payloads() {
        let output = translate_rules("- DOMAIN-SUFFIX,example.org,DIRECT", false, None);
        assert_eq!(output["routingRules"][0]["outboundTag"], "direct");
        let output = translate_rules("payload:\n  - 192.0.2.0/24", true, Some("ipcidr"));
        assert_eq!(output["ip"][0], "192.0.2.0/24");
    }

    #[test]
    fn validate_run_config_checks_profiles() {
        let cfg: RunConfig = serde_json::from_value(json!({
            "active": "p1",
            "profiles": {
                "p1": {
                    "outbounds": [
                        { "tag": "proxy", "protocol": "vless", "settings": { "vnext": [{ "address": "203.0.113.1", "port": 443, "users": [{ "id": "9205c503-358f-4d8d-a081-20c98eddf64a", "encryption": "none" }] }] } },
                        { "tag": "direct", "protocol": "freedom" }
                    ]
                }
            }
        }))
        .unwrap();
        let rt = tokio::runtime::Builder::new_current_thread().enable_all().build().unwrap();
        let local = tokio::task::LocalSet::new();
        let names = local.block_on(&rt, async { validate_run_config(&cfg) }).unwrap();
        assert_eq!(names, vec!["p1"]);
        let mut invalid = cfg;
        invalid.profiles.insert("unselected".into(), json!({"outbounds":[]}));
        assert!(local.block_on(&rt, async { validate_run_config(&invalid) }).is_err());
        invalid.profiles.remove("unselected");
        invalid.control.listen = "127.0.0.1:9090".into();
        assert!(validate_run_config(&invalid).is_err());
        invalid.control.secret = "local".into();
        invalid.control.listen = "0.0.0.0:9090".into();
        assert!(validate_run_config(&invalid).is_err());
    }

    #[test]
    fn merge_shared_profile_dedupes_tags_and_preserves_primary() {
        let profile = json!({
            "outbounds": [
                { "tag": "proxy", "protocol": "vless" },
                { "tag": "chain-entry", "protocol": "socks" },
                { "tag": "direct", "protocol": "freedom" },
                { "tag": "block", "protocol": "blackhole" }
            ],
            "routing": {
                "rules": [],
                "balancers": [
                    { "tag": "balancer", "selector": ["proxy-"] }
                ]
            }
        });
        let empty = SharedConfig::default();
        assert!(matches!(merge_shared_profile(&profile, &empty), Cow::Borrowed(_)));

        let shared = SharedConfig {
            outbounds: vec![
                json!({ "tag": "srv-a", "protocol": "trojan" }),
                json!({ "tag": "chain-entry", "protocol": "http" }),
            ],
            balancers: vec![
                json!({ "tag": "grp-1", "selector": ["srv-a"] }),
                json!({ "tag": "balancer", "selector": ["other"] }),
            ],
        };
        let merged = merge_shared_profile(&profile, &shared);
        let obs = merged["outbounds"].as_array().unwrap();
        let tags: Vec<&str> = obs.iter().filter_map(|o| o["tag"].as_str()).collect();
        assert_eq!(tags, vec!["proxy", "chain-entry", "srv-a", "direct", "block"]);
        // Profile's own `chain-entry` wins over the shared one.
        assert_eq!(obs[1]["protocol"], "socks");

        let balancers = merged["routing"]["balancers"].as_array().unwrap();
        assert_eq!(balancers.len(), 2);
        assert_eq!(balancers[0]["selector"], json!(["proxy-"]));
        assert_eq!(balancers[1]["tag"], "grp-1");
    }
}

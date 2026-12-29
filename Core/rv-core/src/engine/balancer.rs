use super::*;

impl Engine {
    pub(super) fn balance_choice(&self, tag: &str) -> Option<(String, Out)> {
        let measured = self.strategies.get(tag).is_some_and(crate::balance::Strategy::measured);
        if measured && !self.health.borrow().is_empty() {
            self.refresh_balance(tag);
        }
        let choices = self.choices.borrow();
        let h = self.health.borrow();
        let dead = |t: &str| h.get(t).is_some_and(|h| h.fresh() && !h.alive);
        if measured && choices.get(tag).is_none_or(Vec::is_empty) {
            let all = self.candidates.get(tag)?;
            let mut list: Vec<_> = all.iter().filter(|(t, _)| !dead(t)).collect();
            if list.is_empty() {
                if self.fallbacks.contains_key(tag) {
                    return None;
                }
                list = all.iter().collect();
            }
            if list.is_empty() {
                return None;
            }
            let pick = if matches!(self.strategies.get(tag), Some(crate::balance::Strategy::Fallback)) { 0 } else { crate::balance::random(list.len()) };
            let (t, p) = list[pick];
            return Some((t.clone(), Out::Proxy(p.clone())));
        }
        let all = choices.get(tag)?;
        let mut list: Vec<_> = all.iter().filter(|(t, _)| !dead(t)).collect();
        if list.is_empty() {
            if self.fallbacks.contains_key(tag) {
                return None;
            }
            list = all.iter().collect();
        }
        if list.is_empty() {
            return None;
        }
        let index = if matches!(self.strategies.get(tag), Some(crate::balance::Strategy::RoundRobin)) {
            let mut rr = self.round_robin.borrow_mut();
            let i = rr.entry(tag.to_string()).or_default();
            let n = *i % list.len();
            *i = (n + 1) % list.len();
            n
        } else {
            crate::balance::random(list.len())
        };
        Some((*list[index]).clone())
    }

    fn refresh_balance(&self, tag: &str) {
        let (Some(strategy), Some(list)) = (self.strategies.get(tag), self.candidates.get(tag)) else { return };
        let h = self.health.borrow();
        let nodes: Vec<_> = list.iter().map(|(t, _)| (t.as_str(), h.get(t).cloned().unwrap_or_default())).collect();
        let selected = strategy.select(&nodes);
        drop(h);
        let choices: Vec<_> = selected.into_iter().map(|i| (list[i].0.clone(), Out::Proxy(list[i].1.clone()))).collect();
        self.balancers.borrow_mut().remove(tag);
        self.choices.borrow_mut().insert(tag.to_string(), choices);
    }

    pub(super) fn observe_proxy(&self, proxy: &Rc<Proxy>, rtt: Option<Duration>, epoch: u64) {
        if self.candidates.is_empty() || epoch != self.network_epoch.get() {
            return;
        }
        let Some((tag, _)) = self.outs.iter().find(|(_, out)| matches!(out, Out::Proxy(p) if Rc::ptr_eq(p, proxy))) else { return };
        self.health.borrow_mut().entry(tag.clone()).or_default().transport(rtt);
        for (b, list) in &self.candidates {
            if list.iter().any(|(t, _)| t == tag) && self.strategies.get(b).is_some_and(crate::balance::Strategy::measured) {
                self.refresh_balance(b);
            }
        }
    }

    pub(super) async fn failover(
        &self,
        tag: &str,
        failed: &Rc<Proxy>,
        dest: Address,
        port: u16,
        err: Error,
        pending: Option<&std::cell::Cell<Option<Rc<Proxy>>>>,
    ) -> Result<crate::BoxStream, Error> {
        let Some(list) = self.candidates.get(tag) else { return Err(err) };
        for (t, p) in list {
            if Rc::ptr_eq(p, failed) {
                continue;
            }
            let current = match self.balancers.borrow().get(tag) {
                Some(Out::Proxy(c)) if !Rc::ptr_eq(c, failed) => Some(c.clone()),
                _ => None,
            };
            let p = current.as_ref().unwrap_or(p);
            let (started, epoch) = (Instant::now(), self.network_epoch.get());
            let r = self.dial(p, dest.clone(), port, pending).await;
            if !r.as_ref().err().is_some_and(dial_held) {
                self.observe_proxy(p, r.as_ref().ok().map(|_| started.elapsed()), epoch);
            }
            if let Ok(s) = r {
                if current.is_none() {
                    tracing::info!("balancer {tag}: {t} (previous failed: {err})");
                    self.balancers.borrow_mut().insert(tag.to_string(), Out::Proxy(p.clone()));
                    self.udp_routes.borrow_mut().clear();
                }
                return Ok(s);
            }
            if current.is_some() {
                break;
            }
        }
        Err(err)
    }

    pub fn has_balancers(&self) -> bool {
        self.candidates.values().any(|l| !l.is_empty())
    }
}

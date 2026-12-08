use super::*;
use std::collections::HashMap;
#[derive(Clone, Copy, Debug)]
pub enum Body {
    Missile(Missile),
    Mine(Mine),
    Chaff(Chaff),
    Probe(Probe),
}
impl Body {
    pub fn id(self) -> u64 {
        match self {
            Self::Missile(x) => x.id,
            Self::Mine(x) => x.id,
            Self::Chaff(x) => x.id,
            Self::Probe(x) => x.id,
        }
    }
    pub fn live(self) -> bool {
        match self {
            Self::Missile(x) => x.live,
            Self::Mine(x) => x.live,
            Self::Chaff(x) => x.live,
            Self::Probe(x) => x.live,
        }
    }
    pub fn update(&mut self, now: f64, deferred: bool, site: &mut impl Site) {
        match self {
            Self::Missile(x) => x.update(now, deferred, site),
            Self::Mine(x) => x.update(now, site),
            Self::Chaff(x) => x.update(now, deferred, site),
            Self::Probe(x) => x.update(now, site),
        }
    }
}
/// Recycles slots while keeping registration ordinals separate. A full update
/// visits only the entry snapshot, and checks host membership after every
/// synchronous callback. New population peaks may grow storage; no gameplay cap.
pub struct Expendables {
    slots: Vec<Body>,
    order: Vec<usize>,
    free: Vec<usize>,
    ids: HashMap<u64, usize>,
    snapshot: Vec<usize>,
}
impl Expendables {
    pub fn new(capacity: usize) -> Self {
        Self {
            slots: Vec::with_capacity(capacity),
            order: Vec::with_capacity(capacity),
            free: Vec::with_capacity(capacity),
            ids: HashMap::with_capacity(capacity),
            snapshot: Vec::with_capacity(capacity),
        }
    }
    pub fn insert(&mut self, body: Body) {
        let id = body.id();
        assert!(!self.ids.contains_key(&id), "duplicate expendable identity");
        let index = if let Some(index) = self.free.pop() {
            self.slots[index] = body;
            index
        } else {
            self.slots.push(body);
            self.slots.len() - 1
        };
        self.ids.insert(id, index);
        self.order.push(index);
    }
    pub fn get(&self, id: u64) -> Option<&Body> {
        self.ids
            .get(&id)
            .map(|&i| &self.slots[i])
            .filter(|b| b.live())
    }
    pub fn get_mut(&mut self, id: u64) -> Option<&mut Body> {
        let i = *self.ids.get(&id)?;
        self.slots.get_mut(i).filter(|b| b.live())
    }
    pub fn iter(&self) -> impl Iterator<Item = &Body> {
        self.order
            .iter()
            .map(|&i| &self.slots[i])
            .filter(|b| b.live())
    }
    pub fn update(&mut self, now: f64, deferred: bool, site: &mut impl Site) {
        self.snapshot.clear();
        self.snapshot.extend_from_slice(&self.order);
        for &i in &self.snapshot {
            if !site.present(self.slots[i].id()) {
                match &mut self.slots[i] {
                    Body::Missile(x) => x.live = false,
                    Body::Mine(x) => x.live = false,
                    Body::Probe(x) => x.live = false,
                    Body::Chaff(x) => x.live = false,
                }
            } else if self.slots[i].live() {
                self.slots[i].update(now, deferred, site);
            }
        }
        self.collect();
    }
    /// Host-initiated termination. Mine/missile destroy messages belong to
    /// their damage/expiry owners; predictable probe removal always notifies.
    pub fn remove(&mut self, id: u64, site: &mut impl Site) {
        if let Some(body) = self.get_mut(id) {
            match body {
                Body::Missile(x) => x.terminate(site),
                Body::Probe(x) => x.remove(site),
                Body::Mine(x) => {
                    x.live = false;
                    site.event(Event::Terminate(id));
                }
                Body::Chaff(x) => {
                    x.live = false;
                    site.event(Event::Terminate(id));
                }
            }
        }
        self.collect();
    }
    pub fn collect(&mut self) {
        self.order.retain(|&i| {
            if self.slots[i].live() {
                true
            } else {
                self.ids.remove(&self.slots[i].id());
                self.free.push(i);
                false
            }
        });
    }
}

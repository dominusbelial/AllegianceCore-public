//! ADU2 bounded integers, MTU packing and reassembly.
//! C# UdpTransport.Records.cs:7-57; UdpTransport.cs:420-549,573-577,627-653.
use std::collections::HashMap;

pub const MTU: usize = 1200;
pub const HEADER: usize = 32;
pub const PAYLOAD: usize = MTU - HEADER - 24;
pub const MAX_FRAME: usize = 16 * 1024 * 1024;
pub const MAGIC: u32 = 0x3255_4441;
pub type Refusal = &'static str;

pub fn write_var(out: &mut [u8], offset: &mut usize, mut value: u64) {
    while value >= 128 {
        out[*offset] = (value as u8 & 127) | 128;
        *offset += 1;
        value >>= 7;
    }
    out[*offset] = value as u8;
    *offset += 1;
}
pub fn read_var(input: &[u8], offset: &mut usize) -> Option<u64> {
    let mut value = 0;
    for shift in (0..64).step_by(7) {
        let b = *input.get(*offset)?;
        *offset += 1;
        if shift == 63 && b > 1 {
            return None;
        }
        value |= u64::from(b & 127) << shift;
        if b < 128 {
            return Some(value);
        }
    }
    None
}
fn var_size(mut value: u64) -> usize {
    let mut n = 1;
    while value >= 128 {
        n += 1;
        value >>= 7;
    }
    n
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Record {
    pub flags: u8,
    pub key: i32,
    pub sequence: u64,
    pub size: usize,
    pub index: usize,
}
impl Record {
    pub fn read(input: &[u8], offset: &mut usize) -> Option<Self> {
        let flags = *input.get(*offset)?;
        *offset += 1;
        let key = u32::try_from(read_var(input, offset)?).ok()? as i32;
        let sequence = read_var(input, offset)?;
        let size = usize::try_from(read_var(input, offset)?).ok()?;
        if size > MAX_FRAME {
            return None;
        }
        let index = if size > PAYLOAD {
            usize::from(u16::try_from(read_var(input, offset)?).ok()?)
        } else {
            0
        };
        Some(Self {
            flags,
            key,
            sequence,
            size,
            index,
        })
    }
    pub fn encoded_size(self) -> usize {
        1 + var_size(u64::from(self.key as u32))
            + var_size(self.sequence)
            + var_size(self.size as u64)
            + if self.size > PAYLOAD {
                var_size(self.index as u64)
            } else {
                0
            }
    }
    pub fn write(self, out: &mut [u8], offset: &mut usize) {
        out[*offset] = self.flags;
        *offset += 1;
        write_var(out, offset, u64::from(self.key as u32));
        write_var(out, offset, self.sequence);
        write_var(out, offset, self.size as u64);
        if self.size > PAYLOAD {
            write_var(out, offset, self.index as u64);
        }
    }
    pub fn fragment_length(self) -> Option<usize> {
        self.size
            .checked_sub(self.index.checked_mul(PAYLOAD)?)
            .map(|n| n.min(PAYLOAD))
    }
}
/// Caller supplies already eligible fragments. Scheduling and retries belong to H29.
/// No allocation, waiting or ownership transfer; false leaves the builder unchanged.
pub struct PacketBuilder<'a> {
    out: &'a mut [u8; MTU],
    len: usize,
    records: u8,
    limit: usize,
}
impl<'a> PacketBuilder<'a> {
    pub fn new(
        out: &'a mut [u8; MTU],
        token: [u8; 16],
        packet: u64,
        acks: &[u64],
        limit: usize,
    ) -> Result<Self, Refusal> {
        if acks.len() > 64 {
            return Err("UDP invalid ACK count");
        }
        let len = HEADER + acks.iter().map(|v| var_size(*v)).sum::<usize>();
        let limit = limit.min(MTU);
        if len > limit {
            return Err("UDP packet exceeds MTU");
        }
        out[..HEADER].fill(0);
        out[..4].copy_from_slice(&MAGIC.to_le_bytes());
        out[4] = 5;
        out[5] = acks.len() as u8;
        out[8..24].copy_from_slice(&token);
        out[24..32].copy_from_slice(&packet.to_le_bytes());
        let mut offset = HEADER;
        for ack in acks {
            write_var(out, &mut offset, *ack);
        }
        Ok(Self {
            out,
            len,
            records: 0,
            limit,
        })
    }
    pub fn push(&mut self, record: Record, fragment: &[u8]) -> Result<bool, Refusal> {
        if record.size > MAX_FRAME
            || record.index > u16::MAX as usize
            || record.index >= record.size.div_ceil(PAYLOAD).max(1)
            || record.fragment_length() != Some(fragment.len())
        {
            return Err("UDP invalid fragment");
        }
        let length = record.encoded_size() + fragment.len();
        if self.records == 255 || length > self.limit - self.len {
            return Ok(false);
        }
        record.write(self.out, &mut self.len);
        self.out[self.len..self.len + fragment.len()].copy_from_slice(fragment);
        self.len += fragment.len();
        self.records += 1;
        self.out[6] = self.records;
        Ok(true)
    }
    pub fn bytes(&self) -> &[u8] {
        &self.out[..self.len]
    }
    pub(super) fn out_kind(&mut self, kind: u8) {
        self.out[4] = kind;
    }
    pub fn record_count(&self) -> u8 {
        self.records
    }
}
#[derive(Clone, Debug)]
pub struct ReceiveSettings {
    pub frame_cap: usize,
    pub byte_cap: usize,
    pub reliable_timeout_ms: i64,
}
impl ReceiveSettings {
    pub fn host() -> Self {
        Self {
            frame_cap: 64 * 1024,
            byte_cap: 512 * 1024,
            reliable_timeout_ms: 5000,
        }
    }
    pub fn client() -> Self {
        Self {
            frame_cap: MAX_FRAME,
            byte_cap: 32 * 1024 * 1024,
            reliable_timeout_ms: 5000,
        }
    }
}
#[derive(Default)]
struct Assembly {
    data: Vec<u8>,
    seen: Vec<u8>,
    size: usize,
    remaining: usize,
    greet: bool,
    reliable: bool,
    created: i64,
    last_progress: i64,
}
/// Diagnostic borrows never include allocator capacity or hash bucket order.
pub struct AssemblyView<'a> {
    pub key: i32,
    pub sequence: u64,
    pub size: usize,
    pub remaining: usize,
    pub greet: bool,
    pub reliable: bool,
    pub created: i64,
    pub last_progress: i64,
    pub data: &'a [u8],
    pub seen: &'a [u8],
}
/// Sole IO-owner reassembly state. Buffers are reused only after the delivery
/// callback releases its borrow. Joins and new simultaneous peaks may allocate.
pub struct Receiver {
    settings: ReceiveSettings,
    ordered: u64,
    bytes: usize,
    live_capacity: usize,
    assemblies: HashMap<(i32, u64), Assembly>,
    delivered: HashMap<i32, u64>,
    newest: HashMap<i32, u64>,
    pool: Vec<Assembly>,
    pool_bytes: usize,
    expired: Vec<(i32, u64)>,
}
impl Receiver {
    pub fn new(settings: ReceiveSettings) -> Self {
        Self {
            settings,
            ordered: 0,
            bytes: 0,
            live_capacity: 0,
            assemblies: HashMap::new(),
            delivered: HashMap::new(),
            newest: HashMap::new(),
            pool: Vec::new(),
            pool_bytes: 0,
            expired: Vec::new(),
        }
    }
    pub fn settings(&self) -> &ReceiveSettings {
        &self.settings
    }
    pub fn ordered(&self) -> u64 {
        self.ordered
    }
    pub fn reserved_bytes(&self) -> usize {
        self.bytes
    }
    pub fn delivered(&self) -> &HashMap<i32, u64> {
        &self.delivered
    }
    pub fn newest(&self) -> &HashMap<i32, u64> {
        &self.newest
    }
    pub fn assemblies(&self) -> impl Iterator<Item = AssemblyView<'_>> {
        self.assemblies
            .iter()
            .map(|(&(key, sequence), a)| AssemblyView {
                key,
                sequence,
                size: a.size,
                remaining: a.remaining,
                greet: a.greet,
                reliable: a.reliable,
                created: a.created,
                last_progress: a.last_progress,
                data: &a.data,
                seen: &a.seen,
            })
    }
    /// Idle payload storage is explicitly bounded by the receive byte cap.
    /// A reuse budget bounds retained capacity even when a large cached buffer
    /// is reused for an early fragment. Logical C# byte charges stay unchanged.
    pub fn retained_payload_capacity(&self) -> usize {
        self.pool_bytes + self.live_capacity
    }
    fn cache(&mut self, a: Assembly) {
        if self.pool.len() < 256
            && a.data.capacity() <= self.settings.byte_cap.saturating_sub(self.pool_bytes)
        {
            self.pool_bytes += a.data.capacity();
            self.pool.push(a);
        }
    }
    fn recycle(&mut self, id: (i32, u64)) {
        if let Some(a) = self.assemblies.remove(&id) {
            self.bytes -= a.data.len();
            self.live_capacity -= a.data.capacity();
            self.cache(a);
        }
    }
    /// Strict greater-than expiry, including completed ordered frames behind a gap,
    /// exactly as C# Tick scans every retained assembly (not only incomplete ones).
    pub fn expire(&mut self, now: i64) {
        self.expired.clear();
        for (&id, a) in &self.assemblies {
            let baseline = if a.reliable {
                a.last_progress
            } else {
                a.created
            };
            let timeout = if a.reliable {
                self.settings.reliable_timeout_ms
            } else {
                500
            };
            if now - baseline > timeout {
                self.expired.push(id);
            }
        }
        while let Some(id) = self.expired.pop() {
            self.recycle(id);
        }
    }
    pub fn receive(
        &mut self,
        r: Record,
        data: &[u8],
        host: bool,
        now: i64,
        mut deliver: impl FnMut(&[u8], bool) -> Result<(), Refusal>,
    ) -> Result<(), Refusal> {
        let Record {
            flags,
            key,
            sequence: seq,
            size,
            index,
        } = r;
        let count = size.div_ceil(PAYLOAD).max(1);
        if size > self.settings.frame_cap.min(MAX_FRAME)
            || index >= count
            || r.fragment_length() != Some(data.len())
            || flags & !3 != 0
        {
            return Err("UDP invalid fragment");
        }
        if key == 0 && flags & 1 == 0 {
            return Err("UDP invalid ordered flags");
        }
        let greet = flags & 2 != 0;
        if greet && (!host || key != 0 || seq != 0 || size > 128) {
            return Err("UDP invalid greeting");
        }
        if if key == 0 {
            seq < self.ordered
        } else {
            seq <= *self.delivered.get(&key).unwrap_or(&0)
        } {
            return Ok(());
        }
        if key == 0 && seq - self.ordered > 4096 {
            return Err("UDP ordered window exceeded");
        }
        if key != 0 && !self.delivered.contains_key(&key) {
            if self.delivered.len() >= 256 {
                return Err("UDP receive key cap");
            }
            self.delivered.insert(key, 0);
        }
        let newest = *self.newest.get(&key).unwrap_or(&0);
        if key != 0 && seq < newest {
            return Ok(());
        }
        if key != 0 && seq > newest {
            self.recycle((key, newest));
            self.newest.insert(key, seq);
        }
        let id = (key, seq);
        if !self.assemblies.contains_key(&id) {
            let reserve = index * PAYLOAD + data.len();
            if reserve > self.settings.byte_cap.saturating_sub(self.bytes)
                || self.assemblies.len() >= 256
            {
                return Err("UDP reassembly cap");
            }

            let reuse_budget = self
                .settings
                .byte_cap
                .saturating_mul(2)
                .saturating_sub(self.live_capacity);
            let reusable = self
                .pool
                .iter()
                .position(|a| a.data.capacity() >= reserve && a.data.capacity() <= reuse_budget);
            let mut a = if let Some(i) = reusable {
                let a = self.pool.swap_remove(i);
                self.pool_bytes -= a.data.capacity();
                a
            } else {
                Assembly::default()
            };
            a.data.clear();
            a.data.resize(reserve, 0);
            a.seen.clear();
            a.seen.resize(count, 0);
            a.size = size;
            a.remaining = count;
            a.greet = greet;
            a.reliable = flags & 1 != 0;
            a.created = now;
            a.last_progress = now;
            self.live_capacity += a.data.capacity();
            self.assemblies.insert(id, a);
            self.bytes += reserve;
        }
        let a = self.assemblies.get_mut(&id).unwrap();
        if a.size != size
            || a.seen.len() != count
            || a.greet != greet
            || a.reliable != (flags & 1 != 0)
        {
            return Err("UDP inconsistent fragments");
        }
        if a.seen[index] == 0 {
            let end = index * PAYLOAD + data.len();
            if end > a.data.len() {
                let grow = size.min(end.max(a.data.len() * 2));
                let added = grow - a.data.len();
                if added > self.settings.byte_cap.saturating_sub(self.bytes) {
                    return Err("UDP reassembly cap");
                }
                let old_capacity = a.data.capacity();
                a.data.resize(grow, 0);
                self.live_capacity += a.data.capacity() - old_capacity;
                self.bytes += added;
            }
            a.data[index * PAYLOAD..index * PAYLOAD + data.len()].copy_from_slice(data);
            a.seen[index] = 1;
            a.remaining -= 1;
            a.last_progress = now;
        }
        if a.remaining != 0 {
            return Ok(());
        }
        if key == 0 {
            while self
                .assemblies
                .get(&(0, self.ordered))
                .is_some_and(|a| a.remaining == 0)
            {
                let a = self.assemblies.remove(&(0, self.ordered)).unwrap();
                self.ordered = self.ordered.wrapping_add(1);
                self.bytes -= a.data.len();
                self.live_capacity -= a.data.capacity();
                let result = deliver(&a.data, a.greet);
                self.cache(a);
                result?;
            }
        } else {
            self.delivered.insert(key, seq);
            let a = self.assemblies.remove(&id).unwrap();
            self.bytes -= a.data.len();
            self.live_capacity -= a.data.capacity();
            let result = deliver(&a.data, a.greet);
            self.cache(a);
            result?;
        }
        Ok(())
    }
}

// The desktop's own mixer (Audio/SoundMixer.cs, Audio/PeakLimiter.cs) for the browser's audio thread, step by step the same.
// The game says once a frame what plays and how; a late frame only makes that news late, the sound goes on.
// tools/br1-mix-check.cjs compares it with the original.
const HEAD = 6, ROW = 14, VOICES = 0, LOOPED = 1, TAIL = 2, RELEASING = 4;

export class Limiter {
    constructor(rate, ceiling, lookahead = 0.005, release = 0.25) {
        this.ceiling = ceiling;
        this.window = Math.max(1, Math.trunc(rate * lookahead));
        this.delay = new Float32Array(this.window * 2);
        this.smooth = new Float32Array(this.window).fill(1);
        this.sum = this.window;
        this.low = new Float32Array(this.window);
        this.until = new Float64Array(this.window);
        this.head = this.count = this.at = this.sinceSum = this.time = 0;
        this.release = 1;
        this.rise = 1 - Math.exp(-1 / (rate * release));
    }

    process(stereo) {
        const { ceiling, window, delay, smooth, low, until, rise } = this;
        for (let i = 0; i + 1 < stereo.length; i += 2) {
            const left = Number.isFinite(stereo[i]) ? stereo[i] : 0, right = Number.isFinite(stereo[i + 1]) ? stereo[i + 1] : 0;
            const peak = Math.max(Math.abs(left), Math.abs(right)), need = peak > ceiling ? ceiling / peak : 1;
            if (this.count > 0 && until[this.head] <= this.time) { this.head = (this.head + 1) % window; this.count--; }
            while (this.count > 0 && low[(this.head + this.count - 1) % window] >= need) this.count--;
            const tail = (this.head + this.count++) % window;
            low[tail] = need;
            until[tail] = this.time++ + window;
            this.release = Math.min(low[this.head], this.release + (1 - this.release) * rise);
            this.sum -= smooth[this.at];
            smooth[this.at] = this.release;
            this.sum += smooth[this.at];
            if (++this.sinceSum >= 48000) { this.sinceSum = 0; this.sum = smooth.reduce((a, b) => a + b, 0); }
            const gain = this.sum / window;
            delay[this.at * 2] = left;
            delay[this.at * 2 + 1] = right;
            this.at = (this.at + 1) % window;
            stereo[i] = Math.max(-ceiling, Math.min(ceiling, delay[this.at * 2] * gain));
            stereo[i + 1] = Math.max(-ceiling, Math.min(ceiling, delay[this.at * 2 + 1] * gain));
        }
    }
}

class Voice {
    constructor(wave, row) {
        this.wave = wave;
        this.position = row[11];
        this.fresh = true;
        this.fade = row[10] > 0 ? 0 : 1;
        this.fadeSerial = this.fadeStep = 0;
        this.left = this.right = this.l1 = this.l2 = this.r1 = this.r2 = 0;
        this.set(row);
    }

    set(row) {
        this.looped = (row[3] & LOOPED) !== 0; this.tail = (row[3] & TAIL) !== 0; this.releasing = (row[3] & RELEASING) !== 0;
        this.bus = row[4]; this.level = row[5]; this.pan = row[6]; this.pitch = row[7]; this.lowPass = row[8];
        if (this.fadeSerial !== row[9]) { this.fadeSerial = row[9]; this.fadeStep = row[10]; }
        this.start = row[12]; this.length = row[13];
    }

    /** Adds the voice to the block. False: it is over. */
    render(stereo, bus, rate) {
        const { data, channels, frames: total } = this.wave, wide = channels === 2, frames = stereo.length / 2;
        const level = this.level * bus, pan = Math.max(-1, Math.min(1, this.pan)), angle = (pan + 1) * Math.PI / 4;
        const leftTo = level * (wide ? Math.min(1, 1 - pan) : Math.cos(angle)), rightTo = level * (wide ? Math.min(1, 1 + pan) : Math.sin(angle));
        if (this.fresh) { this.left = leftTo; this.right = rightTo; this.fresh = false; }
        const step = Math.pow(2, this.pitch) * this.wave.rate / rate;
        if (level <= 1e-6 && this.left <= 1e-6 && this.right <= 1e-6) {
            if (this.looped && !this.releasing) return true;
            this.position += frames * step;
            if (this.fadeStep < 0) this.fade += this.fadeStep * frames;
            return this.fade > 0 && this.position < total;
        }
        const leftStep = (leftTo - this.left) / frames, rightStep = (rightTo - this.right) / frames;
        const keep = this.lowPass > 0 && this.lowPass < rate * 0.45 ? 1 - Math.exp(-2 * Math.PI * this.lowPass / rate) : 1;
        const looping = this.looped && !(this.tail && this.releasing), start = this.start, length = this.length, end = looping ? start + length : total;
        const get = (frame, channel) => {
            if (frame >= end) { if (!looping) return 0; frame = start + (frame - end) % length; }
            return frame < 0 ? 0 : data[frame * channels + channel];
        };
        const cubic = (at, t, channel) => {
            let a, b, c, d;
            if (at >= 1 && at + 2 < end) { const i = at * channels + channel; a = data[i - channels]; b = data[i]; c = data[i + channels]; d = data[i + 2 * channels]; }
            else { a = get(at - 1, channel); b = get(at, channel); c = get(at + 1, channel); d = get(at + 2, channel); }
            const c1 = 0.5 * (c - a), c2 = a - 2.5 * b + 2 * c - 0.5 * d, c3 = 0.5 * (d - a) + 1.5 * (b - c);
            return (((c3 * t + c2) * t + c1) * t + b) / 32768;
        };
        for (let i = 0; i < frames; i++) {
            if (this.position >= end) {
                if (!looping) return false;
                this.position = start + (this.position - end) % length;
            }
            const at = Math.trunc(this.position), t = this.position - at;
            this.position += step;
            let l = cubic(at, t, 0), r = wide ? cubic(at, t, 1) : l;
            if (keep < 1) {
                this.l1 += keep * (l - this.l1); this.l2 += keep * (this.l1 - this.l2); l = this.l2;
                if (wide) { this.r1 += keep * (r - this.r1); this.r2 += keep * (this.r1 - this.r2); r = this.r2; } else r = l;
            }
            if (this.fadeStep !== 0) {
                this.fade += this.fadeStep;
                if (this.fade <= 0) return false;
                if (this.fade >= 1) { this.fade = 1; this.fadeStep = 0; }
            }
            this.left += leftStep; this.right += rightStep;
            stereo[i * 2] += l * this.left * this.fade;
            stereo[i * 2 + 1] += r * this.right * this.fade;
        }
        this.left = leftTo; this.right = rightTo;
        return true;
    }
}

export class Mixer {
    constructor(rate) {
        this.rate = rate;
        this.battle = new Limiter(rate, Math.pow(10, -6 / 20));
        this.all = new Limiter(rate, Math.pow(10, -1 / 20));
        this.buses = new Float64Array(HEAD).fill(1);
        this.waves = new Map();
        this.voices = new Map();
        this.over = new Set();   // ended here, and the game does not know yet
        this.rest = new Float32Array(0);
    }

    addWave(id, data, rate, channels) { this.waves.set(id, { data, rate, channels, frames: data.length / channels }); }

    /** What the game wants now: the gains of the buses, then one row for every voice that plays. */
    tell(state) {
        this.buses.set(state.subarray(0, HEAD));
        const told = new Set();
        for (let at = HEAD; at < state.length; at += ROW) {
            const row = state.subarray(at, at + ROW), key = row[0] + ":" + row[1], voice = this.voices.get(key);
            told.add(key);
            if (voice) voice.set(row);
            else if (!this.over.has(key) && this.waves.has(row[2])) this.voices.set(key, new Voice(this.waves.get(row[2]), row));
        }
        for (const key of this.over) if (!told.has(key)) this.over.delete(key);
        // The game's clock says it is over: a sound plays its last moments, a loop goes at once, but never with a click.
        for (const [key, voice] of this.voices)
            if (!told.has(key) && voice.looped && !(voice.tail && voice.releasing) && voice.fadeStep >= 0) voice.fadeStep = -1 / (this.rate * 0.008);
    }

    render(stereo) {
        if (this.rest.length !== stereo.length) this.rest = new Float32Array(stereo.length);
        stereo.fill(0); this.rest.fill(0);
        for (const [key, voice] of this.voices)
            if (!voice.render(voice.bus === VOICES ? stereo : this.rest, this.buses[voice.bus], this.rate)) { this.voices.delete(key); this.over.add(key); }
        this.battle.process(this.rest);
        for (let i = 0; i < stereo.length; i++) stereo[i] += this.rest[i];
        this.all.process(stereo);
    }
}

if (typeof registerProcessor === "function") registerProcessor("game-mixer", class extends AudioWorkletProcessor {
    constructor() {
        super();
        this.mixer = new Mixer(sampleRate);
        this.block = new Float32Array(2 * Math.trunc(sampleRate / 100));   // the desktop's blocks: levels glide over 10 ms
        this.at = this.block.length;
        this.port.onmessage = ({ data }) => data instanceof Float64Array ? this.mixer.tell(data) : this.mixer.addWave(data.wave, data.data, data.rate, data.channels);
    }

    process(_, [[left, right]]) {
        for (let i = 0; i < left.length; i++) {
            if (this.at === this.block.length) { this.mixer.render(this.block); this.at = 0; }
            left[i] = this.block[this.at++];
            right[i] = this.block[this.at++];
        }
        return true;
    }
});

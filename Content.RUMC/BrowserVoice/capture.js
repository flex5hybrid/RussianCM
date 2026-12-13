class VoiceCapture extends AudioWorkletProcessor {
    constructor() {
        super();
        this.ring = new Float32Array(4096);
        this.frame = new Float32Array(960);
        this.index = this.phase = this.used = this.peak = 0;
        this.gain = this.limiter = 1;
        this.route = 255;
        this.until = 0;
        this.port.onmessage = ({data: c}) => {
            if (c.Stream !== this.stream || c.Route !== this.route || currentTime >= this.until) {
                this.used = this.phase = 0;
                this.ring.fill(0);
            }
            this.stream = c.Stream;
            this.route = c.Route;
            this.s = c.Settings;
            this.until = currentTime + 1;
        };
    }

    tap(phase) {
        const pos = this.index - 4 - phase * 1440;
        const i = Math.floor(pos);
        const a = this.ring[i & 4095];
        return a + (this.ring[(i + 1) & 4095] - a) * (pos - i);
    }

    process(inputs, outputs) {
        const raw = inputs[0][0];
        if (!raw || !this.s) return true;
        const s = this.s;
        const active = currentTime < this.until && this.route !== 255;
        const local = this.route >= 253;
        const bypass = this.route === 254 || this.route === 2;
        const input = bypass ? raw : inputs[1][0] || raw;
        const out = outputs[0][0];
        const speed = (1 - 2 ** (s[6] / 12)) / 1440;
        const amp = 10 ** ((s[1] + (bypass ? 0 : s[9])) / 20);
        for (let i = 0; i < input.length; i++) {
            this.peak = Math.max(this.peak, Math.abs(raw[i]));
            if (!active) continue;
            let x = input[i] * amp;
            this.ring[this.index] = x;
            if (!bypass && speed) {
                // Overlap two variable delay taps with complementary Hann windows.
                const w = .5 - .5 * Math.cos(2 * Math.PI * this.phase);
                x = w * this.tap(this.phase) + (1 - w) * this.tap((this.phase + .5) % 1);
                this.phase = (this.phase + speed + 1) % 1;
            }
            this.index = (this.index + 1) & 4095;
            if (!bypass) x *= 1 + .45 * s[8] * Math.sin(211 * (currentTime + i / sampleRate));
            this.gain += .002 * ((s[2] ? Math.min(1, .7 / (Math.abs(x) + .001)) : 1) - this.gain);
            x *= this.gain;
            const limit = .89 / Math.max(.89, Math.abs(x));
            this.limiter = Math.min(limit, this.limiter + .00027);
            x *= this.limiter;
            out[i] = x * s[0] * (local ? .65 : s[4] && !bypass ? .32 : 0);
            if (!local) {
                this.frame[this.used++] = x;
                if (this.used === 960) {
                    this.port.postMessage({pcm:this.frame, stream:this.stream, at:currentTime});
                    this.used = 0;
                }
            }
        }
        if (currentFrame % 4096 === 0) {
            this.port.postMessage({peak:this.peak});
            this.peak = 0;
        }
        return true;
    }
}
registerProcessor("voice-capture", VoiceCapture);

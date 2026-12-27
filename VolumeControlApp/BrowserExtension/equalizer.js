import { validateConfig } from "./settings.js";
class FilterBank {
    constructor({ gain, filters }) {
        this.gain = gain;
        this.filters = filters;
        this.delay = new Float64Array(filters.length * 4);
    }

    process(sample, channel) {
        for (let i = 0; i < this.filters.length; i++) {
            const [b0, b1, b2, a1, a2] = this.filters[i];
            const index = i * 4 + channel * 2;
            const output = b0 * sample + this.delay[index];
            this.delay[index] = b1 * sample - a1 * output + this.delay[index + 1];
            this.delay[index + 1] = b2 * sample - a2 * output;
            if (!Number.isFinite(output) || Math.abs(output) > 32) { this.delay.fill(0); return 0; }
            sample = output;
        }
        return sample * this.gain;
    }
}

class VolumeControlEqualizer extends AudioWorkletProcessor {
    constructor() {
        super();
        this.bank = new FilterBank({ gain: 1, filters: [] });
        this.revision = -1;
        this.transitionLength = Math.round(sampleRate / 100);
        this.port.onmessage = event => { if (event.data === "stop") { this.stopped = true; return; } try { this.pending = validateConfig(event.data, true); } catch { this.pending = { revision: -1, bypassed: true, gain: 1, filters: [] }; } };
    }

    process(inputs, outputs) {
        if (this.stopped) return false; // lets the browser free it
        const input = inputs[0];
        const output = outputs[0];
        if (!input.length || !output.length)
            return true;

        if (this.pending && !this.previous) {
            this.previous = this.bank;
            this.bank = new FilterBank(this.pending);
            this.revision = this.pending.revision ?? -1;
            this.pending = undefined;
            this.transition = 0;
        }

        for (let sample = 0; sample < output[0].length; sample++) {
            const mix = this.previous ? (this.transition + 1) / this.transitionLength : 1;
            for (let channel = 0; channel < output.length; channel++) {
                const value = (input[channel] ?? input[0])[sample];
                const processed = this.bank.process(value, channel);
                output[channel][sample] = this.previous
                    ? this.previous.process(value, channel) * (1 - mix) + processed * mix : processed;
                if (!Number.isFinite(output[channel][sample])) output[channel][sample] = 0;
                output[channel][sample] = Math.max(-1, Math.min(1, output[channel][sample]));
            }
            if (this.previous && ++this.transition === this.transitionLength) {
                this.previous = undefined;
                this.port.postMessage({ appliedRevision: this.revision });
            }
        }
        return true;
    }
}

registerProcessor("volume-control-equalizer", VolumeControlEqualizer);

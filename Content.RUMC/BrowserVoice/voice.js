"use strict";
const el = id => document.getElementById(id);
const statusText = text => el("status").textContent = text;
let localPlayer, sampleNode, sampleFilters;
let ticket = location.hash.slice(1);
history.replaceState(null, "", location.pathname);
let ctx, ws, input, source, worklet, filters, encoder, recorder, sample, heartbeat, stopped;
let control = {Route:255, Stream:0, Settings:[.85]}, last = -Infinity, stamp = 0;
const peers = new Map();
const format = {codec:"opus", sampleRate:48000, numberOfChannels:1};
const live = () => performance.now() - last < 1000;
function disableMic() {
    if (recorder?.state === "recording") recorder.stop();
    localPlayer?.stop();
    source?.disconnect();
    input?.getTracks().forEach(t => t.stop());
    input = null;
    if (encoder?.state === "configured") encoder.close();
    encoder = null;
    el("test").hidden = true;
    el("level").value = 0;
}
function stop(message) {
    if (stopped) return;
    stopped = true;
    clearInterval(heartbeat);
    disableMic();
    for (const p of peers.values()) p.close();
    ws?.close();
    ctx?.close();
    document.querySelectorAll("button,select").forEach(b => b.disabled = true);
    statusText(message + " Для подключения снова откройте F12 в игре.");
}
function tools() {
    if (!input || ws?.readyState !== WebSocket.OPEN) return;
    const device = el("device");
    // Keep hardware names and identifiers in the tab.
    ws.send(Uint8Array.of(Math.min(31,device.length - 1) | (window.MediaRecorder ? 32 : 0)
        | (recorder?.state === "recording" ? 64 : 0) | (sample ? 128 : 0),
        (device.selectedIndex & 31) | (localPlayer ? 32 : 0)));
}
function useTool(action) {
    if (!input || !live() || control.Route !== 255 || el("mic").disabled) return;
    if (action === 32 && window.MediaRecorder) el("record").click();
    else if (action === 33 && sample) el("play").click();
    else if (action >= 0 && action < 32 && action < el("device").length) {
        el("device").selectedIndex = action;
        start(true);
    }
}
function announce() {
    if (ws?.readyState === WebSocket.OPEN) ws.send(Uint8Array.of(input ? 1 : 0));
}
function sendFrame({data}) {
    if ("peak" in data) {
        el("level").value = data.peak;
        return;
    }
    if (!input || !live() || control.Route > 4 || data.stream !== control.Stream ||
        ctx.currentTime - data.at > .15 || encoder.encodeQueueSize > 4) return;
    const frame = new AudioData({...format, format:"f32", numberOfFrames:960,
        timestamp:stamp, data:data.pcm});
    stamp += 20000;
    encoder.encode(frame);
    frame.close();
}
function resetEncoder() {
    if (encoder?.state === "configured") encoder.close();
    const stream = control.Stream;
    encoder = new AudioEncoder({
        output(chunk) {
            if (!input || !live() || control.Stream !== stream || control.Route > 4 ||
                ws.readyState !== WebSocket.OPEN || ws.bufferedAmount > 4000 || chunk.byteLength > 400) return;
            const packet = new Uint8Array(2 + chunk.byteLength);
            new DataView(packet.buffer).setUint16(0, stream, true);
            chunk.copyTo(packet.subarray(2));
            ws.send(packet);
        },
        error() { disableMic(); announce(); statusText("Ошибка кодирования Opus. Доступно прослушивание."); }
    });
    encoder.configure({...format, bitrate:32000, opus:{format:"opus", frameDuration:20000}});
}
function cue(start, radio) {
    const t = ctx.currentTime;
    const osc = ctx.createOscillator(), gain = ctx.createGain();
    osc.type = radio ? "triangle" : "sine";
    osc.frequency.value = start ? 680 : 820;
    osc.frequency.setValueAtTime(start ? radio ? 1530 : 980 : 410, t + .035);
    gain.gain.value = .09 * control.Settings[0];
    gain.gain.exponentialRampToValueAtTime(.0001, t + .105);
    osc.connect(gain).connect(ctx.destination);
    osc.start(t);
    osc.stop(t + .11);
}
function update(c) {
    const prev = control;
    const changed = prev.Stream !== c.Stream || c.Route !== prev.Route;
    last = performance.now();
    control = c;
    if (changed && (prev.Route < 5 || c.Route < 5))
        cue(c.Route < 5, c.Route === 1 || prev.Route === 1);
    else if (prev.Channel && c.Channel !== prev.Channel) cue(true, true);
    if (input && changed && c.Route < 5) resetEncoder();
    const s = c.Settings;
    applyEq(filters, s);
    if (sampleNode) {
        applyEq(sampleFilters, s);
        sampleNode.port.postMessage({...c, Route:253});
    }
    if (input && s[3] !== prev.Settings[3])
        input.getAudioTracks()[0].applyConstraints({noiseSuppression:!!s[3]}).catch(()=>{});
    worklet.port.postMessage(c);
    statusText(!input ? "Только прослушивание" : (["Речь рядом","Передача по рации","Проверка микрофона","Улей","OOC"][c.Route]
        || (c.Route === 255 ? "Подключено · передача выключена" : "Локальное прослушивание")));
}

function play(p, data, meta) {
    const [route, level, speech, priority, muffled] = meta;
    const s = control.Settings, radio = route === 1;
    let highest = priority;
    if (!route) for (const other of peers.values())
        if (ctx.currentTime - other.last < .35) highest = Math.max(highest, other.priority);
    const volume = s[0] * (control.Gains?.[p.id] ?? 1) * level / 255 * ([1,.46,1.4][speech] || 1) * (radio && !s[5] ? .77 : 1)
        * Math.max(.25, Math.pow(.64, highest - priority));
    const buffer = ctx.createBuffer(1, 960, 48000);
    const out = buffer.getChannelData(0);
    if (data) data.copyTo(out, {planeIndex:0, format:"f32-planar"});
    const drop = radio && Math.random() < .018;
    for (let i=0; i<960; i++) {
        if (!data) out[i] = .15 * Math.sin((p.time + i/48000) * 825);
        if (radio) out[i] = (drop ? 0 : Math.tanh(out[i] * 1.7)) + .025 * (Math.random() - .5);
    }
    const node = ctx.createBufferSource();
    node.buffer = buffer;
    const gain = ctx.createGain();
    gain.gain.value = volume;
    node.connect(gain);
    let dest = gain;
    if (radio || muffled) {
        const low = ctx.createBiquadFilter();
        low.frequency.value = muffled ? 880 : s[5] ? 3900 : 3100;
        dest = dest.connect(low);
    }
    if (radio) {
        const high = ctx.createBiquadFilter();
        high.type = "highpass";
        high.frequency.value = 320;
        dest = dest.connect(high);
    }
    if (!route) {
        const pan = ctx.createStereoPanner();
        pan.pan.value = (meta[5] - 128) / 128;
        dest = dest.connect(pan);
    }
    dest.connect(ctx.destination);
    if (p.time < ctx.currentTime) p.time = ctx.currentTime + .05;
    if (p.time > ctx.currentTime + .22) return;
    node.start(p.time);
    p.time += .02;
}
function receive(bytes) {
    if (bytes[0] !== 170) {
        const command = JSON.parse(new TextDecoder().decode(bytes));
        if ("Tool" in command) useTool(command.Tool);
        else update(command);
        return;
    }
    if (!live() || bytes.length <= 25) return;
    const key = bytes.slice(6,24).join(".");
    let p = peers.get(key);
    if (!p) {
        if (peers.size >= 32) return;
        p = {id:bytes.slice(6,22).join("."), time:0, stamp:0, pending:new Map(), close() {
            if (p.decoder.state !== "closed") p.decoder.close();
            peers.delete(key);
        }};
        p.decoder = new AudioDecoder({
            output(data) {
                const meta = p.pending.get(data.timestamp);
                p.pending.delete(data.timestamp);
                try {
                    if (meta && data.numberOfFrames === 960 && live()) play(p, data, meta);
                } finally { data.close(); }
            },
            error() { p.close(); }
        });
        p.decoder.configure(format);
        peers.set(key,p);
    }
    p.priority = bytes[1] ? 0 : bytes[4];
    p.last = ctx.currentTime;
    const meta = [...bytes.slice(1,6), bytes[24]];
    if (bytes.length === 26 && !bytes[25]) return play(p,null,meta);
    if (p.pending.size >= 12) return p.close();
    p.pending.set(p.stamp,meta);
    p.decoder.decode(new EncodedAudioChunk({type:"key", timestamp:p.stamp, data:bytes.subarray(25)}));
    p.stamp += 20000;
}
function createEq(node) {
    const eq = [120,250,500,1000,2500,5000].map(frequency => {
        const f = ctx.createBiquadFilter();
        f.type = "peaking";
        f.frequency.value = frequency;
        return f;
    });
    for (let i=1;i<6;i++) eq[i-1].connect(eq[i]);
    eq[5].connect(node,0,1);
    return eq;
}
function applyEq(eq,s) {
    eq.forEach((f,i) => f.gain.setTargetAtTime(Math.max(-6, Math.min(6, s[10+i] + (i === 1 ? -s[7] : i === 4 ? s[7] : 0))), ctx.currentTime, .02));
}
async function connect() {
    if (ctx) return;
    if (!/^[A-F0-9]{64}$/.test(ticket)) return stop("Ссылка недействительна.");
    if (!window.AudioDecoder || !(await AudioDecoder.isConfigSupported(format)).supported)
        return stop("Нужен браузер с WebCodecs Opus. Попробуйте Chrome или Edge.");
    ctx = new AudioContext({sampleRate:48000});
    await ctx.resume();
    await ctx.audioWorklet.addModule("./capture.js");
    if (stopped) return;
    worklet = new AudioWorkletNode(ctx,"voice-capture",{numberOfInputs:2,outputChannelCount:[1],channelCount:1,channelCountMode:"explicit"});
    worklet.port.onmessage = sendFrame;
    worklet.connect(ctx.destination);
    filters = createEq(worklet);
    ws = new WebSocket("wss://" + location.host + location.pathname + "voice");
    ws.binaryType = "arraybuffer";
    ws.onopen = () => {
        ws.send(ticket);
        ticket = "";
        announce();
        heartbeat = setInterval(() => {
            announce();
            tools();
            for (const p of peers.values()) if (ctx.currentTime - p.last > .8) p.close();
            if (!live()) statusText("Ожидание игры · передача остановлена");
        }, 1000);
    };
    ws.onmessage = e => receive(new Uint8Array(e.data));
    ws.onclose = () => stop("Соединение закрыто или ссылка истекла.");
}

async function start(mic) {
    el("mic").disabled = el("listen").disabled = true;
    try {
        await connect();
        if (stopped) return;
        disableMic();
        announce();
        if (!mic) return;
        if (!window.AudioEncoder || !(await AudioEncoder.isConfigSupported(format)).supported)
            throw Error("Opus");
        const deviceId = el("device").value;
        const stream = await navigator.mediaDevices.getUserMedia({audio:{
            deviceId:deviceId ? {exact:deviceId} : undefined,
            channelCount:1, autoGainControl:false, noiseSuppression:control.Settings[3] !== 0, echoCancellation:true
        }});
        if (stopped) {
            stream.getTracks().forEach(t => t.stop());
            return;
        }
        input = stream;
        input.getAudioTracks()[0].onended = () => { disableMic(); announce(); };
        source = ctx.createMediaStreamSource(input);
        source.connect(worklet,0,0);
        source.connect(filters[0]);
        resetEncoder();
        announce();
        el("test").hidden = !window.MediaRecorder;
        const devices = await navigator.mediaDevices.enumerateDevices();
        el("device").replaceChildren(new Option("По умолчанию",""));
        for (const d of devices) if (d.kind === "audioinput")
            el("device").add(new Option(d.label || "Микрофон",d.deviceId));
        el("device").value = deviceId;
        tools();
    } catch {
        if (!ws) return stop("Ошибка аудио. Попробуйте Chrome или Edge.");
        disableMic();
        announce();
        statusText("Микрофон недоступен. Проверьте разрешения браузера.");
        el("mic").textContent = "Повторить подключение микрофона";
    } finally {
        if (!stopped) el("mic").disabled = el("listen").disabled = false;
    }
}
el("mic").onclick = () => start(true);
el("listen").onclick = () => start(false);
el("device").onchange = () => { if (input) start(true); };
el("stop").onclick = () => stop("Отключено.");
window.addEventListener("pagehide", () => stop("Отключено."));
el("record").onclick = () => {
    if (recorder?.state === "recording") return recorder.stop();
    const rec = recorder = new MediaRecorder(input);
    el("record").textContent = "Остановить";
    el("play").disabled = true;
    rec.ondataavailable = async e => {
        el("record").textContent = "Записать до 15 секунд";
        if (stopped || !e.data.size) return;
        sample = await ctx.decodeAudioData(await e.data.arrayBuffer());
        el("play").disabled = false;
        tools();
    };
    rec.start();
    tools();
    setTimeout(() => { if (rec.state === "recording") rec.stop(); },15000);
};
el("play").onclick = () => {
    const player = ctx.createBufferSource();
    player.buffer = sample;
    if (localPlayer) return localPlayer.stop();
    if (!live()) return;
    localPlayer = player;
    tools();
    sampleNode = new AudioWorkletNode(ctx,"voice-capture",{numberOfInputs:2,outputChannelCount:[1],channelCount:1,channelCountMode:"explicit"});
    sampleFilters = createEq(sampleNode);
    applyEq(sampleFilters,control.Settings);
    sampleNode.port.postMessage({...control, Route:253});
    sampleNode.connect(ctx.destination);
    player.connect(sampleNode,0,0);
    player.connect(sampleFilters[0]);
    el("play").textContent = "Остановить";
    player.onended = () => {
        player.disconnect();
        sampleNode.disconnect();
        sampleNode.port.close();
        localPlayer = sampleNode = sampleFilters = null;
        tools();
        el("play").textContent = "Прослушать";
    };
    player.start();
};

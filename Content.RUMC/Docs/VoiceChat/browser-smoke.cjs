const http=require("node:http"),fs=require("node:fs"),path=require("node:path"),os=require("node:os"),cp=require("node:child_process");
const dir=path.resolve("Content.RUMC/BrowserVoice");
const script=`
let n=0, played=0;
const report = result => fetch("/result",{method:"POST",body:result});
onerror = (msg,url,line)=>report(msg+" "+url+":"+line);
onunhandledrejection = e=> report(String(e.reason));
const sendCommand=route=>ws.onmessage({data:new TextEncoder().encode(JSON.stringify({
 Route:route,Stream:1,Gains:{[new Uint8Array(16).join(".")]:.5},Settings:[.8,12,1,0,0,0,0,0,0,-6,6,6,6,6,6,6,0],Channel:""})).buffer});
class Socket {
 static OPEN=1;
 readyState=1;
 bufferedAmount=0;
 constructor(url){if(url!=="wss://"+location.host+"/voice/voice")throw Error(url);setTimeout(()=>this.onopen(),10)}
 send(data){
    if(typeof data==="string"||data.length<=2)return;
    ++n;
    if (control.Route !== 0 || data[0] !== 1 || data.length>402) return report("unexpected frame");
    const response=new Uint8Array(25+data.length-2);
    response[0]=170; response[2]=255;
    response[24]=128; response.set(data.subarray(2),25);
    this.onmessage({data:response.buffer});
 }
 close(){}
}
window.WebSocket=Socket;
navigator.mediaDevices.getUserMedia=async()=>{
 const wave=ctx.createOscillator(), dest=ctx.createMediaStreamDestination();
 wave.connect(dest);wave.start();return dest.stream;
};
const original=play;
play=(...args)=>{original(...args);played++};
(async()=>{
 await start(true);
 await new Promise(r=>setTimeout(r,200));
 if(!input || !ws) return report("setup failed "+el("status").textContent);
 let lastGain;
 const createGain=ctx.createGain.bind(ctx);
 ctx.createGain=()=>lastGain=createGain();
 sendCommand(253);
 await new Promise(r=>setTimeout(r,300));
 if(n)return report("preview escaped");
 sendCommand(0);
 await new Promise(r=>setTimeout(r,650));
 if(n<5 || played<3)return report("audio failed "+n+" / "+played+" "+el("status").textContent);
 if(!lastGain || Math.abs(lastGain.gain.value-.4)>.001) return report("speaker volume failed");
 await new Promise(r=>setTimeout(r,800));
 const froze=n;
 await new Promise(r=>setTimeout(r,300));
 if(n!==froze)return report("watchdog failed");
 sendCommand(255);
 useTool(32);
 await new Promise(r=>setTimeout(r,330));
 if(recorder?.state!=="recording") return report("record control failed");
 useTool(32);
 await new Promise(r=>setTimeout(r,400));
 if(!sample || n!==froze) return report("local recording failed");
 report("PASS volume, EQ, local sample, encoded="+n+" played="+played+" preview and watchdog silent");
})();
`;
const server=http.createServer((req,res)=>{
 if(req.url==="/result"){let body="";req.on("data",x=>body+=x);req.on("end",()=>{res.end();finish(body)});return}
 const asset={"/":"index.html","/voice.js":"voice.js","/capture.js":"capture.js"}[req.url.replace(/^\/voice\//, "/")];
 if(!asset){res.writeHead(404);res.end();return}
 res.setHeader("Content-Type",asset.endsWith("js")?"text/javascript":"text/html; charset=utf-8");
 res.end(fs.readFileSync(path.join(dir,asset),"utf8")+(asset==="index.html"?"<script>"+script+"</script>":""));
});
let edge, finished=false;
function finish(msg){
 if(finished)return;finished=true;
 console.log(msg);edge?.kill();server.close();process.exitCode=msg.startsWith("PASS")?0:1
}
server.listen(0,"127.0.0.1",()=>{
 const profile=fs.mkdtempSync(path.join(os.tmpdir(),"RuCM-audio-test-"));
 edge=cp.spawn(process.env.VOICE_BROWSER || "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe",["--headless","--no-first-run","--disable-background-networking","--autoplay-policy=no-user-gesture-required","--user-data-dir="+profile,"http://127.0.0.1:"+server.address().port+"/voice/#"+"A".repeat(64)],{windowsHide:true,stdio:"ignore"});
 edge.once("exit",()=>fs.rm(profile,{recursive:true,force:true,maxRetries:4},()=>{}));
 setTimeout(()=>finish("timeout"),14000).unref();
});

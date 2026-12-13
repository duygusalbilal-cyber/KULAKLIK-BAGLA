namespace KulaklikBagla.Services
{
    /// <summary>iPhone'da Safari'de açılan dinleme sayfası.</summary>
    public static class BridgePage
    {
        public const string Manifest = """
{"name":"Kulaklık Köprüsü","short_name":"Köprü","display":"standalone","background_color":"#0E1014","theme_color":"#0E1014","start_url":"/"}
""";

        public const string Html = """
<!DOCTYPE html>
<html lang="tr">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<meta name="apple-mobile-web-app-capable" content="yes">
<meta name="apple-mobile-web-app-status-bar-style" content="black-translucent">
<meta name="theme-color" content="#0E1014">
<link rel="manifest" href="/manifest.json">
<title>Kulaklık Köprüsü</title>
<style>
  *{box-sizing:border-box;-webkit-tap-highlight-color:transparent}
  html,body{margin:0;height:100%}
  body{background:radial-gradient(circle at 50% 20%,#1B2A44,#0E1014 60%);color:#F2F4F8;font:16px -apple-system,system-ui,sans-serif;
    display:flex;flex-direction:column;align-items:center;padding:calc(24px + env(safe-area-inset-top)) 20px calc(24px + env(safe-area-inset-bottom));min-height:100dvh}
  h1{font-size:22px;margin:4px 0 2px;font-weight:700}
  .sub{color:#8D96A8;font-size:14px;text-align:center;margin:0 0 26px}
  #play{width:180px;height:180px;border-radius:50%;border:none;font-size:64px;color:#fff;cursor:pointer;
    background:linear-gradient(145deg,#0A84FF,#5AC8FA);box-shadow:0 20px 50px rgba(10,132,255,.35);transition:transform .15s}
  #play:active{transform:scale(.96)}
  #play.on{background:linear-gradient(145deg,#30D158,#20A044);box-shadow:0 20px 50px rgba(48,209,88,.35)}
  #status{margin:22px 0 6px;font-weight:600;font-size:17px;text-align:center}
  #detail{color:#8D96A8;font-size:13px;min-height:18px;text-align:center}
  .meter{width:220px;height:6px;border-radius:3px;background:#232833;margin:16px 0 22px;overflow:hidden}
  .meter i{display:block;height:100%;width:0;background:linear-gradient(90deg,#30D158,#FFD60A,#FF453A);transition:width .08s}
  .card{width:100%;max-width:420px;background:#1B1F27;border:1px solid #2C3240;border-radius:16px;padding:16px;margin-bottom:12px}
  label{display:block;font-size:13px;color:#8D96A8;margin-bottom:8px}
  input[type=range]{width:100%;accent-color:#0A84FF}
  .seg{display:flex;gap:6px}
  .seg button{flex:1;padding:10px 4px;border-radius:10px;border:1px solid #2C3240;background:#232833;color:#F2F4F8;font-size:14px}
  .seg button.on{background:#0A84FF;border-color:#0A84FF}
  #micBtn{width:100%;padding:14px;border-radius:12px;border:none;font-size:16px;font-weight:600;color:#fff;background:#232833;border:1px solid #2C3240}
  #micBtn.on{background:linear-gradient(145deg,#FF453A,#D7281E);border-color:#FF453A}
  #micBtn:disabled{opacity:.45}
  .mmeter{height:6px;border-radius:3px;background:#232833;margin:12px 0 4px;overflow:hidden}
  .mmeter i{display:block;height:100%;width:0;background:#FF453A;transition:width .08s}
  .note{color:#8D96A8;font-size:13px;line-height:1.45;margin:8px 0 0}
  .note a{color:#5AC8FA}
  ul{margin:0;padding-left:18px;color:#B6BECC;font-size:14px;line-height:1.55}
</style>
</head>
<body>
  <h1>🎧 Kulaklık Köprüsü</h1>
  <p class="sub">Bilgisayarın sesi bu iPhone üzerinden AirPods'a gelir</p>

  <button id="play" aria-label="Dinlemeye başla">▶</button>
  <div id="status">Dinlemeye başlamak için dokunun</div>
  <div id="detail"></div>
  <div class="meter"><i id="lvl"></i></div>

  <div class="card">
    <label>🎙 Yayın mikrofonu (AirPods mikrofonu → bilgisayar)</label>
    <button id="micBtn">🎙 Mikrofonu aç</button>
    <div class="mmeter"><i id="micLvl"></i></div>
    <div class="note" id="micNote"></div>
  </div>
  <div class="card">
    <label>Ses düzeyi</label>
    <input id="vol" type="range" min="0" max="1.5" step="0.01" value="1">
  </div>
  <div class="card">
    <label>Gecikme</label>
    <div class="seg" id="lat">
      <button data-v="0.08">Düşük</button>
      <button data-v="0.15" class="on">Normal</button>
      <button data-v="0.30">Kararlı</button>
    </div>
    <label style="margin:10px 0 0">Ses takılırsa "Kararlı"yı seçin. Video izlerken "Düşük" daha iyi eşleşir.</label>
  </div>
  <div class="card">
    <ul>
      <li>AirPods bu iPhone'a bağlı olsun.</li>
      <li>iPhone ile bilgisayar <b>aynı Wi‑Fi</b> ağında olmalı.</li>
      <li>iPhone'un yan tarafındaki <b>sessiz mod</b> anahtarı kapalı olsun.</li>
      <li>Bu sayfa açıkken ekran kilitlenirse ses durur; sayfa ekranı açık tutmaya çalışır.</li>
    </ul>
  </div>

<script>
(function(){
  var ctx=null, gain=null, ws=null, fmt={sr:48000,ch:2}, next=0, target=0.15, on=false, wake=null, retry=null, got=0, lastLvl=0;
  var playBtn=document.getElementById('play'), st=document.getElementById('status'), det=document.getElementById('detail'), lvl=document.getElementById('lvl');
  try{ var saved=localStorage.getItem('kk-lat'); if(saved) target=+saved; }catch(e){}
  document.querySelectorAll('#lat button').forEach(function(b){
    b.classList.toggle('on', +b.dataset.v===target);
    b.onclick=function(){ target=+b.dataset.v; try{localStorage.setItem('kk-lat',target)}catch(e){}
      document.querySelectorAll('#lat button').forEach(function(x){x.classList.toggle('on',x===b)}); next=0; };
  });
  document.getElementById('vol').oninput=function(e){ if(gain) gain.gain.value=+e.target.value; };

  function setStatus(a,b){ st.textContent=a; det.textContent=b||''; }

  function start(){
    if(!ctx){
      var AC=window.AudioContext||window.webkitAudioContext;
      ctx=new AC({latencyHint:'interactive'});
      gain=ctx.createGain(); gain.gain.value=+document.getElementById('vol').value; gain.connect(ctx.destination);
    }
    try{ if(navigator.audioSession) navigator.audioSession.type='playback'; }catch(e){}
    ctx.resume();
    // iOS ses kilidini açmak için kısa sessiz ses
    var b=ctx.createBuffer(1,1,22050), s=ctx.createBufferSource(); s.buffer=b; s.connect(ctx.destination); s.start(0);
    on=true; playBtn.classList.add('on'); playBtn.textContent='⏸';
    keepAwake(); connect();
  }
  function stop(){
    if(micOn) micStop();
    on=false; playBtn.classList.remove('on'); playBtn.textContent='▶';
    if(ws){ try{ws.close()}catch(e){} ws=null; }
    clearTimeout(retry);
    if(ctx) ctx.suspend();
    if(wake){ try{wake.release()}catch(e){} wake=null; }
    setStatus('Durduruldu','');
  }
  playBtn.onclick=function(){ on?stop():start(); };

  function connect(){
    if(!on) return;
    setStatus('Bilgisayara bağlanılıyor…','');
    ws=new WebSocket((location.protocol==='https:'?'wss://':'ws://')+location.host+'/ws'); ws.binaryType='arraybuffer';
    ws.onopen=function(){ next=0; setStatus('🎧 Dinleniyor','Bilgisayarın sesi bu cihaza geliyor'); if(micOn) sendMicHeader(); };
    ws.onmessage=function(e){
      if(typeof e.data==='string'){ try{fmt=JSON.parse(e.data)}catch(x){} return; }
      play(e.data);
    };
    ws.onclose=function(){ if(!on) return; setStatus('Bağlantı koptu','Yeniden bağlanılıyor…'); retry=setTimeout(connect,1500); };
    ws.onerror=function(){ try{ws.close()}catch(e){} };
  }

  function play(buf){
    if(!ctx||ctx.state!=='running'){ if(ctx) ctx.resume(); }
    var i16=new Int16Array(buf), frames=i16.length>>1; if(!frames) return;
    var ab=ctx.createBuffer(2,frames,fmt.sr), L=ab.getChannelData(0), R=ab.getChannelData(1), peak=0;
    for(var i=0,j=0;i<frames;i++,j+=2){ var l=i16[j]/32768, r=i16[j+1]/32768; L[i]=l; R[i]=r; var a=l<0?-l:l; if(a>peak) peak=a; }
    var src=ctx.createBufferSource(); src.buffer=ab; src.connect(gain);
    var now=ctx.currentTime;
    // Tampon boşaldıysa veya fazla birikmişse (gecikme arttıysa) yeniden hizala
    if(next<now+0.01 || next>now+target+0.25) next=now+target;
    src.start(next); next+=ab.duration;
    var t=performance.now(); if(t-lastLvl>60){ lvl.style.width=Math.min(100,peak*140)+'%'; lastLvl=t; }
  }

  // ================= Mikrofon =================
  var micBtn=document.getElementById('micBtn'), micNote=document.getElementById('micNote'), micLvl=document.getElementById('micLvl');
  var micOn=false, micStream=null, micSrc=null, micProc=null, micMute=null, lastMicLvl=0;
  var secure=window.isSecureContext && navigator.mediaDevices && navigator.mediaDevices.getUserMedia;
  if(!secure){
    micBtn.disabled=true;
    micNote.innerHTML='Mikrofon için bilgisayardaki uygulamada <b>“Mikrofonu da kullan (yayın modu)”</b> kutusunu işaretleyip <b>yeni QR kodu</b> okutun (adres <b>https://</b> ile başlar).';
  } else {
    micNote.innerHTML='Mikrofonu açınca AirPods mikrofonundaki sesiniz bilgisayara gider. Bilgisayarda TikTok LIVE Studio’da mikrofon olarak <b>CABLE Output</b> seçin.<br>Mikrofon açıkken AirPods’taki ses biraz telefon görüşmesi gibi olur; bu iPhone’un kuralıdır.<br>Mikrofon izni çıkmazsa: <a href="/sertifika.cer">sertifikayı yükleyin</a> → Ayarlar → Profil İndirildi → Yükle → Genel → Hakkında → Sertifika Güven Ayarları → aç.';
  }
  function sendMicHeader(){ if(ws&&ws.readyState===1&&ctx) ws.send(JSON.stringify({mic:1,sr:Math.round(ctx.sampleRate)})); }
  function micStart(){
    if(!on) start();
    try{ if(navigator.audioSession) navigator.audioSession.type='play-and-record'; }catch(e){}
    micBtn.disabled=true; micBtn.textContent='İzin bekleniyor…';
    navigator.mediaDevices.getUserMedia({audio:{echoCancellation:true,noiseSuppression:true,autoGainControl:true,channelCount:1}}).then(function(stream){
      micStream=stream; ctx.resume();
      micSrc=ctx.createMediaStreamSource(stream);
      micProc=ctx.createScriptProcessor(1024,1,1);
      micMute=ctx.createGain(); micMute.gain.value=0;
      micProc.onaudioprocess=function(ev){
        if(!micOn||!ws||ws.readyState!==1) return;
        var f=ev.inputBuffer.getChannelData(0), o=new Int16Array(f.length), peak=0;
        for(var i=0;i<f.length;i++){ var v=f[i]; if(v>1)v=1; else if(v<-1)v=-1; o[i]=v*32767; var a=v<0?-v:v; if(a>peak)peak=a; }
        if(ws.bufferedAmount<200000) ws.send(o.buffer);
        var t=performance.now(); if(t-lastMicLvl>60){ micLvl.style.width=Math.min(100,peak*160)+'%'; lastMicLvl=t; }
      };
      micSrc.connect(micProc); micProc.connect(micMute); micMute.connect(ctx.destination);
      micOn=true; sendMicHeader();
      micBtn.disabled=false; micBtn.classList.add('on'); micBtn.textContent='🔴 Mikrofon açık — kapatmak için dokun';
      var tr=stream.getAudioTracks()[0]; if(tr) det.textContent='Mikrofon: '+(tr.label||'AirPods');
    }).catch(function(err){
      micBtn.disabled=false; micBtn.textContent='🎙 Mikrofonu aç';
      try{ if(navigator.audioSession) navigator.audioSession.type='playback'; }catch(e){}
      micNote.innerHTML='⚠ Mikrofon açılamadı ('+(err&&err.name||'hata')+'). Ayarlar → Safari → Mikrofon → “İzin Ver” yapın ve sayfayı yenileyin. Olmazsa <a href="/sertifika.cer">sertifikayı yükleyin</a> → Ayarlar → Profil İndirildi → Yükle → Genel → Hakkında → Sertifika Güven Ayarları → aç.';
    });
  }
  function micStop(){
    micOn=false;
    if(ws&&ws.readyState===1) ws.send(JSON.stringify({mic:0}));
    try{ micSrc&&micSrc.disconnect(); micProc&&micProc.disconnect(); micMute&&micMute.disconnect(); }catch(e){}
    if(micStream) micStream.getTracks().forEach(function(t){t.stop()});
    micStream=micSrc=micProc=micMute=null;
    try{ if(navigator.audioSession) navigator.audioSession.type='playback'; }catch(e){}
    micBtn.classList.remove('on'); micBtn.textContent='🎙 Mikrofonu aç'; micLvl.style.width='0';
  }
  micBtn.onclick=function(){ micOn?micStop():micStart(); };

  function keepAwake(){
    try{ if('wakeLock' in navigator) navigator.wakeLock.request('screen').then(function(w){wake=w}).catch(function(){}); }catch(e){}
  }
  document.addEventListener('visibilitychange',function(){
    if(document.visibilityState==='visible' && on){ keepAwake(); if(ctx) ctx.resume(); if(!ws||ws.readyState>1) connect(); }
  });
})();
</script>
</body>
</html>
""";
    }
}

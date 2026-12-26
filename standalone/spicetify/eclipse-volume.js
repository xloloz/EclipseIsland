// Installed with a per-user token by Install-SpicetifyBridge.ps1.
(async function () {
  while (!globalThis.Spicetify?.Player?.getVolume) await new Promise(r=>setTimeout(r,500));
  const token="__ECLIPSE_TOKEN__";
  let last=0;
  async function poll(){
    try {
      const response=await fetch("http://127.0.0.1:47831/volume",{method:"POST",headers:{"Content-Type":"text/plain"},body:JSON.stringify({token,volume:Spicetify.Player.getVolume()})});
      if(response.ok){const cmd=await response.json();if(cmd.id>last){last=cmd.id;if(Number.isFinite(cmd.volume))Spicetify.Player.setVolume(Math.max(0,Math.min(1,cmd.volume)));}}
    } catch {}
    setTimeout(poll,250);
  }
  poll();
})();
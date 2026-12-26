// Installed with a per-user token by Install-SpicetifyBridge.ps1.
(async function () {
  while (!globalThis.Spicetify?.Player?.getVolume) await new Promise(r=>setTimeout(r,500));
  const token="__ECLIPSE_TOKEN__";
  let last=0; const P=Spicetify.Player;
  function track(){const item=P.data?.item||{};const m=item.metadata||item;let art=m.image_xlarge_url||m.image_url||item.album?.images?.[0]?.url||'';if(art.startsWith('spotify:image:'))art='https://i.scdn.co/image/'+art.split(':').pop();return {title:m.title||item.name||'Spotify',artist:m.artist_name||item.artists?.map(a=>a.name).join(', ')||'',art,position:P.getProgress()||0,duration:P.getDuration()||0,playing:P.isPlaying()};}
  async function poll(){
    try {
      const response=await fetch("http://127.0.0.1:47831/volume",{method:"POST",headers:{"Content-Type":"text/plain"},body:JSON.stringify({token,volume:P.getVolume(),track:track()})});
      if(response.ok){const cmd=await response.json();if(cmd.id>last){last=cmd.id;switch(cmd.command){case 'next':P.next();break;case 'previous':if(typeof P.back==='function')P.back();else P.previous();break;case 'toggle':if(typeof P.togglePlay==='function')P.togglePlay();else if(P.isPlaying())P.pause();else P.play();break;case 'seek':await P.seek(Math.round(Math.max(0,Math.min(P.getDuration(),cmd.seek))));break;case 'volume':case undefined:if(Number.isFinite(cmd.volume))P.setVolume(Math.max(0,Math.min(1,cmd.volume)));break;}}}
    } catch {}
    setTimeout(poll,80);
  }
  poll();
})();
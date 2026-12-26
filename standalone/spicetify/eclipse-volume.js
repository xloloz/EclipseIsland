// Installed with a per-user token by Install-SpicetifyBridge.ps1.
(async function () {
  while (!globalThis.Spicetify?.Player?.getVolume) await new Promise(r=>setTimeout(r,500));
  const token="__ECLIPSE_TOKEN__";
  let last=0; const P=Spicetify.Player;
  let pending=null, pendingVolume=null;
  function volume(){const actual=P.getVolume();if(!pendingVolume)return actual;if(Math.abs(actual-pendingVolume.value)<.005||performance.now()-pendingVolume.at>2500){pendingVolume=null;return actual;}return pendingVolume.value;}
  function position(){const actual=P.getProgress()||0;if(!pending)return actual;const elapsed=performance.now()-pending.at;const expected=pending.position+(P.isPlaying()?elapsed:0);if(Math.abs(actual-expected)<900||elapsed>5000){pending=null;return actual;}return Math.min(P.getDuration()||expected,expected);}
  function track(){const item=P.data?.item||{};const m=item.metadata||item;let art=m.image_xlarge_url||m.image_url||item.album?.images?.[0]?.url||'';if(art.startsWith('spotify:image:'))art='https://i.scdn.co/image/'+art.split(':').pop();return {title:m.title||item.name||'Spotify',artist:m.artist_name||item.artists?.map(a=>a.name).join(', ')||'',art,position:position(),duration:P.getDuration()||0,playing:P.isPlaying()};}
  async function poll(){
    try {
      const response=await fetch("http://127.0.0.1:47831/volume",{method:"POST",headers:{"Content-Type":"text/plain"},body:JSON.stringify({token,volume:volume(),track:track()})});
      if(response.ok){const cmd=await response.json();if(cmd.id>last){last=cmd.id;switch(cmd.command){case 'next':pending=null;P.next();break;case 'previous':pending=null;if(typeof P.back==='function')P.back();else P.previous();break;case 'toggle':if(typeof P.togglePlay==='function')P.togglePlay();else if(P.isPlaying())P.pause();else P.play();break;case 'seek':{const destination=Math.round(Math.max(0,Math.min(P.getDuration(),cmd.seek)));pending={position:destination,at:performance.now()};try{Promise.resolve(P.seek(destination)).catch(()=>{pending=null;});}catch(e){pending=null;throw e;}break;}case 'volume':case undefined:if(Number.isFinite(cmd.volume)){const value=Math.max(0,Math.min(1,cmd.volume));pendingVolume={value,at:performance.now()};try{Promise.resolve(P.setVolume(value)).catch(()=>{pendingVolume=null;});}catch(e){pendingVolume=null;throw e;}}break;}}}
    } catch {}
    setTimeout(poll,35);
  }
  poll();
})();
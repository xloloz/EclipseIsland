// Installed with a per-user token by Install-SpicetifyBridge.ps1.
(async function () {
  while (!globalThis.Spicetify?.Player?.getVolume) await new Promise(r=>setTimeout(r,500));
  const token="__ECLIPSE_TOKEN__";
  let last=0; const P=Spicetify.Player;
  let pending=null, queuedVolume=null, writingVolume=false;
  async function writeVolume(value){
    queuedVolume=value;
    if(writingVolume)return;
    writingVolume=true;
    try{
      while(queuedVolume!==null){
        const next=queuedVolume;queuedVolume=null;
        try{await Promise.resolve(P.setVolume(next));}catch{}
      }
    }finally{writingVolume=false;}
  }
  function volume(){return P.getVolume();}
  function position(){const actual=P.getProgress()||0;if(!pending)return actual;const elapsed=performance.now()-pending.at;const expected=pending.position+(P.isPlaying()?elapsed:0);if(Math.abs(actual-expected)<900||elapsed>5000){pending=null;return actual;}return Math.min(P.getDuration()||expected,expected);}
  let metadata={title:"Spotify",artist:"",art:""};
  function refreshMetadata(){
    try{
      const media=navigator.mediaSession?.metadata;
      if(media?.title){let art=media.artwork?.slice().reverse().find(a=>a.src)?.src||"";if(art.startsWith("spotify:image:"))art="https://i.scdn.co/image/"+art.split(":").pop();metadata={title:media.title,artist:media.artist||"",art};return;}
      const state=P.data||{};const item=state.item||state.track||state.contextTrack||{};const m=item.metadata||{};
      const current=Spicetify.Platform?.PlayerAPI?._state?.item||{};
      const title=m.title||item.name||item.title||current.name||current.metadata?.title||"";
      const artist=m.artist_name||m.artist_name_1||item.artists?.map(a=>a.name).filter(Boolean).join(", ")||current.artists?.map(a=>a.name).filter(Boolean).join(", ")||current.metadata?.artist_name||"";
      let art=m.image_xlarge_url||m.image_large_url||m.image_url||item.album?.images?.[0]?.url||current.metadata?.image_url||current.album?.images?.[0]?.url||"";
      if(typeof art!=="string")art="";
      if(art.startsWith("spotify:image:"))art="https://i.scdn.co/image/"+art.split(":").pop();
      if(!title){
        const link=document.querySelector('[data-testid="now-playing-widget"] [data-testid="context-item-link"], [data-testid="now-playing-widget"] a[href*="/track/"], [data-testid="now-playing-widget"] a[href*="/episode/"]');
        const artistNode=document.querySelector('[data-testid="now-playing-widget"] [data-testid="context-item-info-artist"], [data-testid="now-playing-widget"] a[href*="/artist/"]');
        const img=document.querySelector('[data-testid="now-playing-widget"] img');
        metadata={title:link?.textContent?.trim()||"Spotify",artist:artistNode?.textContent?.trim()||"",art:art||img?.currentSrc||""};
      }else metadata={title,artist,art};
    }catch{}
  }
  refreshMetadata();setInterval(refreshMetadata,750);
  P.addEventListener?.("songchange",refreshMetadata);
  function track(){return {...metadata,position:position(),duration:P.getDuration()||0,playing:P.isPlaying()};}
  async function poll(){
    let delay=500;
    try {
      const response=await fetch("http://127.0.0.1:47831/volume",{method:"POST",headers:{"Content-Type":"text/plain"},body:JSON.stringify({token,volume:volume(),track:track(),wait:true,last})});
      if(response.ok){const cmd=await response.json();delay=cmd.fastPoll===true?0:35;if(cmd.id>last){last=cmd.id;switch(cmd.command){case 'next':pending=null;P.next();break;case 'previous':pending=null;if(typeof P.back==='function')P.back();else P.previous();break;case 'toggle':if(typeof P.togglePlay==='function')P.togglePlay();else if(P.isPlaying())P.pause();else P.play();break;case 'seek':{const destination=Math.round(Math.max(0,Math.min(P.getDuration(),cmd.seek)));pending={position:destination,at:performance.now()};try{Promise.resolve(P.seek(destination)).catch(()=>{pending=null;});}catch(e){pending=null;throw e;}break;}case 'volume':case undefined:if(Number.isFinite(cmd.volume)){const value=Math.max(0,Math.min(1,cmd.volume));void writeVolume(value);}break;}}}
    } catch {}
    if(delay===0)void poll();else setTimeout(poll,delay);
  }
  poll();
})();
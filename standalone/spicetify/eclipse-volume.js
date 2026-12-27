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
  const clean=v=>typeof v==="string"?v.trim():"";
  const first=(...values)=>values.map(clean).find(Boolean)||"";
  function actualTitle(title,artist){return !!title&&(title.toLowerCase()!=="spotify"||!!artist);}
  function cover(value){
    let art=clean(value);
    if(art.startsWith("spotify:image:"))art="https://i.scdn.co/image/"+art.split(":").pop();
    try{const uri=new URL(art);return uri.protocol==="https:"&&["i.scdn.co","image-cdn-ak.spotifycdn.com","image-cdn-fa.spotifycdn.com"].includes(uri.hostname)?uri.href:"";}catch{return "";}
  }
  function playerItem(item){
    if(!item||typeof item!=="object")return null;
    const m=item.metadata||{};
    let artists=Array.isArray(item.artists)?item.artists.map(a=>clean(a?.name)).filter(Boolean).join(", "):"";
    const title=first(m.title,item.name,item.title);
    const artist=first(m.artist_name,m.artist_name_1,artists,item.artist?.name,item.artist);
    const art=cover(first(m.image_xlarge_url,m.image_large_url,m.image_url,item.album?.images?.[0]?.url,item.images?.[0]?.url,item.image?.url,item.image));
    return actualTitle(title,artist)?{title,artist,art}:null;
  }
  function refreshMetadata(){
    try{
      const state=P.data||{};
      const current=Spicetify.Platform?.PlayerAPI?._state||{};
      const candidates=[state.item,state.track,state.contextTrack,current.item,current.track].map(playerItem).filter(Boolean);
      const media=navigator.mediaSession?.metadata;
      const mt=clean(media?.title),ma=clean(media?.artist);
      const mediaArt=Array.from(media?.artwork||[]).reverse().map(a=>cover(a?.src)).find(Boolean)||"";
      if(actualTitle(mt,ma))candidates.push({title:mt,artist:ma,art:mediaArt});
      const widget=document.querySelector('[data-testid="now-playing-widget"]');
      if(widget){
        const link=widget.querySelector('[data-testid="context-item-link"], a[href*="/track/"], a[href*="/episode/"]');
        const artistNode=widget.querySelector('[data-testid="context-item-info-artist"], a[href*="/artist/"]');
        const img=widget.querySelector('img');
        const title=clean(link?.textContent),artist=clean(artistNode?.textContent);
        if(actualTitle(title,artist))candidates.push({title,artist,art:cover(img?.currentSrc||img?.src)});
      }
      const selected=candidates[0];
      if(!selected){metadata={title:"Spotify",artist:"",art:""};return;}
      // Enrich only a matching song; never carry forward a previous song's art.
      for(const item of candidates.slice(1)){
        if(item.title.toLowerCase()===selected.title.toLowerCase()&&(!selected.artist||!item.artist||item.artist.toLowerCase()===selected.artist.toLowerCase())){
          selected.artist ||= item.artist;selected.art ||= item.art;
        }
      }
      metadata=selected;
    }catch{metadata={title:"Spotify",artist:"",art:""};}
  }
  refreshMetadata();setInterval(refreshMetadata,750);
  P.addEventListener?.("songchange",()=>{refreshMetadata();setTimeout(refreshMetadata,150);});
  function track(){return {...metadata,position:position(),duration:P.getDuration()||0,playing:P.isPlaying()};}
  async function poll(){
    let delay=500;
    const abort=new AbortController();
    const timeout=setTimeout(()=>abort.abort(),3000);
    try {
      const response=await fetch("http://127.0.0.1:47831/volume",{method:"POST",headers:{"Content-Type":"text/plain"},body:JSON.stringify({token,volume:volume(),track:track(),wait:true,last}),signal:abort.signal});
      if(response.ok){const cmd=await response.json();delay=cmd.fastPoll===true?0:35;if(cmd.id>last){last=cmd.id;switch(cmd.command){case 'next':pending=null;P.next();break;case 'previous':pending=null;if(typeof P.back==='function')P.back();else P.previous();break;case 'toggle':if(typeof P.togglePlay==='function')P.togglePlay();else if(P.isPlaying())P.pause();else P.play();break;case 'seek':{const destination=Math.round(Math.max(0,Math.min(P.getDuration(),cmd.seek)));pending={position:destination,at:performance.now()};try{Promise.resolve(P.seek(destination)).catch(()=>{pending=null;});}catch(e){pending=null;throw e;}break;}case 'volume':case undefined:if(Number.isFinite(cmd.volume)){const value=Math.max(0,Math.min(1,cmd.volume));void writeVolume(value);}break;}}}
    } catch {} finally {clearTimeout(timeout);}
    if(delay===0)void poll();else setTimeout(poll,delay);
  }
  poll();
})();
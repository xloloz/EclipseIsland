const fs=require('fs'),vm=require('vm'),assert=require('assert/strict');
const js=fs.readFileSync('standalone/spicetify/eclipse-volume.js','utf8');
(async()=>{
 let polls=0, writes=[], observed=[], done;
 const finished=new Promise(resolve=>done=resolve);
 const timers=new Map();let nextId=0;
 const context={
  URL,AbortController,performance,
  navigator:{mediaSession:{metadata:null}},document:{querySelector:()=>null},
  Spicetify:{Player:{getVolume:()=>.42,getProgress:()=>10,getDuration:()=>100,isPlaying:()=>false,setVolume:v=>{writes.push(v);done();}}},
  setInterval:()=>0,
  setTimeout:(fn,delay)=>{const id=++nextId;timers.set(id,setTimeout(()=>{timers.delete(id);fn();},delay===3000?5:0));return id;},
  clearTimeout:id=>{clearTimeout(timers.get(id));timers.delete(id);},
  fetch:async(_url,opts)=>{
   const report=JSON.parse(opts.body);observed.push(report.volume);polls++;
   if(polls===1)return new Promise((_,reject)=>opts.signal.addEventListener('abort',()=>reject(new Error('timeout')),{once:true}));
   if(polls===2)return {ok:true,json:async()=>({id:0,command:'',volume:0,fastPoll:true})};
   if(polls===3)return {ok:true,json:async()=>({id:123,command:'volume',volume:.65,fastPoll:false})};
   return new Promise(()=>{});
  }
 };
 const watchdog=setTimeout(()=>{console.error('Bridge retry test timed out');process.exit(1);},2000);
 vm.runInNewContext(js,context);
 await finished;
 clearTimeout(watchdog);
 for(const timer of timers.values())clearTimeout(timer);
 assert.equal(polls,3);assert.deepEqual(observed,[.42,.42,.42]);assert.deepEqual(writes,[.65]);
 console.log('Bridge recovery fixtures passed: timed-out poll retries, reconnect reports actual volume, no stale write, valid command applies.');
})().catch(error=>{console.error(error);process.exit(1);});

// Keep the existing Cloudflare Access application and rate limit on this Worker.
// GITHUB_TOKEN must remain a Worker secret. REPORT_REPO must be a private xloloz repo.
// Never embed credentials in the desktop client or this source file.
const CHECKS = new Set(["NotChecked","Available","NoReading","NeedsPermission","NeedsDriver","Paused","Waiting"]);
const MODES = ["Desktop","DesktopReduced","Gaming","GamingReduced"];
const BETA_KEYS = ["kind","schemaVersion","reportId","version","windowsBuild","cpuVendor","logicalProcessors",
 "gpuVendors","ramGb","installation","audio","rendererTier","driver","gpuCounters","cpuTemperature",
 "gpuTemperature","presentFps","startupSeconds","modes"];
const HEALTH_KEYS = ["moduleFailures","moduleRecoveries","stalledReads","sustainedLoadEvents","sensorLossEvents","uiDelayEvents"];
const MODE_KEYS = ["mode","samples","seconds","avgCpu","peakCpu","avgRamMb","peakRamMb"];
function exactKeys(obj, keys) {
 return obj && typeof obj==="object" && !Array.isArray(obj) &&
  Object.keys(obj).length===keys.length && keys.every(k=>Object.hasOwn(obj,k));
}
function number(v,min,max){return typeof v==="number"&&Number.isFinite(v)&&v>=min&&v<=max;}
function int(v,min,max){return Number.isSafeInteger(v)&&number(v,min,max);}
function optional(v,min,max){return v===null||number(v,min,max);}
function version(v){return typeof v==="string"&&/^\d{1,10}(\.\d{1,10}){1,3}$/.test(v);}
function validId(v){return typeof v==="string"&&/^[A-F0-9]{64}$/.test(v);}
function validBeta(d){
 if(!d||!exactKeys(d,d.schemaVersion===2?[...BETA_KEYS,"health"]:BETA_KEYS)||d.kind!=="beta-performance"||![1,2].includes(d.schemaVersion)||
    (d.schemaVersion===2&&(!exactKeys(d.health,HEALTH_KEYS)||!HEALTH_KEYS.every(k=>int(d.health[k],0,100000))))||
    !validId(d.reportId)||!version(d.version)||!version(d.windowsBuild)||
    !["Unknown","AMD","Intel","NVIDIA","Qualcomm","Other"].includes(d.cpuVendor)||
    !int(d.logicalProcessors,0,65536)||!int(d.gpuVendors,-1,31)||
    !optional(d.ramGb,0,1048576)||!int(d.rendererTier,-1,2)||!optional(d.startupSeconds,0,31536000)||
    !["installation","audio","driver","gpuCounters","cpuTemperature","gpuTemperature","presentFps"].every(k=>CHECKS.has(d[k]))||
    !Array.isArray(d.modes)||d.modes.length!==4)return false;
 for(let i=0;i<MODES.length;i++){
   const m=d.modes[i];
   if(!exactKeys(m,MODE_KEYS)||m.mode!==MODES[i]||!int(m.samples,0,2147483647)||!number(m.seconds,0,315360000))return false;
   if(m.samples===0){if(m.seconds!==0||!["avgCpu","peakCpu","avgRamMb","peakRamMb"].every(k=>m[k]===null))return false;}
   else if(m.seconds<=0||!number(m.avgCpu,0,100)||!number(m.peakCpu,m.avgCpu,100)||
      !number(m.avgRamMb,0,1073741824)||!number(m.peakRamMb,m.avgRamMb,1073741824))return false;
 }
 const enough=m=>m.samples>=3&&m.seconds>=30;
 return ((enough(d.modes[0])||enough(d.modes[1]))&&(enough(d.modes[2])||enough(d.modes[3])))||
    d.modes.some(m=>enough(m)&&m.seconds>=120);
}
function betaBody(d){
 const labels={NotChecked:"Not checked",Available:"Observed",NoReading:"No reading / review",
  NeedsPermission:"Permission needed",NeedsDriver:"Optional driver needed",Paused:"Paused",Waiting:"Waiting"};
 const gpu=d.gpuVendors<0?"Not scanned":d.gpuVendors===0?"Unknown":
  ["AMD","Intel","NVIDIA","Qualcomm","Other"].filter((_,i)=>(d.gpuVendors&(1<<i))!==0).join(" + ");
 const fmt=(v,places=1)=>v===null?"Unknown":v.toFixed(places);
 return [
  "## Compatibility", "Version: "+d.version, "Windows build: "+d.windowsBuild,
  "CPU vendor: "+d.cpuVendor+" · Logical processors: "+(d.logicalProcessors||"Unknown"),
  "GPU vendor(s): "+gpu,"System RAM: "+fmt(d.ramGb)+" GB",
  "Update folder: "+labels[d.installation],"Audio output: "+labels[d.audio],
  "Graphics tier: "+(d.rendererTier<0?"Not checked":d.rendererTier),"CPU driver: "+labels[d.driver],
  "GPU counters: "+labels[d.gpuCounters],"CPU temperature: "+labels[d.cpuTemperature],
  "GPU temperature: "+labels[d.gpuTemperature],"DirectX presented FPS: "+labels[d.presentFps],
  "UI startup after license verification: "+fmt(d.startupSeconds,2)+" s",
  "", "## Eclipse process performance",
  "| Profile | CPU avg / peak | RAM avg / peak | Sample coverage |","|---|---:|---:|---|",
  ...d.modes.map((m,i)=>"| "+["Desktop","Desktop · reduced","Gaming · normal","Gaming · reduced"][i]+
   (m.samples===0?" | — | — | Waiting for samples |":" | "+fmt(m.avgCpu,2)+"% / "+fmt(m.peakCpu,2)+
    "% | "+fmt(m.avgRamMb,0)+" / "+fmt(m.peakRamMb,0)+" MB | "+fmt(m.seconds,0)+"s / "+m.samples+
    " intervals"+(m.samples>=3&&m.seconds>=30?"":" (limited sample)")+" |")),
  ...(d.schemaVersion===2?["","## Optional anonymous health counts",
   "Module read failures: "+d.health.moduleFailures,"Module recoveries: "+d.health.moduleRecoveries,
   "Stalled reads detected: "+d.health.stalledReads,"Sustained app load events: "+d.health.sustainedLoadEvents,
   "Sensor reading losses: "+d.health.sensorLossEvents,"UI dispatch delays (after recovery): "+d.health.uiDelayEvents]:[]),
  "", "Observed session intervals, not stress tests or guaranteed performance. Game and sensor-helper usage are excluded.",
  "This report contains only the allowlisted summary fields; raw inventory, device/account names and tokens are not included."
 ].join("\n");
}
function acknowledge(id,status){return new Response(JSON.stringify({accepted:true,reportId:id}),{
 status,headers:{"Content-Type":"application/json","Cache-Control":"no-store"}
});}
const ingest = {
 async fetch(request,env){
  if(request.method!=="POST"||new URL(request.url).pathname!=="/report")return new Response("Not found",{status:404});
  if(!env.GITHUB_TOKEN||typeof env.REPORT_REPO!=="string"||!/^xloloz\/[A-Za-z0-9_.-]+$/.test(env.REPORT_REPO))return new Response("Not configured",{status:503});
  if(!request.headers.get("content-type")?.startsWith("application/json"))return new Response("JSON required",{status:415});
  const reader=request.body?.getReader();if(!reader)return new Response("Missing body",{status:400});
  let size=0;const chunks=[];
  try{
   while(true){const {done,value}=await reader.read();if(done)break;size+=value.length;
    if(size>20000){await reader.cancel();return new Response("Too large",{status:413});}chunks.push(value);}
  }catch{return new Response("Invalid body",{status:400});}
  let data;try{data=JSON.parse(await new Response(new Blob(chunks)).text());}catch{return new Response("Invalid JSON",{status:400});}
  if(!data||!validId(data.reportId)||!version(data.version))return new Response("Invalid report",{status:400});
  const isBeta=data.kind==="beta-performance";
  let title,body;
  if(isBeta){
   if(!validBeta(data))return new Response("Invalid performance report",{status:400});
   title="Eclipse beta performance "+data.reportId;body=betaBody(data);
  }else{
   // Legacy 6.1.8.35 and earlier: preserve the existing crash envelope and response strings.
   if(data.kind!==undefined||typeof data.crashes!=="string"||data.crashes.length>12000)return new Response("Invalid report",{status:400});
   const lines=data.crashes.trim().split(/\r?\n/);
   if(!lines.length||lines.length>200||lines.some(l=>!/^\d{4}-\d\d-\d\dT[0-9:.]+Z [A-Za-z0-9_`]+(?: \| Eclipse \d+(?:\.\d+){1,3})?$/.test(l)))return new Response("Invalid crash records",{status:400});
   title="Eclipse crash report "+data.reportId;
   body="Version: "+data.version+"\n\nCrash records (UTC):\n\n"+lines.map(l=>"    "+l).join("\n");
  }
  const base="https://api.github.com/repos/"+env.REPORT_REPO;
  const headers={Authorization:"Bearer "+env.GITHUB_TOKEN,Accept:"application/vnd.github+json","User-Agent":"Eclipse-Diagnostics","X-GitHub-Api-Version":"2022-11-28","Content-Type":"application/json"};
  try{
   const repo=await fetch(base,{headers});
   if(!repo.ok||!(await repo.json()).private)return new Response("Private repository required",{status:503});
   const existing=await fetch("https://api.github.com/search/issues?q="+encodeURIComponent("repo:"+env.REPORT_REPO+" is:issue in:title "+data.reportId),{headers});
   if(!existing.ok)return new Response("Retry later",{status:503});
   const found=await existing.json();
   if(Array.isArray(found.items)&&found.items.some(issue=>issue.title===title))
    return isBeta?acknowledge(data.reportId,200):new Response("Already received",{status:200});
   // GitHub search is eventually consistent; this is best-effort retry deduplication.
   const result=await fetch(base+"/issues",{method:"POST",headers,body:JSON.stringify({title,body})});
   if(!result.ok)return new Response("Retry later",{status:503});
   return isBeta?acknowledge(data.reportId,201):new Response("Accepted",{status:201});
  }catch{return new Response("Retry later",{status:503});}
 }
};

// Internal report requests require the private service host and a signed owner Access assertion.
const dec=s=>Uint8Array.from(atob(s.replace(/-/g,'+').replace(/_/g,'/')),c=>c.charCodeAt(0));
async function authorized(r,e){try{
 const t=r.headers.get('Cf-Access-Jwt-Assertion'); if(!t||!e.ACCESS_AUD||!e.ACCESS_TEAM_DOMAIN||!e.OWNER_EMAIL)return false;
 const a=t.split('.');if(a.length!==3)return false;
 const [h,p]=a.slice(0,2).map(x=>JSON.parse(new TextDecoder().decode(dec(x))));
 const iss='https://'+e.ACCESS_TEAM_DOMAIN.replace(/^https:\/\//,'').replace(/\/+$/,''); const now=Date.now()/1000;
 if(h.alg!=='RS256'||p.iss!==iss||!Array.isArray(p.aud)||!p.aud.includes(e.ACCESS_AUD)||typeof p.exp!=='number'||p.exp<=now||(p.nbf&&p.nbf>now)||typeof p.email!=='string'||p.email.toLowerCase()!==e.OWNER_EMAIL.toLowerCase())return false;
 const res=await fetch(iss+'/cdn-cgi/access/certs');if(!res.ok)return false;
 const jwk=(await res.json()).keys.find(k=>k.kid===h.kid);if(!jwk)return false;
 const key=await crypto.subtle.importKey('jwk',jwk,{name:'RSASSA-PKCS1-v1_5',hash:'SHA-256'},false,['verify']);
 return await crypto.subtle.verify('RSASSA-PKCS1-v1_5',key,dec(a[2]),new TextEncoder().encode(a[0]+'.'+a[1]));
}catch{return false;}}
async function authorizeOwnerReport(env,assertion){
 let config;try{config=JSON.parse(env.OWNER_REPORT_ACCESS);}catch{throw Error("Owner report access not configured");}
 if(typeof assertion!=="string"||!assertion||assertion.length>16384||!await authorized({headers:new Headers({"Cf-Access-Jwt-Assertion":assertion})},config))throw Error("Owner report access denied");
}
const OWNER_REPO = "xloloz/EclipseDiagnostics";
const ownerReportKind = x => x && !x.pull_request && typeof x.title==="string" ?
 /^Eclipse beta performance [A-F0-9]{64}$/.test(x.title)?"Performance":/^Eclipse crash report [A-F0-9]{64}$/.test(x.title)?"Crash":null : null;
function ownerReportSummary(x){
 return {number:x.number,kind:ownerReportKind(x),version:String(x.body||"").match(/(?:^|\n)\s*(?:[-*]\s+)?(?:\*\*)?Version(?:\*\*)?\s*:\s*\x60?([^\r\n\x60*]+)/i)?.[1]?.trim().slice(0,60)||"—",createdAt:x.created_at,state:x.state};
}
async function ownerGitHub(env,suffix){
 const response=await fetch("https://api.github.com/repos/"+OWNER_REPO+suffix,{
  headers:{Authorization:"Bearer "+env.GITHUB_TOKEN,Accept:"application/vnd.github+json","User-Agent":"Eclipse-Owner-Reports","X-GitHub-Api-Version":"2022-11-28"},
  redirect:"error"
 });
 if(!response.ok)throw Error("Private reports unavailable");
 return {data:await response.json(),hasMore:/rel="next"/.test(response.headers.get("Link")||"")};
}
async function checkOwnerRepo(env){
 if(!env.GITHUB_TOKEN||env.REPORT_REPO!==OWNER_REPO)throw Error("Private reports not configured");
 const {data}=await ownerGitHub(env,"");
 if(data.private!==true||data.full_name?.toLowerCase()!==OWNER_REPO.toLowerCase())throw Error("Private repository required");
}
const reportJson=(body,status=200)=>Response.json(body,{status,headers:{"Cache-Control":"no-store","X-Content-Type-Options":"nosniff"}});
export default {async fetch(request,env){
 const u=new URL(request.url);
 if(u.origin!=="https://eclipse-owner.internal"||request.method!=="GET"||!(u.pathname==="/__owner_reports"||u.pathname.startsWith("/__owner_reports/")))return ingest.fetch(request,env);
 try{await authorizeOwnerReport(env,request.headers.get("Cf-Access-Jwt-Assertion"));}catch{return reportJson({error:"Access denied"},403);}
 try{
  if(u.pathname==="/__owner_reports"){
   let state=u.searchParams.get("state");state=["open","closed"].includes(state)?state:"all";
   const page=Number(u.searchParams.get("page")||1);
   if(!Number.isSafeInteger(page)||page<1||page>10000)return reportJson({error:"Invalid page"},400);
   await checkOwnerRepo(env);
   const {data,hasMore}=await ownerGitHub(env,"/issues?state="+state+"&sort=created&direction=desc&per_page=8&page="+page);
   if(!Array.isArray(data))throw Error("Invalid reports response");
   return reportJson({rows:data.filter(ownerReportKind).map(ownerReportSummary),hasMore});
  }
  const n=u.pathname.match(/^\/__owner_reports\/([1-9][0-9]{0,9})$/)?.[1];
  if(!n)return reportJson({error:"Not found"},404);
  await checkOwnerRepo(env);
  const {data:x}=await ownerGitHub(env,"/issues/"+n);
  if(!ownerReportKind(x))return reportJson({error:"Report not found"},404);
  return reportJson({...ownerReportSummary(x),body:String(x.body||"").slice(0,24000)});
 }catch{return reportJson({error:"Private reports unavailable"},503);}
}};

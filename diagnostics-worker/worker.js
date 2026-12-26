// Deploy behind a Cloudflare rate limiting rule. Never put the GitHub token in the client.
export default {
 async fetch(request, env) {
  if(request.method !== "POST" || new URL(request.url).pathname !== "/report") return new Response("Not found",{status:404});
  if(!env.GITHUB_TOKEN || !env.REPORT_REPO || !env.REPORT_REPO.startsWith("xloloz/")) return new Response("Not configured",{status:503});
  if(!request.headers.get("content-type")?.startsWith("application/json")) return new Response("JSON required",{status:415});
  const reader=request.body?.getReader(); if(!reader) return new Response("Missing body",{status:400});
  let size=0;const chunks=[];while(true){const {done,value}=await reader.read();if(done)break;size+=value.length;if(size>20000){await reader.cancel();return new Response("Too large",{status:413});}chunks.push(value);}
  let data;try{data=JSON.parse(await new Response(new Blob(chunks)).text());}catch{return new Response("Invalid JSON",{status:400});}
  if(!data || !/^[A-F0-9]{64}$/.test(data.reportId)|| !/^\d+(\.\d+){1,3}$/.test(data.version)||typeof data.crashes!=="string"||data.crashes.length>12000)return new Response("Invalid report",{status:400});
  const lines=data.crashes.trim().split(/\r?\n/);
  if(!lines.length||lines.length>200||lines.some(l=>!/^\d{4}-\d\d-\d\dT[0-9:.]+Z [A-Za-z0-9_`]+(?: \| Eclipse \d+(?:\.\d+){1,3})?$/.test(l)))return new Response("Invalid crash records",{status:400});
  const base="https://api.github.com/repos/"+env.REPORT_REPO;
  const headers={Authorization:"Bearer "+env.GITHUB_TOKEN,Accept:"application/vnd.github+json","User-Agent":"Eclipse-Diagnostics","X-GitHub-Api-Version":"2022-11-28","Content-Type":"application/json"};
  const repo=await fetch(base,{headers});if(!repo.ok||!(await repo.json()).private)return new Response("Private repository required",{status:503});
  const title="Eclipse crash report "+data.reportId;
  const existing=await fetch("https://api.github.com/search/issues?q="+encodeURIComponent("repo:"+env.REPORT_REPO+" is:issue in:title "+data.reportId),{headers});
  if(!existing.ok)return new Response("Retry later",{status:503});
  if((await existing.json()).total_count>0)return new Response("Already received",{status:200});
  const result=await fetch(base+"/issues",{method:"POST",headers,body:JSON.stringify({title,body:"Version: "+data.version+"\n\nCrash records (UTC):\n\n"+lines.map(l=>"    "+l).join("\n")})});
  return new Response(result.ok?"Accepted":"Retry later",{status:result.ok?201:503});
 }
};

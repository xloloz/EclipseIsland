import assert from "node:assert/strict";
import worker from "../diagnostics/eclipse-diagnostics-worker.mjs";

let calls=[],issues=[],privateRepo=true,fail=false;
const env={REPORT_REPO:"xloloz/EclipseDiagnostics",GITHUB_TOKEN:"fixture-secret"};
globalThis.fetch=async (url,options)=>{
 calls.push(url);
 assert.equal(options.headers.Authorization,"Bearer fixture-secret");
 if(url.includes("/search/issues?"))return Response.json({total_count:issues.length,items:issues});
 if(url.endsWith("/issues")){
  if(fail)return new Response("unavailable",{status:503});
  const issue=JSON.parse(options.body);issues.push(issue);return Response.json(issue,{status:201});
 }
 return Response.json({private:privateRepo});
};
const empty=mode=>({mode,samples:0,seconds:0,avgCpu:null,peakCpu:null,avgRamMb:null,peakRamMb:null});
const beta={kind:"beta-performance",schemaVersion:1,reportId:"A".repeat(64),version:"6.1.8.36",windowsBuild:"10.0.26300.0",cpuVendor:"AMD",
 logicalProcessors:16,gpuVendors:4,ramGb:32,installation:"Available",audio:"Available",rendererTier:2,driver:"Available",gpuCounters:"Available",cpuTemperature:"Available",
 gpuTemperature:"Available",presentFps:"Available",startupSeconds:.31,modes:[empty("Desktop"),empty("DesktopReduced"),empty("Gaming"),
 {...empty("GamingReduced"),samples:8,seconds:120,avgCpu:.5,peakCpu:1.2,avgRamMb:300,peakRamMb:350}]};
const post=(data,overrides={})=>worker.fetch(new Request("https://example.invalid/report",{method:"POST",headers:{"content-type":"application/json"},body:JSON.stringify(data),...overrides}),env);
let r=await post(beta);assert.equal(r.status,201);assert.deepEqual(await r.json(),{accepted:true,reportId:beta.reportId});
assert.equal(issues.length,1);assert.match(issues[0].body,/NVIDIA/);assert.match(issues[0].body,/0\.50% \/ 1\.20%/);assert.doesNotMatch(issues[0].body,/fixture-secret/);
r=await post(beta);assert.equal(r.status,200);assert.equal((await r.json()).reportId,beta.reportId);assert.equal(issues.length,1);
const crash={reportId:"B".repeat(64),version:"6.1.8.35",crashes:"2026-12-26T22:44:08Z SimulatedTestException"};
r=await post(crash);assert.equal(r.status,201);assert.equal(await r.text(),"Accepted");
assert.equal(issues.length,2);r=await post(crash);assert.equal(r.status,200);assert.equal(await r.text(),"Already received");
let before=calls.length;
r=await post({});assert.equal(r.status,400);assert.equal(await r.text(),"Invalid report");
for(const bad of [{...beta,deviceName:"PRIVATE"},{...beta,cpuVendor:"name PRIVATE"},{...beta,gpuVendors:32},
 {...beta,modes:beta.modes.map(x=>({...x,processName:"PRIVATE"}))},{...beta,modes:beta.modes.map(x=>({...x,samples:0}))},
 {...beta,reportId:"bad"},{...beta,version:"bad"},{...beta,ramGb:-1},{...crash,crashes:"private file path"}]){
 r=await post(bad);assert.equal(r.status,400);
}
assert.equal(calls.length,before,"Invalid data should never reach GitHub");
r=await post({...beta,extra:"x".repeat(25000)});assert.equal(r.status,413);
privateRepo=false;r=await post({...beta,reportId:"C".repeat(64)});assert.equal(r.status,503);assert.equal(issues.length,2);
privateRepo=true;fail=true;r=await post({...beta,reportId:"D".repeat(64)});assert.equal(r.status,503);assert.equal(issues.length,2);
console.log("PASS: beta issue, exact receipt, retry deduplication, legacy crashes, private-repo requirement, strict input/privacy validation, body limit and failure handling.");

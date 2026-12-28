import assert from "node:assert/strict";
import plain from "../diagnostics/eclipse-diagnostics-worker.mjs";
import owner from "../diagnostics/eclipse-diagnostics-owner-worker.mjs";
const empty=mode=>({mode,samples:0,seconds:0,avgCpu:null,peakCpu:null,avgRamMb:null,peakRamMb:null});
const beta={kind:"beta-performance",schemaVersion:1,reportId:"A".repeat(64),version:"6.1.8.47",windowsBuild:"10.0.26300.0",cpuVendor:"AMD",
 logicalProcessors:16,gpuVendors:4,ramGb:32,installation:"Available",audio:"Available",rendererTier:2,driver:"Available",gpuCounters:"Available",cpuTemperature:"Available",
 gpuTemperature:"Available",presentFps:"Available",startupSeconds:.31,modes:[empty("Desktop"),empty("DesktopReduced"),empty("Gaming"),
 {...empty("GamingReduced"),samples:8,seconds:120,avgCpu:.5,peakCpu:1.2,avgRamMb:300,peakRamMb:350}]};
const health={moduleFailures:3,moduleRecoveries:2,stalledReads:1,sustainedLoadEvents:4,sensorLossEvents:5,uiDelayEvents:6};
const env={REPORT_REPO:"xloloz/EclipseDiagnostics",GITHUB_TOKEN:"fixture-secret"};
for(const worker of [plain,owner]){
 let calls=0,issues=[];
 globalThis.fetch=async (url,options)=>{
   calls++;assert.equal(options.headers.Authorization,"Bearer fixture-secret");
   if(url.includes("/search/issues?"))return Response.json({items:issues});
   if(url.endsWith("/issues")){const issue=JSON.parse(options.body);issues.push(issue);return Response.json(issue,{status:201});}
   return Response.json({private:true});
 };
 const post=data=>worker.fetch(new Request("https://example.invalid/report",{method:"POST",headers:{"content-type":"application/json"},body:JSON.stringify(data)}),env);
 let r=await post(beta);assert.equal(r.status,201);assert.doesNotMatch(issues[0].body,/Optional anonymous health counts/);
 const v2={...beta,schemaVersion:2,reportId:"B".repeat(64),health};
 r=await post(v2);assert.equal(r.status,201);assert.deepEqual(await r.json(),{accepted:true,reportId:v2.reportId});
 assert.match(issues[1].body,/Module read failures: 3/);assert.match(issues[1].body,/Sensor reading losses: 5/);assert.match(issues[1].body,/UI dispatch delays \(after recovery\): 6/);
 assert.doesNotMatch(issues[1].body,/fixture-secret|licenseId|deviceName/);
 r=await post(v2);assert.equal(r.status,200);assert.equal(issues.length,2);
 const before=calls;
 for(const bad of [{...v2,health:{...health,deviceName:"PRIVATE"}},{...v2,health:{...health,moduleFailures:-1}},{...v2,health:{...health,stalledReads:100001}},{...v2,health:{...health,uiDelayEvents:1.5}},{...v2,health:{...health,sensorLossEvents:"5"}},{...v2,health:null},{...beta,health},{...v2,health:undefined},{...v2,schemaVersion:3},{...v2,licenseId:" PRIVATE"}]){
   r=await post(bad);assert.equal(r.status,400,await r.text());
 }
 assert.equal(calls,before);
}
console.log("PASS: both diagnostics Workers accept legacy v1 and optional numeric-only v2 health counts; reject all unknown, missing, invalid and identifying fields, preserve private report and exact acknowledgment.");

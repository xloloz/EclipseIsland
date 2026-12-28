import assert from "node:assert/strict";
import worker from "../diagnostics/eclipse-licensing-worker.mjs";
const enc=new TextEncoder(),hex=b=>Buffer.from(b).toString("hex"),base64=b=>Buffer.from(b).toString("base64");
const keys=await crypto.subtle.generateKey({name:"RSASSA-PKCS1-v1_5",modulusLength:2048,publicExponent:new Uint8Array([1,0,1]),hash:"SHA-256"},true,["sign","verify"]);
const signer=await crypto.subtle.generateKey({name:"RSASSA-PKCS1-v1_5",modulusLength:2048,publicExponent:new Uint8Array([1,0,1]),hash:"SHA-256"},true,["sign","verify"]);
const publicKey=base64(await crypto.subtle.exportKey("spki",keys.publicKey));
const code="d".repeat(64),key_hash=hex(await crypto.subtle.digest("SHA-256",enc.encode(code)));
let license={id:"fixture-license",key_hash,expires_at:Math.floor(Date.now()/1000)+3600,revoked:0,device_public_key:null,generation:1,username:null};
const challenges=new Map(),forwarded=[];
let denyReports=false,presence=null;
const DB={
 prepare(sql){return {bind(...params){return {sql,params,async first(){
  if(sql.startsWith("SELECT * FROM licenses")){const [hash,now]=params;return license.key_hash===hash&&!license.revoked&&license.expires_at>now?{...license}:null;}
  if(sql.startsWith("DELETE FROM challenges WHERE id=")){const [id,now]=params;const c=challenges.get(id);if(!c||c.expires_at<=now)return null;challenges.delete(id);return c;}
  if(sql.startsWith("SELECT id FROM licenses")){const [id,now,g,pub]=params;return license.id===id&&!license.revoked&&license.expires_at>now&&license.generation===g&&license.device_public_key===pub?{id}:null;}
  if(sql.trim().startsWith("UPDATE licenses")){const [pub,user,id,now,g,again]=params;if(license.id!==id||license.revoked||license.expires_at<=now||license.generation!==g||(license.device_public_key&&license.device_public_key!==again))return null;license.device_public_key=pub;license.username??=user;return {...license};}
  if(sql.startsWith("INSERT INTO owner_tester_presence")){const [app_version,app_state,last_seen_at,id,now,generation,pub]=params;if(license.id!==id||license.revoked||license.expires_at<=now||license.generation!==generation||license.device_public_key!==pub)return null;presence={license_id:id,generation,app_version,app_state,last_seen_at};return {license_id:id};}
  throw Error("Unexpected SQL "+sql);
 },async run(){
  if(sql.startsWith("DELETE FROM owner_tester_presence WHERE license_id=")){if(presence?.license_id===params[0]&&presence.generation===params[1]&&license.generation===params[3]&&license.device_public_key===params[4])presence=null;return {};}
  if(sql.startsWith("DELETE FROM owner_tester_presence WHERE last_seen_at<")){if(presence?.last_seen_at<params[0])presence=null;return {};}
  throw Error("Unexpected SQL "+sql);
 }}}}},
 async batch(stmts){for(const {sql,params} of stmts){if(sql.startsWith("DELETE")){for(const [id,c] of challenges)if(c.expires_at<=params[0])challenges.delete(id);}else if(sql.startsWith("INSERT")){const [id,license_id,public_key,nonce,expires_at,generation,username]=params;challenges.set(id,{id,license_id,public_key,nonce,expires_at,generation,username});}else throw Error(sql);}}
};
const binding={async fetch(request){assert.equal(new URL(request.url).pathname,"/report");assert.deepEqual([...request.headers.keys()],["content-type"]);assert.equal(request.headers.get("CF-Connecting-IP"),null);assert.equal(request.headers.get("Authorization"),null);
 const body=await request.text();forwarded.push(body);return Response.json({accepted:true,reportId:JSON.parse(body).reportId},{status:201});}};
const env={DB,LICENSE_LIMITER:{async limit({key}){return {success:!(denyReports&&key.startsWith("presence:"))};}},DIAGNOSTICS:binding,OFFLINE_SIGNING_KEY:base64(await crypto.subtle.exportKey("pkcs8",signer.privateKey))};
const post=(route,body,bindings=env)=>worker.fetch(new Request("https://example.invalid"+route,{method:"POST",headers:{"Content-Type":"application/json","CF-Connecting-IP":"192.0.2.1"},body:JSON.stringify(body)}),bindings);
const challenge=async()=>{const r=await post("/challenge",{license:code,publicKey,username:"fixture"});assert.equal(r.status,200,await r.clone().text());return r.json();};
const sign=async bytes=>base64(await crypto.subtle.sign("RSASSA-PKCS1-v1_5",keys.privateKey,bytes));
const report=JSON.stringify({kind:"beta-performance",reportId:"A".repeat(64)});
const signed=async(c,body=report)=>({id:c.id,signature:await sign(await crypto.subtle.digest("SHA-256",enc.encode("EclipseIsland.Report.v1\n"+c.id+"\n"+c.nonce+"\n"+body))),report:body});

const pulse=async(c,status="online",version="6.1.8.46")=>({id:c.id,signature:await sign(await crypto.subtle.digest("SHA-256",enc.encode("EclipseIsland.Presence.v1\n"+c.id+"\n"+c.nonce+"\n"+status+"\n"+version))),status,version});
let c=await challenge(),r=await post("/presence",await pulse(c));assert.equal(r.status,403);assert.equal(presence,null);
c=await challenge();r=await post("/activate",{id:c.id,signature:await sign(Buffer.from(c.nonce,"hex"))});assert.equal(r.status,200);
c=await challenge();const first=await pulse(c);r=await post("/presence",first);assert.equal(r.status,200,await r.clone().text());assert.deepEqual(await r.json(),{accepted:true,sharing:true});assert.equal(presence.app_state,"online");assert.deepEqual(Object.keys(presence).sort(),["license_id","generation","app_version","app_state","last_seen_at"].sort());
r=await post("/presence",first);assert.equal(r.status,403);
c=await challenge();r=await post("/presence",{...await pulse(c),status:"idle"});assert.equal(r.status,403);assert.equal(presence.app_state,"online");
c=await challenge();r=await post("/presence",{...await pulse(c),version:"6.1.8.99"});assert.equal(r.status,403);
c=await challenge();r=await post("/presence",{...await pulse(c),ip:"192.0.2.1"});assert.equal(r.status,400);
c=await challenge();r=await post("/presence",await pulse(c,"online","gaming"));assert.equal(r.status,400);
c=await challenge();r=await post("/presence",await pulse(c,"playing","6.1.8.46"));assert.equal(r.status,400);
c=await challenge();r=await post("/presence",{...await pulse(c),signature:base64(new Uint8Array(256))});assert.equal(r.status,403);
c=await challenge();r=await post("/activate",{id:c.id,signature:(await pulse(c)).signature});assert.equal(r.status,403);
c=await challenge();r=await post("/presence",{id:c.id,signature:(await signed(c)).signature,status:"online",version:"6.1.8.46"});assert.equal(r.status,403);
c=await challenge();r=await post("/presence",await pulse(c,"idle","6.1.8.45"));assert.equal(r.status,200);assert.equal(presence.app_state,"idle");assert.equal(presence.app_version,"6.1.8.45");
c=await challenge();license.revoked=1;r=await post("/presence",await pulse(c));assert.equal(r.status,403);license.revoked=0;
c=await challenge();license.generation++;r=await post("/presence",await pulse(c));assert.equal(r.status,403);
c=await challenge();denyReports=true;r=await post("/presence",await pulse(c));assert.equal(r.status,429);denyReports=false;
c=await challenge();r=await post("/presence",await pulse(c));assert.equal(r.status,200);
c=await challenge();r=await post("/presence",await pulse(c,"off",""));assert.equal(r.status,200);assert.deepEqual(await r.json(),{accepted:true,sharing:false});assert.equal(presence,null);assert.equal(forwarded.length,0);
console.log("PASS: presence activation requirement, exact fields, signature binding, replay/tamper/invalid version/forgery/cross-route/revoke/reset/rate limits, latest row and opt-out; no linked diagnostic reports.");

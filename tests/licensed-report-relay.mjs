import assert from "node:assert/strict";
import worker from "../diagnostics/eclipse-licensing-worker.mjs";
const enc=new TextEncoder(),hex=b=>Buffer.from(b).toString("hex"),base64=b=>Buffer.from(b).toString("base64");
const keys=await crypto.subtle.generateKey({name:"RSASSA-PKCS1-v1_5",modulusLength:2048,publicExponent:new Uint8Array([1,0,1]),hash:"SHA-256"},true,["sign","verify"]);
const signer=await crypto.subtle.generateKey({name:"RSASSA-PKCS1-v1_5",modulusLength:2048,publicExponent:new Uint8Array([1,0,1]),hash:"SHA-256"},true,["sign","verify"]);
const publicKey=base64(await crypto.subtle.exportKey("spki",keys.publicKey));
const code="d".repeat(64),key_hash=hex(await crypto.subtle.digest("SHA-256",enc.encode(code)));
let license={id:"fixture-license",key_hash,expires_at:Math.floor(Date.now()/1000)+3600,revoked:0,device_public_key:null,generation:1,username:null};
const challenges=new Map(),forwarded=[];
let denyReports=false;
const DB={
 prepare(sql){return {bind(...params){return {sql,params,async first(){
  if(sql.startsWith("SELECT * FROM licenses")){const [hash,now]=params;return license.key_hash===hash&&!license.revoked&&license.expires_at>now?{...license}:null;}
  if(sql.startsWith("DELETE FROM challenges WHERE id=")){const [id,now]=params;const c=challenges.get(id);if(!c||c.expires_at<=now)return null;challenges.delete(id);return c;}
  if(sql.startsWith("SELECT id FROM licenses")){const [id,now,g,pub]=params;return license.id===id&&!license.revoked&&license.expires_at>now&&license.generation===g&&license.device_public_key===pub?{id}:null;}
  if(sql.trim().startsWith("UPDATE licenses")){const [pub,user,id,now,g,again]=params;if(license.id!==id||license.revoked||license.expires_at<=now||license.generation!==g||(license.device_public_key&&license.device_public_key!==again))return null;license.device_public_key=pub;license.username??=user;return {...license};}
  throw Error("Unexpected SQL "+sql);
 }}}}},
 async batch(stmts){for(const {sql,params} of stmts){if(sql.startsWith("DELETE")){for(const [id,c] of challenges)if(c.expires_at<=params[0])challenges.delete(id);}else if(sql.startsWith("INSERT")){const [id,license_id,public_key,nonce,expires_at,generation,username]=params;challenges.set(id,{id,license_id,public_key,nonce,expires_at,generation,username});}else throw Error(sql);}}
};
const binding={async fetch(request){assert.equal(new URL(request.url).pathname,"/report");assert.deepEqual([...request.headers.keys()],["content-type"]);assert.equal(request.headers.get("CF-Connecting-IP"),null);assert.equal(request.headers.get("Authorization"),null);
 const body=await request.text();forwarded.push(body);return Response.json({accepted:true,reportId:JSON.parse(body).reportId},{status:201});}};
const env={DB,LICENSE_LIMITER:{async limit({key}){return {success:!(denyReports&&key.startsWith("report:"))};}},DIAGNOSTICS:binding,OFFLINE_SIGNING_KEY:base64(await crypto.subtle.exportKey("pkcs8",signer.privateKey))};
const post=(route,body,bindings=env)=>worker.fetch(new Request("https://example.invalid"+route,{method:"POST",headers:{"Content-Type":"application/json","CF-Connecting-IP":"192.0.2.1"},body:JSON.stringify(body)}),bindings);
const challenge=async()=>{const r=await post("/challenge",{license:code,publicKey,username:"fixture"});assert.equal(r.status,200,await r.clone().text());return r.json();};
const sign=async bytes=>base64(await crypto.subtle.sign("RSASSA-PKCS1-v1_5",keys.privateKey,bytes));
const report=JSON.stringify({kind:"beta-performance",reportId:"A".repeat(64)});
const signed=async(c,body=report)=>({id:c.id,signature:await sign(await crypto.subtle.digest("SHA-256",enc.encode("EclipseIsland.Report.v1\n"+c.id+"\n"+c.nonce+"\n"+body))),report:body});
// Report route cannot activate an unused license.
let c=await challenge();let r=await post("/report",await signed(c));assert.equal(r.status,403);assert.equal(license.device_public_key,null);
c=await challenge();r=await post("/activate",{id:c.id,signature:await sign(Buffer.from(c.nonce,"hex"))});assert.equal(r.status,200);
const activated=await r.json();assert.equal(activated.active,true);assert.equal(activated.ownerAccess,false);assert.equal(license.device_public_key,publicKey);
assert.equal(await crypto.subtle.verify("RSASSA-PKCS1-v1_5",signer.publicKey,Buffer.from(activated.offlineAuthorization.signature,"base64"),Buffer.from(activated.offlineAuthorization.payload,"base64")),true);
// Owner role is assigned solely by verified license ID; names are never trusted.
for(const [ownerId,expected] of [["fixture-license",true],["other-license",false],["",false]]){
 c=await challenge();
 r=await post("/activate",{id:c.id,signature:await sign(Buffer.from(c.nonce,"hex"))},{...env,OWNER_LICENSE_ID:ownerId});
 assert.equal(r.status,200);
 const response=await r.json();assert.equal(response.ownerAccess,expected);
 assert.equal(Object.hasOwn(JSON.parse(Buffer.from(response.offlineAuthorization.payload,"base64").toString()),"ownerAccess"),false);
}
c=await challenge();r=await post("/activate",{id:c.id,signature:base64(new Uint8Array(256))},{...env,OWNER_LICENSE_ID:"fixture-license"});assert.equal(r.status,403);
c=await challenge();const signedReport=await signed(c);r=await post("/report",signedReport);assert.equal(r.status,201);assert.equal((await r.json()).reportId,"A".repeat(64));assert.deepEqual(forwarded,[report]);
r=await post("/report",signedReport);assert.equal(r.status,403);
c=await challenge();r=await post("/report",{...await signed(c),report:report+" "});assert.equal(r.status,403);
c=await challenge();r=await post("/report",{id:c.id,signature:await sign(Buffer.from(c.nonce,"hex")),report});assert.equal(r.status,403);
c=await challenge();r=await post("/activate",{id:c.id,signature:(await signed(c)).signature});assert.equal(r.status,403);
c=await challenge();license.revoked=1;r=await post("/report",await signed(c));assert.equal(r.status,403);license.revoked=0;
c=await challenge();license.generation++;r=await post("/report",await signed(c));assert.equal(r.status,403);
c=await challenge();denyReports=true;r=await post("/report",await signed(c));assert.equal(r.status,429);denyReports=false;
c=await challenge();r=await post("/report",await signed(c),{...env,DIAGNOSTICS:undefined});assert.equal(r.status,503);
assert.deepEqual(forwarded,[report]);console.log("PASS: owner ID entitlement, invalid proof and offline isolation, legacy license activation/offline signature, licensed service relay, no license/device headers forwarded, replay/tampering/cross-route/revocation/generation/rate-limit/missing-binding guards.");

const enc = new TextEncoder();
const hex = b => Array.from(new Uint8Array(b), x => x.toString(16).padStart(2,"0")).join("");
const hash = async s => hex(await crypto.subtle.digest("SHA-256",enc.encode(s)));
const random = () => hex(crypto.getRandomValues(new Uint8Array(32)));
const decode = s => Uint8Array.from(atob(s), c => c.charCodeAt(0));
const json = (data,status=200) => Response.json(data,{status,headers:{"Cache-Control":"no-store"}});
export default {
 async fetch(req,env) {
  let stage="request";
  try {
   const path = new URL(req.url).pathname;
   if(req.method!=="POST" || !["/challenge","/activate"].includes(path)) return json({error:"Not found"},404);
   if(!env.LICENSE_LIMITER)return json({error:"Service unavailable"},503);
   const ip=req.headers.get("CF-Connecting-IP");
   if(!ip)return json({error:"Service unavailable"},503);
   stage="rate-limit";
   const limit=await env.LICENSE_LIMITER.limit({key:ip});
   if(!limit.success)return json({error:"Too many requests"},429);
   if(!req.headers.get("content-type")?.startsWith("application/json")) return json({error:"JSON required"},415);
   const reader=req.body?.getReader(); if(!reader)return json({error:"Missing body"},400);
   let size=0, chunks=[];
   while(true){const {done,value}=await reader.read();if(done)break;size+=value.length;if(size>8192){await reader.cancel();return json({error:"Too large"},413);}chunks.push(value);}
   let b;try{b=JSON.parse(await new Blob(chunks).text());}catch{return json({error:"Invalid JSON"},400);}
   const now=Math.floor(Date.now()/1000);
   if(path==="/challenge"){
    if(typeof b?.license!=="string"||!/^[a-f0-9]{64}$/.test(b.license)||typeof b.publicKey!=="string"||b.publicKey.length>1024)return json({error:"Invalid request"},400);
    stage="challenge-database";
    const license=await env.DB.prepare("SELECT * FROM licenses WHERE key_hash=? AND revoked=0 AND expires_at>?").bind(await hash(b.license),now).first();
    if(!license || (license.device_public_key && license.device_public_key!==b.publicKey))return json({error:"Activation denied"},403);
    try{const key=await crypto.subtle.importKey("spki",decode(b.publicKey),{name:"RSASSA-PKCS1-v1_5",hash:"SHA-256"},false,["verify"]);if(key.algorithm.modulusLength<2048)return json({error:"Invalid key"},400);}catch{return json({error:"Invalid key"},400);}
    const id=random(),nonce=random();
    await env.DB.batch([env.DB.prepare("DELETE FROM challenges WHERE expires_at<=?").bind(now),env.DB.prepare("INSERT INTO challenges(id,license_id,public_key,nonce,expires_at,generation) VALUES(?,?,?,?,?,?)").bind(id,license.id,b.publicKey,nonce,now+120,license.generation)]);
    return json({id,nonce});
   }
   if(typeof b?.id!=="string"||!/^[a-f0-9]{64}$/.test(b.id)||typeof b.signature!=="string"||b.signature.length>1024)return json({error:"Invalid request"},400);
   stage="consume-challenge";
   const challenge=await env.DB.prepare("DELETE FROM challenges WHERE id=? AND expires_at>? RETURNING *").bind(b.id,now).first();
   if(!challenge)return json({error:"Challenge expired"},403);
   stage="device-proof";
   const key=await crypto.subtle.importKey("spki",decode(challenge.public_key),{name:"RSASSA-PKCS1-v1_5",hash:"SHA-256"},false,["verify"]);
   const nonce=Uint8Array.from(challenge.nonce.match(/../g),x=>parseInt(x,16));
   if(!await crypto.subtle.verify("RSASSA-PKCS1-v1_5",key,decode(b.signature),nonce))return json({error:"Activation denied"},403);
   stage="bind-device";
   const license=await env.DB.prepare("UPDATE licenses SET device_public_key=? WHERE id=? AND revoked=0 AND expires_at>? AND generation=? AND (device_public_key IS NULL OR device_public_key=?) RETURNING id,expires_at").bind(challenge.public_key,challenge.license_id,now,challenge.generation,challenge.public_key).first();
   if(!license)return json({error:"Activation denied"},403);
   const result={active:true,expiresAt:license.expires_at};
   if(env.OFFLINE_SIGNING_KEY){
    stage="offline-key-import";
    const signingKey=await crypto.subtle.importKey("pkcs8",decode(env.OFFLINE_SIGNING_KEY),{name:"RSASSA-PKCS1-v1_5",hash:"SHA-256"},false,["sign"]);
    const payload=JSON.stringify({version:1,audience:"EclipseIsland",licenseId:license.id,device:await hash(challenge.public_key),issuedAt:now,expiresAt:Math.min(now+86400,license.expires_at)});
    const bytes=enc.encode(payload);
    stage="offline-signature";
    const signature=await crypto.subtle.sign("RSASSA-PKCS1-v1_5",signingKey,bytes);
    const base64=b=>btoa(String.fromCharCode(...new Uint8Array(b)));
    result.offlineAuthorization={payload:base64(bytes),signature:base64(signature)};
   }
   return json(result);
  }catch(e){console.error("Licensing failure",stage,e?.name??"Error");return json({error:"Request failed",stage},500);}
 }
};

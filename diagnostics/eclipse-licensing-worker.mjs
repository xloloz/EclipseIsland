const enc = new TextEncoder();
const hex = b => Array.from(new Uint8Array(b), x => ("0"+x.toString(16)).slice(-2)).join("");
const hash = async s => hex(await crypto.subtle.digest("SHA-256",enc.encode(s)));
const random = () => hex(crypto.getRandomValues(new Uint8Array(32)));
const decode = s => Uint8Array.from(atob(s), c => c.charCodeAt(0));
const json = (data,status=200) => Response.json(data,{status,headers:{"Cache-Control":"no-store"}});

// Reporting is separate from activation. A valid device must prove possession
// of its key over the exact report, not merely the normal activation nonce.
// The DIAGNOSTICS service binding targets the existing private receiver.
export default {
 async fetch(req,env) {
  let stage="request";
  try {
   const path = new URL(req.url).pathname;
   if(req.method!=="POST" || !["/challenge","/activate","/report","/presence"].includes(path))
    return json({error:"Not found"},404);

   if(!env.LICENSE_LIMITER)
    return json({error:"Service unavailable"},503);

   const ip=req.headers.get("CF-Connecting-IP");
   if(!ip)return json({error:"Service unavailable"},503);

   stage="rate-limit";
   const limit=await env.LICENSE_LIMITER.limit({key:ip});
   if(!limit.success)return json({error:"Too many requests"},429);

   if(!req.headers.get("content-type")?.startsWith("application/json"))
    return json({error:"JSON required"},415);

   const reader=req.body?.getReader();
   if(!reader)return json({error:"Missing body"},400);

   let size=0,chunks=[];
   const maxSize=path==="/report"?32768:8192;
   while(true){
    const {done,value}=await reader.read();
    if(done)break;
    size+=value.length;
    if(size>maxSize){
     await reader.cancel();
     return json({error:"Too large"},413);
    }
    chunks.push(value);
   }

   let b;
   try{
    b=JSON.parse(await new Blob(chunks).text());
   }catch{
    return json({error:"Invalid JSON"},400);
   }

   const now=Math.floor(Date.now()/1000);

   if(path==="/challenge"){

    if(typeof b?.license!=="string" ||
       !/^[a-f0-9]{64}$/.test(b.license) ||
       typeof b.publicKey!=="string" ||
       b.publicKey.length>1024)
     return json({error:"Invalid request"},400);

    let username=null;

    if(b.username!==undefined && b.username!==""){
     if(typeof b.username!=="string" ||
        !/^[a-zA-Z0-9_.-]{3,32}$/.test(b.username))
      return json({error:"Invalid username"},400);

     username=b.username;
    }

    stage="challenge-database";

    const license=await env.DB.prepare(
     "SELECT * FROM licenses WHERE key_hash=? AND revoked=0 AND expires_at>?"
    ).bind(await hash(b.license),now).first();

    if(!license ||
       (license.device_public_key &&
        license.device_public_key!==b.publicKey))
     return json({error:"Activation denied"},403);

    try{
     const key=await crypto.subtle.importKey(
      "spki",
      decode(b.publicKey),
      {name:"RSASSA-PKCS1-v1_5",hash:"SHA-256"},
      false,
      ["verify"]
     );

     if(key.algorithm.modulusLength<2048)
      return json({error:"Invalid key"},400);

    }catch{
     return json({error:"Invalid key"},400);
    }

    const id=random(),nonce=random();

    await env.DB.batch([
     env.DB.prepare(
      "DELETE FROM challenges WHERE expires_at<=?"
     ).bind(now),
     env.DB.prepare(
      "INSERT INTO challenges(id,license_id,public_key,nonce,expires_at,generation,username) VALUES(?,?,?,?,?,?,?)"
     ).bind(
      id,
      license.id,
      b.publicKey,
      nonce,
      now+120,
      license.generation,
      username
     )
    ]);

    return json({id,nonce});
   }

   if(typeof b?.id!=="string" ||
      !/^[a-f0-9]{64}$/.test(b.id) ||
      typeof b.signature!=="string" ||
      b.signature.length>1024)
    return json({error:"Invalid request"},400);

   if(path==="/report"){
    // Validate the envelope before consuming the one-time challenge. The
    // receiver independently checks the actual report schema and size.
    if(!env.DIAGNOSTICS)return json({error:"Diagnostics binding unavailable"},503);
    if(Object.keys(b).length!==3||typeof b.report!=="string"||
       enc.encode(b.report).byteLength>20000)return json({error:"Invalid report envelope"},400);
   }

   if(path==="/presence"){
    // Separate opt-in heartbeat. The version and app state are the only metadata.
    if(Object.keys(b).length!==4||!["online","idle","off"].includes(b.status)||
       typeof b.version!=="string"||(b.status==="off"?b.version!=="":!/^\d{1,3}(\.\d{1,3}){3}$/.test(b.version)))
     return json({error:"Invalid presence envelope"},400);
   }

   stage="consume-challenge";

   const challenge=await env.DB.prepare(
    "DELETE FROM challenges WHERE id=? AND expires_at>? RETURNING *"
   ).bind(b.id,now).first();

   if(!challenge)
    return json({error:"Challenge expired"},403);

   stage="device-proof";

   const key=await crypto.subtle.importKey(
    "spki",
    decode(challenge.public_key),
    {name:"RSASSA-PKCS1-v1_5",hash:"SHA-256"},
    false,
    ["verify"]
   );

   const nonce=Uint8Array.from(
    challenge.nonce.match(/../g),
    x=>parseInt(x,16)
   );
   // Existing activation proof remains unchanged. Reporting uses a
   // domain-separated 32-byte digest compatible with the existing TPM key.
   const proof=path==="/report"?
     await crypto.subtle.digest("SHA-256",enc.encode("EclipseIsland.Report.v1\n"+b.id+"\n"+challenge.nonce+"\n"+b.report)):
     path==="/presence"?
     await crypto.subtle.digest("SHA-256",enc.encode("EclipseIsland.Presence.v1\n"+b.id+"\n"+challenge.nonce+"\n"+b.status+"\n"+b.version)):
     nonce;

   if(!await crypto.subtle.verify(
    "RSASSA-PKCS1-v1_5",
    key,
    decode(b.signature),
    proof
   ))
    return json({error:"Activation denied"},403);

   if(path==="/report"){
    stage="report-license";
    // Report submission never binds an unactivated device, changes a username,
    // extends a license, or issues an offline authorization. Revocation and
    // generation are checked again after proof, not just at challenge issue.
    const license=await env.DB.prepare(
     "SELECT id FROM licenses WHERE id=? AND revoked=0 AND expires_at>? AND generation=? AND device_public_key=?"
    ).bind(challenge.license_id,now,challenge.generation,challenge.public_key).first();
    if(!license)return json({error:"Reporting denied"},403);
    stage="report-rate-limit";
    const permitted=await env.LICENSE_LIMITER.limit({key:"report:"+license.id});
    if(!permitted.success)return json({error:"Too many reports"},429);

    stage="report-relay";
    // Forward ONLY the signed report body. No license key, device public key,
    // signature, username, token, or originating client headers are forwarded.
    const response=await env.DIAGNOSTICS.fetch(new Request(
     "https://eclipse-diagnostics.monzterrocks.workers.dev/report",
     {method:"POST",headers:{"Content-Type":"application/json"},body:b.report}
    ));
    return new Response(response.body,{
     status:response.status,
     headers:{"Content-Type":response.headers.get("Content-Type")||"text/plain","Cache-Control":"no-store"}
    });
   }

   if(path==="/presence"){
    // No activation or issuance of offline leases. The atomic write rechecks
    // generation, expiry, revocation and bound device after signature verification.
    stage="presence-license";
    const license=await env.DB.prepare("SELECT id FROM licenses WHERE id=? AND revoked=0 AND expires_at>? AND generation=? AND device_public_key=?")
      .bind(challenge.license_id,now,challenge.generation,challenge.public_key).first();
    if(!license)return json({error:"Presence denied"},403);
    const permitted=await env.LICENSE_LIMITER.limit({key:"presence:"+license.id});
    if(!permitted.success)return json({error:"Too many presence updates"},429);
    stage="presence-write";
    try{
     if(b.status==="off"){
      await env.DB.prepare("DELETE FROM owner_tester_presence WHERE license_id=? AND generation=? AND EXISTS(SELECT 1 FROM licenses WHERE id=? AND generation=? AND device_public_key=?)")
        .bind(license.id,challenge.generation,license.id,challenge.generation,challenge.public_key).run();
      return json({accepted:true,sharing:false});
     }
     const current=await env.DB.prepare(`INSERT INTO owner_tester_presence(license_id,generation,app_version,app_state,last_seen_at)
       SELECT id,generation,?,?,? FROM licenses WHERE id=? AND revoked=0 AND expires_at>? AND generation=? AND device_public_key=?
       ON CONFLICT(license_id) DO UPDATE SET generation=excluded.generation,app_version=excluded.app_version,
       app_state=excluded.app_state,last_seen_at=excluded.last_seen_at
       WHERE excluded.generation<>owner_tester_presence.generation OR excluded.last_seen_at>=owner_tester_presence.last_seen_at
       RETURNING license_id`)
       .bind(b.version,b.status,now,license.id,now,challenge.generation,challenge.public_key).first();
     if(!current)return json({error:"Presence denied"},403);
     await env.DB.prepare("DELETE FROM owner_tester_presence WHERE last_seen_at<?").bind(now-30*86400).run();
     return json({accepted:true,sharing:true});
    }catch(e){console.error("Presence storage unavailable",e?.name??"Error");return json({error:"Presence unavailable"},503);}
   }

   stage="bind-device";

   const license=await env.DB.prepare(
    `UPDATE licenses
     SET device_public_key=?,
         username=COALESCE(username,?)
     WHERE id=?
       AND revoked=0
       AND expires_at>?
       AND generation=?
       AND (device_public_key IS NULL OR device_public_key=?)
     RETURNING id,expires_at,username`
   ).bind(
    challenge.public_key,
    challenge.username,
    challenge.license_id,
    now,
    challenge.generation,
    challenge.public_key
   ).first();

   if(!license)
    return json({error:"Activation denied"},403);

   const result={
    active:true,
    expiresAt:license.expires_at,
    username:license.username,
    ownerAccess:typeof env.OWNER_LICENSE_ID==="string" && env.OWNER_LICENSE_ID.length>0 && String(license.id)===env.OWNER_LICENSE_ID
   };

   if(env.OFFLINE_SIGNING_KEY){

    stage="offline-key-import";

    const signingKey=await crypto.subtle.importKey(
     "pkcs8",
     decode(env.OFFLINE_SIGNING_KEY),
     {name:"RSASSA-PKCS1-v1_5",hash:"SHA-256"},
     false,
     ["sign"]
    );

    const payload=JSON.stringify({
     version:1,
     audience:"EclipseIsland",
     licenseId:license.id,
     device:await hash(challenge.public_key),
     issuedAt:now,
     expiresAt:Math.min(now+86400,license.expires_at)
    });

    const bytes=enc.encode(payload);

    stage="offline-signature";

    const signature=await crypto.subtle.sign(
     "RSASSA-PKCS1-v1_5",
     signingKey,
     bytes
    );

    const base64=b=>btoa(
     String.fromCharCode(...new Uint8Array(b))
    );

    result.offlineAuthorization={
     payload:base64(bytes),
     signature:base64(signature)
    };
   }

   return json(result);

  }catch(e){
   console.error("Licensing failure",stage,e?.name??"Error");
   return json({error:"Request failed",stage},500);
  }
 }
};


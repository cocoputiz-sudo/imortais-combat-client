"use strict";
// The raw clip is never displayed as a video element. Only a central crop is
// painted; no audio, no extra encoder, no automatic scene changes.
function decodeReplay(data, now=Date.now()) {
  if (!data || data.version !== 1 || !Number.isSafeInteger(data.updatedAt) ||
      now-data.updatedAt>5000 || data.updatedAt>now+1000) return null;
  const t=data.ticket;
  if (!t) return {ticket:null};
  if (typeof t.id!=="string" || !/^[0-9a-f]{32}$/.test(t.id) ||
      !Number.isFinite(t.start) || !Number.isFinite(t.end) || t.start<0 ||
      t.end-t.start<2 || t.end-t.start>10.01 || t.end>180) return null;
  return {ticket:t};
}
function centerCrop(w,h) {
  if (!Number.isFinite(w)||!Number.isFinite(h)||w<=0||h<=0) return null;
  // Deliberately excludes the outer 22.5% on every edge, including the
  // default minimap/chat placements. Custom HUD layouts still require review.
  return {x:w*.225,y:h*.225,w:w*.55,h:h*.55};
}
function nextReplay(cursor,data,now=Date.now()) {
  const decoded=decodeReplay(data,now);
  if (!decoded) return {cursor:null,play:null,valid:false,ticket:null};
  const id=decoded.ticket?.id??"";
  if (cursor===null) return {cursor:id,play:null,valid:true,ticket:decoded.ticket};
  return {cursor:id || cursor,play:id && cursor!==id ? decoded.ticket : null,valid:true,ticket:decoded.ticket};
}
function startReplay() {
  const box=document.getElementById("replay"),video=document.getElementById("clip");
  const canvas=document.getElementById("frame"),ctx=canvas.getContext("2d");
  let cursor=null,active=null,animation=0,deadline=0,lastFrame=0,timeout=0;
  function stop() {
    active=null;box.hidden=true;cancelAnimationFrame(animation);clearTimeout(timeout);
    video.onloadedmetadata=video.onseeked=video.onerror=video.onended=null;
    if(video.hasAttribute("src")){video.pause();video.removeAttribute("src");video.load();}
    ctx?.clearRect(0,0,canvas.width,canvas.height);
  }
  function play(t) {
    stop();if (!ctx) return;
    const id=t.id;active=id;deadline=performance.now()+15000;lastFrame=0;
    video.muted=true;video.volume=0;
    timeout=setTimeout(()=>{if(active===id)stop();},15000);
    video.onerror=video.onended=()=>{if(active===id)stop();};
    video.onloadedmetadata=()=>{
      if(active!==id)return;
      if(!Number.isFinite(video.duration)||video.duration<t.start+1||!centerCrop(video.videoWidth,video.videoHeight)){stop();return;}
      try {video.currentTime=t.start;}catch{stop();}
      // start at zero may not fire seeked: the video is allowed to play only
      // after the requested cursor is established and the canvas is cropped.
      if(t.start===0)begin();
    };
    video.onseeked=begin;
    let begun=false;
    function begin(){
      if(active!==id||begun)return;begun=true;
      if(Math.abs(video.currentTime-t.start)>.6){stop();return;}
      video.play().then(()=>{if(active===id) animation=requestAnimationFrame(draw);}).catch(()=>{if(active===id)stop();});
    }
    function draw(now){
      if(active!==id)return;
      if(now>deadline||video.currentTime>=t.end||video.currentTime<t.start-.1||video.ended){stop();return;}
      if(video.readyState>=2&&now-lastFrame>=30){
        lastFrame=now;
        const src=centerCrop(video.videoWidth,video.videoHeight);
        if(!src){stop();return;}
        const scale=Math.min(canvas.width/src.w,canvas.height/src.h),w=src.w*scale,h=src.h*scale;
        try{ctx.fillStyle="#101318";ctx.fillRect(0,0,canvas.width,canvas.height);
          ctx.drawImage(video,src.x,src.y,src.w,src.h,(canvas.width-w)/2,(canvas.height-h)/2,w,h);box.hidden=false;}
        catch{stop();return;}
      }
      animation=requestAnimationFrame(draw);
    }
    video.src="./clip/"+id;video.load();
  }
  async function refresh(){
    const controller=new AbortController(),timer=setTimeout(()=>controller.abort(),1500);
    try{
      const response=await fetch("./replay.json",{cache:"no-store",signal:controller.signal});
      const next=nextReplay(cursor,response.ok?await response.json():null);
      cursor=next.cursor;
      if(!next.valid||!next.ticket||(active&&active!==next.ticket.id))stop();
      if(next.play)play(next.play);
    }catch{cursor=null;stop();}
    finally{clearTimeout(timer);setTimeout(refresh,1000);}
  }
  refresh();
}
if(typeof module!=="undefined"&&module.exports)module.exports={decodeReplay,centerCrop,nextReplay};
if(typeof window!=="undefined")window.addEventListener("DOMContentLoaded",startReplay);

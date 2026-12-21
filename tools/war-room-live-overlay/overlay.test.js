"use strict";
const assert = require("node:assert/strict");
const { decodeState, label } = require("./overlay");
const now = Date.now(), s = {version:1,updatedAt:now,show:{kills:true,deaths:true,loot:false,profit:true},metrics:{kills:0,deaths:3,loot:565656,profit:-1000}};
const r = decodeState(s,now);assert.equal(r.values.kills,0);assert.equal(r.values.profit,-1000);assert.equal(r.values.loot,null);assert.equal(r.visible.loot,false);assert.equal(label("kills",0),"0");assert.equal(label("loot",null),"—");assert.equal(decodeState(s,now+6000),null);assert.equal(decodeState({...s,updatedAt:now+2000},now),null);assert.equal(decodeState({...s,metrics:{kills:-1,deaths:1.5,profit:"5"}},now).values.kills,null);assert.equal(decodeState({...s,show:{}},now).values.profit,null);console.log("PASS OBS overlay: explicit permission, privacy, freshness, signed profit, missing versus zero");

const e = decodeState({...s,show:{gear:true,gearLoss:true,consumables:true,result:true},
  metrics:{gear:800,gearLoss:100,consumables:0,result:-30}},now);
assert.equal(e.values.gear,800);assert.equal(e.values.gearLoss,100);
assert.equal(e.values.consumables,0);assert.equal(e.values.result,-30);
assert.equal(decodeState({...s,show:{},metrics:{gear:800,result:-30}},now).values.gear,null);
assert.equal(decodeState({...s,show:{gearLoss:true},metrics:{gearLoss:-1}},now).values.gearLoss,null);
console.log("PASS OBS economy: unknown/zero, signed result and opt-in visibility");


const {acceptSound}=require("./overlay");
const live=(epoch,sequence,events)=>({...s,updatedAt:now,sound:{epoch,sequence,events}});
const evt=(sequence,kind,at=now)=>({sequence,kind,at});
let sound=acceptSound(null,live("one",1,[evt(1,"kill")]),now);
assert.equal(sound.event,null,"no sound on connect");
sound=acceptSound(sound.cursor,live("one",3,[evt(2,"kill"),evt(3,"double")]),now);
assert.equal(sound.event,"double","bursts coalesce intentionally");
assert.equal(acceptSound(sound.cursor,live("one",3,[evt(3,"double")]),now).event,null);
assert.equal(acceptSound(sound.cursor,live("one",4,[evt(4,"death",now-5000)]),now).event,null);
assert.equal(acceptSound(sound.cursor,live("two",1,[evt(1,"kill")]),now).event,null);
assert.equal(acceptSound(sound.cursor,s,now).cursor,null);
assert.equal(acceptSound(sound.cursor,live("one",4,[evt(4,"invalid")]),now).event,null);
const {decodeReplay,centerCrop,nextReplay}=require("./replay");
const ticket=(id,start=34,end=44)=>({version:1,updatedAt:now,ticket:{id,start,end}});
const first="a".repeat(32),second="b".repeat(32);
assert.equal(nextReplay(null,ticket(first),now).play,null,"no replay from old snapshot");
assert.equal(nextReplay(first,ticket(second),now).play.id,second);
assert.equal(nextReplay(second,ticket(second),now).play,null);
assert.equal(decodeReplay(ticket("../private"),now),null);
assert.equal(decodeReplay(ticket(first,1,45),now),null);
assert.equal(decodeReplay(ticket(first),now+6000),null);
assert.deepEqual(centerCrop(1920,1080),{x:432,y:243,w:1056,h:594});
assert.equal(centerCrop(0,1080),null);
console.log("PASS OBS sound/replay: baseline, dedup, stale data, session reset, valid clip, safe crop");

const f = decodeState({...s,show:{...s.show,fame:true},metrics:{...s.metrics,fame:3150000},fameEstimated:true},now);
assert.equal(f.values.fame,3150000);assert.equal(f.fameEstimated,true);assert.equal(f.visible.fame,true);
assert.equal(decodeState({...s,metrics:{...s.metrics,fame:3150000}},now).values.fame,null,"fama só com permissão explícita");
assert.equal(decodeState({...s,show:{fame:true},metrics:{fame:null},fameEstimated:true},now).fameEstimated,false);
assert.equal(label("fame",3150000),new Intl.NumberFormat("pt-BR",{notation:"compact",maximumFractionDigits:2}).format(3150000));
const t0=acceptSound(null,{...s,updatedAt:now,metrics:{},sound:{epoch:"t",sequence:0,events:[]}},now);
assert.equal(acceptSound(t0.cursor,{...s,updatedAt:now,metrics:{},sound:{epoch:"t",sequence:1,events:[evt(1,"test")]}},now).event,"test","teste toca sem personagem identificado");
console.log("PASS OBS fama: opt-in, estimada só com valor, formato compacto; teste de som sem jogo");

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


// The integrated and compact compositions share the very same identifiers and permissions.
const html = require("node:fs").readFileSync(require("node:path").join(__dirname,"overlay.html"),"utf8");
for (const field of ["kills","deaths","loot","profit","gear","gearLoss","consumables","result"]) {
  assert.equal((html.match(new RegExp('id="'+field+'"',"g"))||[]).length,1);
  assert.equal((html.match(new RegExp('id="'+field+'-tile" hidden',"g"))||[]).length,1);
}
assert.equal((html.match(/class="brand"/g)||[]).length,1);
assert.match(html,/max-height: 239px/);
assert.match(html,/class="metric-row primary" hidden/);
assert.match(html,/class="metric-row secondary" hidden/);
console.log("PASS OBS layout: unique metrics, hidden before first authenticated state, integrated and compact modes");

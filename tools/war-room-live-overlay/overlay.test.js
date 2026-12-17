"use strict";
const assert = require("node:assert/strict");
const { decodeState, label } = require("./overlay");
const now = Date.now(), s = {version:1,updatedAt:now,show:{kills:true,deaths:true,loot:false,profit:true},metrics:{kills:0,deaths:3,loot:565656,profit:-1000}};
const r = decodeState(s,now);assert.equal(r.values.kills,0);assert.equal(r.values.profit,-1000);assert.equal(r.values.loot,null);assert.equal(r.visible.loot,false);assert.equal(label("kills",0),"0");assert.equal(label("loot",null),"—");assert.equal(decodeState(s,now+6000),null);assert.equal(decodeState({...s,updatedAt:now+2000},now),null);assert.equal(decodeState({...s,metrics:{kills:-1,deaths:1.5,profit:"5"}},now).values.kills,null);assert.equal(decodeState({...s,show:{}},now).values.profit,null);console.log("PASS OBS overlay: explicit permission, privacy, freshness, signed profit, missing versus zero");

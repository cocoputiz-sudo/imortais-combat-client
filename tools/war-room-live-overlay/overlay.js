"use strict";
// Renderer only. No connection to the game, OBS control, private ledger or Internet.
const FIELDS = ["kills", "deaths", "fame", "loot", "profit", "gear", "gearLoss", "consumables", "result"];
const number = (v, signed = false) => Number.isSafeInteger(v) && (signed || v >= 0) ? v : null;
const compact = new Intl.NumberFormat("pt-BR", { notation: "compact", maximumFractionDigits: 2 });
const exact = new Intl.NumberFormat("pt-BR");
function decodeState(input, now = Date.now()) {
  if (!input || input.version !== 1 || !Number.isSafeInteger(input.updatedAt) || now - input.updatedAt > 5000 || input.updatedAt > now + 1000) return null;
  const m = input.metrics || {}, show = input.show || {};
  // Missing or false permission means hidden. The producer must not include hidden metrics in its response either.
  const result = { visible: Object.fromEntries(FIELDS.map(k => [k, show[k] === true])), values: {} };
  for (const k of FIELDS) result.values[k] = result.visible[k] ? number(m[k], k === "profit" || k === "result") : null;
  result.fameEstimated = result.values.fame !== null && input.fameEstimated === true;
  return result;
}
function label(k, value) { return value === null ? "—" : (k === "kills" || k === "deaths" ? exact.format(value) : compact.format(value)); }
// This cursor is session-scoped: a browser reload, reconnect or reset never
// replays old combat sounds; rapid bursts are coalesced into the newest event.
const SOUND_KINDS = new Set(["kill", "death", "double", "triple", "multi", "test"]);
function acceptSound(cursor, input, now = Date.now()) {
  const sound = input?.sound;
  if (!decodeState(input, now) || !sound || typeof sound.epoch !== "string" ||
      !Number.isSafeInteger(sound.sequence) || sound.sequence < 0) return {cursor:null, event:null};
  const next = {epoch:sound.epoch, sequence:sound.sequence};
  if (!cursor || cursor.epoch !== next.epoch || next.sequence < cursor.sequence)
    return {cursor:next, event:null};
  if (!Array.isArray(sound.events) || sound.events.length > 16) return {cursor:next, event:null};
  const events = sound.events.filter(e => e && SOUND_KINDS.has(e.kind) &&
    Number.isSafeInteger(e.sequence) && e.sequence > cursor.sequence && e.sequence <= next.sequence &&
    Number.isSafeInteger(e.at) && e.at <= now + 1000 && now - e.at <= 4000);
  events.sort((a,b)=>b.sequence-a.sequence);
  return {cursor:next, event:events[0]?.kind ?? null};
}
let soundContext;
async function playSound(kind) {
  if (!SOUND_KINDS.has(kind)) return;
  try {
    const Audio = window.AudioContext || window.webkitAudioContext;
    if (!Audio) return;
    soundContext ||= new Audio();
    if (soundContext.state !== "running") await Promise.race([soundContext.resume(), new Promise(resolve=>setTimeout(resolve,750))]);
    if (soundContext.state !== "running") return;
    const notes = {
      kill:[520,780], death:[330,180], double:[440,620,880],
      triple:[520,690,880,1040], multi:[440,590,790,1050], test:[600,900]
    }[kind];
    const start = soundContext.currentTime;
    notes.forEach((freq,i) => {
      const at = start + i * .105;
      const osc = soundContext.createOscillator(), gain = soundContext.createGain();
      osc.type = kind==="death" ? "triangle" : "sine";
      osc.frequency.setValueAtTime(freq,at);
      gain.gain.setValueAtTime(.0001,at);
      gain.gain.exponentialRampToValueAtTime(.16,at+.015);
      gain.gain.exponentialRampToValueAtTime(.0001,at+.16);
      osc.connect(gain); gain.connect(soundContext.destination);
      osc.start(at); osc.stop(at+.17);
    });
  } catch { /* audio may be disabled by OBS; no impact on stats */ }
}
function startOverlay() {
  const demo = new URLSearchParams(location.search).get("preview") === "1";
  const status = document.getElementById("status");
  let soundCursor = null;
  function render(state) {
    for (const k of FIELDS) {
      const tile = document.getElementById(`${k}-tile`), element = document.getElementById(k);
      tile.hidden = state ? !state.visible[k] : true;
      const n = state ? state.values[k] : null;
      element.textContent = label(k, n);
      if (k === "profit" || k === "result") { element.classList.toggle("positive", n !== null && n > 0); element.classList.toggle("negative", n !== null && n < 0); }
    }
    document.getElementById("fame-sub").textContent = state?.fameEstimated ? "por abate · parte estimada" : "por abate · War Room";
    const kills = state?.values.kills, deaths = state?.values.deaths;
    document.getElementById("kd").textContent = "K/D: " + (kills == null || deaths == null || deaths === 0 ? "—" :
      new Intl.NumberFormat("pt-BR", { maximumFractionDigits: 2 }).format(kills / deaths));
    status.textContent = demo ? "DEMONSTRAÇÃO · DADOS FICTÍCIOS" : state ? "" : "AGUARDANDO CLIENT";
    status.classList.toggle("demo", demo);
  }
  if (demo) { render(decodeState({ version: 1, updatedAt: Date.now(), show: { kills: true, deaths: true, fame: true, loot: true, profit: true, gear: true, gearLoss: true, consumables: true, result: true }, metrics: { kills: 24, deaths: 3, fame: 3150000, loot: 8600000, profit: 4250000, gear: 2100000, gearLoss: 3200000, consumables: 900000, result: 4500000 } })); return; }
  render(null);
  async function refresh() {
    const controller = new AbortController(); const timeout = setTimeout(() => controller.abort(), 1500);
    try {
      const response = await fetch("./stats.json", { cache: "no-store", signal: controller.signal });
      const data = response.ok ? await response.json() : null;
      render(decodeState(data));
      const sound = acceptSound(soundCursor,data);
      soundCursor = sound.cursor;
      if (sound.event) void playSound(sound.event);
    } catch { soundCursor = null; render(null); }
    finally { clearTimeout(timeout); setTimeout(refresh, 1000); }
  }
  refresh();
}
if (typeof module !== "undefined" && module.exports) module.exports = { decodeState, label, acceptSound };
if (typeof window !== "undefined") window.addEventListener("DOMContentLoaded", startOverlay);


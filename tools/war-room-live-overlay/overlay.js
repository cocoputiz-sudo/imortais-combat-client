"use strict";
// Renderer only. No connection to the game, OBS control, private ledger or Internet.
const FIELDS = ["kills", "deaths", "loot", "profit"];
const number = (v, signed = false) => Number.isSafeInteger(v) && (signed || v >= 0) ? v : null;
const compact = new Intl.NumberFormat("pt-BR", { notation: "compact", maximumFractionDigits: 2 });
const exact = new Intl.NumberFormat("pt-BR");
function decodeState(input, now = Date.now()) {
  if (!input || input.version !== 1 || !Number.isSafeInteger(input.updatedAt) || now - input.updatedAt > 5000 || input.updatedAt > now + 1000) return null;
  const m = input.metrics || {}, show = input.show || {};
  // Missing or false permission means hidden. The producer must not include hidden metrics in its response either.
  const result = { visible: Object.fromEntries(FIELDS.map(k => [k, show[k] === true])), values: {} };
  for (const k of FIELDS) result.values[k] = result.visible[k] ? number(m[k], k === "profit") : null;
  return result;
}
function label(k, value) { return value === null ? "—" : (k === "loot" || k === "profit" ? compact.format(value) : exact.format(value)); }
function startOverlay() {
  const demo = new URLSearchParams(location.search).get("preview") === "1";
  const status = document.getElementById("status");
  function render(state) {
    for (const k of FIELDS) {
      const tile = document.getElementById(`${k}-tile`), element = document.getElementById(k);
      tile.hidden = state ? !state.visible[k] : true;
      const n = state ? state.values[k] : null;
      element.textContent = label(k, n);
      if (k === "profit") { element.classList.toggle("positive", n !== null && n > 0); element.classList.toggle("negative", n !== null && n < 0); }
    }
    status.textContent = demo ? "DEMONSTRAÇÃO · DADOS FICTÍCIOS" : state ? "" : "AGUARDANDO CLIENT";
    status.classList.toggle("demo", demo);
  }
  if (demo) { render(decodeState({ version: 1, updatedAt: Date.now(), show: { kills: true, deaths: true, loot: true, profit: true }, metrics: { kills: 24, deaths: 3, loot: 8600000, profit: 4250000 } })); return; }
  render(null);
  async function refresh() {
    const controller = new AbortController(); const timeout = setTimeout(() => controller.abort(), 1500);
    try {
      const response = await fetch("./stats.json", { cache: "no-store", signal: controller.signal });
      render(response.ok ? decodeState(await response.json()) : null);
    } catch { render(null); }
    finally { clearTimeout(timeout); setTimeout(refresh, 1000); }
  }
  refresh();
}
if (typeof module !== "undefined" && module.exports) module.exports = { decodeState, label };
if (typeof window !== "undefined") window.addEventListener("DOMContentLoaded", startOverlay);

// Blackchamber-X console: local models (Ollama / LM Studio features on the C++ engine), chat playground,
// Magnitude-style browser agent, token saver and readable search. Uses el/api/go helpers from app.js.
"use strict";

function loader(text) { return el("div", { class: "loader", role: "status" }, el("span", { class: "spin" }), text || "Working…"); }

async function withLoader(host, text, fn) {
  const l = loader(text);
  host.append(l);
  try { return await fn(); } finally { l.remove(); }
}

function fmtBytes(n) { return n >= 1e9 ? (n / 1e9).toFixed(2) + " GB" : n >= 1e6 ? (n / 1e6).toFixed(1) + " MB" : Math.round(n / 1e3) + " KB"; }

// Reads a text/event-stream response and calls onEvent(obj) per "data:" line.
async function readSse(res, onEvent) {
  const reader = res.body.getReader(), dec = new TextDecoder();
  let buf = "";
  for (;;) {
    const { value, done } = await reader.read();
    if (done) break;
    buf += dec.decode(value, { stream: true });
    let i;
    while ((i = buf.indexOf("\n\n")) >= 0) {
      const chunk = buf.slice(0, i); buf = buf.slice(i + 2);
      for (const line of chunk.split("\n")) if (line.startsWith("data: ")) { try { onEvent(JSON.parse(line.slice(6))); } catch { /* skip */ } }
    }
  }
}

async function postStream(path, body, onEvent, signal) {
  const headers = { "Content-Type": "application/json", Accept: "text/event-stream" };
  if (state.token) headers.Authorization = "Bearer " + state.token;
  const res = await fetch(path, { method: "POST", headers, body: JSON.stringify(body), signal });
  if (!res.ok) { const d = await res.json().catch(() => ({})); throw new Error(d.error || res.statusText); }
  await readSse(res, onEvent);
}

Object.assign(screens, {
  // ------------------------------------------------------------ model library
  async localmodels() {
    const card = el("div", { class: "card" }, el("h1", null, "Local models"),
      el("p", { class: "muted" }, "GGUF models run inside Blackchamber-X on the in-house C++ engine. Same API as Ollama (/api/*) and LM Studio (/v1, /api/v0). Weights are AES-256 encrypted at rest."),
      errorBox());
    $view.append(card);
    const status = await withLoader(card, "Checking engine…", () => api("GET", "/studio/native/status"));
    card.append(el("p", null, el("span", { class: "tag " + (status.available ? "ok" : "bad") }, status.available ? `C++ engine v${status.version} · ${status.threads} threads` : "C++ engine missing"),
      " ", el("span", { class: "tag" }, status.encryptAtRest ? "AES-256 at rest" : "plain at rest"),
      " ", el("span", { class: "tag" }, "raw access: " + status.rawModelAccess)));

    // pull / import / demo
    const pullBtn = el("button", { type: "button" }, "Pull");
    const pullRow = el("div", { class: "row" },
      field("Pull from Hugging Face (hf.co/user/repo:Q4_K_M) or an https .gguf link", input("lm-src", { placeholder: "hf.co/bartowski/SmolLM2-135M-Instruct-GGUF:Q8_0" })),
      field("Name (optional)", input("lm-name", { placeholder: "smol:latest" })), pullBtn);
    pullBtn.addEventListener("click", () => guarded(pullBtn, async () => {
      await api("POST", "/studio/local-models/pull", { source: val("lm-src"), name: val("lm-name") || null });
      watchJobs();
    }));
    const file = el("input", { type: "file", accept: ".gguf", id: "lm-file" });
    const impBtn = el("button", { type: "button" }, "Import file");
    impBtn.addEventListener("click", () => guarded(impBtn, async () => {
      if (!file.files[0]) throw new Error("choose a .gguf file");
      const fd = new FormData(); fd.append("file", file.files[0]); if (val("lm-name")) fd.append("name", val("lm-name"));
      await withLoader(card, "Importing and encrypting…", () => api("POST", "/studio/local-models/import", fd, true));
      go("localmodels", null, false);
    }));
    const demoBtn = el("button", { type: "button", class: "ghost" }, "Add tiny demo model");
    demoBtn.addEventListener("click", () => guarded(demoBtn, async () => { await api("POST", "/studio/local-models/demo"); go("localmodels", null, false); }));
    const jobs = el("div");
    card.append(pullRow, el("div", { class: "row" }, field("Import a .gguf file", file), impBtn, demoBtn), jobs);

    let timer = null;
    async function watchJobs() {
      clearInterval(timer);
      const tick = async () => {
        const list = await api("GET", "/studio/local-models/jobs").catch(() => []);
        jobs.replaceChildren(...list.slice(0, 5).map(j => el("div", { class: "meta" },
          `${j.name}: ${j.status}${j.total ? ` ${j.percent}% (${fmtBytes(j.completed)} / ${fmtBytes(j.total)})` : ""}${j.error ? " — " + j.error : ""}`)));
        const busy = list.some(j => j.status !== "success" && j.status !== "error");
        if (busy && !jobs.querySelector(".loader")) jobs.prepend(loader("Downloading…"));
        if (!busy) { clearInterval(timer); if (list.length && list[0].status === "success") go("localmodels", null, false); }
      };
      await tick(); timer = setInterval(tick, 1500);
    }

    const models = await withLoader(card, "Loading models…", () => api("GET", "/studio/local-models"));
    const table = el("table", null, el("tr", null, ["Model", "Family", "Size", "Quant", "Context", "State", ""].map(h => el("th", null, h))));
    for (const m of models) {
      const actions = el("div", { class: "row" },
        el("button", { type: "button", onclick: () => go("playground", m.name) }, "Chat"),
        el("button", { type: "button", class: "ghost", onclick: () => go("localmodel", m.name) }, "Details"));
      table.append(el("tr", null, el("td", null, el("strong", null, m.name)), el("td", null, `${m.family} ${m.parameterSize}`),
        el("td", null, fmtBytes(m.sizeBytes)), el("td", null, m.quantization), el("td", null, String(m.contextTrain || "")),
        el("td", null, el("span", { class: "tag " + (m.loaded ? "ok" : "") }, m.loaded ? "loaded" : "on disk")), el("td", null, actions)));
    }
    card.append(models.length ? table : el("p", null, "No local models yet. Pull one, import a .gguf file, or add the tiny demo model."));
    watchJobs();
  },

  async localmodel(name) {
    const card = el("div", { class: "card" }, el("h1", null, name), errorBox());
    $view.append(card);
    const info = await withLoader(card, "Reading model…", () => api("GET", `/studio/local-models/${encodeURIComponent(name)}/info`));
    const m = info.manifest, md = (info.gguf && info.gguf.metadata) || {};
    card.append(el("p", null, `${m.family} · ${m.quantization} · ${fmtBytes(m.sizeBytes)} · ${info.gguf ? info.gguf.parameters.toLocaleString() + " parameters" : ""} · source: ${m.source}`));

    const loadBtn = el("button", { type: "button" }, "Load");
    const unloadBtn = el("button", { type: "button", class: "ghost" }, "Unload");
    loadBtn.addEventListener("click", () => guarded(loadBtn, async () => {
      const r = await withLoader(card, "Loading into memory…", () => api("POST", `/studio/local-models/${encodeURIComponent(name)}/load`,
        { context: Number(val("lm-ctx")) || null, threads: Number(val("lm-th")) || null, keepAliveMinutes: val("lm-ka") === "" ? null : Number(val("lm-ka")) }));
      showError(`Loaded: context ${r.context}, ${r.threads} threads`);
    }));
    unloadBtn.addEventListener("click", () => guarded(unloadBtn, async () => { await api("POST", `/studio/local-models/${encodeURIComponent(name)}/unload`); showError("Unloaded"); }));
    card.append(el("h2", null, "Server"), el("div", { class: "row" },
      field("Context tokens", input("lm-ctx", { type: "number", placeholder: "4096" })), field("Threads", input("lm-th", { type: "number", placeholder: "auto" })),
      field("Keep alive (minutes, -1 = forever)", input("lm-ka", { type: "number", placeholder: "5" })), loadBtn, unloadBtn));

    // preset (LM Studio preset / Ollama Modelfile)
    const p = m.preset || {};
    const saveBtn = el("button", { type: "button" }, "Save preset");
    saveBtn.addEventListener("click", () => guarded(saveBtn, async () => {
      const params = {};
      for (const k of ["temperature", "top_k", "top_p", "min_p", "repeat_penalty", "num_predict", "num_ctx"]) if (val("pp-" + k) !== "") params[k] = Number(val("pp-" + k));
      await api("PUT", `/studio/local-models/${encodeURIComponent(name)}/preset`, { system: val("pp-system") || null, template: val("pp-template"), parameters: params, stop: list("pp-stop") });
      showError("Preset saved");
    }));
    const pv = k => (p.parameters && p.parameters[k] !== undefined ? String(p.parameters[k]) : "");
    card.append(el("h2", null, "Preset"),
      field("System prompt", el("textarea", { id: "pp-system" }, p.system || "")),
      el("div", { class: "row" }, field("Chat template", select("pp-template", ["auto", "jinja", "chatml", "llama3", "mistral", "phi3", "gemma", "plain"], p.template || "auto")),
        ...["temperature", "top_k", "top_p", "min_p", "repeat_penalty", "num_predict", "num_ctx"].map(k => field(k, input("pp-" + k, { type: "number", step: "any", value: pv(k) })))),
      field("Stop sequences (comma separated)", input("pp-stop", { value: (p.stop || []).join(", ") })), saveBtn);

    // copy / quantize / delete
    const copyBtn = el("button", { type: "button", class: "ghost" }, "Copy");
    copyBtn.addEventListener("click", () => guarded(copyBtn, async () => { await api("POST", `/studio/local-models/${encodeURIComponent(name)}/copy`, { to: val("lm-copy") }); go("localmodels", null, false); }));
    const qBtn = el("button", { type: "button" }, "Quantize (C++)");
    qBtn.addEventListener("click", () => guarded(qBtn, async () => {
      await withLoader(card, "Quantizing…", () => api("POST", `/studio/local-models/${encodeURIComponent(name)}/quantize`, { target: val("lm-qt"), to: val("lm-qto") || null }));
      go("localmodels", null, false);
    }));
    const delBtn = el("button", { type: "button", class: "danger" }, "Delete");
    delBtn.addEventListener("click", () => guarded(delBtn, async () => {
      if (!confirm(`Delete ${name}?`)) return;
      await api("DELETE", `/studio/local-models/${encodeURIComponent(name)}`); go("localmodels", null, false);
    }));
    card.append(el("h2", null, "Manage"),
      el("div", { class: "row" }, field("Copy as", input("lm-copy", { placeholder: "my-model:v2" })), copyBtn),
      el("div", { class: "row" }, field("Quantize to", select("lm-qt", ["Q8_0", "Q4_0", "F16"], "Q8_0")), field("New name (optional)", input("lm-qto")), qBtn),
      el("div", { class: "row" }, delBtn),
      el("h2", null, "Modelfile"), el("pre", null, info.modelfile),
      el("h2", null, "Metadata"), el("pre", null, Object.entries(md).slice(0, 60).map(([k, v]) => `${k}: ${typeof v === "object" ? JSON.stringify(v) : v}`).join("\n")));
  },

  // ------------------------------------------------------------ chat playground (LM Studio style)
  async playground(preselect) {
    const models = await api("GET", "/studio/local-models");
    const card = el("div", { class: "card" }, el("h1", null, "Chat playground"), errorBox());
    $view.append(card);
    if (!models.length) { card.append(el("p", null, "Add a local model first."), el("button", { onclick: () => go("localmodels") }, "Local models")); return; }
    const history = [];
    const box = el("div", { class: "chat", "aria-live": "polite" });
    const stats = el("div", { class: "meta" });
    const send = el("button", { type: "submit" }, "Send");
    const stop = el("button", { type: "button", class: "ghost", disabled: true }, "Stop");
    let aborter = null;
    const opts = el("div", { class: "row" },
      field("Model", select("pg-model", models.map(m => m.name), preselect || models[0].name)),
      field("Temperature", input("pg-temp", { type: "number", step: "0.1", value: "0.7" })),
      field("Max tokens", input("pg-max", { type: "number", value: "256" })),
      field("Seed (optional)", input("pg-seed", { type: "number" })),
      field("Token saver", select("pg-save", ["on", "off"], "on")));
    const sys = el("textarea", { id: "pg-sys", placeholder: "System prompt (optional)" });
    const msg = el("textarea", { id: "pg-msg", placeholder: "Message… (Ctrl+Enter to send)" });
    msg.addEventListener("keydown", e => { if (e.key === "Enter" && e.ctrlKey) form.requestSubmit(); });
    const form = el("form", {
      onsubmit: e => {
        e.preventDefault();
        const text = val("pg-msg"); if (!text) return;
        guarded(send, async () => {
          history.push({ role: "user", content: text });
          box.append(el("div", { class: "msg user" }, text));
          msg.value = "";
          const out = el("div", { class: "msg bot" });
          const spin = loader("Thinking…");
          box.append(out, spin); box.scrollTop = box.scrollHeight;
          const messages = (val("pg-sys") ? [{ role: "system", content: val("pg-sys") }] : []).concat(history);
          const options = { temperature: Number(val("pg-temp")), num_predict: Number(val("pg-max")) };
          if (val("pg-seed") !== "") options.seed = Number(val("pg-seed"));
          stop.disabled = false;
          aborter = new AbortController();
          let reply = "";
          try {
            await postStream("/studio/playground/chat", { model: val("pg-model"), messages, options, saveTokens: val("pg-save") === "on" }, ev => {
              if (ev.type === "token") { spin.remove(); reply += ev.text; out.textContent = reply; box.scrollTop = box.scrollHeight; }
              else if (ev.type === "done") {
                const s = ev.tokenSaver;
                stats.textContent = `${ev.evalTokens} tokens · ${ev.tokensPerSecond} tok/s · first token ${ev.timeToFirstTokenMs} ms · prompt ${ev.promptTokens} (${ev.cachedTokens} cached) · ${ev.doneReason}`
                  + (s ? ` · token saver: −${s.tokensSaved} (${s.percentSaved}%)` : "");
              } else if (ev.type === "error") throw new Error(ev.message);
            }, aborter.signal);
          } catch (err) { if (err.name !== "AbortError") throw err; stats.textContent = "Stopped."; }
          finally { spin.remove(); stop.disabled = true; }
          history.push({ role: "assistant", content: reply });
        });
      }
    }, field("System", sys), box, stats, field("Message", msg), el("div", { class: "row" }, send, stop,
      el("button", { type: "button", class: "ghost", onclick: () => { history.length = 0; box.replaceChildren(); stats.textContent = ""; } }, "New chat")));
    stop.addEventListener("click", () => { if (aborter) aborter.abort(); });
    card.append(opts, form);
  },

  // ------------------------------------------------------------ browser agent (Magnitude style)
  async browser() {
    const card = el("div", { class: "card" }, el("h1", null, "Browser agent"),
      el("p", null, "Write test steps in plain English. Built-in rules run most steps with zero model tokens; a local model is asked only when a step cannot be read."),
      errorBox());
    $view.append(card);
    const status = await api("GET", "/studio/native/status");
    card.append(el("p", null, el("span", { class: "tag " + (status.browser ? "ok" : "bad") }, status.browser ? "Browser: " + status.browser : "No Chrome / Edge / Chromium found")));
    const models = await api("GET", "/studio/local-models").catch(() => []);
    const suite = el("textarea", { id: "br-suite", class: "tall" },
      "# Login works\nnav: http://localhost:5000/\ncheck: title contains Blackchamber\ncheck: page shows Sign in\ntype 'admin@test.local' into email\nextract: page title");
    const run = el("button", { type: "button" }, "Run");
    const results = el("div");
    run.addEventListener("click", () => guarded(run, async () => {
      results.replaceChildren(loader("Running in a headless browser…"));
      const table = el("table", null, el("tr", null, ["#", "Step", "Result", "Engine", "Tokens", "ms"].map(h => el("th", null, h))));
      let first = true;
      await postStream("/studio/browser/run", { suite: val("br-suite"), model: val("br-model") === "(rules only)" ? null : val("br-model") }, ev => {
        if (first) { results.replaceChildren(table); first = false; }
        if (ev.type === "step") {
          const s = ev.step;
          table.append(el("tr", null, el("td", null, String(s.index)), el("td", null, `${s.type}: ${s.text}`),
            el("td", { class: s.status === "pass" ? "ok" : "bad" }, `${s.status} — ${s.detail}${s.value ? ` → ${s.value}` : ""}`),
            el("td", null, s.engine), el("td", null, String(s.tokens)), el("td", null, String(Math.round(s.ms)))));
        } else if (ev.type === "done") {
          const r = ev.run;
          results.append(el("p", { class: r.passed ? "ok" : "bad" }, `${r.passed ? "PASSED" : "FAILED"} in ${Math.round(r.ms)} ms · model tokens used ${r.tokensUsed} · about ${r.tokensSavedEstimate} saved vs screenshot agents`));
          if (r.screenshotPngBase64) results.append(el("img", { class: "thumb", alt: "Final page", src: "data:image/png;base64," + r.screenshotPngBase64 }));
        } else if (ev.type === "error") throw new Error(ev.message);
      });
    }));
    card.append(field("Steps (nav: / act / check: / extract:)", suite),
      el("div", { class: "row" }, field("Fallback model", select("br-model", ["(rules only)"].concat(models.map(m => m.name)), "(rules only)")), run), results);
  },

  // ------------------------------------------------------------ token saver + readable search
  tokens() {
    const card = el("div", { class: "card" }, el("h1", null, "Token saver"),
      el("p", null, "Paste long context and a question. The C++ engine keeps the sentences that answer it, drops near-duplicates and fits your budget."), errorBox());
    const out = el("pre");
    const stats = el("div", { class: "meta" });
    const btn = el("button", { type: "button" }, "Compress");
    btn.addEventListener("click", () => guarded(btn, async () => {
      const r = await withLoader(card, "Compressing…", () => api("POST", "/studio/tokens/compress", { query: val("tk-q"), context: val("tk-ctx"), budget: Number(val("tk-b")) || 512 }));
      out.textContent = r.text;
      stats.textContent = `${r.tokensBefore} → ${r.tokensAfter} tokens (saved ${r.percentSaved}%)${r.native ? " · C++" : ""}`;
    }));
    const sOut = el("div");
    const sBtn = el("button", { type: "button" }, "Search");
    sBtn.addEventListener("click", () => guarded(sBtn, async () => {
      const docs = val("tk-ctx").split(/\n\s*\n/).map((t, i) => ({ id: String(i + 1), title: t.split("\n")[0].slice(0, 60), text: t }));
      const hits = await api("POST", "/studio/search/readable", { query: val("tk-q"), documents: docs, k: 8 });
      sOut.replaceChildren(...hits.map(h => {
        const p = el("p");
        // snippetHtml is HTML-encoded by the server; only <mark> tags are markup
        const frag = new DOMParser().parseFromString(`<div>${h.snippetHtml}</div>`, "text/html").body.firstChild;
        for (const n of [...frag.querySelectorAll("*")]) if (n.tagName !== "MARK") n.replaceWith(document.createTextNode(n.textContent));
        p.append(...frag.childNodes);
        return el("div", { class: "card" }, el("strong", null, `#${h.id} ${h.title}`), el("span", { class: "tag" }, "score " + h.score), p);
      }));
    }));
    card.append(field("Question / search", input("tk-q", { placeholder: "how often does the key rotate?" })),
      field("Context (blank lines split documents for search)", el("textarea", { id: "tk-ctx", class: "tall" })),
      el("div", { class: "row" }, field("Token budget", input("tk-b", { type: "number", value: "256" })), btn, sBtn), stats, out, sOut);
    $view.append(card);
  },
});

// add the tiles to the home screen
(function addTiles() {
  const home = screens.home;
  screens.home = async function () {
    await home();
    const grid = $view.querySelector(".grid");
    if (!grid) return;
    const extra = [
      ["Local models", "Ollama / LM Studio: pull, import, quantize, presets", () => go("localmodels")],
      ["Chat playground", "Stream from local GGUF models with stats", () => go("playground")],
      ["Browser agent", "Plain-English web tests, near-zero tokens", () => go("browser")],
      ["Token saver & search", "Compress context, readable highlighted search", () => go("tokens")],
    ];
    grid.prepend(...extra.map(([t, s, f]) => el("button", { class: "tile", onclick: f }, el("strong", null, t), el("small", null, s))));
  };
})();

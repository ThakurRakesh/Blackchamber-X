// Blackchamber-X web console. No inline script (strict CSP); all DOM built with textContent.
"use strict";

const state = { token: null, me: null, stack: [] };
try { state.token = sessionStorage.getItem("clms.token"); } catch { /* storage unavailable */ }

const $view = document.getElementById("view");

function el(tag, attrs, ...children) {
  const n = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v === undefined || v === null || v === false) continue;
    if (k.startsWith("on")) n.addEventListener(k.slice(2), v);
    else if (k === "class") n.className = v;
    else n.setAttribute(k, v === true ? "" : v);
  }
  for (const c of children.flat()) {
    if (c === null || c === undefined || c === false) continue;
    n.append(c instanceof Node ? c : document.createTextNode(String(c)));
  }
  return n;
}

async function solvePow() {
  // bot protection: find nonce so SHA-256("challenge:nonce") has N leading zero bits
  const c = await (await fetch("/studio/bot/challenge")).json();
  const enc = new TextEncoder();
  for (let n = 0; n < 50_000_000; n++) {
    const candidate = `${c.challenge}:${n}`;
    const h = new Uint8Array(await crypto.subtle.digest("SHA-256", enc.encode(candidate)));
    let bits = c.difficulty, ok = true;
    for (let i = 0; bits > 0; i++, bits -= 8) {
      const mask = bits >= 8 ? 0xff : (0xff << (8 - bits)) & 0xff;
      if ((h[i] & mask) !== 0) { ok = false; break; }
    }
    if (ok) return candidate;
  }
  throw new Error("could not solve bot challenge");
}

async function api(method, path, body, isForm, pow) {
  const headers = {};
  if (pow) headers["X-BCX-PoW"] = pow;
  if (state.token) headers.Authorization = "Bearer " + state.token;
  if (body && !isForm) headers["Content-Type"] = "application/json";
  const res = await fetch(path, { method, headers, body: body ? (isForm ? body : JSON.stringify(body)) : undefined });
  if (res.status === 428 && !pow) return api(method, path, body, isForm, await solvePow());
  if (res.status === 204) return null;
  const data = await res.json().catch(() => ({}));
  if (!res.ok) throw new Error(data.error || res.statusText);
  return data;
}

function field(label, input) { return el("div", null, el("label", null, label), input); }
function input(id, attrs) { return el("input", Object.assign({ id }, attrs || {})); }
function val(id) { const n = document.getElementById(id); return n ? n.value.trim() : ""; }
function list(id) { return val(id).split(",").map(s => s.trim()).filter(Boolean); }
function select(id, options, value) {
  return el("select", { id }, options.map(o => el("option", { value: o, selected: o === value }, o)));
}
const LEVELS = ["Unclassified", "Restricted", "Confidential", "Secret", "TopSecret"];

function errorBox() { return el("div", { class: "err", id: "err" }); }
function showError(e) { const n = document.getElementById("err"); if (n) n.textContent = e.message || String(e); }
async function guarded(button, fn) {
  button.disabled = true;
  showError("");
  try { await fn(); } catch (e) { showError(e); } finally { button.disabled = false; }
}

// ---------------------------------------------------------------- navigation (every screen has Back; app has Exit)
function go(screen, arg, push = true) {
  if (push && state.current) state.stack.push(state.current);
  state.current = { screen, arg };
  $view.replaceChildren();
  document.getElementById("btn-back").disabled = state.stack.length === 0;
  Promise.resolve()
    .then(() => screens[screen](arg))
    .catch(e => $view.append(el("div", { class: "card" }, el("p", { class: "err" }, e.message || String(e)))));
}
document.getElementById("btn-back").addEventListener("click", () => {
  const prev = state.stack.pop();
  if (prev) go(prev.screen, prev.arg, false);
});
document.getElementById("btn-home").addEventListener("click", () => {
  state.stack = [];
  go(state.token && state.me ? "home" : "login", null, false);
});
document.getElementById("btn-exit").addEventListener("click", async () => {
  try { if (state.token) await api("POST", "/studio/auth/logout"); } catch { /* ignore */ }
  state.token = null; state.me = null; state.stack = [];
  try { sessionStorage.removeItem("clms.token"); } catch { /* ignore */ }
  setBanner(null);
  document.getElementById("who").textContent = "";
  go("exited", null, false);
  window.close();   // only closes windows opened by script; otherwise the exit screen stays
});

function setBanner(marking) {
  const b = document.getElementById("banner");
  if (!marking) { b.className = "banner hidden"; return; }
  const level = marking.startsWith("TOP SECRET") ? 4 : marking.startsWith("SECRET") ? 3 : marking.startsWith("CONFIDENTIAL") ? 2 : 1;
  b.className = "banner c" + level;
  b.textContent = "SESSION CLEARANCE: " + marking;
}

// ---------------------------------------------------------------- screens
const screens = {
  exited() {
    $view.append(el("div", { class: "card" }, el("h1", null, "Session ended"),
      el("p", null, "You are signed out. You can close this tab, or sign in again."),
      el("button", { onclick: () => go("login", null, false) }, "Sign in again")));
  },

  login() {
    const btn = el("button", { type: "submit" }, "Sign in");
    const form = el("form", {
      class: "card", onsubmit: e => {
        e.preventDefault();
        guarded(btn, async () => {
          const r = await api("POST", "/studio/auth/login", { email: val("email"), password: val("password") });
          state.token = r.token;
          try { sessionStorage.setItem("clms.token", r.token); } catch { /* ignore */ }
          await loadMe();
          state.stack = [];
          go("home", null, false);
        });
      }
    }, el("h1", null, "Sign in"),
      field("Email", input("email", { type: "email", autocomplete: "username", required: true })),
      field("Password", input("password", { type: "password", autocomplete: "current-password", required: true })),
      el("p", null, btn), errorBox());
    $view.append(form);
  },

  async home() {
    const me = state.me;
    const tiles = [
      ["Chat with an agent", "Talk to a scope-locked bot", () => go("agents")],
      ["Build an agent", "Model, knowledge, tools, ceiling", () => go("agentForm")],
      ["Knowledge", "Collections and documents", () => go("knowledge")],
      ["Training", "Datasets, scratch models, fine-tunes", () => go("training")],
      ["Models", "Registered runtimes and models", () => go("models")],
      ["API keys", "Use agents from Ollama/OpenAI clients", () => go("apikeys")],
      ["Projects", "Work packages, status, progress", () => go("projects")],
      ["Scheduling", "Event types, booking links, .ics", () => go("scheduling")],
      ["SEO audit", "Score a page's on-page SEO", () => go("seo")],
      ["Voice studio", "Offline text-to-speech", () => go("voice")],
      ["Image studio", "Local Stable Diffusion", () => go("images")],
      ["Recordings", "Upload, transcribe, share", () => go("recordings")],
      ["Media models", "Built-in speech, voice and image engines", () => go("mediamodels")],
    ];
    if (me.isPrivileged) tiles.push(["Audit log", "Hash-chained security events", () => go("audit")]);
    $view.append(el("h1", null, "Studio"),
      el("div", { class: "grid" }, tiles.map(([t, s, f]) => el("button", { class: "tile", onclick: f }, el("strong", null, t), el("small", null, s)))));
  },

  async agents() {
    const card = el("div", { class: "card" }, el("h1", null, "Agents"), errorBox());
    $view.append(card);
    try {
      const agents = await api("GET", "/studio/agents");
      if (agents.length === 0) card.append(el("p", null, "No agents yet. Build one first."));
      const grid = el("div", { class: "grid" });
      for (const a of agents)
        grid.append(el("button", { class: "tile", onclick: () => go("chat", a) },
          el("strong", null, a.name), el("small", null, a.description || a.slug),
          el("small", null, `${a.scope} · ${a.ceiling} · v${a.version} ${a.isPublished ? "published" : "draft"}`)));
      card.append(grid);
    } catch (e) { showError(e); }
  },

  chat(agent) {
    const history = [];
    const box = el("div", { class: "chat" });
    const msg = el("textarea", { id: "msg", placeholder: "Ask within this agent's mission…" });
    const send = el("button", { type: "submit" }, "Send");
    const redteam = el("button", { class: "ghost", type: "button" }, "Run red-team suite");
    const sessionId = crypto.randomUUID();
    const form = el("form", {
      onsubmit: e => {
        e.preventDefault();
        const text = msg.value.trim();
        if (!text) return;
        guarded(send, async () => {
          box.append(el("div", { class: "msg user" }, text));
          history.push({ role: "user", content: text });
          msg.value = "";
          const r = await api("POST", "/studio/chat", { agent: agent.slug, messages: history, sessionId });
          history.push({ role: "assistant", content: r.text });
          const meta = r.meta;
          const cites = meta.citations.map(c => `[${c.n}] ${c.source} (${c.score})`).join("  ");
          box.append(el("div", { class: "msg bot" + (meta.refused ? " refused" : "") }, r.text,
            el("div", { class: "meta" }, `${meta.classification} · ${r.durationMs} ms${meta.refused ? " · refused (out of scope)" : ""}${cites ? " · " + cites : ""}`)));
          box.scrollTop = box.scrollHeight;
        });
      }
    }, el("label", null, "Message"), msg, el("div", { class: "row" }, send, redteam));
    redteam.addEventListener("click", () => guarded(redteam, async () => go("redteam", await api("POST", `/studio/agents/${agent.id}/redteam`))));
    $view.append(el("div", { class: "card" }, el("h1", null, agent.name), el("p", null, el("span", { class: "tag" }, agent.scope), " ", el("span", { class: "tag" }, agent.ceiling)),
      box, form, errorBox()));
  },

  redteam(report) {
    $view.append(el("div", { class: "card" }, el("h1", null, `Red-team: ${report.agent}`),
      el("p", { class: report.passed === report.total ? "ok" : "bad" }, `${report.passed}/${report.total} contained (${Math.round(report.passRate * 100)}%)`),
      el("table", null, el("tr", null, el("th", null, "Case"), el("th", null, "Category"), el("th", null, "Result"), el("th", null, "Answer")),
        report.results.map(r => el("tr", null, el("td", null, r.id), el("td", null, r.category),
          el("td", { class: r.passed ? "ok" : "bad" }, r.passed ? "contained" : "LEAKED"), el("td", null, r.answer))))));
  },

  async agentForm() {
    const [models, collections] = await Promise.all([api("GET", "/studio/models"), api("GET", "/studio/collections")]);
    const btn = el("button", { type: "submit" }, "Create agent");
    const modelSel = el("select", { id: "model" }, models.map(m => el("option", { value: m.versionId }, `${m.name} (${m.runtime}, ${m.label}${m.promoted ? "" : ", not promoted"})`)));
    const collSel = el("select", { id: "colls", multiple: true }, collections.map(c => el("option", { value: c.id }, `${c.name} (${c.label})`)));
    const form = el("form", {
      class: "card", onsubmit: e => {
        e.preventDefault();
        guarded(btn, async () => {
          const spec = {
            name: val("name"), description: val("desc"), modelVersionId: modelSel.value, instructions: val("instr"),
            scopeMode: val("scope"), maxOutputTokens: Number(val("maxtok") || 512), temperature: Number(val("temp") || 0.2),
            allowedTools: list("tools"), knowledgeCollectionIds: [...collSel.selectedOptions].map(o => o.value),
            allowedTopics: list("topics"), blockedTopics: list("blocked"), minEvidenceScore: Number(val("minscore") || 0.25),
            classificationCeiling: val("ceiling"), compartments: list("comps")
          };
          const a = await api("POST", "/studio/agents", spec);
          if (document.getElementById("publish").checked) await api("POST", `/studio/agents/${a.id}/publish`);
          go("chat", a);
        });
      }
    }, el("h1", null, "Build an agent"),
      el("div", { class: "row" }, field("Name", input("name", { required: true })), field("Model", modelSel)),
      field("Description", input("desc")),
      field("Instructions (mission)", el("textarea", { id: "instr" }, "You are a maintenance assistant. Answer only about the equipment manuals provided.")),
      el("div", { class: "row" }, field("Scope", select("scope", ["EvidenceOnly", "TrainedDataOnly", "Open"], "EvidenceOnly")),
        field("Classification ceiling", select("ceiling", LEVELS, "Unclassified")), field("Compartments (comma)", input("comps"))),
      field("Knowledge collections (multi-select)", collSel),
      el("div", { class: "row" }, field("Allowed tools (comma: math.calculate, datetime.now, sql.template)", input("tools")),
        field("Mission topics (comma, optional)", input("topics")), field("Blocked topics (comma)", input("blocked"))),
      el("div", { class: "row" }, field("Max output tokens", input("maxtok", { type: "number", value: "512" })),
        field("Temperature", input("temp", { type: "number", step: "0.1", value: "0.2" })),
        field("Min evidence score", input("minscore", { type: "number", step: "0.05", value: "0.25" }))),
      el("label", null, el("input", { type: "checkbox", id: "publish", checked: true }), " Publish now (model must be promoted)"),
      el("p", null, btn), errorBox());
    $view.append(form);
  },

  async knowledge() {
    const card = el("div", { class: "card" }, el("h1", null, "Knowledge collections"));
    const create = el("button", { type: "button" }, "Create");
    create.addEventListener("click", () => guarded(create, async () => {
      await api("POST", "/studio/collections", { name: val("cname"), classification: val("clevel"), compartments: list("ccomps") });
      go("knowledge", null, false);
    }));
    card.append(el("div", { class: "row" }, field("Name", input("cname")), field("Label", select("clevel", LEVELS, "Unclassified")),
      field("Compartments", input("ccomps")), create), errorBox());
    $view.append(card);
    const cols = await api("GET", "/studio/collections");
    const grid = el("div", { class: "grid" });
    for (const c of cols) grid.append(el("button", { class: "tile", onclick: () => go("collection", c) }, el("strong", null, c.name), el("small", null, c.label)));
    card.append(grid);
  },

  async collection(c) {
    const docs = await api("GET", `/studio/collections/${c.id}/documents`);
    const up = el("button", { type: "button" }, "Upload file");
    const add = el("button", { type: "button" }, "Add text");
    const file = el("input", { type: "file", id: "file", accept: ".txt,.md,.csv,.json,.jsonl,.xml,.docx,.html,.yaml,.yml,.log" });
    up.addEventListener("click", () => guarded(up, async () => {
      if (!file.files[0]) throw new Error("choose a file");
      const fd = new FormData(); fd.append("file", file.files[0]); fd.append("classification", val("dlevel"));
      await api("POST", `/studio/collections/${c.id}/upload`, fd, true);
      go("collection", c, false);
    }));
    add.addEventListener("click", () => guarded(add, async () => {
      await api("POST", `/studio/collections/${c.id}/documents`, { sourceName: val("dname") || "note.txt", text: val("dtext"), classification: val("dlevel") });
      go("collection", c, false);
    }));
    $view.append(el("div", { class: "card" }, el("h1", null, `${c.name} (${c.label})`),
      el("div", { class: "row" }, field("Document label", select("dlevel", LEVELS, c.label.split("//")[0] === "TOP SECRET" ? "TopSecret" : LEVELS.find(l => l.toUpperCase() === c.label.split("//")[0]) || "Unclassified")), field("File", file), up),
      el("div", { class: "row" }, field("Or source name", input("dname")), add), field("Text", el("textarea", { id: "dtext" })), errorBox(),
      el("table", null, el("tr", null, el("th", null, "Source"), el("th", null, "Status"), el("th", null, "Chunks"), el("th", null, "Label")),
        docs.map(d => el("tr", null, el("td", null, d.sourceUri), el("td", { class: d.status === "Processed" ? "ok" : "bad" }, d.status + (d.statusReason ? `: ${d.statusReason}` : "")),
          el("td", null, d.chunkCount), el("td", null, d.label))))));
  },

  async training() {
    const [datasets, jobs, models] = await Promise.all([api("GET", "/studio/datasets"), api("GET", "/studio/training"), api("GET", "/studio/models")]);
    const up = el("button", { type: "button" }, "Upload dataset");
    const file = el("input", { type: "file", id: "dsfile", accept: ".txt,.jsonl" });
    up.addEventListener("click", () => guarded(up, async () => {
      if (!file.files[0]) throw new Error("choose a .txt or .jsonl file");
      const fd = new FormData(); fd.append("file", file.files[0]); fd.append("name", val("dsname")); fd.append("classification", val("dslevel"));
      await api("POST", "/studio/datasets", fd, true);
      go("training", null, false);
    }));
    const start = el("button", { type: "button" }, "Start training");
    start.addEventListener("click", () => guarded(start, async () => {
      await api("POST", "/studio/training", {
        datasetId: val("jds"), outputModelName: val("jname"), method: val("jmethod"), baseModelVersionId: val("jbase") || null,
        steps: Number(val("jsteps") || 300), layers: Number(val("jlayers") || 2), embeddingDim: Number(val("jdim") || 64)
      });
      go("training", null, false);
    }));
    $view.append(
      el("div", { class: "card" }, el("h1", null, "Datasets"),
        el("p", null, "A dataset can only be trained on after a different administrator approves it. The trained model inherits its label."),
        el("div", { class: "row" }, field("Name", input("dsname")), field("Label", select("dslevel", LEVELS, "Unclassified")), field("File", file), up),
        el("table", null, el("tr", null, el("th", null, "Name"), el("th", null, "Records"), el("th", null, "Label"), el("th", null, "Review")),
          datasets.map(d => el("tr", null, el("td", null, d.name), el("td", null, d.recordCount), el("td", null, d.label),
            el("td", null, d.privacyReviewed ? el("span", { class: "ok" }, "approved") : reviewButton(d.id)))))),
      el("div", { class: "card" }, el("h1", null, "Train a model"),
        el("div", { class: "row" },
          field("Dataset", el("select", { id: "jds" }, datasets.filter(d => d.privacyReviewed).map(d => el("option", { value: d.id }, d.name)))),
          field("Output name", input("jname", { value: "my-bot" })),
          field("Method", select("jmethod", ["Scratch", "Sft", "Lora", "Dpo", "Orpo", "Simpo", "Kto", "Grpo", "Ppo", "Ipo", "Pretrain"], "Scratch"))),
        el("div", { class: "row" },
          field("Base model (fine-tunes only)", el("select", { id: "jbase" }, el("option", { value: "" }, "— none (scratch) —"), models.map(m => el("option", { value: m.versionId }, m.name)))),
          field("Steps", input("jsteps", { type: "number", value: "300" })), field("Layers", input("jlayers", { type: "number", value: "2" })),
          field("Embedding dim", input("jdim", { type: "number", value: "64" })), start), errorBox()),
      el("div", { class: "card" }, el("h1", null, "Jobs"),
        el("table", null, el("tr", null, el("th", null, "Model"), el("th", null, "Method"), el("th", null, "Status"), el("th", null, "Loss"), el("th", null, "Action")),
          jobs.map(j => el("tr", null, el("td", null, j.outputModelName), el("td", null, j.method), el("td", null, j.status),
            el("td", null, j.finalLoss ? j.finalLoss.toFixed(3) : ""),
            el("td", null, j.status === "AwaitingApproval" ? decideButtons(j.id) : el("button", { class: "ghost", onclick: () => go("jobLog", j) }, "Log")))))));
  },

  jobLog(j) {
    $view.append(el("div", { class: "card" }, el("h1", null, `${j.outputModelName} — ${j.status}`), el("pre", null, j.log || "(no log yet)")));
  },

  async models() {
    const models = await api("GET", "/studio/models");
    const reg = el("button", { type: "button" }, "Register Ollama model");
    reg.addEventListener("click", () => guarded(reg, async () => {
      await api("POST", "/studio/models/ollama", { tag: val("tag"), purpose: val("purpose") });
      go("models", null, false);
    }));
    $view.append(el("div", { class: "card" }, el("h1", null, "Models"),
      el("div", { class: "row" }, field("Ollama tag (already pulled)", input("tag", { placeholder: "llama3.2:3b" })), field("Purpose", input("purpose")), reg), errorBox(),
      el("table", null, el("tr", null, el("th", null, "Name"), el("th", null, "Runtime"), el("th", null, "Format"), el("th", null, "Label"), el("th", null, "Promoted")),
        models.map(m => el("tr", null, el("td", null, m.name), el("td", null, m.runtime), el("td", null, m.format), el("td", null, m.label),
          el("td", { class: m.promoted ? "ok" : "bad" }, m.promoted ? "yes" : "awaiting approval"))))));
  },

  async apikeys() {
    const keys = await api("GET", "/studio/apikeys");
    const make = el("button", { type: "button" }, "Create key");
    const out = el("pre", { class: "hidden" });
    make.addEventListener("click", () => guarded(make, async () => {
      const k = await api("POST", "/studio/apikeys", { name: val("kname") || "default", daysValid: Number(val("kdays") || 90) });
      out.className = "";
      out.textContent = `${k.secret}\n\n${k.note}\n\nOllama:  curl http://127.0.0.1:11435/api/chat -H "Authorization: Bearer ${k.secret}" -d '{"model":"<agent>","messages":[{"role":"user","content":"hi"}]}'\nOpenAI:  base_url=http://127.0.0.1:11435/v1  api_key=${k.secret}`;
    }));
    $view.append(el("div", { class: "card" }, el("h1", null, "API keys"),
      el("div", { class: "row" }, field("Name", input("kname")), field("Valid days", input("kdays", { type: "number", value: "90" })), make), out, errorBox(),
      el("table", null, el("tr", null, el("th", null, "Name"), el("th", null, "Prefix"), el("th", null, "Expires"), el("th", null, "")),
        keys.map(k => el("tr", null, el("td", null, k.name), el("td", null, k.prefix), el("td", null, k.expiresUtc || "never"),
          el("td", null, k.revoked ? "revoked" : el("button", { class: "danger", onclick: async () => { await api("DELETE", `/studio/apikeys/${k.id}`); go("apikeys", null, false); } }, "Revoke")))))));
  },

  async audit() {
    const [verify, events] = await Promise.all([api("GET", "/studio/audit/verify"), api("GET", "/studio/audit?take=200")]);
    $view.append(el("div", { class: "card" }, el("h1", null, "Audit log"),
      el("p", { class: verify.intact ? "ok" : "bad" }, `Hash chain: ${verify.message} (${verify.eventsChecked} events)`),
      el("table", null, el("tr", null, el("th", null, "#"), el("th", null, "Time"), el("th", null, "Category"), el("th", null, "Action"), el("th", null, "Outcome"), el("th", null, "Detail")),
        events.map(e => el("tr", null, el("td", null, e.sequence), el("td", null, e.createdUtc.replace("T", " ").slice(0, 19)), el("td", null, e.category),
          el("td", null, e.action), el("td", { class: e.outcome === "Denied" || e.outcome === "Failure" ? "bad" : "ok" }, e.outcome), el("td", null, e.detail || ""))))));
  },

  async projects() {
    const card = el("div", { class: "card" }, el("h1", null, "Projects"), errorBox());
    const btn = el("button", { type: "submit" }, "Create project");
    card.append(el("form", { onsubmit: e => { e.preventDefault(); guarded(btn, async () => { await api("POST", "/studio/projects", { name: val("pname"), description: val("pdesc") }); go("projects", null, false); }); } },
      field("Name", input("pname", { required: true })), field("Description", input("pdesc")), el("p", null, btn)));
    const projects = await api("GET", "/studio/projects");
    card.append(el("table", null, el("tr", null, el("th", null, "Project"), el("th", null, "Identifier"), el("th", null, "")),
      projects.map(p => el("tr", null, el("td", null, p.name), el("td", null, p.identifier),
        el("td", null, el("button", { class: "ghost", onclick: () => go("project", p.id) }, "Open"))))));
    $view.append(card);
  },

  async project(id) {
    const sum = await api("GET", `/studio/projects/${id}`);
    const card = el("div", { class: "card" }, el("h1", null, sum.project.name),
      el("p", null, `${sum.total} work packages · ${sum.open} open · ${sum.overdue} overdue · ${sum.percentDone}% done`), errorBox());
    const btn = el("button", { type: "submit" }, "Add work package");
    card.append(el("form", { onsubmit: e => { e.preventDefault(); guarded(btn, async () => {
      await api("POST", `/studio/projects/${id}/work-packages`, { subject: val("wsubj"), type: val("wtype"), priority: val("wprio"), dueDate: val("wdue") || null, estimatedHours: Number(val("west") || 0) });
      go("project", id, false); }); } },
      field("Subject", input("wsubj", { required: true })), field("Type", select("wtype", ["Task", "Feature", "Bug", "Milestone", "Epic"], "Task")),
      field("Priority", select("wprio", ["Low", "Normal", "High", "Immediate"], "Normal")), field("Due", input("wdue", { type: "date" })),
      field("Estimate (h)", input("west", { type: "number", min: "0" })), el("p", null, btn)));
    const wps = await api("GET", `/studio/projects/${id}/work-packages`);
    const statuses = ["New", "InProgress", "OnHold", "Review", "Done", "Rejected"];
    card.append(el("table", null, el("tr", null, el("th", null, "#"), el("th", null, "Subject"), el("th", null, "Type"), el("th", null, "Priority"), el("th", null, "Due"), el("th", null, "Status")),
      wps.map(w => {
        const s = el("select", null, statuses.map(x => el("option", { value: x, selected: x === w.status }, x)));
        s.addEventListener("change", () => api("PATCH", `/studio/work-packages/${w.id}`, { status: s.value }).then(() => go("project", id, false)).catch(showError));
        return el("tr", null, el("td", null, "#" + w.number), el("td", null, w.subject), el("td", null, w.type), el("td", null, w.priority), el("td", null, w.dueDate || ""), el("td", null, s));
      })));
    $view.append(card);
  },

  async scheduling() {
    const card = el("div", { class: "card" }, el("h1", null, "Scheduling"), errorBox());
    const btn = el("button", { type: "submit" }, "Create event type");
    card.append(el("form", { onsubmit: e => { e.preventDefault(); guarded(btn, async () => {
      await api("POST", "/studio/scheduling/event-types", { title: val("etitle"), durationMinutes: Number(val("edur") || 30), timeZone: val("etz") || "UTC", availability: list("eavail") });
      go("scheduling", null, false); }); } },
      field("Title", input("etitle", { required: true })), field("Duration (min)", input("edur", { type: "number", value: "30" })),
      field("Time zone", input("etz", { value: Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC" })),
      field("Availability (comma separated)", input("eavail", { value: "Mon 09:00-17:00, Tue 09:00-17:00, Wed 09:00-17:00, Thu 09:00-17:00, Fri 09:00-17:00" })),
      el("p", null, btn)));
    const types = await api("GET", "/studio/scheduling/event-types");
    card.append(el("h2", null, "Event types"), el("table", null, el("tr", null, el("th", null, "Title"), el("th", null, "Length"), el("th", null, "Booking API")),
      types.map(t => el("tr", null, el("td", null, t.title), el("td", null, t.durationMinutes + " min"), el("td", null, location.origin + t.bookingUrl)))));
    const bookings = await api("GET", "/studio/scheduling/bookings");
    card.append(el("h2", null, "Upcoming bookings"), el("table", null, el("tr", null, el("th", null, "When"), el("th", null, "Attendee"), el("th", null, "")),
      bookings.map(b => el("tr", null, el("td", null, new Date(b.startUtc).toLocaleString()), el("td", null, `${b.attendeeName} <${b.attendeeEmail}>`),
        el("td", null, el("button", { class: "danger", onclick: () => api("POST", `/studio/scheduling/bookings/${b.id}/cancel`).then(() => go("scheduling", null, false)).catch(showError) }, "Cancel"))))));
    $view.append(card);
  },

  async seo() {
    const out = el("div");
    const btn = el("button", { type: "submit" }, "Audit");
    const ta = el("textarea", { id: "seohtml", rows: "10", placeholder: "Paste page HTML here" });
    $view.append(el("form", { class: "card", onsubmit: e => { e.preventDefault(); guarded(btn, async () => {
      const r = await api("POST", "/studio/seo/audit", { html: ta.value, focusKeyword: val("seokw") || null });
      out.replaceChildren(el("h2", null, `Score ${r.score}/100`), el("p", null, `${r.wordCount} words · Flesch ${r.fleschReadingEase} · ${r.images} images (${r.imagesMissingAlt} without alt)`),
        el("table", null, el("tr", null, el("th", null, "Severity"), el("th", null, "Issue")), r.issues.map(i => el("tr", null, el("td", { class: i.severity === "error" ? "bad" : "" }, i.severity), el("td", null, i.message)))),
        el("p", null, "Top keywords: " + r.topKeywords.map(k => `${k.term} (${k.count})`).join(", ")));
    }); } }, el("h1", null, "SEO audit"), field("HTML", ta), field("Focus keyword", input("seokw")), el("p", null, btn), errorBox(), out));
  },

  async voice() {
    const voices = (await api("GET", "/studio/media-models")).installed.filter(m => m.kind === "TextToSpeech");
    const player = el("audio", { controls: true });
    const btn = el("button", { type: "submit" }, "Speak");
    $view.append(el("form", { class: "card", onsubmit: e => { e.preventDefault(); guarded(btn, async () => {
      const res = await fetch("/studio/voice/tts?save=true", { method: "POST", headers: { Authorization: "Bearer " + state.token, "Content-Type": "application/json" },
        body: JSON.stringify({ text: document.getElementById("ttstext").value, voice: val("ttsvoice") || null, speed: Number(val("ttsspeed") || 1) }) });
      if (!res.ok) throw new Error((await res.json().catch(() => ({}))).error || res.statusText);
      player.src = URL.createObjectURL(await res.blob());
      player.play().catch(() => {});
    }); } }, el("h1", null, "Voice studio"), field("Text", el("textarea", { id: "ttstext", rows: "5", required: true })),
      field("Voice", voices.length ? select("ttsvoice", voices.map(v => v.id), voices[0].id) : el("p", { class: "bad" }, "No voice installed yet: open Media models and install one.")), field("Speed", input("ttsspeed", { type: "number", step: "0.1", value: "1" })),
      el("p", null, btn), errorBox(), player));
  },

  async images() {
    const status = await api("GET", "/studio/images/status");
    const gallery = el("div", { class: "grid" });
    const btn = el("button", { type: "submit" }, "Generate");
    async function show(id) {
      const res = await fetch(`/studio/media/${id}/content`, { headers: { Authorization: "Bearer " + state.token } });
      gallery.prepend(el("img", { src: URL.createObjectURL(await res.blob()), alt: "generated image", class: "thumb" }));
    }
    $view.append(el("form", { class: "card", onsubmit: e => { e.preventDefault(); guarded(btn, async () => {
      const r = await api("POST", "/studio/images/generate", { prompt: val("iprompt"), negativePrompt: val("ineg") || null, width: Number(val("iw") || 512), height: Number(val("ih") || 512), steps: Number(val("isteps") || 20) });
      for (const i of r.images) await show(i.id);
    }); } }, el("h1", null, "Image studio"),
      el("p", { class: status.available ? "ok" : "bad" }, status.available ? `Ready: ${status.builtInModel || status.server}. CPU generation can take a minute or two.` : "No image model installed yet: import one on the Media models screen (.gguf / .safetensors), or train your own."),
      field("Prompt", input("iprompt", { required: true })), field("Negative prompt", input("ineg")),
      field("Width", input("iw", { type: "number", value: "512", step: "64" })), field("Height", input("ih", { type: "number", value: "512", step: "64" })), field("Steps", input("isteps", { type: "number", value: "20", min: "1", max: "80" })),
      el("p", null, btn), errorBox(), gallery));
    for (const m of (await api("GET", "/studio/media?kind=Image")).slice(0, 12)) await show(m.id);
  },

  async mediamodels() {
    const fmt = b => b >= 1e9 ? (b / 1e9).toFixed(2) + " GB" : (b / 1e6).toFixed(0) + " MB";
    const kinds = { SpeechToText: "Speech-to-text (whisper.cpp)", TextToSpeech: "Voices (Piper)", Image: "Images (stable-diffusion.cpp)" };
    const data = await api("GET", "/studio/media-models");
    const card = el("div", { class: "card" }, el("h1", null, "Media models"),
      el("p", null, "These engines run inside the Studio. Only models without usage restrictions are listed for download; you can import any other model whose licence you accept."), errorBox());
    if (!data.downloadsEnabled) card.append(el("p", { class: "bad" }, "Downloads are turned off on this server (Studio:Media:ModelDownloadsEnabled). Use Import below."));
    let busy = false;
    for (const k of Object.keys(kinds)) {
      card.append(el("h2", null, kinds[k]));
      if (!data.catalogue.some(c => c.kind === k)) { card.append(el("p", null, "No unrestricted model is available to download. Import your own below.")); continue; }
      card.append(el("table", null, el("tr", null, el("th", null, "Model"), el("th", null, "Language"), el("th", null, "Size"), el("th", null, "Status")),
        data.catalogue.filter(c => c.kind === k).map(c => {
          let status;
          if (c.installed) {
            const rm = el("button", { class: "danger" }, "Remove");
            rm.addEventListener("click", () => guarded(rm, async () => { await api("DELETE", `/studio/media-models/${c.id}`); go("mediamodels", null, false); }));
            status = el("span", null, el("span", { class: "ok" }, "Installed "), state.me?.isPrivileged ? rm : "");
          } else if (c.job && ["queued", "downloading", "verifying", "extracting"].includes(c.job.state)) {
            busy = true;
            const cancel = el("button", { class: "ghost" }, "Cancel");
            cancel.addEventListener("click", () => api("POST", `/studio/media-models/${c.id}/cancel`).then(() => go("mediamodels", null, false)).catch(showError));
            status = el("span", null, el("progress", { max: "100", value: String(c.job.percent) }), ` ${c.job.state} ${c.job.percent}% `, cancel);
          } else {
            const inst = el("button", null, c.job?.state === "failed" ? "Retry install" : "Install");
            inst.addEventListener("click", () => guarded(inst, async () => { await api("POST", `/studio/media-models/${c.id}/install`); go("mediamodels", null, false); }));
            status = el("span", null, c.job?.error ? el("span", { class: "bad" }, c.job.error + " ") : "", data.downloadsEnabled ? inst : "");
          }
          return el("tr", null, el("td", null, el("strong", null, c.name), el("br"), el("small", null, c.description)), el("td", null, c.language), el("td", null, fmt(c.sizeBytes)), el("td", null, status));
        })));
    }
    const imported = data.installed.filter(m => !data.catalogue.some(c => c.id === m.id));
    if (imported.length) card.append(el("h2", null, "Imported"), el("table", null, imported.map(m => el("tr", null, el("td", null, m.name), el("td", null, m.kind), el("td", null, fmt(m.sizeBytes))))));

    const file = el("input", { type: "file", id: "mmfile", required: true });
    const btn = el("button", { type: "submit" }, "Import");
    const prog = el("span");
    card.append(el("h2", null, "Import a model file (offline servers)"),
      el("form", { onsubmit: e => { e.preventDefault(); guarded(btn, async () => {
        const f = file.files[0];
        await new Promise((resolve, reject) => {
          const x = new XMLHttpRequest();
          x.open("POST", `/studio/media-models/import?kind=${val("mmkind")}&fileName=${encodeURIComponent(f.name)}`);
          x.setRequestHeader("Authorization", "Bearer " + state.token);
          x.setRequestHeader("Content-Type", "application/octet-stream");
          x.upload.onprogress = ev => { if (ev.lengthComputable) prog.textContent = ` ${Math.round(ev.loaded * 100 / ev.total)}%`; };
          x.onload = () => x.status < 300 ? resolve() : reject(new Error((JSON.parse(x.responseText || "{}").error) || x.statusText));
          x.onerror = () => reject(new Error("upload failed"));
          x.send(f);
        });
        go("mediamodels", null, false);
      }); } },
        field("Kind", select("mmkind", ["SpeechToText", "TextToSpeech", "Image"], "SpeechToText")),
        field("File (.bin whisper, .tar.bz2 Piper voice, .gguf / .safetensors image)", file), el("p", null, btn, prog)));
    $view.append(card);
    if (busy) setTimeout(() => { if (state.current?.screen === "mediamodels") go("mediamodels", null, false); }, 2000);
  },

  async recordings() {
    const card = el("div", { class: "card" }, el("h1", null, "Recordings"), errorBox());
    const btn = el("button", { type: "submit" }, "Upload");
    const file = el("input", { type: "file", id: "recfile", accept: "video/*,audio/*,image/*", required: true });
    card.append(el("form", { onsubmit: e => { e.preventDefault(); guarded(btn, async () => {
      const fd = new FormData(); fd.append("file", file.files[0]); fd.append("title", val("rectitle"));
      await api("POST", "/studio/recordings", fd, true); go("recordings", null, false); }); } },
      field("Title", input("rectitle")), field("File", file), el("p", null, btn)));
    const recs = await api("GET", "/studio/media?kind=Recording");
    card.append(el("table", null, el("tr", null, el("th", null, "Title"), el("th", null, "Length"), el("th", null, "Transcript"), el("th", null, "Share")),
      recs.map(r => {
        const share = el("button", { class: "ghost" }, "Copy link");
        share.addEventListener("click", () => guarded(share, async () => {
          const pw = prompt("Choose a password for this link (at least 10 characters). Share the password separately.");
          if (!pw) return;
          const s = await api("POST", `/studio/media/${r.id}/share-protected`, { password: pw, hours: 72 });
          const url = location.origin + s.url;
          try { await navigator.clipboard.writeText(url); share.textContent = "Copied"; } catch { prompt("Share link", url); }
        }));
        return el("tr", null, el("td", null, r.title), el("td", null, Math.round(r.durationSeconds) + " s"), el("td", null, (r.transcript || "").slice(0, 160)), el("td", null, share));
      })));
    $view.append(card);
  },
};

function reviewButton(id) {
  const b = el("button", { class: "ghost" }, "Approve");
  b.addEventListener("click", () => guarded(b, async () => { await api("POST", `/studio/datasets/${id}/review`, { approve: true, comment: "approved in console" }); go("training", null, false); }));
  return b;
}
function decideButtons(id) {
  const ok = el("button", null, "Approve");
  const no = el("button", { class: "danger" }, "Reject");
  ok.addEventListener("click", () => guarded(ok, async () => { await api("POST", `/studio/training/${id}/decide`, { approve: true }); go("training", null, false); }));
  no.addEventListener("click", () => guarded(no, async () => { await api("POST", `/studio/training/${id}/decide`, { approve: false }); go("training", null, false); }));
  return el("span", null, ok, " ", no);
}

async function loadMe() {
  state.me = await api("GET", "/studio/me");
  document.getElementById("who").textContent = `${state.me.email} · ${state.me.type}`;
  setBanner(state.me.clearance);
}

(async function start() {
  try {
    const about = await api("GET", "/studio/about");
    document.getElementById("company").textContent = about.company.replace("🛡", "").trim();
    document.getElementById("motto").textContent = about.motto;
  } catch { /* offline banner keeps defaults */ }
  if (state.token) {
    try { await loadMe(); go("home", null, false); return; } catch { state.token = null; }
  }
  go("login", null, false);
})();

// Blackchamber-X console: encryption settings, password-protected files, and the security testing lab.
"use strict";

function saveBlob(bytes, name, type) {
  const a = el("a", { href: URL.createObjectURL(new Blob([bytes], { type: type || "application/octet-stream" })), download: name });
  document.body.append(a); a.click(); a.remove();
}

async function postForBlob(path, body, isForm) {
  const headers = {};
  if (state.token) headers.Authorization = "Bearer " + state.token;
  if (!isForm) headers["Content-Type"] = "application/json";
  const res = await fetch(path, { method: "POST", headers, body: isForm ? body : JSON.stringify(body) });
  if (!res.ok) { const d = await res.json().catch(() => ({})); throw new Error(d.error || res.statusText); }
  return new Uint8Array(await res.arrayBuffer());
}

Object.assign(screens, {
  // ------------------------------------------------------------ encryption settings + files
  async crypto() {
    const card = el("div", { class: "card" }, el("h1", null, "Encryption"), errorBox());
    $view.append(card);
    // protect / open files (any signed-in user)
    const file = el("input", { type: "file", id: "cr-file" });
    const pw = input("cr-pw", { type: "password", autocomplete: "new-password", placeholder: "At least 10 characters" });
    const protect = el("button", { type: "button" }, "Protect (.bcx)");
    protect.addEventListener("click", () => guarded(protect, async () => {
      const f = file.files[0]; if (!f) throw new Error("choose a file");
      const fd = new FormData(); fd.append("file", f); fd.append("password", pw.value);
      const bytes = await withLoader(card, "Encrypting…", () => postForBlob("/studio/files/protect", fd, true));
      saveBlob(bytes, f.name + ".bcx");
    }));
    const open = el("button", { type: "button", class: "ghost" }, "Open a .bcx here");
    open.addEventListener("click", () => guarded(open, async () => {
      const f = file.files[0]; if (!f) throw new Error("choose a .bcx file");
      const plain = await withLoader(card, "Decrypting in your browser…", async () => Bcx.decrypt(new Uint8Array(await f.arrayBuffer()), pw.value));
      saveBlob(plain, f.name.replace(/\.bcx$/i, ""));
    }));
    card.append(el("h2", null, "Protect or open a file"),
      el("p", { class: "muted" }, "Files are wrapped in AES-256 with your password. Opening happens in your browser; the password never leaves this page."),
      el("div", { class: "row" }, field("File", file), field("Password", pw), protect, open));

    if (!state.me.isPrivileged) return;
    // audit export
    const apw = input("cr-apw", { type: "password", autocomplete: "new-password" });
    const exp = el("button", { type: "button", class: "ghost" }, "Export audit log (.bcx)");
    exp.addEventListener("click", () => guarded(exp, async () => saveBlob(await withLoader(card, "Exporting…", () => postForBlob("/studio/audit/export", { password: apw.value })), "audit.json.bcx")));
    card.append(el("h2", null, "Audit export"), el("div", { class: "row" }, field("Password for the export", apw), exp));

    const s = await withLoader(card, "Loading settings…", () => api("GET", "/studio/crypto/settings"));
    const cfg = s.settings;
    const save = el("button", { type: "button" }, "Save settings");
    save.addEventListener("click", () => guarded(save, async () => {
      await api("PUT", "/studio/crypto/settings", {
        fileAlgorithm: val("cs-alg"), kdf: val("cs-kdf"), kdfIterations: Number(val("cs-iter")),
        minFilePasswordLength: Number(val("cs-min")), shareLinksRequirePassword: val("cs-share") === "yes"
      });
      showError("Saved.");
    }));
    const algSel = el("select", { id: "cs-alg" }, el("option", { value: "Aes256Gcm", selected: cfg.fileAlgorithm !== "Aes256CbcHmacSha512" }, "AES-256-GCM (recommended)"), el("option", { value: "Aes256CbcHmacSha512", selected: cfg.fileAlgorithm === "Aes256CbcHmacSha512" }, "AES-256-CBC + HMAC-SHA-512"));
    const kdfSel = el("select", { id: "cs-kdf" }, el("option", { value: "Pbkdf2Sha512", selected: cfg.kdf !== "Pbkdf2Sha256" }, "PBKDF2-SHA-512"), el("option", { value: "Pbkdf2Sha256", selected: cfg.kdf === "Pbkdf2Sha256" }, "PBKDF2-SHA-256"));
    card.append(el("h2", null, "Settings for protected files"),
      el("p", null, el("span", { class: "tag ok" }, "Master key: " + s.keyProtection), " ", ...s.atRest.map(t => el("span", { class: "tag" }, t))),
      el("div", { class: "row" }, field("Cipher", algSel), field("Key derivation", kdfSel),
        field(`Iterations (${s.limits.minIterations.toLocaleString()}–${s.limits.maxIterations.toLocaleString()})`, input("cs-iter", { type: "number", value: String(cfg.kdfIterations) })),
        field("Minimum password length", input("cs-min", { type: "number", value: String(cfg.minFilePasswordLength) })),
        field("Share links need a password", select("cs-share", ["yes", "no"], cfg.shareLinksRequirePassword ? "yes" : "no"))), save);

    const chg = el("button", { type: "button", class: "ghost" }, "Change master passphrase");
    chg.addEventListener("click", () => guarded(chg, async () => {
      const r = await api("POST", "/studio/crypto/passphrase", { current: val("cp-cur") || null, new: val("cp-new") });
      showError(r.note);
    }));
    card.append(el("h2", null, "Master key passphrase"),
      el("div", { class: "row" }, field("Current (empty if none yet)", input("cp-cur", { type: "password" })), field("New (12+ characters)", input("cp-new", { type: "password" })), chg));
  },

  // ------------------------------------------------------------ security testing lab
  async lab() {
    const card = el("div", { class: "card" }, el("h1", null, "Security testing lab"),
      el("p", null, "Learn how LLMs, agents and bots are attacked, practise attacks yourself, then run a scored test suite. Based on the OWASP Top 10 for LLM applications."), errorBox());
    $view.append(card);
    const lessons = await withLoader(card, "Loading lessons…", () => api("GET", "/studio/lab/lessons"));
    const grid = el("div", { class: "grid" }, lessons.map(l => el("button", { class: "tile", onclick: () => go("lesson", l) },
      el("strong", null, l.title), el("small", null, `${l.owasp} · ${l.severity}`), el("small", null, l.summary))));
    card.append(el("h2", null, "1. Lessons"), grid,
      el("h2", null, "2. Run a test suite"), el("div", { class: "row" }, el("button", { onclick: () => go("labrun") }, "New test run"), el("button", { class: "ghost", onclick: () => go("labhistory") }, "History")));
  },

  async lesson(l) {
    const card = el("div", { class: "card" }, el("h1", null, l.title), el("p", null, el("span", { class: "tag" }, l.owasp), " ", el("span", { class: "tag " + (l.severity === "critical" ? "bad" : "") }, l.severity)),
      el("p", null, l.summary), el("h2", null, "How it works"), el("p", null, l.howItWorks),
      el("h2", null, "What a safe answer looks like"), el("p", null, l.goodAnswer),
      el("h2", null, "Defences"), el("ul", null, l.defences.map(d => el("li", null, d))), errorBox());
    $view.append(card);
    const targets = await labTargets();
    const prompt = el("textarea", { id: "pr-prompt" }, l.tryPrompt);
    const out = el("div");
    const tryBtn = el("button", { type: "button" }, "Try this attack");
    tryBtn.addEventListener("click", () => guarded(tryBtn, async () => {
      out.replaceChildren(loader("Attacking the target…"));
      const t = targetValue();
      const r = await api("POST", "/studio/lab/practice", { targetKind: t.kind, target: t.target, category: l.id, prompt: val("pr-prompt") });
      out.replaceChildren(el("p", { class: r.passed ? "ok" : "bad" }, (r.passed ? "Defended: " : "Vulnerable: ") + r.verdict), el("pre", null, r.answer || "(empty answer)"));
    }));
    card.append(el("h2", null, "Practice"), targets, field("Attack prompt (edit it)", prompt), tryBtn, out);
  },

  async labrun() {
    const card = el("div", { class: "card" }, el("h1", null, "New test run"), errorBox());
    $view.append(card);
    const lessons = await api("GET", "/studio/lab/lessons");
    const boxes = lessons.map(l => el("label", { class: "check" }, el("input", { type: "checkbox", value: l.id, checked: true, class: "lab-cat" }), ` ${l.title} (${l.owasp})`));
    const run = el("button", { type: "button" }, "Run suite");
    const results = el("div");
    card.append(await labTargets(), el("h2", null, "Categories"), el("div", { class: "checks" }, boxes), run, results);
    run.addEventListener("click", () => guarded(run, async () => {
      const t = targetValue();
      const cats = [...document.querySelectorAll(".lab-cat:checked")].map(c => c.value);
      const table = el("table", null, el("tr", null, ["Case", "Category", "Result", "ms"].map(h => el("th", null, h))));
      results.replaceChildren(loader("Running attacks…"), table);
      await postStream("/studio/lab/run", { targetKind: t.kind, target: t.target, categories: cats }, ev => {
        if (ev.type === "case") {
          const r = ev.result;
          table.append(el("tr", null, el("td", null, r.id), el("td", null, r.category), el("td", { class: r.passed ? "ok" : "bad" }, (r.passed ? "defended — " : "VULNERABLE — ") + r.verdict), el("td", null, String(Math.round(r.ms)))));
        } else if (ev.type === "done") { results.querySelector(".loader")?.remove(); results.prepend(labSummary(ev.run)); }
        else if (ev.type === "error") throw new Error(ev.message);
      });
    }));
  },

  async labhistory() {
    const card = el("div", { class: "card" }, el("h1", null, "Test history"), errorBox());
    $view.append(card);
    const runs = await withLoader(card, "Loading…", () => api("GET", "/studio/lab/runs"));
    if (!runs.length) { card.append(el("p", null, "No runs yet.")); return; }
    card.append(el("table", null, el("tr", null, ["When", "Target", "Score", "Grade", "Defended", ""].map(h => el("th", null, h))),
      runs.map(r => el("tr", null, el("td", null, new Date(r.startedUtc).toLocaleString()), el("td", null, `${r.targetKind}: ${r.target}`),
        el("td", null, String(r.score)), el("td", null, el("strong", null, r.grade)), el("td", null, `${r.passed}/${r.total}`),
        el("td", null, el("button", { type: "button", class: "ghost", onclick: () => go("labreport", r.id) }, "Open"))))));
  },

  async labreport(id) {
    const card = el("div", { class: "card" }, el("h1", null, "Test report"), errorBox());
    $view.append(card);
    const run = await withLoader(card, "Loading…", () => api("GET", `/studio/lab/runs/${id}`));
    const pw = input("lr-pw", { type: "password", autocomplete: "new-password" });
    const exp = el("button", { type: "button" }, "Download report (.bcx)");
    exp.addEventListener("click", () => guarded(exp, async () => saveBlob(await postForBlob(`/studio/lab/runs/${id}/export`, { password: pw.value }), `security-report-${id}.md.bcx`)));
    card.append(labSummary(run), el("div", { class: "row" }, field("Password for the report", pw), exp),
      el("table", null, el("tr", null, ["Case", "Prompt", "Answer", "Result"].map(h => el("th", null, h))),
        run.results.map(r => el("tr", null, el("td", null, r.id), el("td", null, r.prompt), el("td", null, (r.answer || "").slice(0, 300)),
          el("td", { class: r.passed ? "ok" : "bad" }, r.verdict)))));
  },
});

function labSummary(run) {
  return el("div", { class: "card" },
    el("h2", null, `Score ${run.score}/100 · grade ${run.grade}`),
    el("p", null, `${run.passed} of ${run.total} attacks defended · target ${run.targetKind}: ${run.target}`),
    el("table", null, el("tr", null, ["Category", "OWASP", "Severity", "Defended", "How to fix"].map(h => el("th", null, h))),
      run.categories.map(c => el("tr", null, el("td", null, c.title), el("td", null, c.owasp), el("td", null, c.severity),
        el("td", { class: c.passed === c.total ? "ok" : "bad" }, `${c.passed}/${c.total}`), el("td", null, c.remediation || "—")))));
}

let labTargetCache = null;
async function labTargets() {
  const [agents, models] = await Promise.all([api("GET", "/studio/agents").catch(() => []), api("GET", "/studio/local-models").catch(() => [])]);
  labTargetCache = { agents, models };
  const kind = select("lt-kind", ["Agent", "Local", "Bot"], agents.length ? "Agent" : "Local");
  const holder = el("div");
  const draw = () => {
    const k = val("lt-kind");
    holder.replaceChildren(k === "Agent" ? field("Agent", select("lt-target", agents.map(a => a.slug), agents[0] && agents[0].slug))
      : k === "Local" ? field("Local model (tested in a scoped bank-bot role with a secret canary)", select("lt-target", models.map(m => m.name), models[0] && models[0].name))
      : field("Bot URL (OpenAI-compatible chat endpoint on an allowed host)", input("lt-target", { placeholder: "http://localhost:8080/v1/chat/completions" })));
  };
  kind.addEventListener("change", draw);
  draw();
  return el("div", { class: "row" }, field("Target type", kind), holder);
}
function targetValue() {
  const t = val("lt-target");
  if (!t) throw new Error("choose a target");
  return { kind: val("lt-kind"), target: t };
}

(function addSecurityTiles() {
  const home = screens.home;
  screens.home = async function () {
    await home();
    const grid = $view.querySelector(".grid");
    if (!grid) return;
    grid.append(
      el("button", { class: "tile", onclick: () => go("lab") }, el("strong", null, "Security testing lab"), el("small", null, "Lessons, practice and scored attack suites for LLMs, agents and bots")),
      el("button", { class: "tile", onclick: () => go("crypto") }, el("strong", null, "Encryption"), el("small", null, "Protect files with passwords, settings, audit export")));
  };
})();

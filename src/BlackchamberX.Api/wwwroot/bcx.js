// Opens Blackchamber-X password-protected files (.bcx) in the browser with WebCrypto. Nothing is uploaded.
// Format: "BCXF" | ver | alg | kdf | iterations(BE32) | salt(16), then
//   alg 1 AES-256-GCM: noncePrefix(4), chunks [len(BE32) | counter(BE64) | tag(16) | ct]; AAD = header ‖ counter ‖ final
//   alg 2 AES-256-CBC + HMAC-SHA-512: iv(16) | ct | mac(64) over header ‖ iv ‖ ct
"use strict";

const Bcx = (() => {
  const HEADER = 27;

  function u64(n) { const b = new Uint8Array(8); new DataView(b.buffer).setBigUint64(0, BigInt(n)); return b; }
  function concat(...parts) { const n = parts.reduce((s, p) => s + p.length, 0); const o = new Uint8Array(n); let i = 0; for (const p of parts) { o.set(p, i); i += p.length; } return o; }

  async function deriveBits(password, salt, kdf, iterations) {
    const base = await crypto.subtle.importKey("raw", new TextEncoder().encode(password), "PBKDF2", false, ["deriveBits"]);
    const bits = await crypto.subtle.deriveBits({ name: "PBKDF2", salt, iterations, hash: kdf === 1 ? "SHA-256" : "SHA-512" }, base, 512);
    return new Uint8Array(bits);
  }

  async function decrypt(bytes, password) {
    const data = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes);
    if (data.length < HEADER || String.fromCharCode(...data.subarray(0, 4)) !== "BCXF" || data[4] !== 1) throw new Error("This is not a Blackchamber-X protected file.");
    const header = data.subarray(0, HEADER), alg = data[5], kdf = data[6];
    const iterations = new DataView(data.buffer, data.byteOffset).getInt32(7);
    if (iterations < 1000 || iterations > 5000000) throw new Error("The file header is damaged.");
    const keys = await deriveBits(password, data.subarray(11, 27), kdf, iterations);
    const fail = () => new Error("Wrong password, or the file was changed.");
    if (alg === 1) {
      const key = await crypto.subtle.importKey("raw", keys.subarray(0, 32), "AES-GCM", false, ["decrypt"]);
      const prefix = data.subarray(HEADER, HEADER + 4);
      const view = new DataView(data.buffer, data.byteOffset);
      const out = [];
      let pos = HEADER + 4, expected = 0;
      while (pos < data.length) {
        if (pos + 28 > data.length) throw new Error("The file is truncated.");
        const len = view.getInt32(pos), counter = Number(view.getBigUint64(pos + 4));
        if (len < 0 || len > 65536 || counter !== expected) throw new Error("The file is damaged or reordered.");
        const tag = data.subarray(pos + 12, pos + 28), ct = data.subarray(pos + 28, pos + 28 + len);
        if (ct.length !== len) throw new Error("The file is truncated.");
        pos += 28 + len;
        const final = pos >= data.length;
        try {
          out.push(new Uint8Array(await crypto.subtle.decrypt({ name: "AES-GCM", iv: concat(prefix, u64(counter)), additionalData: concat(header, u64(counter), new Uint8Array([final ? 1 : 0])), tagLength: 128 },
            key, concat(ct, tag))));
        } catch { throw fail(); }
        expected++;
      }
      if (expected === 0) throw new Error("The file is truncated.");
      return concat(...out);
    }
    if (alg === 2) {
      const iv = data.subarray(HEADER, HEADER + 16), ct = data.subarray(HEADER + 16, data.length - 64), mac = data.subarray(data.length - 64);
      const hk = await crypto.subtle.importKey("raw", keys.subarray(32, 64), { name: "HMAC", hash: "SHA-512" }, false, ["verify"]);
      if (!(await crypto.subtle.verify("HMAC", hk, mac, concat(header, iv, ct)))) throw fail();
      const key = await crypto.subtle.importKey("raw", keys.subarray(0, 32), "AES-CBC", false, ["decrypt"]);
      return new Uint8Array(await crypto.subtle.decrypt({ name: "AES-CBC", iv }, key, ct));
    }
    throw new Error("Unsupported encryption mode.");
  }

  return { decrypt };
})();

// share page: /share/p/{token}
(function sharePage() {
  const root = document.getElementById("share");
  if (!root) return;
  const token = location.pathname.split("/").pop();
  const $ = id => document.getElementById(id);
  const fmt = n => n >= 1e6 ? (n / 1e6).toFixed(1) + " MB" : Math.max(1, Math.round(n / 1e3)) + " KB";
  let info = null;
  fetch(`/share/p/${encodeURIComponent(token)}/info`).then(r => r.ok ? r.json() : r.json().then(d => Promise.reject(new Error(d.error || "This link is not valid."))))
    .then(i => { info = i; $("sh-name").textContent = i.fileName; $("sh-meta").textContent = `${fmt(i.sizeBytes)} · link expires ${new Date(i.expiresUtc).toLocaleString()}`; $("sh-form").classList.remove("hidden"); })
    .catch(e => { $("sh-name").textContent = "Link unavailable"; $("sh-err").textContent = e.message; });
  $("sh-form").addEventListener("submit", async ev => {
    ev.preventDefault();
    const btn = $("sh-open"); btn.disabled = true; $("sh-err").textContent = ""; $("sh-busy").classList.remove("hidden");
    try {
      const res = await fetch(`/share/p/${encodeURIComponent(token)}/file`);
      if (!res.ok) throw new Error("The file could not be downloaded.");
      const plain = await Bcx.decrypt(new Uint8Array(await res.arrayBuffer()), $("sh-pw").value);
      const url = URL.createObjectURL(new Blob([plain], { type: info.contentType }));
      const out = $("sh-out"); out.replaceChildren();
      const kind = (info.contentType || "").split("/")[0];
      if (kind === "image") { const img = document.createElement("img"); img.src = url; img.alt = info.fileName; img.className = "thumb"; out.append(img); }
      else if (kind === "audio" || kind === "video") { const m = document.createElement(kind); m.src = url; m.controls = true; m.className = "thumb"; out.append(m); }
      const a = document.createElement("a"); a.href = url; a.download = info.fileName; a.textContent = "Download " + info.fileName; a.className = "button"; out.append(a);
    } catch (e) { $("sh-err").textContent = e.message; }
    finally { btn.disabled = false; $("sh-busy").classList.add("hidden"); }
  });
})();

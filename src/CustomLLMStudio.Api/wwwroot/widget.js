// Custom LLM Studio (ZARQEV TECHNOLOGIES) - Embeddable Agent Chat Widget
// Re-implemented with attribution to Chatwoot widget architecture.
(function () {
  const currentScript = document.currentScript || Array.from(document.querySelectorAll('script')).pop();
  const agentSlug = currentScript?.getAttribute('data-agent') || 'default';
  const apiKey = currentScript?.getAttribute('data-api-key') || '';
  const apiBase = currentScript?.getAttribute('data-base') || '';

  const styles = `
    #clms-widget-container { position: fixed; bottom: 24px; right: 24px; z-index: 999999; font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, Helvetica, Arial, sans-serif; }
    #clms-widget-btn { width: 56px; height: 56px; border-radius: 50%; background: #0284c7; color: #fff; border: none; box-shadow: 0 4px 12px rgba(0,0,0,0.25); cursor: pointer; display: flex; align-items: center; justify-content: center; font-size: 24px; transition: transform 0.2s; }
    #clms-widget-btn:hover { transform: scale(1.05); }
    #clms-widget-box { display: none; width: 380px; height: 560px; max-width: calc(100vw - 32px); max-height: calc(100vh - 96px); background: #0f172a; color: #f8fafc; border: 1px solid #334155; border-radius: 12px; box-shadow: 0 8px 32px rgba(0,0,0,0.4); flex-direction: column; overflow: hidden; margin-bottom: 12px; }
    #clms-widget-header { background: #1e293b; padding: 12px 16px; display: flex; justify-content: space-between; align-items: center; border-bottom: 1px solid #334155; }
    #clms-widget-header .title { font-weight: 600; font-size: 14px; display: flex; align-items: center; gap: 6px; }
    #clms-widget-header .nav-btns { display: flex; gap: 6px; }
    #clms-widget-header button { background: #334155; color: #cbd5e1; border: none; border-radius: 4px; padding: 4px 8px; font-size: 11px; cursor: pointer; }
    #clms-widget-header button:hover { background: #475569; color: #fff; }
    #clms-widget-messages { flex: 1; padding: 12px; overflow-y: auto; display: flex; flex-direction: column; gap: 8px; }
    .clms-msg { max-width: 80%; padding: 8px 12px; border-radius: 8px; font-size: 13px; line-height: 1.4; word-break: break-word; }
    .clms-msg-user { align-self: flex-end; background: #0284c7; color: #fff; border-bottom-right-radius: 2px; }
    .clms-msg-bot { align-self: flex-start; background: #1e293b; color: #e2e8f0; border-bottom-left-radius: 2px; border: 1px solid #334155; }
    #clms-widget-inputbar { display: flex; gap: 8px; padding: 12px; background: #1e293b; border-top: 1px solid #334155; }
    #clms-widget-input { flex: 1; background: #0f172a; border: 1px solid #334155; border-radius: 6px; color: #f8fafc; padding: 8px 10px; font-size: 13px; outline: none; }
    #clms-widget-input:focus { border-color: #0284c7; }
    #clms-widget-send { background: #0284c7; color: #fff; border: none; border-radius: 6px; padding: 8px 14px; font-size: 13px; font-weight: 500; cursor: pointer; }
    #clms-widget-send:hover { background: #0369a1; }
  `;

  const styleEl = document.createElement('style');
  styleEl.textContent = styles;
  document.head.appendChild(styleEl);

  const container = document.createElement('div');
  container.id = 'clms-widget-container';
  container.innerHTML = `
    <div id="clms-widget-box">
      <div id="clms-widget-header">
        <div class="title">🛡 <span>ZARQEV Studio Chat</span></div>
        <div class="nav-btns">
          <button id="clms-nav-home" title="Home">Home</button>
          <button id="clms-nav-back" title="Back">Back</button>
          <button id="clms-nav-exit" title="Exit">✕</button>
        </div>
      </div>
      <div id="clms-widget-messages"></div>
      <div id="clms-widget-inputbar">
        <input type="text" id="clms-widget-input" placeholder="Type a message..." autocomplete="off" />
        <button id="clms-widget-send">Send</button>
      </div>
    </div>
    <button id="clms-widget-btn" title="Open ZARQEV Chat">🛡</button>
  `;
  document.body.appendChild(container);

  const btn = document.getElementById('clms-widget-btn');
  const box = document.getElementById('clms-widget-box');
  const exitBtn = document.getElementById('clms-nav-exit');
  const homeBtn = document.getElementById('clms-nav-home');
  const backBtn = document.getElementById('clms-nav-back');
  const sendBtn = document.getElementById('clms-widget-send');
  const inputEl = document.getElementById('clms-widget-input');
  const msgsEl = document.getElementById('clms-widget-messages');

  let sessionId = null;

  function toggle(open) {
    box.style.display = open ? 'flex' : 'none';
    if (open) {
      if (!sessionId) initSession();
      inputEl.focus();
    }
  }

  btn.addEventListener('click', () => toggle(box.style.display !== 'flex'));
  exitBtn.addEventListener('click', () => toggle(false));
  homeBtn.addEventListener('click', () => {
    msgsEl.innerHTML = '';
    initSession();
  });
  backBtn.addEventListener('click', () => toggle(false));

  function addMsg(role, text) {
    const d = document.createElement('div');
    d.className = `clms-msg ${role === 'user' ? 'clms-msg-user' : 'clms-msg-bot'}`;
    d.textContent = text;
    msgsEl.appendChild(d);
    msgsEl.scrollTop = msgsEl.scrollHeight;
  }

  async function api(path, opts = {}) {
    const headers = { 'Content-Type': 'application/json' };
    if (apiKey) headers['Authorization'] = `Bearer ${apiKey}`;
    const res = await fetch(`${apiBase}${path}`, { ...opts, headers });
    if (!res.ok) {
      const err = await res.json().catch(() => ({ error: res.statusText }));
      throw new Error(err.error || res.statusText);
    }
    return res.json();
  }

  async function initSession() {
    try {
      addMsg('bot', 'Connecting to secure agent session...');
      const session = await api('/studio/inbox/sessions', {
        method: 'POST',
        body: JSON.stringify({ agentSlug: agentSlug, title: `Web Chat: ${agentSlug}` })
      });
      sessionId = session.id;
      msgsEl.innerHTML = '';
      addMsg('bot', `Connected to ${agentSlug}. You may now ask questions within the agent's authorized scope.`);
    } catch (e) {
      addMsg('bot', `Error starting session: ${e.message}`);
    }
  }

  async function send() {
    const text = inputEl.value.trim();
    if (!text) return;
    inputEl.value = '';
    addMsg('user', text);
    try {
      if (!sessionId) await initSession();
      const res = await api(`/studio/inbox/sessions/${sessionId}/messages`, {
        method: 'POST',
        body: JSON.stringify({ content: text })
      });
      addMsg('bot', res.assistantMessage.content);
    } catch (e) {
      addMsg('bot', `Error: ${e.message}`);
    }
  }

  sendBtn.addEventListener('click', send);
  inputEl.addEventListener('keydown', (e) => {
    if (e.key === 'Enter') send();
  });
})();

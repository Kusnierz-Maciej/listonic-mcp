(() => {
  // Write guard for the Listonic web app (https://app.listonic.com) in the MCP-driven Chrome: blocks every
  // non-GET request to any listonic.com host — the API (api.listonic.com) and the app's own origin, where a
  // Next.js app may send writes as POSTs ("server actions") — so browsing the real account can't add, tick,
  // rename or delete anything by accident. Install it AFTER signing in (sign-in and token refresh are POSTs too)
  // and again after every navigation or reload; check with `() => window.__guard ? 'on' : 'off'`.
  // Not covered: WebSocket messages and sendBeacon — see docs/RECON.md.
  if (window.__guard) return "guard already on, blocked so far: " + window.__guard.blocked.length;
  const g = window.__guard = { blocked: [] };
  const listonic = (u) => {
    try { const h = new URL(String(u), location.href).hostname; return h === "listonic.com" || h.endsWith(".listonic.com"); }
    catch { return false; }
  };
  const bad = (m, u) => listonic(u) && !["GET", "HEAD", "OPTIONS"].includes(String(m || "GET").toUpperCase());
  const block = (m, u) => { g.blocked.push([String(m).toUpperCase(), String(u), new Date().toISOString()]); return new Error("write guard: blocked " + m + " " + u); };

  const open = XMLHttpRequest.prototype.open, send = XMLHttpRequest.prototype.send;
  XMLHttpRequest.prototype.open = function (m, u) { this.__gm = m; this.__gu = u; return open.apply(this, arguments); };
  XMLHttpRequest.prototype.send = function () {
    if (bad(this.__gm, this.__gu)) throw block(this.__gm, this.__gu);
    return send.apply(this, arguments);
  };
  const f = window.fetch;
  window.fetch = function (input, init) {
    const m = (init && init.method) || (input instanceof Request ? input.method : "GET");
    const u = input instanceof Request ? input.url : input;
    if (bad(m, u)) return Promise.reject(block(m, u));
    return f.apply(this, arguments);
  };
  // A plain <form method=post> to a listonic.com URL would bypass fetch/XHR.
  document.addEventListener("submit", (e) => {
    const form = e.target;
    if (form instanceof HTMLFormElement && bad(form.method, form.action)) { e.preventDefault(); e.stopImmediatePropagation(); block(form.method, form.action); }
  }, true);
  return "guard on: non-GET requests to listonic.com are blocked";
})()

(() => {
  "use strict";

  let ws = null;
  let config = { port: 47821, browser: "vivaldi", instanceId: "" };
  let reconnectTimer = null;
  let pingTimer = null;
  let reconnectAttempt = 0;
  let lastStatus = "disconnected";
  let lastError = "";
  let shouldConnect = false;

  const RECONNECT_DELAYS = [1000, 2000, 5000];

  const notifyBackground = (payload) => {
    try {
      chrome.runtime.sendMessage(payload, () => {
        void chrome.runtime.lastError;
      });
    } catch (_) {
      // Ignore if service worker is restarting.
    }
  };

  const setStatus = (status, errorText = "") => {
    lastStatus = status;
    lastError = errorText;
    notifyBackground({
      type: "WS_STATUS",
      status,
      error: errorText
    });
  };

  const clearTimers = () => {
    if (reconnectTimer) {
      clearTimeout(reconnectTimer);
      reconnectTimer = null;
    }
    if (pingTimer) {
      clearInterval(pingTimer);
      pingTimer = null;
    }
  };

  const sendRaw = (obj) => {
    if (ws && ws.readyState === WebSocket.OPEN) {
      try {
        ws.send(JSON.stringify(obj));
        return true;
      } catch (_) {
        return false;
      }
    }
    return false;
  };

  const scheduleReconnect = () => {
    if (!shouldConnect || reconnectTimer) return;
    const delay = RECONNECT_DELAYS[Math.min(reconnectAttempt, RECONNECT_DELAYS.length - 1)];
    reconnectAttempt++;
    reconnectTimer = setTimeout(() => {
      reconnectTimer = null;
      connect();
    }, delay);
  };

  const disconnect = () => {
    clearTimers();
    if (ws) {
      try {
        ws.onopen = null;
        ws.onmessage = null;
        ws.onerror = null;
        ws.onclose = null;
        ws.close();
      } catch (_) {
        // Ignore close errors.
      }
      ws = null;
    }
  };

  const connect = () => {
    disconnect();
    if (!config.instanceId) {
      return;
    }

    const url = `ws://127.0.0.1:${config.port}`;
    setStatus("connecting");

    try {
      ws = new WebSocket(url);
    } catch (err) {
      setStatus("disconnected", String(err));
      scheduleReconnect();
      return;
    }

    ws.onopen = () => {
      reconnectAttempt = 0;
      setStatus("connected");
      sendRaw({
        type: "hello",
        browser: config.browser,
        instanceId: config.instanceId,
        version: 1
      });
      notifyBackground({ type: "WS_CONNECTED" });

      pingTimer = setInterval(() => {
        sendRaw({
          type: "ping",
          instanceId: config.instanceId
        });
      }, 15000);
    };

    ws.onmessage = (event) => {
      try {
        const msg = JSON.parse(event.data);
        if (msg && msg.type && msg.type !== "pong") {
          notifyBackground({ type: "WS_COMMAND", message: msg });
        }
      } catch (_) {
        // Ignore malformed payloads.
      }
    };

    ws.onerror = () => {
      setStatus("disconnected", `Não foi possível conectar em 127.0.0.1:${config.port}`);
    };

    ws.onclose = () => {
      clearTimers();
      ws = null;
      if (lastStatus !== "disconnected") {
        setStatus("disconnected", `Desconectado de 127.0.0.1:${config.port}`);
      }
      scheduleReconnect();
    };
  };

  chrome.runtime.onMessage.addListener((message, _sender, sendResponse) => {
    if (!message || message.target !== "offscreen") return;

    if (message.type === "OFFSCREEN_CONNECT") {
      if (message.config) {
        config = { ...config, ...message.config };
      }
      shouldConnect = true;
      reconnectAttempt = 0;
      connect();
      sendResponse({ ok: true });
      return;
    }

    if (message.type === "OFFSCREEN_SEND") {
      const sent = sendRaw(message.payload);
      sendResponse({ ok: sent });
      return;
    }

    if (message.type === "OFFSCREEN_GET_STATUS") {
      sendResponse({ status: lastStatus, error: lastError, port: config.port, browser: config.browser });
    }
  });

  // Notify background that offscreen script is ready.
  notifyBackground({ type: "OFFSCREEN_READY" });
})();

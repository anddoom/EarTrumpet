(() => {
  "use strict";

  const DEFAULT_PORT = 47821;
  const DEFAULT_BROWSER = "auto";
  const OFFSCREEN_URL = "offscreen.html";
  const KEEPALIVE_ALARM = "et-keepalive-offscreen";

  let tabsDebounceTimer = null;
  let ensuringOffscreen = null;
  let memoryVolumes = {};
  let memorySinks = {};
  const pendingSinkResults = new Map();
  let connectionStatus = { status: "disconnected", error: "" };
  let cachedDetectedBrowser = null;

  const BROWSER_LABELS = {
    vivaldi: "Vivaldi",
    chrome: "Chrome",
    msedge: "Edge",
    brave: "Brave",
    opera: "Opera"
  };

  const updateActionIcon = (status) => {
    const normalized = status === "connected" || status === "connecting" ? status : "disconnected";
    const title =
      normalized === "connected"
        ? "EarTrumpet Bridge — Conectado"
        : normalized === "connecting"
          ? "EarTrumpet Bridge — Conectando..."
          : "EarTrumpet Bridge — Desconectado";

    try {
      chrome.action.setIcon({
        path: {
          "16": `icons/${normalized}-16.png`,
          "32": `icons/${normalized}-32.png`,
          "48": `icons/${normalized}-48.png`
        }
      });
      chrome.action.setTitle({ title });
    } catch (_) {
      // Ignore transient icon update errors.
    }
  };

  const detectBrowser = async () => {
    if (cachedDetectedBrowser) {
      return cachedDetectedBrowser;
    }

    const ua = (typeof navigator !== "undefined" && navigator.userAgent) || "";
    const brands =
      typeof navigator !== "undefined" &&
      navigator.userAgentData &&
      Array.isArray(navigator.userAgentData.brands)
        ? navigator.userAgentData.brands.map((b) => (b.brand || "").toLowerCase())
        : [];

    const hasBrand = (token) => brands.some((b) => b.includes(token));

    if (ua.includes("Edg/") || hasBrand("microsoft edge")) {
      cachedDetectedBrowser = "msedge";
      return cachedDetectedBrowser;
    }
    if (ua.includes("OPR/") || hasBrand("opera")) {
      cachedDetectedBrowser = "opera";
      return cachedDetectedBrowser;
    }
    if (ua.includes("Vivaldi/") || hasBrand("vivaldi")) {
      cachedDetectedBrowser = "vivaldi";
      return cachedDetectedBrowser;
    }
    if (hasBrand("brave")) {
      cachedDetectedBrowser = "brave";
      return cachedDetectedBrowser;
    }

    try {
      if (typeof navigator !== "undefined" && navigator.brave && typeof navigator.brave.isBrave === "function") {
        if (await navigator.brave.isBrave()) {
          cachedDetectedBrowser = "brave";
          return cachedDetectedBrowser;
        }
      }
    } catch (_) {
      // Ignore Brave detection failures.
    }

    try {
      // Vivaldi strips "Vivaldi" from service worker UA in many builds,
      // but attaches vivExtData to chrome.tabs objects.
      const tabs = await chrome.tabs.query({});
      if (tabs.some((t) => t && Object.prototype.hasOwnProperty.call(t, "vivExtData"))) {
        cachedDetectedBrowser = "vivaldi";
        return cachedDetectedBrowser;
      }
    } catch (_) {
      // Ignore tab inspection failures.
    }

    cachedDetectedBrowser = "chrome";
    return cachedDetectedBrowser;
  };

  const getConfig = async () => {
    const stored = await chrome.storage.local.get(["port", "browser", "instanceId"]);
    let instanceId = stored.instanceId;
    if (!instanceId) {
      instanceId = typeof crypto.randomUUID === "function"
        ? crypto.randomUUID()
        : `${Date.now()}-${Math.random().toString(16).slice(2)}`;
      await chrome.storage.local.set({ instanceId });
    }

    let port = Number(stored.port);
    if (!Number.isInteger(port) || port < 1024 || port > 65535) {
      port = DEFAULT_PORT;
    }

    const browserSetting = typeof stored.browser === "string" && stored.browser.trim()
      ? stored.browser.trim().toLowerCase()
      : DEFAULT_BROWSER;

    const detectedBrowser = await detectBrowser();
    const browser = browserSetting === "auto" ? detectedBrowser : browserSetting;

    return {
      port,
      browserSetting,
      browser,
      detectedBrowser,
      detectedBrowserLabel: BROWSER_LABELS[detectedBrowser] || detectedBrowser,
      instanceId
    };
  };

  const getTabVolumes = async () => {
    try {
      const data = await chrome.storage.session.get("tabVolumes");
      if (data && data.tabVolumes && typeof data.tabVolumes === "object") {
        memoryVolumes = data.tabVolumes;
      }
    } catch (_) {
      // Fallback to in-memory map.
    }
    return memoryVolumes;
  };

  const setTabVolumeStored = async (tabId, volume) => {
    const volumes = await getTabVolumes();
    volumes[String(tabId)] = volume;
    try {
      await chrome.storage.session.set({ tabVolumes: volumes });
    } catch (_) {
      // Keep in-memory copy.
    }
  };

  const removeTabVolumeStored = async (tabId) => {
    const volumes = await getTabVolumes();
    if (Object.prototype.hasOwnProperty.call(volumes, String(tabId))) {
      delete volumes[String(tabId)];
      try {
        await chrome.storage.session.set({ tabVolumes: volumes });
      } catch (_) {
        // Keep in-memory copy.
      }
    }
    const sinks = await getTabSinks();
    if (Object.prototype.hasOwnProperty.call(sinks, String(tabId))) {
      delete sinks[String(tabId)];
      try {
        await chrome.storage.session.set({ tabSinks: sinks });
      } catch (_) {
        // Keep in-memory copy.
      }
    }
  };

  const getTabSinks = async () => {
    try {
      const data = await chrome.storage.session.get("tabSinks");
      if (data && data.tabSinks && typeof data.tabSinks === "object") {
        memorySinks = data.tabSinks;
      }
    } catch (_) {
      // Fallback to in-memory map.
    }
    return memorySinks;
  };

  const setTabSinkStored = async (tabId, sinkLabel) => {
    const sinks = await getTabSinks();
    const key = String(tabId);
    if (!sinkLabel) {
      delete sinks[key];
    } else {
      sinks[key] = sinkLabel;
    }
    try {
      await chrome.storage.session.set({ tabSinks: sinks });
    } catch (_) {
      // Keep in-memory copy.
    }
  };

  const hasOffscreenDocument = async () => {
    if (chrome.runtime.getContexts) {
      const contexts = await chrome.runtime.getContexts({
        contextTypes: ["OFFSCREEN_DOCUMENT"],
        documentUrls: [chrome.runtime.getURL(OFFSCREEN_URL)]
      });
      return contexts.length > 0;
    }
    if (chrome.offscreen && chrome.offscreen.hasDocument) {
      return chrome.offscreen.hasDocument();
    }
    return false;
  };

  const sendToOffscreen = async (message) => {
    try {
      return await chrome.runtime.sendMessage({ target: "offscreen", ...message });
    } catch (_) {
      return null;
    }
  };

  const ensureOffscreenDocument = async (forceReconnect = false) => {
    if (ensuringOffscreen) {
      await ensuringOffscreen;
      if (forceReconnect) {
        const config = await getConfig();
        await sendToOffscreen({ type: "OFFSCREEN_CONNECT", config });
      }
      return;
    }

    ensuringOffscreen = (async () => {
      const exists = await hasOffscreenDocument();
      if (!exists) {
        await chrome.offscreen.createDocument({
          url: OFFSCREEN_URL,
          reasons: ["WORKERS"],
          justification: "Maintain persistent local WebSocket connection to EarTrumpet fork."
        });
      }
      const config = await getConfig();
      await sendToOffscreen({ type: "OFFSCREEN_CONNECT", config });
    })();

    try {
      await ensuringOffscreen;
    } catch (err) {
      console.warn("EarTrumpet Bridge: failed to ensure offscreen document", err);
    } finally {
      ensuringOffscreen = null;
    }
  };

  const collectAndSendTabs = async () => {
    const config = await getConfig();
    const volumes = await getTabVolumes();
    const sinks = await getTabSinks();
    const allTabs = await chrome.tabs.query({});
    const audioTabs = allTabs
      .filter((t) => t.id !== undefined && (t.audible === true || (t.mutedInfo && t.mutedInfo.muted === true)))
      .map((t) => {
        const key = String(t.id);
        const vol = Object.prototype.hasOwnProperty.call(volumes, key)
          ? Number(volumes[key])
          : 1.0;
        const sinkLabel = Object.prototype.hasOwnProperty.call(sinks, key)
          ? String(sinks[key] || "")
          : "";
        return {
          id: t.id,
          title: t.title || t.url || "Tab",
          url: t.url || "",
          favIconUrl: t.favIconUrl || "",
          audible: !!t.audible,
          muted: !!(t.mutedInfo && t.mutedInfo.muted),
          volume: Number.isFinite(vol) ? Math.max(0, Math.min(1, vol)) : 1.0,
          sinkLabel
        };
      });

    await sendToOffscreen({
      type: "OFFSCREEN_SEND",
      payload: {
        type: "tabs",
        instanceId: config.instanceId,
        tabs: audioTabs
      }
    });
  };

  const scheduleSendTabs = () => {
    if (tabsDebounceTimer) {
      clearTimeout(tabsDebounceTimer);
    }
    tabsDebounceTimer = setTimeout(() => {
      tabsDebounceTimer = null;
      collectAndSendTabs().catch(() => {});
    }, 80);
  };

  const injectScriptsIntoTab = async (tabId) => {
    if (!chrome.scripting || typeof tabId !== "number") {
      return false;
    }
    try {
      await chrome.scripting.executeScript({
        target: { tabId, allFrames: true },
        world: "MAIN",
        files: ["audio-hook.js"]
      });
      await chrome.scripting.executeScript({
        target: { tabId, allFrames: true },
        world: "ISOLATED",
        files: ["bridge-relay.js"]
      });
      return true;
    } catch (err) {
      console.warn(`EarTrumpet Bridge: failed to inject scripts into tab ${tabId}`, err);
      return false;
    }
  };

  const sendSinkResultToBridge = async (tabId, status, deviceLabel, message) => {
    const config = await getConfig();
    await sendToOffscreen({
      type: "OFFSCREEN_SEND",
      payload: {
        type: "sinkResult",
        instanceId: config.instanceId,
        tabId,
        status,
        deviceLabel: deviceLabel || "",
        message: message || ""
      }
    });
  };

  const finalizePendingSinkResult = async (requestId) => {
    const entry = pendingSinkResults.get(requestId);
    if (!entry) return;
    pendingSinkResults.delete(requestId);
    if (entry.timer) clearTimeout(entry.timer);

    const results = entry.results;
    if (results.length === 0) {
      await sendSinkResultToBridge(
        entry.tabId,
        "error",
        entry.deviceLabel,
        "Sem resposta da aba (página protegida ou script bloqueado)."
      );
      return;
    }

    const top = results.find((r) => r.isTopFrame);
    const anyNeedsPerm = results.some((r) => r.status === "needs_permission");
    const anyOk = results.some((r) => r.status === "ok" && (r.appliedCount > 0 || r.isTopFrame));
    const anyError = results.some((r) => r.status === "error");
    const anyPartial = results.some((r) => r.status === "partial");

    let status = "ok";
    let message = "";

    if (top && top.status === "needs_permission") {
      status = "needs_permission";
      message = top.message || "Permissão de seleção de saída necessária nesta aba.";
    } else if (anyPartial || (anyOk && (anyError || anyNeedsPerm))) {
      status = "partial";
      const detail = results.find((r) => r.status === "partial" || r.status === "error" || r.status === "needs_permission");
      message = detail ? detail.message : "Aplicado parcialmente (um iframe bloqueou ou precisa de permissão).";
    } else if (anyError) {
      status = "error";
      const detail = results.find((r) => r.status === "error");
      message = detail ? detail.message : "Falha ao alterar saída de áudio da aba.";
    } else if (anyNeedsPerm) {
      status = "needs_permission";
      const detail = results.find((r) => r.status === "needs_permission");
      message = detail ? detail.message : "Permissão de seleção de saída necessária.";
    } else {
      status = "ok";
      const detail = top || results[0];
      message = detail ? detail.message : "";
    }

    if (status === "ok" || status === "partial") {
      await setTabSinkStored(entry.tabId, entry.deviceLabel);
      scheduleSendTabs();
    }

    await sendSinkResultToBridge(entry.tabId, status, entry.deviceLabel, message);
  };

  const handleBridgeCommand = async (msg) => {
    const config = await getConfig();
    if (!msg || msg.instanceId !== config.instanceId) {
      return;
    }

    if (msg.type === "setMuted" && typeof msg.tabId === "number") {
      try {
        await chrome.tabs.update(msg.tabId, { muted: !!msg.muted });
        scheduleSendTabs();
      } catch (_) {
        // Tab may have been closed.
      }
      return;
    }

    if (msg.type === "setVolume" && typeof msg.tabId === "number") {
      const vol = Math.max(0, Math.min(1, Number(msg.volume)));
      if (!Number.isFinite(vol)) return;
      await setTabVolumeStored(msg.tabId, vol);
      try {
        await chrome.tabs.sendMessage(msg.tabId, { type: "SET_VOLUME", volume: vol });
      } catch (_) {
        // Tab was likely already open before extension loaded; inject on demand and retry.
        const injected = await injectScriptsIntoTab(msg.tabId);
        if (injected) {
          try {
            await chrome.tabs.sendMessage(msg.tabId, { type: "SET_VOLUME", volume: vol });
          } catch (retryErr) {
            console.warn(`EarTrumpet Bridge: retry setVolume failed for tab ${msg.tabId}`, retryErr);
          }
        }
      }
      return;
    }

    if (msg.type === "setSink" && typeof msg.tabId === "number") {
      const deviceLabel = typeof msg.deviceLabel === "string" ? msg.deviceLabel.trim() : "";
      const requestId = `${Date.now()}-${Math.random().toString(16).slice(2)}`;

      if (!deviceLabel) {
        await setTabSinkStored(msg.tabId, "");
      }

      const timer = setTimeout(() => {
        finalizePendingSinkResult(requestId).catch(() => {});
      }, 450);

      pendingSinkResults.set(requestId, {
        tabId: msg.tabId,
        deviceLabel,
        results: [],
        timer
      });

      const payload = { type: "SET_SINK", deviceLabel, requestId, allowBanner: true };
      try {
        await chrome.tabs.sendMessage(msg.tabId, payload);
      } catch (_) {
        const injected = await injectScriptsIntoTab(msg.tabId);
        if (injected) {
          try {
            await chrome.tabs.sendMessage(msg.tabId, payload);
          } catch (retryErr) {
            clearTimeout(timer);
            pendingSinkResults.delete(requestId);
            await sendSinkResultToBridge(
              msg.tabId,
              "error",
              deviceLabel,
              `Não foi possível enviar comando para a aba: ${retryErr.message || retryErr}`
            );
          }
        } else {
          clearTimeout(timer);
          pendingSinkResults.delete(requestId);
          await sendSinkResultToBridge(
            msg.tabId,
            "error",
            deviceLabel,
            "Não foi possível injetar script nesta aba (página interna ou restrita)."
          );
        }
      }
    }
  };

  chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
    if (!message || message.target === "offscreen") return;

    if (message.type === "GET_TAB_STATE" || message.type === "GET_TAB_VOLUME") {
      const tabId = sender.tab && sender.tab.id;
      if (tabId === undefined) {
        sendResponse({ volume: 1.0, sinkLabel: "" });
        return;
      }
      Promise.all([getTabVolumes(), getTabSinks()]).then(([volumes, sinks]) => {
        const key = String(tabId);
        const val = Object.prototype.hasOwnProperty.call(volumes, key)
          ? Number(volumes[key])
          : 1.0;
        const sinkLabel = Object.prototype.hasOwnProperty.call(sinks, key)
          ? String(sinks[key] || "")
          : "";
        sendResponse({ volume: Number.isFinite(val) ? val : 1.0, sinkLabel });
      });
      return true;
    }

    if (message.type === "SINK_RESULT_FRAME") {
      const tabId = sender.tab && sender.tab.id;
      if (tabId === undefined) return;

      const reqId = message.requestId || "";
      const entry = pendingSinkResults.get(reqId);
      if (entry) {
        entry.results.push({
          status: message.status,
          deviceLabel: message.deviceLabel,
          message: message.message,
          appliedCount: message.appliedCount || 0,
          failedCount: message.failedCount || 0,
          isTopFrame: !!message.isTopFrame
        });
      } else {
        // Delayed result (e.g., user just clicked "Permitir" on the in-page banner).
        (async () => {
          if (message.status === "ok" || message.status === "partial") {
            await setTabSinkStored(tabId, message.deviceLabel || "");
            scheduleSendTabs();
          }
          await sendSinkResultToBridge(tabId, message.status || "error", message.deviceLabel || "", message.message || "");
        })();
      }
      return;
    }

    if (message.type === "OFFSCREEN_READY") {
      getConfig().then((config) => sendToOffscreen({ type: "OFFSCREEN_CONNECT", config }));
      return;
    }

    if (message.type === "WS_STATUS") {
      connectionStatus = { status: message.status || "disconnected", error: message.error || "" };
      updateActionIcon(connectionStatus.status);
      return;
    }

    if (message.type === "WS_CONNECTED") {
      connectionStatus = { status: "connected", error: "" };
      updateActionIcon("connected");
      collectAndSendTabs().catch(() => {});
      return;
    }

    if (message.type === "WS_COMMAND") {
      handleBridgeCommand(message.message).catch(() => {});
      return;
    }

    if (message.type === "POPUP_GET_STATE") {
      (async () => {
        const config = await getConfig();
        const offStatus = await sendToOffscreen({ type: "OFFSCREEN_GET_STATUS" });
        sendResponse({
          config,
          status: offStatus ? offStatus.status : connectionStatus.status,
          error: offStatus ? offStatus.error : connectionStatus.error
        });
      })();
      return true;
    }

    if (message.type === "POPUP_SAVE_AND_RECONNECT") {
      (async () => {
        const port = Number(message.port);
        if (!Number.isInteger(port) || port < 1024 || port > 65535) {
          sendResponse({ ok: false, error: "Porta inválida (1024–65535)." });
          return;
        }
        const browser = typeof message.browser === "string" ? message.browser.trim().toLowerCase() : DEFAULT_BROWSER;
        await chrome.storage.local.set({ port, browser });
        await ensureOffscreenDocument(true);
        sendResponse({ ok: true });
      })();
      return true;
    }
  });

  chrome.tabs.onUpdated.addListener((_tabId, changeInfo) => {
    if (
      "audible" in changeInfo ||
      "mutedInfo" in changeInfo ||
      "title" in changeInfo ||
      "favIconUrl" in changeInfo ||
      "url" in changeInfo
    ) {
      ensureOffscreenDocument(false).catch(() => {});
      scheduleSendTabs();
    }
  });

  chrome.tabs.onRemoved.addListener((tabId) => {
    removeTabVolumeStored(tabId).catch(() => {});
    scheduleSendTabs();
  });

  chrome.tabs.onActivated.addListener(() => {
    ensureOffscreenDocument(false).catch(() => {});
  });

  chrome.alarms.onAlarm.addListener((alarm) => {
    if (alarm.name === KEEPALIVE_ALARM) {
      ensureOffscreenDocument(false).catch(() => {});
    }
  });

  const bootstrap = () => {
    updateActionIcon(connectionStatus.status);
    chrome.alarms.create(KEEPALIVE_ALARM, { periodInMinutes: 1 });
    ensureOffscreenDocument(false).catch(() => {});
  };

  chrome.runtime.onInstalled.addListener(bootstrap);
  chrome.runtime.onStartup.addListener(bootstrap);
  bootstrap();
})();

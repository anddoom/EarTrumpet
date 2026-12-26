(() => {
  "use strict";

  const RELAY_FLAG = "__eartrumpetBridgeRelayInstalled";
  if (window[RELAY_FLAG]) {
    return;
  }
  window[RELAY_FLAG] = true;

  const forwardVolume = (volume) => {
    window.postMessage(
      {
        source: "eartrumpet-relay",
        type: "ET_SET_VOLUME",
        volume: typeof volume === "number" ? volume : 1.0
      },
      "*"
    );
  };

  const forwardSink = (deviceLabel, requestId, allowBanner = true) => {
    window.postMessage(
      {
        source: "eartrumpet-relay",
        type: "ET_SET_SINK",
        deviceLabel: typeof deviceLabel === "string" ? deviceLabel : "",
        requestId: requestId || "",
        allowBanner
      },
      "*"
    );
  };

  window.addEventListener("message", (event) => {
    if (event.source !== window || !event.data) return;
    if (event.data.source === "eartrumpet-hook" && event.data.type === "ET_SINK_RESULT") {
      try {
        chrome.runtime.sendMessage({
          type: "SINK_RESULT_FRAME",
          requestId: event.data.requestId || "",
          status: event.data.status || "error",
          deviceLabel: event.data.deviceLabel || "",
          message: event.data.message || "",
          appliedCount: event.data.appliedCount || 0,
          failedCount: event.data.failedCount || 0,
          isTopFrame: !!event.data.isTopFrame
        });
      } catch (_) {
        // Extension context invalidated during reload.
      }
    }
  });

  chrome.runtime.onMessage.addListener((message) => {
    if (!message) return;
    if (message.type === "SET_VOLUME") {
      forwardVolume(message.volume);
    } else if (message.type === "SET_SINK") {
      forwardSink(message.deviceLabel, message.requestId, message.allowBanner !== false);
    }
  });

  try {
    chrome.runtime.sendMessage({ type: "GET_TAB_STATE" }, (response) => {
      if (chrome.runtime.lastError || !response) return;
      if (typeof response.volume === "number") {
        forwardVolume(response.volume);
      }
      if (typeof response.sinkLabel === "string" && response.sinkLabel.length > 0) {
        forwardSink(response.sinkLabel, "restore", false);
      }
    });
  } catch (_) {
    // Extension context invalidated during reload.
  }
})();

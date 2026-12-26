(() => {
  "use strict";

  const dot = document.getElementById("dot");
  const statusText = document.getElementById("statusText");
  const errorText = document.getElementById("errorText");
  const browserSelect = document.getElementById("browserSelect");
  const autoOption = document.getElementById("autoOption");
  const portInput = document.getElementById("portInput");
  const saveBtn = document.getElementById("saveBtn");
  const instanceMeta = document.getElementById("instanceMeta");

  let initialized = false;

  const renderStatus = (status, error) => {
    dot.className = "dot " + (status || "disconnected");
    if (status === "connected") {
      statusText.textContent = "Conectado ao EarTrumpet";
    } else if (status === "connecting") {
      statusText.textContent = "Conectando...";
    } else {
      statusText.textContent = "Desconectado";
    }
    errorText.textContent = error || "";
  };

  const refreshState = () => {
    chrome.runtime.sendMessage({ type: "POPUP_GET_STATE" }, (res) => {
      if (chrome.runtime.lastError || !res) {
        renderStatus("disconnected", "Sem resposta do service worker.");
        return;
      }
      if (res.config) {
        if (autoOption) {
          autoOption.textContent = res.config.detectedBrowserLabel
            ? `Automático (${res.config.detectedBrowserLabel})`
            : "Automático";
        }
        if (!initialized) {
          browserSelect.value = res.config.browserSetting || "auto";
          portInput.value = res.config.port || 47821;
          initialized = true;
        }
        if (res.config.instanceId) {
          instanceMeta.textContent = `Instância: ${res.config.instanceId.slice(0, 8)}`;
        }
      }
      renderStatus(res.status, res.error);
    });
  };

  saveBtn.addEventListener("click", () => {
    const port = Number(portInput.value);
    const browser = browserSelect.value;
    errorText.textContent = "";

    chrome.runtime.sendMessage(
      { type: "POPUP_SAVE_AND_RECONNECT", port, browser },
      (res) => {
        if (chrome.runtime.lastError) {
          errorText.textContent = "Erro ao enviar configuração.";
          return;
        }
        if (res && !res.ok) {
          errorText.textContent = res.error || "Configuração inválida.";
          return;
        }
        setTimeout(refreshState, 400);
      }
    );
  });

  refreshState();
  setInterval(refreshState, 1500);
})();

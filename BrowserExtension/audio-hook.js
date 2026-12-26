(() => {
  "use strict";

  const HOOK_FLAG = "__eartrumpetAudioHookInstalled";
  if (window[HOOK_FLAG]) {
    return;
  }
  window[HOOK_FLAG] = true;

  let tabVolumeFactor = 1.0;
  let tabSinkLabel = "";
  let tabSinkDeviceId = "";
  let permissionBannerHost = null;
  let permissionBannerErrEl = null;
  let permissionBannerSubEl = null;
  let permissionDenied = false;
  let pendingTargetLabel = "";
  let lastSinkRequestId = null;

  const siteVolumes = new WeakMap();
  const mediaRefs = new Set();
  const contextGains = new WeakMap();
  const activeGains = new Set();
  const activeContexts = new Set();

  const clamp01 = (v) => {
    const n = Number(v);
    if (!Number.isFinite(n)) return 1.0;
    return Math.max(0, Math.min(1, n));
  };

  const trackMedia = (el) => {
    if (!el || el.__etTracked) return;
    el.__etTracked = true;
    mediaRefs.add(typeof WeakRef === "function" ? new WeakRef(el) : { deref: () => el });
  };

  const scanMedia = (root) => {
    if (!root || typeof root.querySelectorAll !== "function") return;
    try {
      const elements = root.querySelectorAll("audio, video");
      for (const el of elements) {
        trackMedia(el);
      }
      const all = root.querySelectorAll("*");
      for (const node of all) {
        if (node.shadowRoot) {
          scanMedia(node.shadowRoot);
        }
      }
    } catch (_) {
      // Ignore restricted DOM subtrees.
    }
  };

  const trackGain = (gainNode) => {
    if (!gainNode || gainNode.__etTracked) return;
    gainNode.__etTracked = true;
    activeGains.add(typeof WeakRef === "function" ? new WeakRef(gainNode) : { deref: () => gainNode });
  };

  const trackContext = (ctx) => {
    if (!ctx || ctx.__etCtxTracked) return;
    if (typeof OfflineAudioContext === "function" && ctx instanceof OfflineAudioContext) return;
    ctx.__etCtxTracked = true;
    activeContexts.add(typeof WeakRef === "function" ? new WeakRef(ctx) : { deref: () => ctx });
    if (tabSinkDeviceId && typeof ctx.setSinkId === "function") {
      try {
        ctx.setSinkId(tabSinkDeviceId).catch(() => {});
      } catch (_) {
        // Ignore if blocked in this frame.
      }
    }
  };

  const normalizeLabel = (label) => String(label || "").replace(/\s+/g, " ").trim().toLowerCase();

  const postSinkResult = (requestId, status, deviceLabel, message, appliedCount, failedCount) => {
    window.postMessage(
      {
        source: "eartrumpet-hook",
        type: "ET_SINK_RESULT",
        requestId,
        status,
        deviceLabel: deviceLabel || "",
        message: message || "",
        appliedCount: appliedCount || 0,
        failedCount: failedCount || 0,
        isTopFrame: window === window.top
      },
      "*"
    );
  };

  const removePermissionBanner = () => {
    if (permissionBannerHost && permissionBannerHost.parentNode) {
      permissionBannerHost.parentNode.removeChild(permissionBannerHost);
    }
    permissionBannerHost = null;
    permissionBannerErrEl = null;
    permissionBannerSubEl = null;
  };

  const hasSelectAudioOutput = () =>
    Boolean(navigator.mediaDevices && typeof navigator.mediaDevices.selectAudioOutput === "function");

  const hasGetUserMedia = () =>
    Boolean(navigator.mediaDevices && typeof navigator.mediaDevices.getUserMedia === "function");

  const showPermissionBanner = (targetLabel, requestId) => {
    if (window !== window.top) {
      return;
    }

    pendingTargetLabel = targetLabel || "";
    lastSinkRequestId = requestId || lastSinkRequestId;

    // If banner is already visible, just update the target label in place.
    if (permissionBannerHost && permissionBannerSubEl) {
      permissionBannerSubEl.textContent = pendingTargetLabel
        ? `Destino: ${pendingTargetLabel}`
        : "Necessário uma única vez neste site.";
      return;
    }

    removePermissionBanner();

    const useNativePicker = hasSelectAudioOutput();
    const useMicFallback = !useNativePicker && hasGetUserMedia();

    const host = document.createElement("div");
    host.id = "__eartrumpet-sink-banner";
    host.style.cssText = "all:initial;position:fixed;top:16px;right:16px;z-index:2147483647;";

    const shadow = host.attachShadow({ mode: "closed" });
    const style = document.createElement("style");
    style.textContent = `
      .card {
        display: flex;
        align-items: flex-start;
        gap: 10px;
        max-width: 390px;
        padding: 12px 14px;
        border-radius: 8px;
        background: rgba(28, 28, 30, 0.96);
        color: #f5f5f7;
        border: 1px solid rgba(255,255,255,0.16);
        box-shadow: 0 8px 24px rgba(0,0,0,0.45);
        font: 12px/1.38 "Segoe UI", system-ui, sans-serif;
      }
      .text { flex: 1; }
      .title { font-weight: 600; }
      .sub { color: #d0d0d8; font-size: 11px; margin-top: 2px; }
      .note { color: #a8a8b2; font-size: 11px; margin-top: 5px; }
      .err { color: #ff8e8e; font-size: 11px; margin-top: 5px; }
      .actions { display: flex; align-items: center; gap: 4px; margin-top: 2px; }
      button {
        border: none;
        border-radius: 5px;
        padding: 6px 10px;
        font: 600 12px "Segoe UI", system-ui, sans-serif;
        cursor: pointer;
        white-space: nowrap;
      }
      .allow { background: #0078d4; color: #fff; }
      .allow:hover { background: #1084dc; }
      .allow:disabled { opacity: 0.65; cursor: wait; }
      .close {
        background: transparent;
        color: #b8b8c0;
        padding: 4px 6px;
        font-size: 14px;
      }
      .close:hover { color: #fff; }
    `;

    const card = document.createElement("div");
    card.className = "card";

    const textWrap = document.createElement("div");
    textWrap.className = "text";

    const title = document.createElement("div");
    title.className = "title";
    title.textContent = useNativePicker
      ? "EarTrumpet: permitir troca de saída?"
      : "EarTrumpet: liberar nomes das saídas de áudio?";

    const sub = document.createElement("div");
    sub.className = "sub";
    sub.textContent = pendingTargetLabel
      ? `Destino: ${pendingTargetLabel}`
      : "Necessário uma única vez neste site.";

    const note = document.createElement("div");
    note.className = "note";
    if (useNativePicker) {
      note.textContent = "Permissão de seleção de saída solicitada uma única vez para este site.";
    } else if (useMicFallback) {
      note.textContent =
        "Este navegador não oferece selectAudioOutput(). O navegador pedirá permissão de microfone apenas para liberar os nomes das saídas — o acesso é encerrado na hora, sem gravar nada. A permissão fica salva nas configurações do site e pode ser revogada lá.";
    } else {
      note.textContent = "Este navegador não expõe selectAudioOutput() nem getUserMedia() neste contexto.";
    }

    const errEl = document.createElement("div");
    errEl.className = "err";
    errEl.style.display = "none";

    textWrap.appendChild(title);
    textWrap.appendChild(sub);
    textWrap.appendChild(note);
    textWrap.appendChild(errEl);

    const actions = document.createElement("div");
    actions.className = "actions";

    const allowBtn = document.createElement("button");
    allowBtn.className = "allow";
    allowBtn.textContent = "Permitir";

    const closeBtn = document.createElement("button");
    closeBtn.className = "close";
    closeBtn.textContent = "×";
    closeBtn.title = "Fechar";

    allowBtn.addEventListener("click", async () => {
      if (!useNativePicker && !useMicFallback) {
        const msg = "Este navegador não expõe selectAudioOutput() nem getUserMedia() para liberar saídas de áudio.";
        errEl.textContent = msg;
        errEl.style.display = "block";
        postSinkResult(lastSinkRequestId, "error", pendingTargetLabel, msg, 0, 1);
        return;
      }

      allowBtn.disabled = true;
      allowBtn.textContent = "Aguardando...";
      errEl.style.display = "none";

      try {
        if (hasSelectAudioOutput()) {
          // Priority 1: never request microphone when selectAudioOutput() is available.
          await navigator.mediaDevices.selectAudioOutput();
        } else {
          // Fallback: request audio permission once to unlock output labels, then stop all tracks immediately.
          const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
          try {
            stream.getTracks().forEach((track) => track.stop());
          } catch (_) {
            // Best-effort immediate cleanup.
          }
        }

        permissionDenied = false;
        const labelToApply = pendingTargetLabel;
        const reqToApply = lastSinkRequestId;
        removePermissionBanner();

        // Re-enumerate devices and reapply the originally dragged device automatically.
        await applySinkByLabel(labelToApply, reqToApply, false);
      } catch (err) {
        const isDeniedOrCanceled =
          err &&
          (err.name === "NotAllowedError" ||
            err.name === "PermissionDeniedError" ||
            err.name === "AbortError");

        if (isDeniedOrCanceled) {
          permissionDenied = true;
        }

        const msg = isDeniedOrCanceled
          ? "Permissão negada ou cancelada. Não vou pedir novamente ao arrastar — clique em 'Permitir' aqui se quiser tentar outra vez, ou libere nas configurações do site."
          : `Falha ao solicitar permissão: ${(err && err.message) || err}`;

        allowBtn.disabled = false;
        allowBtn.textContent = "Permitir";
        errEl.textContent = msg;
        errEl.style.display = "block";
        postSinkResult(lastSinkRequestId, "error", pendingTargetLabel, msg, 0, 1);
      }
    });

    closeBtn.addEventListener("click", () => {
      removePermissionBanner();
    });

    if (useNativePicker || useMicFallback) {
      actions.appendChild(allowBtn);
    }
    actions.appendChild(closeBtn);

    card.appendChild(textWrap);
    card.appendChild(actions);
    shadow.appendChild(style);
    shadow.appendChild(card);

    (document.documentElement || document.body).appendChild(host);
    permissionBannerHost = host;
    permissionBannerErrEl = errEl;
    permissionBannerSubEl = sub;
  };

  const resolveSinkId = async (targetLabel) => {
    if (!targetLabel) {
      return { status: "ok", deviceId: "", label: "" };
    }

    if (!navigator.mediaDevices || typeof navigator.mediaDevices.enumerateDevices !== "function") {
      return { status: "error", message: "enumerateDevices() indisponível neste navegador/contexto." };
    }

    let devices;
    try {
      devices = await navigator.mediaDevices.enumerateDevices();
    } catch (err) {
      return { status: "error", message: `Erro ao listar dispositivos: ${(err && err.message) || err}` };
    }

    const allOutputs = devices.filter((d) => d.kind === "audiooutput");
    const outputs = allOutputs.filter(
      (d) => d.deviceId !== "default" && d.deviceId !== "communications"
    );

    const candidateList = outputs.length > 0 ? outputs : allOutputs;
    const hasAnyLabel = candidateList.some((d) => typeof d.label === "string" && d.label.trim().length > 0);
    if (!hasAnyLabel) {
      return {
        status: "needs_permission",
        message: "Permissão de seleção de saída necessária nesta aba."
      };
    }

    const stripRolePrefix = (label) =>
      normalizeLabel(label).replace(/^(default|padrão|padrao|communications|comunicações|comunicacoes)\s*[-–—:]\s*/i, "");

    const stripChromiumTransportSuffix = (label) =>
      stripRolePrefix(label)
        .replace(/\s*\([0-9a-f]{4}:[0-9a-f]{4}\)\s*$/i, "")
        .replace(/\s*\(bluetooth\)\s*$/i, "")
        .trim();

    const targetNorm = normalizeLabel(targetLabel);
    let matches = outputs.filter((d) => normalizeLabel(d.label) === targetNorm);

    if (matches.length === 0) {
      matches = outputs.filter((d) => stripRolePrefix(d.label) === targetNorm);
    }

    if (matches.length === 0) {
      matches = outputs.filter((d) => stripChromiumTransportSuffix(d.label) === targetNorm);
    }

    if (matches.length === 0) {
      // Diagnostic: include actual labels returned by the browser so mismatches are immediately visible.
      const available = candidateList.map((d) => d.label || "(sem nome)").join(" | ");
      console.warn("[EarTrumpet] Sink not found:", { targetLabel, available: allOutputs.map((d) => ({ id: d.deviceId, label: d.label })) });
      return {
        status: "error",
        message: `Dispositivo "${targetLabel}" não encontrado. Disponíveis: ${available}`
      };
    }

    if (matches.length > 1) {
      return {
        status: "error",
        message: `Existem ${matches.length} dispositivos com o mesmo nome "${targetLabel}".`
      };
    }

    return { status: "ok", deviceId: matches[0].deviceId, label: matches[0].label };
  };

  const applySinkIdToElement = async (el, deviceId) => {
    if (!el || typeof el.setSinkId !== "function") {
      return { ok: false, error: "setSinkId não suportado no elemento de mídia." };
    }
    try {
      await el.setSinkId(deviceId);
      return { ok: true };
    } catch (err) {
      return { ok: false, error: `${(err && err.name) || "Erro"}: ${(err && err.message) || err}` };
    }
  };

  const applySinkByLabel = async (targetLabel, requestId, allowBanner = true) => {
    const label = typeof targetLabel === "string" ? targetLabel.trim() : "";
    lastSinkRequestId = requestId || lastSinkRequestId;

    if (!label) {
      removePermissionBanner();
    }

    const resolved = await resolveSinkId(label);
    if (resolved.status === "needs_permission") {
      tabSinkLabel = label;
      pendingTargetLabel = label;

      if (permissionDenied) {
        // Do not keep nagging after denial; update target if the banner is still open.
        if (permissionBannerHost && permissionBannerSubEl) {
          permissionBannerSubEl.textContent = label
            ? `Destino: ${label}`
            : "Necessário uma única vez neste site.";
        }
        postSinkResult(
          requestId,
          "error",
          label,
          "Permissão negada neste site. Libere nas configurações do site ou clique em 'Permitir' no aviso da aba.",
          0,
          1
        );
        return;
      }

      if (allowBanner) {
        showPermissionBanner(label, requestId);
      }
      postSinkResult(requestId, "needs_permission", label, resolved.message, 0, 0);
      return;
    }

    if (resolved.status === "ok" && label) {
      permissionDenied = false;
    }

    if (resolved.status !== "ok") {
      postSinkResult(requestId, "error", label, resolved.message, 0, 1);
      return;
    }

    removePermissionBanner();
    tabSinkLabel = label;
    tabSinkDeviceId = resolved.deviceId;

    scanMedia(document);

    const tasks = [];
    for (const ref of Array.from(mediaRefs)) {
      const el = ref.deref();
      if (!el) {
        mediaRefs.delete(ref);
        continue;
      }
      tasks.push(applySinkIdToElement(el, resolved.deviceId));
    }

    for (const ref of Array.from(activeContexts)) {
      const ctx = ref.deref();
      if (!ctx) {
        activeContexts.delete(ref);
        continue;
      }
      if (typeof ctx.setSinkId === "function") {
        tasks.push(
          ctx.setSinkId(resolved.deviceId).then(
            () => ({ ok: true }),
            (err) => ({ ok: false, error: `${(err && err.name) || "Erro"}: ${(err && err.message) || err}` })
          )
        );
      }
    }

    const results = await Promise.all(tasks);
    const appliedCount = results.filter((r) => r.ok).length;
    const failures = results.filter((r) => !r.ok);

    if (failures.length === 0) {
      const msg = label
        ? (appliedCount > 0 ? `Saída alterada para ${label}.` : `Saída definida para ${label} (aguardando player).`)
        : "Saída restaurada para o dispositivo padrão.";
      postSinkResult(requestId, "ok", label, msg, appliedCount, 0);
    } else if (appliedCount > 0) {
      postSinkResult(
        requestId,
        "partial",
        label,
        `Aplicado parcialmente (${appliedCount} ok, ${failures.length} falha): ${failures[0].error}`,
        appliedCount,
        failures.length
      );
    } else {
      postSinkResult(
        requestId,
        "error",
        label,
        `setSinkId rejeitado: ${failures[0].error}`,
        0,
        failures.length
      );
    }
  };

  const volumeDescriptor = Object.getOwnPropertyDescriptor(HTMLMediaElement.prototype, "volume");
  if (volumeDescriptor && volumeDescriptor.get && volumeDescriptor.set) {
    const nativeGet = volumeDescriptor.get;
    const nativeSet = volumeDescriptor.set;

    const applyMediaVolume = (el) => {
      try {
        const desired = siteVolumes.has(el) ? siteVolumes.get(el) : clamp01(nativeGet.call(el));
        siteVolumes.set(el, desired);
        nativeSet.call(el, clamp01(desired * tabVolumeFactor));
        if (tabSinkDeviceId && typeof el.setSinkId === "function" && el.sinkId !== tabSinkDeviceId) {
          el.setSinkId(tabSinkDeviceId).catch(() => {});
        }
      } catch (_) {
        // Ignore detached or restricted elements.
      }
    };

    Object.defineProperty(HTMLMediaElement.prototype, "volume", {
      configurable: true,
      enumerable: volumeDescriptor.enumerable,
      get() {
        if (siteVolumes.has(this)) {
          return siteVolumes.get(this);
        }
        return nativeGet.call(this);
      },
      set(value) {
        trackMedia(this);
        const desired = clamp01(value);
        siteVolumes.set(this, desired);
        nativeSet.call(this, clamp01(desired * tabVolumeFactor));
      }
    });

    const nativePlay = HTMLMediaElement.prototype.play;
    if (typeof nativePlay === "function") {
      HTMLMediaElement.prototype.play = function (...args) {
        trackMedia(this);
        applyMediaVolume(this);
        return nativePlay.apply(this, args);
      };
    }

    const nativeConnect = AudioNode.prototype.connect;
    const nativeDisconnect = AudioNode.prototype.disconnect;
    const connectedInputs = new WeakMap();

    const getInputSet = (ctx) => {
      let set = connectedInputs.get(ctx);
      if (!set) {
        set = new Set();
        connectedInputs.set(ctx, set);
      }
      return set;
    };

    const cleanupGainIfUnused = (ctx, destination) => {
      const masterGain = contextGains.get(ctx);
      if (!masterGain) return;
      const inputs = connectedInputs.get(ctx);
      if (!inputs) return;

      for (const ref of Array.from(inputs)) {
        if (!ref.deref()) {
          inputs.delete(ref);
        }
      }

      if (inputs.size === 0) {
        try {
          if (typeof nativeDisconnect === "function") {
            nativeDisconnect.call(masterGain, destination || ctx.destination);
          }
        } catch (_) {
          // Ignore if already disconnected.
        }
        contextGains.delete(ctx);
        connectedInputs.delete(ctx);
      }
    };

    if (typeof nativeConnect === "function" && typeof AudioDestinationNode === "function") {
      AudioNode.prototype.connect = function (destination, ...rest) {
        try {
          // Always pass AudioParam overloads straight through untouched.
          if (typeof AudioParam === "function" && destination instanceof AudioParam) {
            return nativeConnect.call(this, destination, ...rest);
          }

          if (destination instanceof AudioDestinationNode && destination.context && typeof destination.context.createGain === "function") {
            const ctx = destination.context;
            // Never hook OfflineAudioContext rendering.
            if (typeof OfflineAudioContext === "function" && ctx instanceof OfflineAudioContext) {
              return nativeConnect.call(this, destination, ...rest);
            }
            trackContext(ctx);
            let masterGain = contextGains.get(ctx);
            if (!masterGain) {
              masterGain = ctx.createGain();
              masterGain.gain.value = tabVolumeFactor;
              contextGains.set(ctx, masterGain);
              trackGain(masterGain);
              nativeConnect.call(masterGain, destination);
            }
            if (this === masterGain) {
              return nativeConnect.call(this, destination, ...rest);
            }
            if (!this.__etDestRef) {
              this.__etDestRef = typeof WeakRef === "function" ? new WeakRef(this) : { deref: () => this };
            }
            getInputSet(ctx).add(this.__etDestRef);
            return nativeConnect.call(this, masterGain, ...rest);
          }
        } catch (_) {
          // Fall back to native connect.
        }
        return nativeConnect.call(this, destination, ...rest);
      };
    }

    if (typeof nativeDisconnect === "function" && typeof AudioDestinationNode === "function") {
      AudioNode.prototype.disconnect = function (...args) {
        try {
          const ctx = this.context;
          if (ctx && !(typeof OfflineAudioContext === "function" && ctx instanceof OfflineAudioContext)) {
            const masterGain = contextGains.get(ctx);
            if (masterGain && this !== masterGain) {
              if (args.length === 0) {
                if (this.__etDestRef) {
                  getInputSet(ctx).delete(this.__etDestRef);
                }
                const ret = nativeDisconnect.call(this);
                cleanupGainIfUnused(ctx, ctx.destination);
                return ret;
              }
              if (args[0] instanceof AudioDestinationNode) {
                const redirectedArgs = [masterGain, ...args.slice(1)];
                if (this.__etDestRef) {
                  getInputSet(ctx).delete(this.__etDestRef);
                }
                const ret = nativeDisconnect.apply(this, redirectedArgs);
                cleanupGainIfUnused(ctx, args[0]);
                return ret;
              }
            }
          }
        } catch (_) {
          // Fall back to native disconnect.
        }
        return nativeDisconnect.apply(this, args);
      };
    }

    const updateAll = (factor) => {
      tabVolumeFactor = clamp01(factor);
      scanMedia(document);

      for (const ref of Array.from(mediaRefs)) {
        const el = ref.deref();
        if (!el) {
          mediaRefs.delete(ref);
          continue;
        }
        applyMediaVolume(el);
      }

      for (const ref of Array.from(activeGains)) {
        const gainNode = ref.deref();
        if (!gainNode) {
          activeGains.delete(ref);
          continue;
        }
        try {
          gainNode.gain.value = tabVolumeFactor;
        } catch (_) {
          // Context may be closed.
        }
      }
    };

    document.addEventListener(
      "play",
      (event) => {
        if (event.target instanceof HTMLMediaElement) {
          trackMedia(event.target);
          applyMediaVolume(event.target);
        }
      },
      true
    );

    scanMedia(document);

    window.addEventListener("message", (event) => {
      if (event.source !== window || !event.data) return;
      if (event.data.source === "eartrumpet-relay") {
        if (event.data.type === "ET_SET_VOLUME") {
          updateAll(event.data.volume);
        } else if (event.data.type === "ET_SET_SINK") {
          applySinkByLabel(event.data.deviceLabel, event.data.requestId, event.data.allowBanner !== false).catch(() => {});
        }
      }
    });
  }
})();

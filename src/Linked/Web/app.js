(function () {
  "use strict";

  // The host owns every state decision and every visible string. This script listens to
  // host messages, renders them into the fixed markup, and sends user intent back.
  const webview = window.chrome && window.chrome.webview ? window.chrome.webview : null;
  const root = document.documentElement;

  const darkQuery = window.matchMedia ? window.matchMedia("(prefers-color-scheme: dark)") : null;
  const contrastQuery = window.matchMedia ? window.matchMedia("(prefers-contrast: more)") : null;
  const forcedColorsQuery = window.matchMedia ? window.matchMedia("(forced-colors: active)") : null;
  const reducedMotionQuery = window.matchMedia ? window.matchMedia("(prefers-reduced-motion: reduce)") : null;

  const eqBars = [];
  const rowIds = ["statusValue0", "statusValue1", "statusValue2", "statusValue3", "outputValue", "statusValue5"];
  const rowLabelIds = ["detailLabel0", "detailLabel1", "detailLabel2", "detailLabel3", "detailLabel4", "detailLabel5"];

  let state = null;
  let themePreference = normalizePreference(root.dataset.themePreference);
  let theme = root.dataset.theme === "dark" ? "dark" : "light";
  let pendingFocus = null;
  let lastAnnouncement = "";
  let lastLogsSignature = "";
  let lastOptionsSignature = "";
  let lastQualityOptionsSignature = "";
  let lastOutputDevicesSignature = "";
  let outputQuery = "";
  let renderedScheduled = false;
  let copyStatusTimer = 0;
  let navTicking = false;

  function $(id) {
    return document.getElementById(id);
  }

  function post(message) {
    if (!webview) return;
    try {
      webview.postMessage(message);
    } catch (error) {
      if (window.console && console.error) console.error("PhoneAudio: postMessage failed", error);
    }
  }

  function reportJsError(error, source) {
    const message = error && error.message ? error.message : String(error || "Unknown error");
    const stack = error && error.stack ? String(error.stack) : "";
    post({
      type: "jsError",
      message: stack ? message + "\n" + stack : message,
      source: source || "app.js",
      line: error && typeof error.lineNumber === "number" ? error.lineNumber : 0,
    });
  }

  window.addEventListener("error", function (event) {
    if (!event || (!event.message && !event.error)) return;
    post({
      type: "jsError",
      message: event.error && event.error.stack ? String(event.error.stack) : String(event.message || ""),
      source: event.filename || "window.error",
      line: typeof event.lineno === "number" ? event.lineno : 0,
    });
  });

  window.addEventListener("unhandledrejection", function (event) {
    reportJsError(event ? event.reason : null, "unhandledrejection");
  });

  function normalizePreference(value) {
    return value === "light" || value === "dark" ? value : "auto";
  }

  function systemTheme() {
    return darkQuery && darkQuery.matches ? "dark" : "light";
  }

  function probeFonts() {
    const names = [
      "Segoe UI Variable Display",
      "Segoe UI Variable Text",
      "Segoe UI",
      "Microsoft YaHei UI",
      "Consolas",
      "SF Pro Display",
      "SF Pro Text",
      "PingFang SC",
    ];
    return names
      .map(function (name) {
        let available = false;
        try {
          available = document.fonts && document.fonts.check('16px "' + name + '"');
        } catch (error) {
          available = false;
        }
        return name + (available ? ":yes" : ":no");
      })
      .join(", ");
  }

  function applyThemeVisual() {
    root.dataset.theme = theme;
    root.dataset.themePreference = themePreference;
    document.querySelectorAll(".theme-option").forEach(function (button) {
      const pressed = button.dataset.pref === themePreference;
      button.setAttribute("aria-pressed", pressed ? "true" : "false");
    });
  }

  function applyContrastMode() {
    const more = Boolean((contrastQuery && contrastQuery.matches) || (forcedColorsQuery && forcedColorsQuery.matches));
    if (more) root.dataset.contrast = "more";
    else delete root.dataset.contrast;
  }

  function setThemePreference(value) {
    themePreference = normalizePreference(value);
    theme = themePreference === "auto" ? systemTheme() : themePreference;
    applyThemeVisual();
    post({ type: "theme", preference: themePreference, resolved: theme });
  }

  function onSystemThemeChanged() {
    if (themePreference !== "auto") return;
    const resolved = systemTheme();
    if (resolved === theme) return;
    theme = resolved;
    applyThemeVisual();
    post({ type: "theme", preference: "auto", resolved: resolved });
  }

  function watchMedia(query, handler) {
    if (!query) return;
    if (query.addEventListener) query.addEventListener("change", handler);
    else if (query.addListener) query.addListener(handler);
  }

  function setText(id, value) {
    const node = $(id);
    if (!node) return;
    const text = value == null ? "" : String(value);
    if (node.textContent !== text) node.textContent = text;
  }

  function setDescription(node, description, fallbackTitle) {
    if (!node) return;
    const value = description == null ? "" : String(description);
    if (value) {
      node.setAttribute("aria-description", value);
      node.title = value;
    } else {
      node.removeAttribute("aria-description");
      if (fallbackTitle) node.title = fallbackTitle;
      else node.removeAttribute("title");
    }
  }

  function setImage(id, dataUri) {
    const image = $(id);
    if (!image) return;
    if (dataUri) {
      if (image.getAttribute("src") !== dataUri) image.src = dataUri;
      image.hidden = false;
    } else {
      image.removeAttribute("src");
      image.hidden = true;
    }
  }

  function setStatusAnnouncement(text) {
    const value = text == null ? "" : String(text);
    if (!value || value === lastAnnouncement) return;
    lastAnnouncement = value;
    const announcer = $("statusAnnouncer");
    if (announcer) announcer.textContent = value;
  }

  function renderLogs(logView, text, emptyText) {
    const hadContent = logView.dataset.populated === "true";
    const previousTop = logView.scrollTop;

    logView.textContent = "";
    if (!text) {
      const empty = document.createElement("span");
      empty.className = "log-empty";
      empty.textContent = emptyText || "";
      logView.appendChild(empty);
      logView.dataset.populated = "false";
      logView.scrollTop = 0;
      return;
    }

    const fragment = document.createDocumentFragment();
    const pattern = /^(\d{2}:\d{2}:\d{2})\s+(\S+)\s+(.*)$/;
    text.split(/\r?\n/).forEach(function (line) {
      if (!line.length) return;
      const row = document.createElement("span");
      row.className = "log-line";
      const match = pattern.exec(line);
      if (!match) {
        const message = document.createElement("span");
        message.className = "log-msg";
        message.textContent = line;
        row.appendChild(message);
      } else {
        const level = match[2];
        if (/^warn/i.test(level)) row.dataset.level = "warn";
        else if (/^(err|fatal|crit)/i.test(level)) row.dataset.level = "error";
        const time = document.createElement("span");
        time.className = "log-time";
        time.textContent = match[1];
        const levelNode = document.createElement("span");
        levelNode.className = "log-level";
        levelNode.textContent = level;
        const message = document.createElement("span");
        message.className = "log-msg";
        message.textContent = match[3];
        row.appendChild(time);
        row.appendChild(document.createTextNode(" "));
        row.appendChild(levelNode);
        row.appendChild(document.createTextNode(" "));
        row.appendChild(message);
      }
      fragment.appendChild(row);
    });
    logView.appendChild(fragment);
    logView.dataset.populated = "true";
    logView.scrollTop = hadContent ? previousTop : 0;
  }

  function showCopyStatus(text) {
    const status = $("copyStatus");
    if (!status) return;
    status.textContent = text;
    window.clearTimeout(copyStatusTimer);
    copyStatusTimer = window.setTimeout(function () {
      status.textContent = "";
    }, 2200);
  }

  function fallbackCopy(text) {
    const area = document.createElement("textarea");
    area.value = text;
    area.setAttribute("readonly", "");
    area.style.position = "fixed";
    area.style.top = "0";
    area.style.left = "-9999px";
    area.style.opacity = "0";
    document.body.appendChild(area);
    area.focus();
    area.select();
    let copied = false;
    try {
      copied = document.execCommand("copy");
    } catch (error) {
      copied = false;
    }
    document.body.removeChild(area);
    const logView = $("logView");
    if (logView) {
      try { logView.focus({ preventScroll: true }); } catch (error) { logView.focus(); }
    }
    return copied;
  }

  function copyLogs() {
    const text = state && state.detail && state.detail.logs ? state.detail.logs.text || "" : "";
    if (!text) {
      showCopyStatus("暂无可复制的事件");
      return;
    }
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(text).then(
        function () { showCopyStatus("已复制"); },
        function () { showCopyStatus(fallbackCopy(text) ? "已复制" : "复制失败"); }
      );
    } else {
      showCopyStatus(fallbackCopy(text) ? "已复制" : "复制失败");
    }
  }

  function tryPendingFocus() {
    if (!pendingFocus) return;
    const target = $(pendingFocus);
    if (!target) return;
    if (target.disabled) return;
    if (target.closest("[hidden]")) return;
    try {
      target.focus({ preventScroll: false });
    } catch (error) {
      try { target.focus(); } catch (ignored) { return; }
    }
    if (document.activeElement === target) {
      pendingFocus = null;
      scheduleRendered();
    }
  }

  function reportRendered() {
    if (!state) return;
    const active = document.activeElement;
    post({
      type: "rendered",
      rev: state.rev,
      stateKey: state.stateKey || "",
      activeElement: active ? active.id || active.tagName.toLowerCase() : "",
      scrollTop: window.scrollY || 0,
      scrollHeight: document.documentElement.scrollHeight,
      clientHeight: window.innerHeight,
    });
  }

  function scheduleRendered() {
    if (renderedScheduled) return;
    renderedScheduled = true;
    const raf = window.requestAnimationFrame || function (callback) { return window.setTimeout(callback, 16); };
    raf(function () {
      raf(function () {
        renderedScheduled = false;
        reportRendered();
      });
    });
  }

  function updateBridgeMeter(bridge, meterCaption) {
    const meter = $("bridgeMeter");
    if (!meter) return;
    const level = Math.max(0, Math.min(1, Number(bridge.level) || 0));
    const signal = Boolean(bridge.signal);
    meter.classList.toggle("is-signal", signal);
    meter.setAttribute("aria-valuenow", String(Math.round(level * 100)));
    meter.setAttribute("aria-valuetext", bridge.levelText || "");
    meter.setAttribute("aria-label", bridge.meterAccessibleName || "手机音频电平");
    const label = meterCaption && bridge.levelText ? meterCaption + " · " + bridge.levelText : bridge.levelText || "";
    setText("bridgeLevelText", label);
    eqBars.forEach(function (bar, index) {
      if (!signal) {
        bar.style.height = "12px";
        return;
      }
      const shape = 0.35 + 0.65 * Math.abs(Math.sin(index * 1.7 + 0.4));
      bar.style.height = Math.round(10 + level * 38 * shape) + "px";
    });
  }

  function applyDevice(device) {
    const select = $("deviceCombo");
    const wrap = $("deviceSelectWrap");
    const readOnly = $("deviceReadOnly");
    const visible = Boolean(device.comboVisible);

    if (wrap) wrap.hidden = !visible;
    if (readOnly) {
      readOnly.hidden = visible;
      setText("deviceReadOnly", device.readOnlyText || "");
      readOnly.setAttribute("aria-label", device.readOnlyAccessibleName || "");
    }
    setText("deviceCaption", device.caption || "");
    if (!select) return;

    const options = Array.isArray(device.options) ? device.options : [];
    const signature = JSON.stringify(options);
    if (signature !== lastOptionsSignature) {
      lastOptionsSignature = signature;
      select.textContent = "";
      options.forEach(function (option) {
        const node = document.createElement("option");
        node.value = option.value == null ? "" : String(option.value);
        node.textContent = option.label == null ? "" : String(option.label);
        select.appendChild(node);
      });
    }
    if (device.selected != null) {
      const selected = String(device.selected);
      if (select.value !== selected) select.value = selected;
    }
    select.disabled = !device.comboEnabled;
    select.setAttribute("aria-label", device.accessibleName || "iPhone 音频来源，已选");
    setDescription(select, device.description);
  }

  function applyCheckbox(inputId, labelId, descriptionId, check) {
    const input = $(inputId);
    if (!input || !check) return;
    input.checked = Boolean(check.checked);
    input.disabled = check.enabled === false;
    setText(labelId, check.label);
    setText(descriptionId, check.description);
    setDescription(input, check.description);
  }

  function applyAudio(audio) {
    if (!audio || typeof audio !== "object") return;
    setText("audioKicker", audio.kicker);
    setText("audioSettingsHeading", audio.heading);
    const buffer = audio.buffer || {};
    setText("bufferLabel", buffer.label);
    setText("bufferDescription", buffer.description);
    setText("bufferValue", buffer.valueText);
    const bufferValue = $("bufferValue");
    if (bufferValue) bufferValue.setAttribute("aria-label", buffer.valueAccessibleName || "");
    const decrease = $("bufferDecrease");
    if (decrease) {
      decrease.disabled = buffer.enabled === false || buffer.canDecrease === false;
      decrease.setAttribute("aria-label", buffer.decreaseLabel || "");
    }
    const increase = $("bufferIncrease");
    if (increase) {
      increase.disabled = buffer.enabled === false || buffer.canIncrease === false;
      increase.setAttribute("aria-label", buffer.increaseLabel || "");
    }

    const quality = audio.quality || {};
    setText("qualityLabel", quality.label);
    setText("qualityDescription", quality.description);
    const select = $("qualitySelect");
    if (select) {
      const options = Array.isArray(quality.options) ? quality.options : [];
      const signature = JSON.stringify(options);
      if (signature !== lastQualityOptionsSignature) {
        lastQualityOptionsSignature = signature;
        select.textContent = "";
        options.forEach(function (option) {
          const node = document.createElement("option");
          node.value = option.value == null ? "" : String(option.value);
          node.textContent = option.label == null ? "" : String(option.label);
          select.appendChild(node);
        });
      }
      if (quality.value != null) {
        const value = String(quality.value);
        if (select.value !== value) select.value = value;
      }
      select.disabled = quality.enabled === false;
      select.setAttribute("aria-label", quality.accessibleName || quality.label || "");
      setDescription(select, quality.description);
    }
    setText("audioNote", audio.note);
  }

  function outputMatches(device, query) {
    if (!query) return true;
    const haystack = [device.name, device.meta, device.accessibleName]
      .filter(Boolean)
      .join(" ")
      .toLocaleLowerCase();
    return haystack.indexOf(query) >= 0;
  }

  function createOutputDevice(device) {
    const label = document.createElement("label");
    label.className = "output-device";
    label.dataset.deviceId = device.id == null ? "" : String(device.id);

    const input = document.createElement("input");
    input.type = "radio";
    input.name = "outputDevice";
    input.className = "output-device-input";
    input.value = device.id == null ? "" : String(device.id);
    label.appendChild(input);

    const icon = document.createElement("span");
    icon.className = "output-device-icon";
    icon.setAttribute("aria-hidden", "true");
    const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    svg.setAttribute("class", "icon");
    svg.setAttribute("aria-hidden", "true");
    svg.setAttribute("focusable", "false");
    const use = document.createElementNS("http://www.w3.org/2000/svg", "use");
    use.setAttribute("href", device.isHeadphones ? "#i-headphones" : "#i-speaker");
    svg.appendChild(use);
    icon.appendChild(svg);
    label.appendChild(icon);

    const copy = document.createElement("span");
    copy.className = "output-device-copy";
    const name = document.createElement("span");
    name.className = "output-device-name";
    name.textContent = device.name == null ? "" : String(device.name);
    const meta = document.createElement("span");
    meta.className = "output-device-meta";
    meta.textContent = device.meta == null ? "" : String(device.meta);
    copy.appendChild(name);
    copy.appendChild(meta);
    label.appendChild(copy);

    const mark = document.createElement("span");
    mark.className = "output-device-mark";
    mark.setAttribute("aria-hidden", "true");
    label.appendChild(mark);

    return label;
  }

  function renderOutputDevices(output) {
    const list = $("outputDeviceList");
    if (!list) return;
    const devices = Array.isArray(output.devices) ? output.devices : [];
    const active = document.activeElement;
    const listHadFocus = Boolean(active && list.contains(active));
    const focusedValue = listHadFocus && active.classList && active.classList.contains("output-device-input")
      ? active.value
      : "";

    const signature = JSON.stringify(devices.map(function (device) {
      return [device.id, device.name, device.meta, Boolean(device.isHeadphones)];
    }));
    if (signature !== lastOutputDevicesSignature) {
      lastOutputDevicesSignature = signature;
      list.textContent = "";
      devices.forEach(function (device) {
        list.appendChild(createOutputDevice(device));
      });
    }

    const query = outputQuery.trim().toLocaleLowerCase();
    let visibleCount = 0;
    const byId = {};
    devices.forEach(function (device) {
      byId[device.id == null ? "" : String(device.id)] = device;
    });
    Array.prototype.forEach.call(list.querySelectorAll(".output-device"), function (row) {
      const device = byId[row.dataset.deviceId] || {};
      const input = row.querySelector(".output-device-input");
      const matched = outputMatches(device, query);
      row.hidden = !matched;
      if (!matched) return;
      visibleCount += 1;
      if (!input) return;
      input.checked = Boolean(device.isDefault);
      input.disabled = output.enabled === false;
      input.setAttribute("aria-label", device.accessibleName || device.name || "");
    });

    if (listHadFocus) {
      const inputs = list.querySelectorAll(".output-device-input");
      let restore = null;
      Array.prototype.forEach.call(inputs, function (input) {
        if (focusedValue && input.value === focusedValue) restore = input;
        else if (!restore && !focusedValue && input.checked) restore = input;
      });
      if (restore) restore.focus();
    }

    if (query) {
      const format = output.filteredCountFormat || "";
      setText("outputDevicesCount", format.replace("{0}", String(visibleCount)).replace("{1}", String(devices.length)));
    } else {
      setText("outputDevicesCount", output.countText || "");
    }

    const empty = $("outputDeviceEmpty");
    if (empty) {
      let message = "";
      if (!output.hasError && devices.length === 0) message = output.emptyText || "";
      else if (!output.hasError && devices.length > 0 && visibleCount === 0) message = output.noMatchText || "";
      empty.textContent = message;
      empty.hidden = !message;
    }
  }

  function applyOutputDevices(output) {
    if (!output || typeof output !== "object") return;
    setText("outputDevicesHeading", output.heading);
    setText("outputDevicesDescription", output.description);
    setText("outputSearchLabel", output.searchLabel);

    const search = $("outputDeviceSearch");
    if (search) {
      search.placeholder = output.searchPlaceholder || "";
      search.setAttribute("aria-label", output.searchAccessibleName || output.searchLabel || "");
      search.disabled = output.enabled === false;
    }

    const error = $("outputDevicesError");
    if (error) {
      const message = output.hasError ? output.errorText || "" : "";
      if (error.textContent !== message) error.textContent = message;
      error.hidden = !message;
    }
    const feedback = $("outputDevicesFeedback");
    if (feedback) {
      const message = output.feedback || "";
      if (feedback.textContent !== message) feedback.textContent = message;
      feedback.hidden = !message;
    }

    renderOutputDevices(output);
  }

  function applyView(view) {
    if (!view || typeof view !== "object") return;
    state = view;

    root.dataset.state = view.stateKey || "";
    themePreference = normalizePreference(view.themePreference);
    theme = view.theme === "dark" ? "dark" : "light";
    applyThemeVisual();

    if (view.title) document.title = view.title;
    setText("brandName", view.brand);
    setText("brandSub", view.brandSubtitle);
    setImage("brandIcon", view.iconDataUri);
    setImage("aboutIcon", view.iconDataUri);

    // Main status
    const pill = $("statusPill");
    if (pill) {
      pill.dataset.state = view.tone || "neutral";
      pill.classList.toggle("is-pulsing", Boolean(view.dotPulse));
    }
    setText("statusTitle", view.mainStatus);
    const statusTitle = $("statusTitle");
    if (statusTitle) statusTitle.setAttribute("aria-label", view.statusAccessibleName || view.mainStatus || "");
    setText("statusExplanation", view.explanation);
    setStatusAnnouncement(view.statusAnnouncement || "");

    // Hero bridge summary
    const bridge = view.bridge || {};
    setText("deviceSourceName", bridge.sourceName);
    setText("deviceSourceMeta", bridge.sourceMeta);
    setText("outputDeviceName", bridge.outputName);
    setText("outputDeviceMeta", bridge.outputMeta);
    setText("metricBuffer", bridge.bufferText);
    setText("metricBytes", bridge.bytesText);
    setText("metricReconnect", bridge.reconnectText);
    updateBridgeMeter(bridge, view.detail && view.detail.meter ? view.detail.meter.caption : "");

    // Primary action
    const button = view.button || {};
    const startButton = $("startButton");
    if (startButton) {
      setText("startButtonLabel", button.text);
      startButton.disabled = !button.enabled;
      startButton.dataset.mode = button.busy ? "busy" : button.isStop ? "stop" : "start";
      startButton.classList.toggle("is-busy", Boolean(button.busy));
      startButton.setAttribute("aria-busy", button.busy ? "true" : "false");
      startButton.setAttribute("aria-label", button.accessibleName || button.text || "");
      setDescription(startButton, button.description);
    }
    const bridgeRefresh = $("bridgeRefreshButton");
    const device = view.device || {};
    if (bridgeRefresh) {
      bridgeRefresh.disabled = device.refreshEnabled === false;
      bridgeRefresh.setAttribute("aria-label", device.refreshAccessibleName || "刷新已绑定 iPhone");
      setDescription(bridgeRefresh, device.refreshDescription, "刷新已绑定 iPhone");
    }

    // Alert
    const alert = view.alert || {};
    const alertVisible = Boolean(alert.visible);
    const alertWrap = $("alertWrap");
    const alertBar = $("alertBar");
    if (alertWrap) alertWrap.hidden = !alertVisible;
    if (alertBar) {
      alertBar.hidden = !alertVisible;
      alertBar.dataset.tone = alert.tone || (alert.isError ? "error" : "warning");
      alertBar.setAttribute("aria-label", alert.accessibleName || "");
      setDescription(alertBar, alert.description);
    }
    setText("alertTitle", alert.title);
    setText("alertBody", alert.body);
    const glyphUse = $("alertGlyphUse");
    if (glyphUse) glyphUse.setAttribute("href", alert.isError ? "#i-alert-circle" : "#i-alert-triangle");
    const alertAction = $("alertActionButton");
    if (alertAction) {
      const hasAction = alertVisible && Boolean(alert.actionLabel) && Boolean(alert.action);
      alertAction.hidden = !hasAction;
      setText("alertActionButton", hasAction ? alert.actionLabel : "");
      setDescription(alertAction, alert.actionDescription);
    }

    // Output line and source
    const output = view.output || {};
    const outputRow = $("outputRow");
    if (outputRow) {
      outputRow.hidden = !output.visible;
      outputRow.dataset.tone = output.tone || "secondary";
    }
    const outputCaption = $("outputCaption");
    if (outputCaption) outputCaption.textContent = output.caption ? output.caption + "：" : "";
    setText("outputLine", output.line);
    const outputLine = $("outputLine");
    if (outputLine) outputLine.setAttribute("aria-label", output.accessibleName || output.line || "");

    applyDevice(device);

    // Details
    const detail = view.detail || {};
    const detailCard = $("detailCard");
    if (detailCard) {
      detailCard.hidden = !detail.expanded;
      detailCard.setAttribute("aria-label", detail.regionAccessibleName || "运行详情");
    }
    const detailsToggle = $("detailsToggle");
    if (detailsToggle) {
      detailsToggle.dataset.expanded = detail.expanded ? "true" : "false";
      setText("detailsToggleText", detail.headerText);
      setText("detailsRight", detail.headerRight);
      detailsToggle.setAttribute("aria-label", detail.headerAccessibleName || "");
      setDescription(detailsToggle, detail.headerDescription);
    }
    setText("deviceCaption", detail.sourceCaption);
    const rows = Array.isArray(detail.rows) ? detail.rows : [];
    rows.forEach(function (row, index) {
      if (index >= rowIds.length) return;
      setText(rowLabelIds[index], row.label);
      setText(rowIds[index], row.value);
      const valueNode = $(rowIds[index]);
      if (!valueNode) return;
      valueNode.setAttribute("aria-label", row.value || "");
      if (row.tone === "warn" || row.tone === "error") valueNode.dataset.tone = row.tone;
      else delete valueNode.dataset.tone;
    });
    setText("detailExtra", detail.extra);

    // Inline meter
    const meter = detail.meter || {};
    const meterSection = $("meterSection");
    if (meterSection) meterSection.hidden = !meter.visible;
    setText("meterCaption", meter.caption);
    setText("levelText", meter.levelText);
    setText("meterStats", meter.stats);
    const levelMeter = $("levelMeter");
    if (levelMeter) {
      const level = Math.max(0, Math.min(1, Number(meter.value) || 0));
      levelMeter.classList.toggle("is-signal", Boolean(meter.signal));
      levelMeter.setAttribute("aria-valuenow", String(Math.round(level * 100)));
      levelMeter.setAttribute("aria-valuetext", meter.levelText || "");
      levelMeter.setAttribute("aria-label", meter.accessibleName || "手机音频电平");
    }
    const fill = $("levelMeterFill");
    if (fill) {
      const level = Math.max(0, Math.min(1, Number(meter.value) || 0));
      fill.style.width = (level * 100).toFixed(1) + "%";
    }

    // Logs
    const logs = detail.logs || {};
    setText("logsHeading", logs.heading);
    const logsButton = $("logsButton");
    if (logsButton) {
      setText("logsButton", logs.buttonText);
      logsButton.setAttribute("aria-label", logs.buttonAccessibleName || logs.buttonText || "");
      setDescription(logsButton, logs.buttonDescription);
    }
    setText("logHint", logs.hint);
    const logView = $("logView");
    if (logView) {
      logView.setAttribute("aria-label", logs.accessibleName || "");
      setDescription(logView, logs.description);
      const newText = logs.hasEntries ? logs.text || "" : "";
      const signature = newText + "\u0000" + (logs.emptyText || "");
      if (signature !== lastLogsSignature) {
        lastLogsSignature = signature;
        renderLogs(logView, newText, logs.emptyText);
      }
    }

    // Detail feedback
    const detailFeedback = view.detailFeedback || {};
    const detailFeedbackNode = $("detailFeedback");
    if (detailFeedbackNode) {
      detailFeedbackNode.hidden = !detailFeedback.visible;
      setText("detailFeedback", detailFeedback.text);
    }

    // Settings and footer controls
    const footer = view.footer || {};
    applyCheckbox("autoReconnectCheck", "autoReconnectLabel", "autoReconnectDesc", footer.autoReconnect);
    applyCheckbox("autoConnectCheck", "autoConnectLabel", "autoConnectDesc", footer.autoConnect);
    applyCheckbox("startWithWindowsCheck", "startWithWindowsLabel", "startWithWindowsDesc", footer.startWithWindows);
    const footerFeedback = view.footerFeedback || {};
    const footerFeedbackNode = $("footerFeedback");
    if (footerFeedbackNode) {
      footerFeedbackNode.hidden = !footerFeedback.visible;
      setText("footerFeedbackTitle", footerFeedback.title);
      setText("footerFeedbackDetail", footerFeedback.detail);
    }
    const hide = footer.hide || {};
    const hideButton = $("hideButton");
    if (hideButton) {
      setText("hideButtonLabel", hide.text);
      hideButton.setAttribute("aria-label", hide.accessibleName || hide.text || "");
      setDescription(hideButton, hide.description);
    }

    applyAudio(view.audio);
    applyOutputDevices(view.outputDevices);

    tryPendingFocus();
    scheduleRendered();
  }

  function updateNav() {
    const ids = ["receiver", "details", "settings"];
    let current = ids[0];
    const marker = window.scrollY + Math.min(Math.max(window.innerHeight * 0.35, 160), 320);
    ids.forEach(function (id) {
      const section = $(id);
      if (!section) return;
      const top = section.getBoundingClientRect().top + window.scrollY;
      if (top <= marker) current = id;
    });
    const atBottom = window.innerHeight + window.scrollY >= document.documentElement.scrollHeight - 4;
    if (atBottom) current = ids[ids.length - 1];
    document.querySelectorAll(".primary-nav a").forEach(function (link) {
      const active = link.dataset.nav === current;
      link.classList.toggle("is-active", active);
      if (active) link.setAttribute("aria-current", "location");
      else link.removeAttribute("aria-current");
    });
  }

  function onScroll() {
    if (navTicking) return;
    navTicking = true;
    const raf = window.requestAnimationFrame || function (callback) { return window.setTimeout(callback, 16); };
    raf(function () {
      navTicking = false;
      updateNav();
    });
  }

  function onWebMessage(event) {
    let message = event ? event.data : null;
    if (typeof message === "string") {
      try {
        message = JSON.parse(message);
      } catch (error) {
        return;
      }
    }
    if (!message || typeof message !== "object") return;
    try {
      if (message.type === "view") {
        applyView(message.state);
      } else if (message.type === "focus") {
        pendingFocus = message.target || null;
        tryPendingFocus();
      }
    } catch (error) {
      reportJsError(error, "message:" + (message.type || "unknown"));
    }
  }

  function initEqBars() {
    const meter = $("bridgeMeter");
    if (!meter) return;
    for (let index = 0; index < 24; index += 1) {
      const bar = document.createElement("span");
      bar.style.setProperty("--d", String(index));
      bar.style.height = "12px";
      meter.appendChild(bar);
      eqBars.push(bar);
    }
  }

  function init() {
    initEqBars();
    applyContrastMode();
    applyThemeVisual();
    watchMedia(darkQuery, onSystemThemeChanged);
    watchMedia(contrastQuery, applyContrastMode);
    watchMedia(forcedColorsQuery, applyContrastMode);

    const readOnly = $("deviceReadOnly");
    if (readOnly) readOnly.setAttribute("role", "group");

    const startButton = $("startButton");
    if (startButton) {
      startButton.addEventListener("click", function () {
        if (!state) return;
        post({ type: "action" });
      });
    }

    const bridgeRefresh = $("bridgeRefreshButton");
    if (bridgeRefresh) {
      bridgeRefresh.addEventListener("click", function () {
        post({ type: "refresh" });
      });
    }

    const refreshButton = $("refreshButton");
    if (refreshButton) {
      refreshButton.addEventListener("click", function () {
        post({ type: "refresh" });
      });
    }

    const detailsToggle = $("detailsToggle");
    if (detailsToggle) {
      detailsToggle.addEventListener("click", function () {
        post({ type: "toggleDetails" });
      });
    }

    const logsButton = $("logsButton");
    if (logsButton) {
      logsButton.addEventListener("click", function () {
        post({ type: "openLogs" });
      });
    }

    const alertAction = $("alertActionButton");
    if (alertAction) {
      alertAction.addEventListener("click", function () {
        if (!state || !state.alert || !state.alert.visible || !state.alert.action) return;
        post({ type: "alertAction", action: state.alert.action });
      });
    }

    const hideButton = $("hideButton");
    if (hideButton) {
      hideButton.addEventListener("click", function () {
        post({ type: "hide" });
      });
    }

    const select = $("deviceCombo");
    if (select) {
      select.addEventListener("change", function () {
        post({ type: "selectDevice", address: select.value });
      });
    }

    const bufferDecrease = $("bufferDecrease");
    if (bufferDecrease) {
      bufferDecrease.addEventListener("click", function () {
        post({ type: "buffer", delta: -20 });
      });
    }

    const bufferIncrease = $("bufferIncrease");
    if (bufferIncrease) {
      bufferIncrease.addEventListener("click", function () {
        post({ type: "buffer", delta: 20 });
      });
    }

    const qualitySelect = $("qualitySelect");
    if (qualitySelect) {
      qualitySelect.addEventListener("change", function () {
        post({ type: "quality", value: qualitySelect.value });
      });
    }

    const outputSearch = $("outputDeviceSearch");
    if (outputSearch) {
      outputSearch.addEventListener("input", function () {
        outputQuery = outputSearch.value || "";
        if (state && state.outputDevices) renderOutputDevices(state.outputDevices);
      });
    }

    const outputList = $("outputDeviceList");
    if (outputList) {
      outputList.addEventListener("change", function (event) {
        const target = event.target;
        if (!target || target.name !== "outputDevice" || !target.checked) return;
        post({ type: "selectOutput", id: target.value });
      });
    }

    document.querySelectorAll(".theme-option").forEach(function (button) {
      button.addEventListener("click", function () {
        setThemePreference(button.dataset.pref);
      });
    });

    const checkboxNames = [
      ["autoReconnectCheck", "autoreconnect"],
      ["autoConnectCheck", "autoconnect"],
      ["startWithWindowsCheck", "startwithwindows"],
    ];
    checkboxNames.forEach(function (entry) {
      const input = $(entry[0]);
      if (!input) return;
      input.addEventListener("change", function () {
        post({ type: "checkbox", name: entry[1], checked: Boolean(input.checked) });
      });
    });

    const logView = $("logView");
    if (logView) {
      logView.addEventListener("keydown", function (event) {
        if ((event.ctrlKey || event.metaKey) && (event.key === "c" || event.key === "C")) {
          event.preventDefault();
          copyLogs();
          return;
        }
        const lineStep = 22;
        const pageStep = Math.max(40, logView.clientHeight - 40);
        switch (event.key) {
          case "ArrowDown":
            logView.scrollTop += lineStep;
            event.preventDefault();
            break;
          case "ArrowUp":
            logView.scrollTop -= lineStep;
            event.preventDefault();
            break;
          case "PageDown":
            logView.scrollTop += pageStep;
            event.preventDefault();
            break;
          case "PageUp":
            logView.scrollTop -= pageStep;
            event.preventDefault();
            break;
          case "Home":
            logView.scrollTop = 0;
            event.preventDefault();
            break;
          case "End":
            logView.scrollTop = logView.scrollHeight;
            event.preventDefault();
            break;
          default:
            break;
        }
      });
    }

    window.addEventListener("scroll", onScroll, { passive: true });
    window.addEventListener("resize", onScroll);
    updateNav();

    if (webview) webview.addEventListener("message", onWebMessage);
    if (document.fonts && document.fonts.ready) {
      document.fonts.ready.then(function () { scheduleRendered(); }, function () { });
    }

    post({
      type: "ready",
      dpr: window.devicePixelRatio || 1,
      fonts: probeFonts(),
      viewport: { width: window.innerWidth, height: window.innerHeight },
      systemTheme: systemTheme(),
      reducedMotion: Boolean(reducedMotionQuery && reducedMotionQuery.matches),
    });
  }

  init();

  // Read-only hook for diagnostics/tests; it never changes app state.
  window.__phoneaudio = {
    getState: function () {
      return state;
    },
  };
})();

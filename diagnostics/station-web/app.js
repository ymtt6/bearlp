"use strict";

(() => {
  const element = (id) => document.getElementById(id);
  const ui = Object.fromEntries([
    "connectForm", "apiKey", "connectButton", "disconnectButton", "connectionPanel", "connectionStatus",
    "stationName", "stationAddress", "labelForm", "printInputs", "printerSelect", "templateSelect",
    "copiesInput", "fields", "previewButton", "previewImage", "previewPlaceholder", "previewTarget",
    "previewStatus", "confirmPrint", "printButton", "printStatus", "refreshJobsButton", "recentJobs",
    "historyStatus", "emptyHistory"
  ].map((id) => [id, element(id)]));
  const storageKey = "bearlp.web.jobs.v1";
  const queryMessages = new Map();
  const state = {
    key: "", session: 0, connected: false, connecting: false, previewing: false, printing: false,
    station: "", printers: [], fieldNames: Object.create(null), hashes: Object.create(null),
    revision: 0, preview: null, querying: new Set(), controllers: new Set()
  };
  let history = readHistory();
  ui.stationAddress.textContent = window.location.origin;

  function message(target, text, kind = "") {
    target.textContent = text;
    target.classList.toggle("error", kind === "error");
    target.classList.toggle("success", kind === "success");
  }

  function safeMessage(value, fallback) {
    if (typeof value !== "string" || !value) return fallback;
    let text = value;
    if (state.key) text = text.split(state.key).join("[密钥已隐藏]");
    return text.replace(/[\u0000-\u0008\u000b\u000c\u000e-\u001f]/g, "").slice(0, 600);
  }

  function syncControls() {
    ui.connectButton.disabled = state.connecting || state.printing;
    ui.disconnectButton.disabled = state.printing;
    ui.disconnectButton.hidden = !state.connected;
    ui.printInputs.disabled = !state.connected || state.printing;
    ui.previewButton.disabled = !state.connected || state.previewing || state.printing || !ui.templateSelect.value || !ui.printerSelect.value;
    ui.confirmPrint.disabled = !state.preview || state.printing;
    ui.printButton.disabled = !state.connected || !state.preview || !ui.confirmPrint.checked || state.printing;
    ui.refreshJobsButton.disabled = !state.connected || state.querying.size > 0;
    ui.previewButton.textContent = state.previewing ? "正在生成预览…" : "生成预览";
    ui.printButton.textContent = state.printing ? "正在提交，请稍候…" : "提交到工位打印";
  }

  function invalidatePreview(text = "内容已改变，请重新生成预览。") {
    state.revision += 1;
    state.preview = null;
    ui.confirmPrint.checked = false;
    ui.previewImage.hidden = true;
    ui.previewImage.removeAttribute("src");
    ui.previewPlaceholder.hidden = false;
    ui.previewPlaceholder.textContent = text;
    ui.previewTarget.textContent = "";
    message(ui.previewStatus, text);
    syncControls();
  }

  function disconnect() {
    state.session += 1;
    for (const controller of state.controllers) controller.abort();
    state.key = "";
    state.connected = false;
    state.connecting = false;
    state.previewing = false;
    state.printing = false;
    ui.apiKey.value = "";
    ui.connectionPanel.open = true;
    message(ui.connectionStatus, "尚未连接");
    invalidatePreview("连接工位后可生成预览。");
    renderHistory();
  }

  async function api(path, body, timeout = 15000) {
    if (!path.startsWith("/bearlp/v2/")) throw new Error("接口路径无效。");
    const controller = new AbortController();
    state.controllers.add(controller);
    const timer = window.setTimeout(() => controller.abort(), timeout);
    try {
      const headers = { "X-bearlp-Key": state.key, "Accept": "application/json" };
      const options = {
        method: body === undefined ? "GET" : "POST", headers,
        mode: "same-origin", redirect: "error", credentials: "omit", cache: "no-store", signal: controller.signal
      };
      if (body !== undefined) {
        headers["Content-Type"] = "application/json";
        options.body = JSON.stringify(body);
      }
      const response = await fetch(path, options);
      const text = await response.text();
      let reply;
      try { reply = JSON.parse(text); }
      catch { throw new Error("工位返回的响应格式无法识别。"); }
      if (!response.ok || !reply || reply.code !== "0") {
        const error = new Error(safeMessage(reply && reply.message, "请求未完成，请检查工位连接和 API Key。"));
        error.httpStatus = response.status;
        throw error;
      }
      return reply;
    } catch (error) {
      if (error.name === "AbortError") throw new Error("请求超时或已断开，请检查工位连接。");
      if (error instanceof TypeError) throw new Error("无法连接工位，请检查网络、端口及允许的调用方地址。");
      throw error;
    } finally {
      window.clearTimeout(timer);
      state.controllers.delete(controller);
    }
  }

  function option(text, value, disabled = false) {
    const item = document.createElement("option");
    item.textContent = text;
    item.value = value;
    item.disabled = disabled;
    return item;
  }

  ui.connectForm.addEventListener("submit", async (event) => {
    event.preventDefault();
    if (state.connecting || state.printing) return;
    const key = ui.apiKey.value.trim();
    if (!key) return;
    disconnect();
    state.key = key;
    state.connecting = true;
    const session = state.session;
    ui.apiKey.value = "";
    message(ui.connectionStatus, "正在连接…");
    syncControls();
    try {
      const [status, catalog] = await Promise.all([api("/bearlp/v2/status"), api("/bearlp/v2/templates")]);
      if (session !== state.session) return;
      if (typeof status.station !== "string" || typeof catalog.station !== "string" || catalog.station !== status.station || !Array.isArray(status.printers) || !Array.isArray(catalog.templates))
        throw new Error("工位目录与状态信息不一致，请刷新后重新连接。");
      state.station = status.station;
      state.printers = status.printers.filter((printer) => printer && typeof printer.printerKey === "string" && typeof printer.printerName === "string");
      state.fieldNames = catalog.templateFields && typeof catalog.templateFields === "object" ? catalog.templateFields : Object.create(null);
      state.hashes = catalog.templateHashes && typeof catalog.templateHashes === "object" ? catalog.templateHashes : Object.create(null);
      ui.printerSelect.replaceChildren();
      for (const printer of state.printers) {
        ui.printerSelect.append(option(printer.printerName + (printer.available === true ? "" : "（队列不可用）"), printer.printerKey, printer.available !== true));
      }
      const available = state.printers.find((printer) => printer.available === true);
      if (available) ui.printerSelect.value = available.printerKey;
      else ui.printerSelect.prepend(option("当前没有可用打印机", "", true));
      ui.templateSelect.replaceChildren();
      for (const code of catalog.templates) if (typeof code === "string") ui.templateSelect.append(option(code, code));
      if (!ui.templateSelect.options.length) ui.templateSelect.append(option("当前工位没有模板", "", true));
      state.connected = true;
      ui.stationName.textContent = state.station;
      ui.connectionPanel.open = false;
      buildFields();
      message(ui.connectionStatus, "已连接", "success");
      renderHistory();
      void refreshHistory();
    } catch (error) {
      if (session !== state.session) return;
      state.key = "";
      message(ui.connectionStatus, safeMessage(error.message, "连接失败，请重试。"), "error");
      ui.connectionPanel.open = true;
    } finally {
      if (session === state.session) state.connecting = false;
      syncControls();
    }
  });

  function buildFields() {
    ui.fields.replaceChildren();
    const code = ui.templateSelect.value;
    const names = Object.prototype.hasOwnProperty.call(state.fieldNames, code) && Array.isArray(state.fieldNames[code]) ? state.fieldNames[code] : [];
    const distinct = Array.from(new Set(names.filter((name) => typeof name === "string")));
    distinct.forEach((name, index) => {
      const wrapper = document.createElement("div");
      const label = document.createElement("label");
      const input = document.createElement("input");
      input.type = "text";
      input.id = "business-field-" + index;
      input.dataset.field = name;
      input.autocomplete = "off";
      input.spellcheck = false;
      label.htmlFor = input.id;
      label.textContent = name;
      wrapper.append(label, input);
      ui.fields.append(wrapper);
    });
    invalidatePreview("填写业务内容后生成预览。");
  }

  ui.templateSelect.addEventListener("change", buildFields);
  ui.labelForm.addEventListener("input", () => invalidatePreview());
  ui.labelForm.addEventListener("change", () => invalidatePreview());
  ui.apiKey.addEventListener("input", () => invalidatePreview("密钥已改变，请重新连接并生成预览。"));
  ui.confirmPrint.addEventListener("change", syncControls);
  ui.disconnectButton.addEventListener("click", disconnect);

  function newJobId() {
    const random = new Uint8Array(16);
    window.crypto.getRandomValues(random);
    return "web-" + Date.now().toString(36) + "-" + Array.from(random, (byte) => byte.toString(16).padStart(2, "0")).join("");
  }

  function currentPayload(jobId) {
    const printer = state.printers.find((item) => item.printerKey === ui.printerSelect.value && item.available === true);
    const copies = Number(ui.copiesInput.value);
    if (!printer) throw new Error("请选择当前可用的打印机。");
    if (!ui.templateSelect.value) throw new Error("请选择标签模板。");
    if (!Number.isInteger(copies) || copies < 1 || copies > 32767) throw new Error("份数需要是 1 至 32767 的整数。");
    const fields = Object.create(null);
    for (const input of ui.fields.querySelectorAll("input[data-field]")) fields[input.dataset.field] = input.value;
    const payload = { station: state.station, jobId, printerKey: printer.printerKey, templateCode: ui.templateSelect.value, fields, copies };
    const hash = Object.prototype.hasOwnProperty.call(state.hashes, payload.templateCode) ? state.hashes[payload.templateCode] : null;
    if (typeof hash === "string" && /^[a-f0-9]{64}$/i.test(hash)) payload.templateSha256 = hash;
    return payload;
  }

  ui.labelForm.addEventListener("submit", async (event) => {
    event.preventDefault();
    if (!state.connected || state.previewing || state.printing) return;
    invalidatePreview("正在生成预览…");
    const revision = state.revision;
    const session = state.session;
    state.previewing = true;
    syncControls();
    try {
      const payload = currentPayload(newJobId());
      const reply = await api("/bearlp/v2/preview", payload, 60000);
      if (session !== state.session || revision !== state.revision) return;
      if (reply.jobId !== payload.jobId || typeof reply.pngBase64 !== "string" || !/^iVBORw0KGgo[A-Za-z0-9+/=\r\n]*$/.test(reply.pngBase64) ||
          typeof reply.templateSha256 !== "string" || !/^[a-f0-9]{64}$/i.test(reply.templateSha256))
        throw new Error("预览结果缺少图像、作业标识或模板版本，请重新生成。");
      if (payload.templateSha256 && payload.templateSha256.toUpperCase() !== reply.templateSha256.toUpperCase())
        throw new Error("模板版本已经改变，请重新连接工位后生成预览。");
      payload.templateSha256 = reply.templateSha256;
      state.preview = { payload, revision, session };
      ui.previewImage.src = "data:image/png;base64," + reply.pngBase64;
      ui.previewImage.hidden = false;
      ui.previewPlaceholder.hidden = true;
      const printer = state.printers.find((item) => item.printerKey === payload.printerKey);
      ui.previewTarget.textContent = printer.printerName + " · " + payload.copies + " 份";
      message(ui.previewStatus, "预览已就绪 · " + payload.templateCode, "success");
      message(ui.printStatus, "核对预览后勾选确认，再提交打印。");
    } catch (error) {
      if (session === state.session && revision === state.revision) {
        message(ui.previewStatus, safeMessage(error.message, "生成预览失败，请检查输入内容。"), "error");
        ui.previewPlaceholder.textContent = "本次预览未生成，请检查提示后重试。";
      }
    } finally {
      if (session === state.session) state.previewing = false;
      syncControls();
    }
  });

  ui.printButton.addEventListener("click", async () => {
    if (!state.connected || state.printing || !state.preview || !ui.confirmPrint.checked) return;
    const preview = state.preview;
    if (preview.revision !== state.revision || preview.session !== state.session) { invalidatePreview(); return; }
    try {
      const current = currentPayload(preview.payload.jobId);
      current.templateSha256 = preview.payload.templateSha256;
      if (JSON.stringify(current) !== JSON.stringify(preview.payload)) { invalidatePreview(); return; }
    } catch (error) {
      invalidatePreview(safeMessage(error.message, "请重新核对输入并生成预览。"));
      return;
    }
    state.printing = true;
    state.preview = null;
    ui.confirmPrint.checked = false;
    syncControls();
    const printer = state.printers.find((item) => item.printerKey === preview.payload.printerKey);
    const record = {
      id: preview.payload.jobId, station: preview.payload.station, printerKey: preview.payload.printerKey,
      printerName: printer.printerName, templateCode: preview.payload.templateCode,
      copies: preview.payload.copies, createdAt: new Date().toISOString(), status: "sending"
    };
    try {
      remember(record);
    } catch {
      state.printing = false;
      invalidatePreview("浏览器无法保存查询记录，请允许此站点存储后重新生成预览。");
      message(ui.printStatus, "发送前的记录保存失败，本次请求未发送到工位。", "error");
      return;
    }
    message(ui.printStatus, "正在提交原作业，请等待工位响应。");
    try {
      const reply = await api("/bearlp/v2/print", preview.payload, 45000);
      record.status = reply.queueAccepted === true || reply.status === "submitted" || reply.status === "duplicate" ? "accepted" : "uncertain";
      recordState(record, record.status);
      message(ui.printStatus, record.status === "accepted" ? "已提交到 Windows 队列，实际出纸请现场核对。" : "工位结果待核对，请查询原作业。", record.status === "accepted" ? "success" : "error");
    } catch (error) {
      recordState(record, "uncertain");
      message(ui.printStatus, "提交结果待核对。请先查询原作业并核对现场，勿重新提交同一标签。", "error");
      await queryRecord(record);
    } finally {
      state.printing = false;
      message(ui.previewStatus, "本次预览已用于提交。再次打印需要重新生成预览。");
      syncControls();
    }
  });

  function readHistory() {
    try {
      const current = localStorage.getItem(storageKey);
      // Compatibility input only: retain the former key as a recovery copy and never replace new history.
      const previous = current === null ? localStorage.getItem("LabelPrint.web.jobs.v1") : null;
      const data = JSON.parse(current === null ? previous || "[]" : current);
      if (!Array.isArray(data)) return [];
      const records = data.filter((entry) => entry && typeof entry.id === "string" && /^[A-Za-z0-9_-]{1,192}$/.test(entry.id))
        .slice(0, 30).map((entry) => ({
          id: entry.id, station: String(entry.station || "").slice(0, 128),
          printerKey: String(entry.printerKey || "").slice(0, 128), printerName: String(entry.printerName || "").slice(0, 256),
          templateCode: String(entry.templateCode || "").slice(0, 128),
          copies: Number.isInteger(entry.copies) && entry.copies > 0 && entry.copies <= 32767 ? entry.copies : 1,
          createdAt: typeof entry.createdAt === "string" ? entry.createdAt.slice(0, 40) : "",
          status: ["sending", "accepted", "uncertain", "confirmed", "queue-completed"].includes(entry.status) ? entry.status : "uncertain"
        }));
      if (previous !== null) {
        try { persistHistory(records); }
        catch { /* Storage may be read-only or full; keep the existing records available for queries. */ }
      }
      return records;
    } catch { return []; }
  }

  function remember(record) {
    const next = [record, ...history.filter((item) => item.id !== record.id)].slice(0, 30);
    persistHistory(next);
    history = next;
    renderHistory();
  }

  function recordState(record, status) {
    record.status = status;
    try { persistHistory(history); }
    catch { message(ui.historyStatus, "浏览器记录更新失败，已保存的原作业 ID 仍可用于查询。", "error"); }
    renderHistory();
  }

  function persistHistory(records) {
    const metadata = records.slice(0, 30).map((record) => ({
      id: record.id, station: record.station, printerKey: record.printerKey, printerName: record.printerName,
      templateCode: record.templateCode, copies: record.copies, createdAt: record.createdAt, status: record.status
    }));
    localStorage.setItem(storageKey, JSON.stringify(metadata));
  }

  function resultText(record) {
    switch (record.status) {
      case "accepted": return "Windows 队列已接收 · 实物出纸待现场核对";
      case "queue-completed": return "Windows 队列报告完成 · 实物出纸待现场核对";
      case "confirmed": return "工位已记录实物出纸确认";
      case "sending": return "已保存发送记录 · 请查询原作业结果";
      default: return "结果待核对 · 请查询原作业并核对现场";
    }
  }

  function renderHistory() {
    ui.recentJobs.replaceChildren();
    ui.emptyHistory.hidden = history.length > 0;
    for (const record of history) {
      const row = document.createElement("li");
      row.className = "job-row";
      row.dataset.jobId = record.id;
      const content = document.createElement("div");
      const title = document.createElement("p");
      title.className = "job-title";
      title.textContent = record.templateCode + " · " + record.copies + " 份";
      const detail = document.createElement("p");
      detail.className = "job-detail";
      detail.textContent = record.station + " · " + record.printerName;
      const id = document.createElement("p");
      id.className = "job-id";
      id.textContent = record.id;
      const result = document.createElement("p");
      result.className = "job-result";
      result.textContent = queryMessages.get(record.id) || resultText(record);
      content.append(title, detail, id, result);
      const query = document.createElement("button");
      query.type = "button";
      query.dataset.action = "query-job";
      query.textContent = state.querying.has(record.id) ? "查询中…" : "查询";
      query.disabled = !state.connected || state.querying.has(record.id) || record.station !== state.station;
      query.addEventListener("click", () => { void queryRecord(record); });
      row.append(content, query);
      ui.recentJobs.append(row);
    }
    syncControls();
  }

  async function queryRecord(record) {
    if (!state.connected || state.querying.has(record.id) || record.station !== state.station) return;
    const session = state.session;
    state.querying.add(record.id);
    renderHistory();
    try {
      const reply = await api("/bearlp/v2/jobs/" + encodeURIComponent(record.id));
      if (session !== state.session) return;
      if (reply.jobId !== record.id || reply.station !== record.station) throw new Error("作业回执标识不一致，请联系工位核对。");
      queryMessages.delete(record.id);
      const status = reply.deviceConfirmed === true ? "confirmed" : reply.queueState === "completed" ? "queue-completed" : reply.queueAccepted === true || reply.state === "submitted" ? "accepted" : "uncertain";
      recordState(record, status);
    } catch (error) {
      if (session !== state.session) return;
      queryMessages.set(record.id, error.httpStatus === 404 ? "工位尚无该 ID 的回执，请保留原作业并核对现场。" : safeMessage(error.message, "暂时无法查询，请稍后查询原作业。"));
    } finally {
      state.querying.delete(record.id);
      renderHistory();
    }
  }

  async function refreshHistory() {
    if (!state.connected) return;
    message(ui.historyStatus, "正在查询本浏览器的原作业记录…");
    for (const record of history) if (record.station === state.station) await queryRecord(record);
    message(ui.historyStatus, "查询操作仅核对原作业结果。");
  }
  ui.refreshJobsButton.addEventListener("click", () => { void refreshHistory(); });
  renderHistory();
  syncControls();
})();

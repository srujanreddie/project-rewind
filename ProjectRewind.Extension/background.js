"use strict";

const HOST_NAME = "com.projectrewind.host";
const PROTOCOL_VERSION = 1;
let detectedBrowser = null;

async function getBrowserName() {
  if (detectedBrowser) {
    return detectedBrowser;
  }
  try {
    if (navigator.brave && typeof navigator.brave.isBrave === "function") {
      if (await navigator.brave.isBrave()) {
        detectedBrowser = "brave";
        return detectedBrowser;
      }
    }
  } catch {
    // Ignore probe errors
  }

  const ua = navigator.userAgent || "";
  if (ua.includes("Edg/")) {
    detectedBrowser = "edge";
  } else if (ua.includes("OPR/")) {
    detectedBrowser = "opera";
  } else if (ua.includes("Vivaldi/")) {
    detectedBrowser = "vivaldi";
  } else {
    detectedBrowser = "chrome";
  }
  return detectedBrowser;
}

const KEEPALIVE_ALARM = "projectrewind-keepalive";
const SCROLL_CAPTURE_TIMEOUT_MS = 500;
const PENDING_SCROLL_TTL_MS = 60_000;
const MIN_RECONNECT_DELAY_MS = 1000;
const MAX_RECONNECT_DELAY_MS = 30_000;
const MAX_OFFLINE_QUEUE = 500;
const OFFLINE_QUEUE_KEY = "projectrewind_offline_queue";
const PRIVACY_RULES_KEY = "projectrewind_privacy_rules";

const DEFAULT_EXTENSION_PRIVACY_RULES = [
  { id: -1, ruleType: "DOMAIN_REGEX", pattern: "(/login|/signin|/checkout|accounts\\.google\\.com)", isEnabled: true },
  { id: -2, ruleType: "DOMAIN_REGEX", pattern: "(^|\\.)(bitwarden\\.com|1password\\.com|lastpass\\.com|paypal\\.com|stripe\\.com|chase\\.com|bankofamerica\\.com|wellsfargo\\.com|citibank\\.com)$", isEnabled: true },
  { id: -3, ruleType: "WINDOW_TITLE_REGEX", pattern: "\\b(bitwarden|1password|keepass|incognito|inprivate)\\b", isEnabled: true }
];

const VALID_WINDOW_STATES = new Set(["normal", "minimized", "maximized", "fullscreen"]);
const STARTER_NEWTAB_URLS = new Set([
  "chrome://newtab/",
  "chrome://newtab",
  "chrome://new-tab-page/",
  "edge://newtab/",
  "edge://newtab",
  "about:blank"
]);

let port = null;
let reconnectTimer = null;
let reconnectAttempt = 0;
let tabSnapshotTimer = null;
let restoreQueue = Promise.resolve();
let storageQueue = Promise.resolve();
let cachedPrivacyRules = DEFAULT_EXTENSION_PRIVACY_RULES;
let cachedQueueLength = 0;
let recordingStatus = "ACTIVE";
let recordingReason = "";

function updateActionBadge(status, reason) {
  recordingStatus = typeof status === "string" ? status : "ACTIVE";
  recordingReason = typeof reason === "string" ? reason : "";
  if (!chrome.action) {
    return;
  }

  try {
    if (recordingStatus === "AUTO_PAUSED") {
      void chrome.action.setBadgeText({ text: "AUTO" });
      void chrome.action.setBadgeBackgroundColor({ color: "#D97706" });
      void chrome.action.setTitle({
        title: recordingReason
          ? `Project Rewind — Auto-Paused (${recordingReason})`
          : "Project Rewind — Auto-Paused (Privacy Rule)"
      });
    } else if (recordingStatus === "MANUALLY_PAUSED") {
      void chrome.action.setBadgeText({ text: "PAUS" });
      void chrome.action.setBadgeBackgroundColor({ color: "#6B7280" });
      void chrome.action.setTitle({ title: "Project Rewind — Paused" });
    } else {
      void chrome.action.setBadgeText({ text: "" });
      void chrome.action.setTitle({ title: "Project Rewind — Active" });
    }
  } catch {
    // Ignore badge errors if action API is unavailable.
  }
}

/** @type {Map<number, { x: number, y: number, createdAt: number }>} */
const pendingScrolls = new Map();

/** @type {Set<number>} */
const protectedWindowIds = new Set();

function isScriptableUrl(url) {
  return (
    typeof url === "string" &&
    (url.startsWith("http://") || url.startsWith("https://") || url.startsWith("file://"))
  );
}

function isSafeLaunchUrl(url) {
  return (
    typeof url === "string" &&
    url.length > 0 &&
    !url.startsWith("devtools://") &&
    !url.startsWith("javascript:")
  );
}

function isStarterBlankWindow(win) {
  if (!win || win.incognito || !Array.isArray(win.tabs) || win.tabs.length !== 1) {
    return false;
  }
  const url = win.tabs[0].url || win.tabs[0].pendingUrl || "";
  return STARTER_NEWTAB_URLS.has(url);
}

function cleanupExpiredScrolls() {
  const now = Date.now();
  for (const [tabId, entry] of pendingScrolls.entries()) {
    if (now - entry.createdAt > PENDING_SCROLL_TTL_MS) {
      pendingScrolls.delete(tabId);
    }
  }
}

function ensureAlarm() {
  chrome.alarms.create(KEEPALIVE_ALARM, { periodInMinutes: 1 });
}

function withStorageLock(fn) {
  storageQueue = storageQueue.then(fn, fn);
  return storageQueue;
}

async function loadCachedPrivacyRules() {
  try {
    const data = await chrome.storage.local.get([PRIVACY_RULES_KEY, OFFLINE_QUEUE_KEY]);
    if (Array.isArray(data[PRIVACY_RULES_KEY]) && data[PRIVACY_RULES_KEY].length > 0) {
      cachedPrivacyRules = data[PRIVACY_RULES_KEY];
    } else {
      await chrome.storage.local.set({ [PRIVACY_RULES_KEY]: DEFAULT_EXTENSION_PRIVACY_RULES });
      cachedPrivacyRules = DEFAULT_EXTENSION_PRIVACY_RULES;
    }
    if (Array.isArray(data[OFFLINE_QUEUE_KEY])) {
      cachedQueueLength = data[OFFLINE_QUEUE_KEY].length;
    }
  } catch {
    // Fallback to in-memory defaults
  }
}

function isTabBlockedByLocalRules(tab) {
  const rawUrl = (tab && (tab.url || tab.pendingUrl)) || "";
  const title = (tab && tab.title) || "";
  let domain = "";
  try {
    domain = new URL(rawUrl).hostname.toLowerCase();
  } catch {
    domain = "";
  }

  for (const rule of cachedPrivacyRules) {
    if (!rule || rule.isEnabled === false || !rule.pattern) {
      continue;
    }
    let rx;
    try {
      rx = new RegExp(rule.pattern, "i");
    } catch {
      continue;
    }
    if (rule.ruleType === "DOMAIN_REGEX") {
      if ((domain && rx.test(domain)) || (rawUrl && rx.test(rawUrl))) {
        return rule.pattern;
      }
    } else if (rule.ruleType === "WINDOW_TITLE_REGEX") {
      if (title && rx.test(title)) {
        return rule.pattern;
      }
    }
  }
  return null;
}

function scheduleReconnect(explicitDelayMs) {
  if (reconnectTimer !== null) {
    return;
  }
  const delayMs = typeof explicitDelayMs === "number"
    ? explicitDelayMs
    : Math.min(MAX_RECONNECT_DELAY_MS, MIN_RECONNECT_DELAY_MS * (2 ** reconnectAttempt));
  reconnectAttempt = Math.min(reconnectAttempt + 1, 6);

  reconnectTimer = setTimeout(() => {
    reconnectTimer = null;
    connect();
  }, delayMs);
}

function send(message) {
  if (!port) {
    return false;
  }
  try {
    port.postMessage(message);
    return true;
  } catch {
    port = null;
    scheduleReconnect();
    return false;
  }
}

async function enqueueOfflineEvent(eventObj) {
  return withStorageLock(async () => {
    try {
      const data = await chrome.storage.local.get(OFFLINE_QUEUE_KEY);
      const list = Array.isArray(data[OFFLINE_QUEUE_KEY]) ? data[OFFLINE_QUEUE_KEY] : [];
      list.push(eventObj);
      if (list.length > MAX_OFFLINE_QUEUE) {
        list.splice(0, list.length - MAX_OFFLINE_QUEUE);
      }
      await chrome.storage.local.set({ [OFFLINE_QUEUE_KEY]: list });
      cachedQueueLength = list.length;
      return list.length;
    } catch {
      return cachedQueueLength;
    }
  });
}

async function flushOfflineQueue() {
  if (!port) {
    return;
  }
  return withStorageLock(async () => {
    try {
      const data = await chrome.storage.local.get(OFFLINE_QUEUE_KEY);
      const list = Array.isArray(data[OFFLINE_QUEUE_KEY]) ? data[OFFLINE_QUEUE_KEY] : [];
      if (list.length === 0) {
        cachedQueueLength = 0;
        return;
      }

      const remaining = [];
      for (let i = 0; i < list.length; i++) {
        if (!send(list[i])) {
          remaining.push(...list.slice(i));
          break;
        }
      }

      await chrome.storage.local.set({ [OFFLINE_QUEUE_KEY]: remaining });
      cachedQueueLength = remaining.length;
    } catch {
      // Keep queue intact on transient storage failure
    }
  });
}

function sendOrQueueEvent(eventObj) {
  if (send(eventObj)) {
    return Promise.resolve(true);
  }
  return enqueueOfflineEvent(eventObj).then(() => false);
}

function connect() {
  if (port) {
    return;
  }
  if (reconnectTimer !== null) {
    clearTimeout(reconnectTimer);
    reconnectTimer = null;
  }

  let nextPort;
  try {
    nextPort = chrome.runtime.connectNative(HOST_NAME);
  } catch {
    scheduleReconnect();
    return;
  }

  port = nextPort;
  nextPort.onMessage.addListener((msg) => {
    reconnectAttempt = 0;
    void handleMessage(msg);
  });
  nextPort.onDisconnect.addListener(() => {
    void chrome.runtime.lastError;
    if (port === nextPort) {
      port = null;
    }
    scheduleReconnect();
  });

  void (async () => {
    await loadCachedPrivacyRules();
    const browser = await getBrowserName();
    if (port === nextPort && send({ type: "hello", browser, protocolVersion: PROTOCOL_VERSION })) {
      await flushOfflineQueue();
    }
  })();
}

async function handleMessage(msg) {
  if (!msg || typeof msg !== "object") {
    return;
  }
  if (msg.type === "capture") {
    await handleCapture(msg.reqId);
  } else if (msg.type === "PAUSE_STATE") {
    const payload = msg.payload || {};
    updateActionBadge(payload.status || "ACTIVE", payload.reason || "");
  } else if (msg.type === "PRIVACY_RULES_SYNC") {
    const rules = (msg.payload && Array.isArray(msg.payload.rules)) ? msg.payload.rules : null;
    if (rules) {
      await withStorageLock(async () => {
        cachedPrivacyRules = rules;
        await chrome.storage.local.set({ [PRIVACY_RULES_KEY]: rules });
      });
    }
  } else if (msg.type === "RESTORE_WORKSPACE") {
    restoreQueue = restoreQueue.then(
      () => handleRestoreWorkspace(msg),
      () => handleRestoreWorkspace(msg)
    );
    await restoreQueue;
  } else if (msg.type === "restore_window") {
    restoreQueue = restoreQueue.then(
      () => handleRestoreWindow(msg),
      () => handleRestoreWindow(msg)
    );
    await restoreQueue;
  }
}

async function captureTabScroll(tab) {
  const url = tab.url || tab.pendingUrl || "";
  if (
    tab.id == null ||
    tab.discarded === true ||
    tab.status !== "complete" ||
    !isScriptableUrl(url)
  ) {
    return { scrollX: 0, scrollY: 0 };
  }

  let timerId = null;
  const timeoutPromise = new Promise((resolve) => {
    timerId = setTimeout(() => resolve({ scrollX: 0, scrollY: 0 }), SCROLL_CAPTURE_TIMEOUT_MS);
  });

  const execPromise = chrome.scripting
    .executeScript({
      target: { tabId: tab.id },
      world: "ISOLATED",
      func: () => ({
        scrollX: Math.round(window.scrollX || 0),
        scrollY: Math.round(window.scrollY || 0)
      })
    })
    .then((results) => {
      const result = results && results[0] && results[0].result;
      if (result && typeof result.scrollX === "number" && typeof result.scrollY === "number") {
        return {
          scrollX: Math.round(result.scrollX),
          scrollY: Math.round(result.scrollY)
        };
      }
      return { scrollX: 0, scrollY: 0 };
    })
    .catch(() => ({ scrollX: 0, scrollY: 0 }));

  try {
    return await Promise.race([execPromise, timeoutPromise]);
  } finally {
    if (timerId !== null) {
      clearTimeout(timerId);
    }
  }
}

async function handleCapture(reqId) {
  try {
    const rawWindows = await chrome.windows.getAll({
      populate: true,
      windowTypes: ["normal"]
    });

    const windows = await Promise.all(
      rawWindows
        .filter((win) => win && !win.incognito && Array.isArray(win.tabs))
        .map(async (win) => {
          const sortedTabs = [...win.tabs].sort((a, b) => a.index - b.index);
          const scrollResults = await Promise.allSettled(sortedTabs.map(captureTabScroll));

          const tabs = sortedTabs.map((tab, idx) => {
            const settled = scrollResults[idx];
            const scroll =
              settled && settled.status === "fulfilled" && settled.value
                ? settled.value
                : { scrollX: 0, scrollY: 0 };

            return {
              index: typeof tab.index === "number" ? tab.index : idx,
              url: tab.url || tab.pendingUrl || "",
              title: typeof tab.title === "string" ? tab.title : "",
              active: Boolean(tab.active),
              pinned: Boolean(tab.pinned),
              scrollX: scroll.scrollX,
              scrollY: scroll.scrollY
            };
          });

          return {
            left: Math.round(win.left ?? 0),
            top: Math.round(win.top ?? 0),
            width: Math.round(win.width ?? 1024),
            height: Math.round(win.height ?? 768),
            state: VALID_WINDOW_STATES.has(win.state) ? win.state : "normal",
            tabs
          };
        })
    );

    const browser = await getBrowserName();
    send({
      type: "capture_result",
      reqId,
      browser,
      windows
    });
  } catch {
    const browser = await getBrowserName();
    send({
      type: "capture_result",
      reqId,
      browser,
      windows: []
    });
  }
}

function clampValue(val, min, max) {
  return Math.max(min, Math.min(max, val));
}

function selectTargetDisplay(displays, left, top, width, height) {
  const validRect =
    Number.isFinite(left) &&
    Number.isFinite(top) &&
    Number.isFinite(width) &&
    Number.isFinite(height) &&
    width > 0 &&
    height > 0;

  if (validRect) {
    let bestDisplay = null;
    let bestIntersection = 0;

    for (const d of displays) {
      const wa = d.workArea;
      if (!wa || wa.width <= 0 || wa.height <= 0) {
        continue;
      }
      const ix = Math.max(0, Math.min(left + width, wa.left + wa.width) - Math.max(left, wa.left));
      const iy = Math.max(0, Math.min(top + height, wa.top + wa.height) - Math.max(top, wa.top));
      const area = ix * iy;
      if (area > bestIntersection) {
        bestIntersection = area;
        bestDisplay = d;
      }
    }

    if (bestDisplay) {
      return bestDisplay;
    }

    const cx = left + width / 2;
    const cy = top + height / 2;
    let nearestDisplay = null;
    let minDistSq = Infinity;

    for (const d of displays) {
      const wa = d.workArea;
      if (!wa || wa.width <= 0 || wa.height <= 0) {
        continue;
      }
      const dcx = wa.left + wa.width / 2;
      const dcy = wa.top + wa.height / 2;
      const distSq = (cx - dcx) ** 2 + (cy - dcy) ** 2;
      if (distSq < minDistSq) {
        minDistSq = distSq;
        nearestDisplay = d;
      }
    }

    if (nearestDisplay) {
      return nearestDisplay;
    }
  }

  return displays.find((d) => d.isPrimary) || displays[0];
}

async function clampWindowBounds(savedWin) {
  const rawLeft = Number(savedWin.left);
  const rawTop = Number(savedWin.top);
  const rawWidth = Number(savedWin.width);
  const rawHeight = Number(savedWin.height);

  let displays = [];
  try {
    displays = await chrome.system.display.getInfo();
  } catch {
    displays = [];
  }

  if (!Array.isArray(displays) || displays.length === 0) {
    return {
      left: Number.isFinite(rawLeft) ? Math.round(rawLeft) : 50,
      top: Number.isFinite(rawTop) ? Math.round(rawTop) : 50,
      width: Number.isFinite(rawWidth) && rawWidth > 0 ? Math.round(rawWidth) : 1024,
      height: Number.isFinite(rawHeight) && rawHeight > 0 ? Math.round(rawHeight) : 768
    };
  }

  const target = selectTargetDisplay(displays, rawLeft, rawTop, rawWidth, rawHeight);
  const wa = target && target.workArea ? target.workArea : { left: 0, top: 0, width: 1280, height: 800 };

  const minW = Math.min(300, wa.width);
  const minH = Math.min(200, wa.height);
  const defaultW = Math.min(1024, wa.width);
  const defaultH = Math.min(768, wa.height);

  const width = clampValue(
    Number.isFinite(rawWidth) && rawWidth > 0 ? Math.round(rawWidth) : defaultW,
    minW,
    wa.width
  );
  const height = clampValue(
    Number.isFinite(rawHeight) && rawHeight > 0 ? Math.round(rawHeight) : defaultH,
    minH,
    wa.height
  );
  const left = clampValue(
    Number.isFinite(rawLeft) ? Math.round(rawLeft) : wa.left,
    wa.left,
    wa.left + wa.width - width
  );
  const top = clampValue(
    Number.isFinite(rawTop) ? Math.round(rawTop) : wa.top,
    wa.top,
    wa.top + wa.height - height
  );

  return { left, top, width, height };
}

function findMatchingExistingWindow(existingWindows, savedTabs) {
  if (savedTabs.length === 0) {
    return null;
  }
  const targetUrls = savedTabs.map((t) => t.url || "");
  for (const win of existingWindows) {
    if (!win || win.incognito || !Array.isArray(win.tabs)) {
      continue;
    }
    const existingTabs = [...win.tabs].sort((a, b) => a.index - b.index);
    if (existingTabs.length !== targetUrls.length) {
      continue;
    }
    let allMatch = true;
    for (let i = 0; i < targetUrls.length; i++) {
      const existingUrl = existingTabs[i].url || existingTabs[i].pendingUrl || "";
      if (existingUrl !== targetUrls[i]) {
        allMatch = false;
        break;
      }
    }
    if (allMatch) {
      return { win, existingTabs };
    }
  }
  return null;
}

function injectedScrollRestore(targetX, targetY) {
  function isTargetReached() {
    return (
      Math.abs((window.scrollX || 0) - targetX) <= 2 &&
      Math.abs((window.scrollY || 0) - targetY) <= 2
    );
  }

  window.scrollTo({ left: targetX, top: targetY, behavior: "instant" });
  if (isTargetReached()) {
    return;
  }

  let stopped = false;
  let observer = null;
  const timers = [];
  const abortEvents = ["wheel", "touchstart", "pointerdown", "keydown"];

  function cleanup() {
    if (stopped) {
      return;
    }
    stopped = true;
    if (observer) {
      observer.disconnect();
      observer = null;
    }
    for (const id of timers) {
      clearTimeout(id);
    }
    for (const evt of abortEvents) {
      window.removeEventListener(evt, onUserInput, { capture: true });
    }
  }

  function onUserInput() {
    cleanup();
  }

  function attempt() {
    if (stopped) {
      return;
    }
    window.scrollTo({ left: targetX, top: targetY, behavior: "instant" });
    if (isTargetReached()) {
      cleanup();
    }
  }

  for (const evt of abortEvents) {
    window.addEventListener(evt, onUserInput, { capture: true, passive: true });
  }

  if (typeof ResizeObserver === "function") {
    observer = new ResizeObserver(() => {
      attempt();
    });
    if (document.documentElement) {
      observer.observe(document.documentElement);
    }
    if (document.body) {
      observer.observe(document.body);
    }
  }

  for (const delay of [150, 500, 1200, 2000]) {
    timers.push(setTimeout(attempt, delay));
  }
  timers.push(setTimeout(cleanup, 2500));
}

async function applyScroll(tabId, x, y, url) {
  if (url && !isScriptableUrl(url)) {
    return;
  }
  try {
    await chrome.scripting.executeScript({
      target: { tabId },
      world: "ISOLATED",
      args: [x, y],
      func: injectedScrollRestore
    });
  } catch {
    // Ignore restricted pages (e.g., Web Store or file:// without permission)
  }
}

async function scheduleOrApplyScroll(tabId, scrollX, scrollY, expectedUrl) {
  if (tabId == null) {
    return;
  }
  const x = Math.round(scrollX || 0);
  const y = Math.round(scrollY || 0);
  if (x === 0 && y === 0) {
    return;
  }
  if (expectedUrl && !isScriptableUrl(expectedUrl)) {
    return;
  }

  cleanupExpiredScrolls();
  pendingScrolls.set(tabId, { x, y, createdAt: Date.now() });

  try {
    const tab = await chrome.tabs.get(tabId);
    if (tab && tab.status === "complete") {
      const entry = pendingScrolls.get(tabId);
      if (entry) {
        pendingScrolls.delete(tabId);
        await applyScroll(tabId, entry.x, entry.y, tab.url || tab.pendingUrl || "");
      }
    }
  } catch {
    pendingScrolls.delete(tabId);
  }
}

async function closeStarterWindows(starterWindowIds, excludeWindowId) {
  for (const winId of starterWindowIds) {
    if (winId === excludeWindowId || protectedWindowIds.has(winId)) {
      continue;
    }
    try {
      const win = await chrome.windows.get(winId, { populate: true });
      if (!isStarterBlankWindow(win)) {
        continue;
      }
      await chrome.windows.remove(winId);
    } catch {
      // Window may already be closed
    }
  }
}

async function handleRestoreWindow(msg) {
  const reqId = msg.reqId;
  const savedWin = msg.window;
  const closeStarterNewTabs = Boolean(msg.closeStarterNewTabs);

  if (!savedWin || typeof savedWin !== "object") {
    send({ type: "restore_result", reqId, ok: false, windowId: null, skippedTabs: 0 });
    return;
  }

  let skippedTabs = 0;

  try {
    const savedTabs = Array.isArray(savedWin.tabs)
      ? [...savedWin.tabs].sort((a, b) => (a.index ?? 0) - (b.index ?? 0))
      : [];

    const bounds = await clampWindowBounds(savedWin);
    const targetState = VALID_WINDOW_STATES.has(savedWin.state) ? savedWin.state : "normal";

    const existingWindows = await chrome.windows.getAll({
      populate: true,
      windowTypes: ["normal"]
    });

    const starterWindowIds = closeStarterNewTabs
      ? existingWindows.filter(isStarterBlankWindow).map((w) => w.id)
      : [];

    const matched = findMatchingExistingWindow(existingWindows, savedTabs);
    if (matched) {
      const { win, existingTabs } = matched;
      if (win.id != null) {
        protectedWindowIds.add(win.id);
      }
      if (win.state && win.state !== "normal") {
        try {
          await chrome.windows.update(win.id, { state: "normal" });
        } catch {
          // Best effort
        }
      }
      try {
        await chrome.windows.update(win.id, {
          left: bounds.left,
          top: bounds.top,
          width: bounds.width,
          height: bounds.height
        });
      } catch {
        // Best effort
      }

      let activeTabId = null;
      for (let i = 0; i < savedTabs.length; i++) {
        const savedTab = savedTabs[i];
        const existingTab = existingTabs[i];
        if (!existingTab || existingTab.id == null) {
          continue;
        }
        if (Boolean(savedTab.pinned) !== Boolean(existingTab.pinned)) {
          try {
            await chrome.tabs.update(existingTab.id, { pinned: Boolean(savedTab.pinned) });
          } catch {
            // Ignore
          }
        }
        if (savedTab.active) {
          activeTabId = existingTab.id;
        }
        await scheduleOrApplyScroll(
          existingTab.id,
          savedTab.scrollX,
          savedTab.scrollY,
          savedTab.url
        );
      }

      if (activeTabId !== null) {
        try {
          await chrome.tabs.update(activeTabId, { active: true });
        } catch {
          // Ignore
        }
      }

      if (targetState !== "normal") {
        try {
          await chrome.windows.update(win.id, { state: targetState });
        } catch {
          // Ignore
        }
      }

      if (closeStarterNewTabs && starterWindowIds.length > 0) {
        await closeStarterWindows(starterWindowIds, win.id);
      }

      send({
        type: "restore_result",
        reqId,
        ok: true,
        windowId: win.id,
        skippedTabs: 0
      });
      return;
    }

    if (savedTabs.length === 0) {
      send({
        type: "restore_result",
        reqId,
        ok: true,
        windowId: null,
        skippedTabs: 0
      });
      return;
    }

    let firstIndex = -1;
    for (let i = 0; i < savedTabs.length; i++) {
      if (isSafeLaunchUrl(savedTabs[i].url)) {
        firstIndex = i;
        break;
      }
      skippedTabs++;
    }

    let createdWin = null;
    let firstTabHandled = false;
    let activeTabIdToFocus = null;

    if (firstIndex !== -1) {
      const firstSaved = savedTabs[firstIndex];
      try {
        createdWin = await chrome.windows.create({
          url: firstSaved.url,
          left: bounds.left,
          top: bounds.top,
          width: bounds.width,
          height: bounds.height
        });
        firstTabHandled = true;
      } catch {
        skippedTabs++;
      }

      if (createdWin && Array.isArray(createdWin.tabs) && createdWin.tabs[0]) {
        const firstTab = createdWin.tabs[0];
        if (firstSaved.pinned && firstTab.id != null) {
          try {
            await chrome.tabs.update(firstTab.id, { pinned: true });
          } catch {
            // Ignore
          }
        }
        if (firstSaved.active && firstTab.id != null) {
          activeTabIdToFocus = firstTab.id;
        }
        await scheduleOrApplyScroll(
          firstTab.id,
          firstSaved.scrollX,
          firstSaved.scrollY,
          firstSaved.url
        );
      }
    }

    if (!createdWin) {
      createdWin = await chrome.windows.create({
        url: "about:blank",
        left: bounds.left,
        top: bounds.top,
        width: bounds.width,
        height: bounds.height
      });
    }

    if (createdWin && createdWin.id != null) {
      protectedWindowIds.add(createdWin.id);
    }

    const startIdx = firstIndex !== -1 ? firstIndex + 1 : savedTabs.length;
    let blankTabIdToReplace =
      !firstTabHandled && createdWin && Array.isArray(createdWin.tabs) && createdWin.tabs[0]
        ? createdWin.tabs[0].id
        : null;

    for (let i = startIdx; i < savedTabs.length; i++) {
      const savedTab = savedTabs[i];
      if (!isSafeLaunchUrl(savedTab.url)) {
        skippedTabs++;
        continue;
      }
      try {
        let createdTab;
        if (blankTabIdToReplace !== null) {
          createdTab = await chrome.tabs.update(blankTabIdToReplace, {
            url: savedTab.url,
            pinned: Boolean(savedTab.pinned),
            active: false
          });
          blankTabIdToReplace = null;
        } else {
          createdTab = await chrome.tabs.create({
            windowId: createdWin.id,
            url: savedTab.url,
            pinned: Boolean(savedTab.pinned),
            active: false
          });
        }

        if (createdTab && createdTab.id != null) {
          if (savedTab.active) {
            activeTabIdToFocus = createdTab.id;
          }
          await scheduleOrApplyScroll(
            createdTab.id,
            savedTab.scrollX,
            savedTab.scrollY,
            savedTab.url
          );
        }
      } catch {
        skippedTabs++;
      }
    }

    if (activeTabIdToFocus !== null) {
      try {
        await chrome.tabs.update(activeTabIdToFocus, { active: true });
      } catch {
        // Ignore
      }
    }

    if (targetState !== "normal") {
      try {
        await chrome.windows.update(createdWin.id, { state: targetState });
      } catch {
        // Ignore
      }
    }

    const groupTitle = typeof msg.groupTitle === "string" ? msg.groupTitle : null;
    if (groupTitle && chrome.tabs && typeof chrome.tabs.group === "function" && createdWin.id != null) {
      try {
        const currentTabs = await chrome.tabs.query({ windowId: createdWin.id });
        const unpinnedIds = currentTabs
          .filter((t) => t && t.id != null && !t.pinned)
          .map((t) => t.id);
        if (unpinnedIds.length > 0) {
          const groupId = await chrome.tabs.group({
            tabIds: unpinnedIds,
            createProperties: { windowId: createdWin.id }
          });
          if (chrome.tabGroups && typeof chrome.tabGroups.update === "function") {
            await chrome.tabGroups.update(groupId, { title: groupTitle, color: "orange" });
          }
        }
      } catch {
        // Tab groups are best-effort across Chromium variants.
      }
    }

    if (closeStarterNewTabs && starterWindowIds.length > 0) {
      await closeStarterWindows(starterWindowIds, createdWin.id);
    }

    send({
      type: "restore_result",
      reqId,
      ok: true,
      windowId: createdWin.id,
      skippedTabs
    });
  } catch {
    send({
      type: "restore_result",
      reqId,
      ok: false,
      windowId: null,
      skippedTabs
    });
  }
}

async function handleRestoreWorkspace(msg) {
  const reqId = msg.reqId;
  const payload = msg.payload || {};
  const windows = Array.isArray(payload.windows) ? payload.windows : [];
  const useTabGroup = payload.useTabGroup !== false;
  const label = typeof payload.timestampLabel === "string" && payload.timestampLabel
    ? payload.timestampLabel
    : new Date().toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" });
  const groupTitle = useTabGroup ? `Rewind - ${label}` : null;

  let restoredWindows = 0;
  for (let i = 0; i < windows.length; i++) {
    const win = windows[i];
    await handleRestoreWindow({
      reqId: `${reqId}_w${i}`,
      window: win,
      closeStarterNewTabs: i === 0,
      groupTitle
    });
    restoredWindows++;
  }

  send({
    version: "2.0",
    type: "RESTORE_WORKSPACE_RESULT",
    reqId,
    timestamp_utc: Date.now(),
    payload: {
      ok: restoredWindows > 0,
      restoredWindows
    }
  });
}

async function buildCleanWindowsSnapshot() {
  const rawWindows = await chrome.windows.getAll({
    populate: true,
    windowTypes: ["normal"]
  });

  let activeBlockedReason = null;
  const windows = rawWindows
    .filter((win) => win && !win.incognito && Array.isArray(win.tabs))
    .map((win) => {
      const sortedTabs = [...win.tabs]
        .filter((tab) => {
          if (!tab || tab.incognito) {
            return false;
          }
          const matchedRule = isTabBlockedByLocalRules(tab);
          if (matchedRule) {
            if (tab.active) {
              activeBlockedReason = matchedRule;
            }
            return false;
          }
          return true;
        })
        .sort((a, b) => a.index - b.index);

      return {
        windowId: win.id ?? 0,
        left: Math.round(win.left ?? 0),
        top: Math.round(win.top ?? 0),
        width: Math.round(win.width ?? 1024),
        height: Math.round(win.height ?? 768),
        state: VALID_WINDOW_STATES.has(win.state) ? win.state : "normal",
        tabs: sortedTabs.map((tab, idx) => ({
          index: typeof tab.index === "number" ? tab.index : idx,
          url: tab.url || tab.pendingUrl || "",
          title: typeof tab.title === "string" ? tab.title : "",
          active: Boolean(tab.active),
          pinned: Boolean(tab.pinned),
          scrollX: 0,
          scrollY: 0
        }))
      };
    });

  return { windows, activeBlockedReason };
}

async function pushV2TabSnapshot() {
  if (recordingStatus === "MANUALLY_PAUSED") {
    return;
  }

  try {
    const { windows, activeBlockedReason } = await buildCleanWindowsSnapshot();
    if (activeBlockedReason) {
      updateActionBadge("AUTO_PAUSED", activeBlockedReason);
      return;
    }

    const browser = await getBrowserName();
    await sendOrQueueEvent({
      version: "2.0",
      type: "TAB_SNAPSHOT",
      timestamp_utc: Date.now(),
      payload: {
        status: recordingStatus,
        browser,
        windows
      }
    });
  } catch {
    // Ignore transient query errors cleanly.
  }
}

function scheduleTabSnapshotPush() {
  if (tabSnapshotTimer !== null) {
    clearTimeout(tabSnapshotTimer);
  }
  tabSnapshotTimer = setTimeout(() => {
    tabSnapshotTimer = null;
    void pushV2TabSnapshot();
  }, 200);
}

chrome.runtime.onMessage.addListener((request, _sender, sendResponse) => {
  if (!request || typeof request !== "object") {
    return false;
  }

  void (async () => {
    await loadCachedPrivacyRules();

    switch (request.command) {
      case "GET_POPUP_STATE":
        sendResponse({
          connected: Boolean(port),
          status: recordingStatus,
          reason: recordingReason,
          queueLength: cachedQueueLength
        });
        break;

      case "TOGGLE_PAUSE": {
        const sent = send({
          version: "2.0",
          type: "PAUSE_STATE",
          timestamp_utc: Date.now(),
          payload: { action: "TOGGLE" }
        });
        sendResponse({ ok: sent, status: recordingStatus });
        break;
      }

      case "PIN_MOMENT": {
        const { windows, activeBlockedReason } = await buildCleanWindowsSnapshot();
        if (activeBlockedReason) {
          sendResponse({ ok: false, error: `Blocked by privacy rule (${activeBlockedReason})` });
          break;
        }
        const browser = await getBrowserName();
        const sent = await sendOrQueueEvent({
          version: "2.0",
          type: "PIN_REQUEST",
          timestamp_utc: Date.now(),
          payload: {
            note: typeof request.note === "string" ? request.note : "Pinned from browser",
            tags: typeof request.tags === "string" ? request.tags : "",
            browser,
            windows
          }
        });
        sendResponse({ ok: true, queued: !sent });
        break;
      }

      case "OPEN_APP":
        sendResponse({
          ok: send({
            version: "2.0",
            type: "OPEN_APP",
            timestamp_utc: Date.now(),
            payload: {}
          })
        });
        break;

      case "GET_PRIVACY_RULES":
        sendResponse({ rules: cachedPrivacyRules });
        break;

      case "SAVE_PRIVACY_RULES": {
        const rules = Array.isArray(request.rules) ? request.rules : [];
        await withStorageLock(async () => {
          cachedPrivacyRules = rules;
          await chrome.storage.local.set({ [PRIVACY_RULES_KEY]: rules });
        });
        send({
          version: "2.0",
          type: "PRIVACY_RULES_SYNC",
          timestamp_utc: Date.now(),
          payload: { rules }
        });
        sendResponse({ ok: true, rules });
        break;
      }

      default:
        sendResponse({ ok: false });
        break;
    }
  })();

  return true;
});

chrome.tabs.onActivated.addListener((activeInfo) => {
  chrome.tabs.get(activeInfo.tabId, (tab) => {
    void chrome.runtime.lastError;
    if (!tab || tab.incognito) {
      return;
    }
    scheduleTabSnapshotPush();
  });
});

chrome.tabs.onUpdated.addListener((tabId, changeInfo, tab) => {
  if (tab && tab.incognito) {
    pendingScrolls.delete(tabId);
    return;
  }
  if (changeInfo.status === "complete" || typeof changeInfo.url === "string") {
    scheduleTabSnapshotPush();
  }
  if (changeInfo.status !== "complete") {
    return;
  }
  const entry = pendingScrolls.get(tabId);
  if (!entry) {
    return;
  }
  pendingScrolls.delete(tabId);

  if (Date.now() - entry.createdAt > PENDING_SCROLL_TTL_MS) {
    return;
  }

  const url = (tab && (tab.url || tab.pendingUrl)) || "";
  void applyScroll(tabId, entry.x, entry.y, url);
});

chrome.tabs.onRemoved.addListener((tabId) => {
  pendingScrolls.delete(tabId);
});

chrome.windows.onRemoved.addListener((winId) => {
  protectedWindowIds.delete(winId);
});

chrome.windows.onCreated.addListener(() => {
  ensureAlarm();
  connect();
});

chrome.tabs.onCreated.addListener(() => {
  connect();
});

chrome.alarms.onAlarm.addListener((alarm) => {
  if (alarm.name === KEEPALIVE_ALARM) {
    cleanupExpiredScrolls();
    connect();
  }
});

chrome.runtime.onStartup.addListener(() => {
  ensureAlarm();
  connect();
});

chrome.runtime.onInstalled.addListener(() => {
  ensureAlarm();
  connect();
});

ensureAlarm();
connect();

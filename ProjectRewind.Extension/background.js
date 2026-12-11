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
const RECONNECT_DELAY_MS = 2000;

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
let restoreQueue = Promise.resolve();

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

function scheduleReconnect(delayMs = RECONNECT_DELAY_MS) {
  if (reconnectTimer !== null) {
    return;
  }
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
    const browser = await getBrowserName();
    if (port === nextPort) {
      send({
        type: "hello",
        browser,
        protocolVersion: PROTOCOL_VERSION
      });
    }
  })();
}

async function handleMessage(msg) {
  if (!msg || typeof msg !== "object") {
    return;
  }
  if (msg.type === "capture") {
    await handleCapture(msg.reqId);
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

chrome.tabs.onUpdated.addListener((tabId, changeInfo, tab) => {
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

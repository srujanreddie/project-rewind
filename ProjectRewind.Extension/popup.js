"use strict";

const connBadge = document.getElementById("connBadge");
const statusDot = document.getElementById("statusDot");
const statusLabel = document.getElementById("statusLabel");
const queueLabel = document.getElementById("queueLabel");
const togglePauseBtn = document.getElementById("togglePauseBtn");
const pinNoteInput = document.getElementById("pinNoteInput");
const pinMomentBtn = document.getElementById("pinMomentBtn");
const openAppBtn = document.getElementById("openAppBtn");
const optionsBtn = document.getElementById("optionsBtn");
const feedback = document.getElementById("feedback");

function renderState(state) {
  if (!state) {
    return;
  }
  connBadge.textContent = state.connected ? "Connected" : "Offline Queue";
  connBadge.className = state.connected ? "badge connected" : "badge offline";

  queueLabel.textContent = `Queue: ${state.queueLength || 0}`;

  const rec = state.status || "ACTIVE";
  statusDot.className = rec === "AUTO_PAUSED"
    ? "dot auto"
    : rec === "MANUALLY_PAUSED"
      ? "dot paused"
      : "dot";

  if (rec === "AUTO_PAUSED") {
    statusLabel.textContent = state.reason ? `AUTO-PAUSED (${state.reason})` : "AUTO-PAUSED";
    togglePauseBtn.textContent = "Pause Recording";
  } else if (rec === "MANUALLY_PAUSED") {
    statusLabel.textContent = "PAUSED";
    togglePauseBtn.textContent = "Resume Recording";
  } else {
    statusLabel.textContent = "ACTIVE";
    togglePauseBtn.textContent = "Pause Recording";
  }
}

function refresh() {
  chrome.runtime.sendMessage({ command: "GET_POPUP_STATE" }, (res) => {
    void chrome.runtime.lastError;
    renderState(res);
  });
}

togglePauseBtn.addEventListener("click", () => {
  chrome.runtime.sendMessage({ command: "TOGGLE_PAUSE" }, (res) => {
    void chrome.runtime.lastError;
    feedback.textContent = res && res.ok ? "Toggled recording." : "Desktop app offline.";
    setTimeout(refresh, 150);
  });
});

pinMomentBtn.addEventListener("click", () => {
  const raw = (pinNoteInput.value || "").trim();
  const note = raw || "Pinned browser tabs";
  chrome.runtime.sendMessage({ command: "PIN_MOMENT", note, tags: "" }, (res) => {
    void chrome.runtime.lastError;
    if (res && res.ok) {
      pinNoteInput.value = "";
      feedback.textContent = res.queued ? "Queued pin offline." : "Moment pinned.";
      setTimeout(refresh, 150);
    } else {
      feedback.textContent = (res && res.error) || "Could not pin moment.";
    }
  });
});

openAppBtn.addEventListener("click", () => {
  chrome.runtime.sendMessage({ command: "OPEN_APP" }, (res) => {
    void chrome.runtime.lastError;
    feedback.textContent = res && res.ok ? "Opening Project Rewind..." : "Start ProjectRewind.App.exe first.";
  });
});

optionsBtn.addEventListener("click", () => {
  chrome.runtime.openOptionsPage();
});

refresh();

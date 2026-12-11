"use strict";

const ruleTypeEl = document.getElementById("ruleType");
const patternInput = document.getElementById("patternInput");
const addBtn = document.getElementById("addBtn");
const rulesList = document.getElementById("rulesList");
const statusMsg = document.getElementById("statusMsg");

let currentRules = [];

function renderRules() {
  rulesList.innerHTML = "";
  if (currentRules.length === 0) {
    const empty = document.createElement("div");
    empty.className = "item";
    empty.textContent = "No rules configured.";
    rulesList.appendChild(empty);
    return;
  }

  for (let i = 0; i < currentRules.length; i++) {
    const rule = currentRules[i];
    const row = document.createElement("div");
    row.className = "item";

    const chk = document.createElement("input");
    chk.type = "checkbox";
    chk.style.flex = "0 0 auto";
    chk.checked = rule.isEnabled !== false;
    chk.addEventListener("change", () => {
      rule.isEnabled = chk.checked;
      persistRules("Updated rule state.");
    });

    const tag = document.createElement("span");
    tag.className = "type-tag";
    tag.textContent = rule.ruleType;

    const pat = document.createElement("span");
    pat.className = "pattern";
    pat.textContent = rule.pattern;

    const del = document.createElement("button");
    del.className = "danger";
    del.textContent = "Remove";
    del.addEventListener("click", () => {
      currentRules.splice(i, 1);
      persistRules("Removed rule.");
    });

    row.append(chk, tag, pat, del);
    rulesList.appendChild(row);
  }
}

function persistRules(msg) {
  chrome.runtime.sendMessage({ command: "SAVE_PRIVACY_RULES", rules: currentRules }, () => {
    void chrome.runtime.lastError;
    statusMsg.textContent = msg;
    renderRules();
  });
}

addBtn.addEventListener("click", () => {
  const pattern = (patternInput.value || "").trim();
  if (!pattern) {
    statusMsg.textContent = "Pattern cannot be empty.";
    return;
  }
  try {
    new RegExp(pattern, "i");
  } catch (err) {
    statusMsg.textContent = `Invalid regex: ${err.message}`;
    return;
  }

  currentRules.push({
    id: Date.now(),
    ruleType: ruleTypeEl.value,
    pattern,
    isEnabled: true
  });
  patternInput.value = "";
  persistRules("Rule added and synced.");
});

chrome.runtime.sendMessage({ command: "GET_PRIVACY_RULES" }, (res) => {
  void chrome.runtime.lastError;
  currentRules = (res && Array.isArray(res.rules)) ? res.rules : [];
  renderRules();
});

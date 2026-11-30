let websocket = null;
let actionUUID = null; // context ID of this action
let actionName = null;

function connectElgatoStreamDeckSocket(inPort, inUUID, inRegisterEvent, inInfo, inActionInfo) {
    actionUUID = inUUID;
    try {
        // The action identifier is in the 5th argument (actionInfo), not in the application info
        const actionInfo = JSON.parse(inActionInfo || "{}");
        actionName = actionInfo.action || null;
    } catch (e) {}

    websocket = new WebSocket("ws://127.0.0.1:" + inPort);

    websocket.onopen = function() {
        // Register the Property Inspector
        const json = {
            "event": inRegisterEvent,
            "uuid": inUUID
        };
        websocket.send(JSON.stringify(json));
        
        // Show command container if it is voice command action
        if (actionName === "com.xurudragon.xuruvoip.action.voice-command") {
            const container = document.getElementById("command-container");
            if (container) container.style.display = "flex";
        }
        
        // Request existing settings
        getSettings();
    };

    websocket.onmessage = function(evt) {
        const jsonObj = JSON.parse(evt.data);
        const event = jsonObj["event"];
        const payload = jsonObj["payload"] || {};

        if (event === "didReceiveSettings") {
            const settings = payload.settings || {};
            if (settings.port) {
                document.getElementById("port-input").value = settings.port;
            }
            if (settings.command) {
                document.getElementById("command-input").value = settings.command;
            }
        }
    };
}

function getSettings() {
    if (websocket) {
        websocket.send(JSON.stringify({
            "event": "getSettings",
            "context": actionUUID
        }));
    }
}

function readPort() {
    const input = document.getElementById("port-input");
    const raw = input.value.trim();
    const port = Number(raw);
    const valid = raw === "" || (Number.isInteger(port) && port >= 1 && port <= 65535);
    input.setCustomValidity(valid ? "" : "Port must be between 1 and 65535");
    input.reportValidity();
    if (!valid) return null;
    return raw === "" ? 8891 : port;
}

function saveSettings() {
    if (websocket) {
        const portVal = readPort();
        if (portVal === null) return;
        const commandVal = document.getElementById("command-input").value || "";
        websocket.send(JSON.stringify({
            "event": "setSettings",
            "context": actionUUID,
            "payload": {
                "port": portVal,
                "command": commandVal
            }
        }));
    }
}

let saveTimer = null;
function saveSettingsDebounced() {
    clearTimeout(saveTimer);
    saveTimer = setTimeout(saveSettings, 400);
}

document.getElementById("port-input").addEventListener("change", saveSettings);
document.getElementById("port-input").addEventListener("input", saveSettingsDebounced);
document.getElementById("command-input").addEventListener("change", saveSettings);
document.getElementById("command-input").addEventListener("input", saveSettingsDebounced);

// Entry point called by Elgato Stream Deck
window.connectElgatoStreamDeckSocket = function(inPort, inUUID, inRegisterEvent, inInfo) {
    connectElgatoStreamDeckSocket(inPort, inUUID, inRegisterEvent, inInfo);
};

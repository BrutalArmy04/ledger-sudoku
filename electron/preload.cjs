const { contextBridge, ipcRenderer } = require('electron');

const API_ENABLED_ARG = '--ledger-api-enabled';

// Main appends --ledger-api-enabled to additionalArguments only when an API
// base URL is resolved. Without it, window.ledgerApi stays undefined so the
// renderer treats the API as unavailable and makes zero network calls.
if (process.argv.includes(API_ENABLED_ARG)) {
  contextBridge.exposeInMainWorld('ledgerApi', {
    request: (req) => ipcRenderer.invoke('api:request', req),
  });
}

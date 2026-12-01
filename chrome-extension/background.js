let watcher;
function connectWatcher() {
  if (watcher) return;
  const port = chrome.runtime.connectNative('com.helloautofill.host');
  watcher = port;
  port.onMessage.addListener(async message => {
    if (!message.activate) return;
    try {
      const win = await chrome.windows.getLastFocused();
      if (!win.focused) return;
      const [tab] = await chrome.tabs.query({active: true, windowId: win.id});
      if (tab) await activate(tab);
    } catch (error) { notify(error.message || String(error)); }
  });
  port.onDisconnect.addListener(() => {
    if (watcher === port) watcher = null;
    setTimeout(connectWatcher, 5000);
  });
  port.postMessage({watch: true});
}
connectWatcher();
chrome.action.onClicked.addListener(activate);
async function activate(tab) {
  try {
    if (!tab.id || !tab.url) throw new Error('Open an HTTP or HTTPS login page first.');
    const url = new URL(tab.url);
    if (!['http:', 'https:'].includes(url.protocol)) throw new Error('Open an HTTP or HTTPS login page first.');
    const initial = await chrome.scripting.executeScript({target: {tabId: tab.id, frameIds: [0]}, func: inspect});
    if (!initial[0]?.result || !initial[0].documentId) throw new Error('Could not identify one visible username and password form.');
    const documentId = initial[0].documentId;
    const origin = url.origin;
    const port = chrome.runtime.connectNative('com.helloautofill.host');
    let finished = false;
    port.onMessage.addListener(async login => {
      if (finished) return;
      finished = true;
      try {
        if (login.error) throw new Error(login.error);
        if (typeof login.username !== 'string' || typeof login.password !== 'string') throw new Error('Invalid response from the native host.');
        if (typeof login.autoSubmit !== 'boolean') throw new Error('Update the Hello Autofill native host before using this version of the extension.');
        const [active] = await chrome.tabs.query({active: true, lastFocusedWindow: true});
        if (!active || active.id !== tab.id || new URL(active.url).origin !== origin) throw new Error('The active tab changed; fill cancelled.');
        const result = await chrome.scripting.executeScript({target: {tabId: tab.id, documentIds: [documentId]}, func: fill, args: [origin, login.username, login.password, login.autoSubmit]});
        const outcome = result[0]?.result;
        if (!outcome) throw new Error('The page or login form changed; fill cancelled.');
        notify(outcome === 'submitted' ? 'Filled and submission requested.' : outcome === 'filled-no-submit' ? 'Filled. Submit the form when ready.' : 'Filled, but could not submit this form. Press Enter to continue.');
      } catch (error) { notify(error.message || String(error)); }
      finally { port.disconnect(); }
    });
    port.onDisconnect.addListener(() => {
      if (!finished) { finished = true; notify(chrome.runtime.lastError?.message || 'The native host disconnected.'); }
    });
    port.postMessage({origin});
  } catch (error) { notify(error.message || String(error)); }
}
function notify(message) {
  chrome.notifications.create({type: 'basic', iconUrl: 'store-icon.png', title: 'Hello Autofill', message});
}
function inspect() {
  const visible = e => !e.disabled && !e.readOnly && e.getClientRects().length > 0;
  const passwords = [...document.querySelectorAll('input[type="password"]')].filter(visible);
  if (passwords.length !== 1) return false;
  const p = passwords[0], root = p.form || document;
  if (p.form && new URL(p.form.action, location.href).origin !== location.origin) return false;
  const users = [...root.querySelectorAll('input')].filter(e => visible(e) && ['text', 'email'].includes(e.type));
  return users.length === 1;
}
function fill(origin, username, password, autoSubmit) {
  if (location.origin !== origin || window.top !== window) return false;
  const visible = e => !e.disabled && !e.readOnly && e.getClientRects().length > 0;
  const passwords = [...document.querySelectorAll('input[type="password"]')].filter(visible);
  if (passwords.length !== 1) return false;
  const p = passwords[0], root = p.form || document;
  if (p.form && new URL(p.form.action, location.href).origin !== location.origin) return false;
  const users = [...root.querySelectorAll('input')].filter(e => visible(e) && ['text', 'email'].includes(e.type));
  if (users.length !== 1) return false;
  const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
  for (const [field, value] of [[users[0], username], [p, password]]) {
    setter.call(field, value); field.dispatchEvent(new Event('input', {bubbles: true})); field.dispatchEvent(new Event('change', {bubbles: true}));
  }
  if (!autoSubmit) return 'filled-no-submit';
  const form = p.form;
  if (!form || users[0].form !== form || !form.isConnected || !p.isConnected || !users[0].isConnected || location.origin !== origin || new URL(form.action, location.href).origin !== origin) return 'filled';
  // Enter activates the form's default submit button, including its click handlers
  // and name/value. requestSubmit() without that button skips those semantics.
  const submitter = [...document.querySelectorAll('button, input')].find(element =>
    element.form === form && ((element.tagName === 'BUTTON' && element.type === 'submit') ||
      (element.tagName === 'INPUT' && ['submit', 'image'].includes(element.type))));
  if (submitter) {
    if (submitter.matches(':disabled')) return 'filled';
    const action = submitter.hasAttribute('formaction') ? submitter.formAction : form.action;
    if (new URL(action, location.href).origin !== origin) return 'filled';
    submitter.click();
  } else {
    HTMLFormElement.prototype.requestSubmit.call(form);
  }
  return 'submitted';
}

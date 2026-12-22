// Headless browser check of a running `azcfg ui --demo` (ADR 0016): the Fluent UI JS initializers ran and the Blazor
// circuit renders the workbench and stays interactive. HTTP status codes cannot tell either.
// Usage: node --experimental-websocket ui-circuit-check.mjs <login-url>
// No packages: Node 20.10+ and an installed Chrome, Chromium or Edge (CHROME_BIN overrides the lookup).
import { spawn, spawnSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { delimiter, join } from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';

const timeoutMs = 30_000;
// The 0.6.0/0.7.0 circuit died about a second after the first render; wait longer than that before interacting.
const settleMs = 3_000;

const loginUrl = process.argv[2];
if (!loginUrl) {
  console.error('usage: node --experimental-websocket ui-circuit-check.mjs <login-url>');
  process.exit(2);
}

function findBrowser() {
  if (process.env.CHROME_BIN) return process.env.CHROME_BIN;
  const names = ['google-chrome', 'google-chrome-stable', 'chromium', 'chromium-browser', 'microsoft-edge'];
  const onPath = (process.env.PATH ?? '').split(delimiter).flatMap(dir => names.map(name => join(dir, name)));
  const installed = [process.env.PROGRAMFILES, process.env['PROGRAMFILES(X86)'], process.env.LOCALAPPDATA]
    .filter(Boolean)
    .flatMap(root => [
      join(root, 'Google/Chrome/Application/chrome.exe'),
      join(root, 'Microsoft/Edge/Application/msedge.exe'),
    ]);
  const mac = ['/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'];
  const found = [...onPath, ...installed, ...mac].find(path => existsSync(path));
  if (!found) throw new Error('no Chrome, Chromium or Edge found; set CHROME_BIN');
  return found;
}

async function waitUntil(what, probe) {
  const deadline = Date.now() + timeoutMs;
  let last;
  while (Date.now() < deadline) {
    try {
      last = await probe();
      if (last.ok) return last.value;
    } catch (error) {
      last = { reason: error.message };
    }
    await sleep(250);
  }
  throw new Error(`timed out waiting for ${what}${last?.reason ? ` (${last.reason})` : ''}`);
}

function connect(url, onEvent) {
  return new Promise((resolve, reject) => {
    const socket = new WebSocket(url);
    const pending = new Map();
    let id = 0;
    socket.onerror = () => reject(new Error('cannot connect to the browser'));
    socket.onclose = () => pending.forEach(p => p.reject(new Error('browser connection closed')));
    socket.onmessage = ({ data }) => {
      const message = JSON.parse(data);
      if (message.id === undefined) return onEvent(message);
      const call = pending.get(message.id);
      pending.delete(message.id);
      if (message.error) call.reject(new Error(message.error.message));
      else call.resolve(message.result);
    };
    socket.onopen = () => resolve({
      send: (method, params = {}) => new Promise((res, rej) => {
        pending.set(++id, { resolve: res, reject: rej });
        socket.send(JSON.stringify({ id, method, params }));
      }),
      close: () => socket.close(),
    });
  });
}

const errors = [];
function collectErrors({ method, params }) {
  if (method === 'Runtime.exceptionThrown') {
    errors.push(params.exceptionDetails.exception?.description ?? params.exceptionDetails.text);
  } else if (method === 'Runtime.consoleAPICalled' && params.type === 'error') {
    errors.push(params.args.map(a => a.value ?? a.description).join(' '));
  } else if (method === 'Network.responseReceived' && params.response.status >= 400) {
    const { pathname } = new URL(params.response.url);
    if (pathname !== '/favicon.ico') errors.push(`HTTP ${params.response.status} ${pathname}`);
  }
}

const profile = mkdtempSync(join(tmpdir(), 'azcfg-smoke-browser-'));
let browser;
let page;
let failure;
try {
  const args = [
    '--headless=new', '--remote-debugging-port=0', `--user-data-dir=${profile}`, '--no-first-run',
    '--no-default-browser-check', '--disable-gpu', '--window-size=1400,900',
  ];
  // Hosted Linux runners may not allow the Chrome sandbox; the only page loaded is the local app under test.
  if (process.env.CI && process.platform === 'linux') args.push('--no-sandbox');
  const executable = findBrowser();
  console.log(`ui-circuit-check: ${executable}`);
  browser = spawn(executable, [...args, 'about:blank'], { stdio: 'ignore' });
  let spawnError;
  browser.on('error', error => { spawnError = error; });

  const target = await waitUntil('the browser to start', async () => {
    if (spawnError) return { ok: false, reason: spawnError.message };
    const port = readFileSync(join(profile, 'DevToolsActivePort'), 'utf8').split('\n')[0];
    const targets = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
    const found = targets.find(t => t.type === 'page');
    return { ok: Boolean(found), value: found };
  });
  page = await connect(target.webSocketDebuggerUrl, collectErrors);
  await page.send('Runtime.enable');
  await page.send('Network.enable');
  await page.send('Page.enable');

  const evaluate = async expression =>
    (await page.send('Runtime.evaluate', { expression, returnByValue: true })).result.value;
  // `checks` maps a name to a page expression; waits until all are true and reports the ones that never were.
  const waitForPage = (what, checks) => waitUntil(what, async () => {
    const missing = [];
    for (const [name, expression] of Object.entries(checks)) {
      if (!await evaluate(`Boolean(${expression})`)) missing.push(name);
    }
    return { ok: missing.length === 0, reason: `missing: ${missing.join(', ')}` };
  });

  await page.send('Page.navigate', { url: loginUrl });
  await waitForPage('the JS initializers and the first render', {
    'Fluent web components': `customElements.get('fluent-button')`,
    'Blazor.theme': `typeof window.Blazor?.theme?.setBrandThemeFromSettings === 'function'`,
    'KeyCode JS': `typeof window.Microsoft?.FluentUI?.Blazor?.Components?.KeyCode?.RegisterKeyCode === 'function'`,
    'environment map rendered by the circuit': `document.querySelector('.az-map-group[data-service="orders"]')`,
  });
  console.log('ui-circuit-check: initializers ran, the environment map rendered');

  await sleep(settleMs);
  // The map is the home tab (ADR 0023); Welcome with the recent folders is a palette command (Ctrl+K).
  await page.send('Input.dispatchKeyEvent', { type: 'keyDown', key: 'k', code: 'KeyK', windowsVirtualKeyCode: 75, modifiers: 2 });
  await page.send('Input.dispatchKeyEvent', { type: 'keyUp', key: 'k', code: 'KeyK', windowsVirtualKeyCode: 75, modifiers: 2 });
  await waitForPage('the command palette', { 'palette input': `document.querySelector('.az-palette-input')` });
  await evaluate(`(() => {
    const input = document.querySelector('.az-palette-input');
    input.value = '> welcome';
    input.dispatchEvent(new Event('input', { bubbles: true }));
  })()`);
  await waitForPage('the welcome command', {
    'Show welcome first': `document.querySelector('.az-palette-item')?.innerText.includes('Show welcome')`,
  });
  await evaluate(`document.querySelector('.az-palette-item').click()`);
  await waitForPage('the Welcome tab', {
    'recent demo folder': `document.querySelector('.az-recent-item')`,
  });
  // A server round trip: only a live circuit can open the folder and render its projects.
  await evaluate(`document.querySelector('.az-recent-item').click()`);
  await waitForPage('the circuit to open the demo folder', {
    'Orders.Api in the workspace tree': `document.body.innerText.includes('Orders.Api')`,
  });
  await sleep(settleMs);

  // A remote screen (ADR 0014 amendment 3): Orders.Functions › Sync › Migrate lists the demo Function App's settings.
  await evaluate(`[...document.querySelectorAll('fluent-tree-item, [role=treeitem]')]
    .filter(e => e.innerText.trim().startsWith('Orders.Functions'))
    .sort((a, b) => a.innerText.length - b.innerText.length)[0]?.click()`);
  await waitForPage('the Orders.Functions project tab', {
    'Sync mode button': `[...document.querySelectorAll('.az-project-mode')].some(b => b.innerText.trim() === 'Sync')`,
  });
  await evaluate(`[...document.querySelectorAll('.az-project-mode')].find(b => b.innerText.trim() === 'Sync').click()`);
  await waitForPage('the Migrate sub-view tab', {
    'Migrate tab': `[...document.querySelectorAll('.az-sync-tab')].some(b => b.innerText.startsWith('Migrate'))`,
  });
  await evaluate(`[...document.querySelectorAll('.az-sync-tab')].find(b => b.innerText.startsWith('Migrate')).click()`);
  await waitForPage('the migration groups of orders-func-dev', {
    'Move to orders group': `/move to orders/i.test(document.body.innerText)`,
    'Drift group': `document.body.innerText.toLowerCase().includes('drift (')`,
  });
  console.log('ui-circuit-check: Migrate view rendered the demo app settings');
  await sleep(settleMs);
  if (errors.length === 0) console.log('ui-circuit-check: circuit is interactive, no browser errors');
} catch (error) {
  failure = error.message;
} finally {
  page?.close();
  if (browser?.pid) {
    if (process.platform === 'win32') spawnSync('taskkill', ['/pid', String(browser.pid), '/t', '/f'], { stdio: 'ignore' });
    else browser.kill('SIGKILL');
    await sleep(500);
  }
  try {
    rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
  } catch {
    // A leftover temp profile must not change the result.
  }
}

if (failure || errors.length > 0) {
  if (failure) console.error(`ui-circuit-check: FAIL - ${failure}`);
  for (const error of errors) console.error(`ui-circuit-check: browser error: ${error}`);
  process.exit(1);
}
process.exit(0);

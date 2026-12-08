// Captures the README screenshots in docs/images from the labs running locally and offline. It drives a Chromium-based
// browser in headless mode through the Chrome DevTools Protocol, with Node.js 22 or later and no packages to install.
//
// 1. Start each lab offline in its own terminal: ./Start-Demo.ps1 -Lab 1 -Offline, then -Lab 2, -Lab 3 and -Lab 4.
// 2. From the repository root: node scripts/capture-screenshots.mjs [lab1 lab2 lab3 lab4]
//
// Each shot runs the lab's first-success path (the simulation in Lab 001, the recorded runs in Labs 002 to 004), at
// 1280 CSS pixels wide and 1.5x density, in the light color scheme. Set BROWSER to a Chrome or Edge executable to use
// another browser than Microsoft Edge in its default Windows location.
import { spawn } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const outDir = join(import.meta.dirname, '..', 'docs', 'images');
const only = process.argv.slice(2);
const browserPath = process.env.BROWSER ?? 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe';
const width = 1280;
const density = 1.5;
const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));

// What each shot does: the page, the button that runs the first-success path, the text that proves it finished, and
// the text at the bottom of the region to keep (the end of the first result card).
const shots = {
  lab1: {
    file: 'lab-001-support-signal.png', url: 'http://localhost:5187/', done: 'Reliability', bottom: 'Awaiting human review.', pad: 84,
    run: async page => {
      await page.waitFor(`!document.getElementById('analyze').disabled`, 'Analyze request to be enabled');
      await page.evaluate(`document.querySelector('[data-scenario=outage]').click()`);
      await sleep(300);
      await page.evaluate(`document.getElementById('analyze').click()`);
    },
  },
  lab2: { file: 'lab-002-bid-review-queue.png', url: 'http://localhost:5190/', click: 'Decide every pay item', done: '35 / 35', bottom: 'Approve line' },
  lab3: { file: 'lab-003-bid-clarification-desk.png', url: 'http://localhost:5193/', click: 'Draft clarifications', done: '3 / 3', bottom: 'Approve draft' },
  lab4: { file: 'lab-004-invoice-review-agent.png', url: 'http://localhost:5196/', click: 'Review invoices', done: '5 / 5', bottom: 'Approve for payment' },
};

mkdirSync(outDir, { recursive: true });
const port = 9333;
const profile = mkdtempSync(join(tmpdir(), 'ffn-screenshots-'));
const browser = spawn(browserPath, ['--headless=new', `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`, '--no-first-run',
  '--hide-scrollbars', '--force-color-profile=srgb', '--lang=en-US', 'about:blank'], { stdio: 'ignore' });

try {
  let target;
  for (let attempt = 0; attempt < 50 && !target; attempt++) {
    try { target = (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()).find(t => t.type === 'page'); }
    catch { await sleep(200); }
  }
  if (!target) throw new Error(`The browser at ${browserPath} did not start. Set BROWSER to a Chrome or Edge executable.`);
  const page = await connect(target.webSocketDebuggerUrl);
  await page.send('Page.enable');
  await page.send('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-color-scheme', value: 'light' }, { name: 'prefers-reduced-motion', value: 'reduce' }] });
  for (const [name, shot] of Object.entries(shots)) {
    if (only.length && !only.includes(name)) continue;
    await capture(page, shot);
  }
  page.close();
} finally {
  browser.kill();
  await sleep(500);
  try { rmSync(profile, { recursive: true, force: true }); } catch { /* the browser may still hold the profile */ }
}

async function connect(url) {
  const socket = new WebSocket(url);
  await new Promise((resolve, reject) => { socket.addEventListener('open', resolve, { once: true }); socket.addEventListener('error', reject, { once: true }); });
  let nextId = 0;
  const pending = new Map();
  const listeners = [];
  socket.addEventListener('message', event => {
    const message = JSON.parse(event.data);
    if (message.id && pending.has(message.id)) {
      const { resolve, reject } = pending.get(message.id);
      pending.delete(message.id);
      if (message.error) reject(new Error(message.error.message)); else resolve(message.result);
    }
    else if (message.method) listeners.filter(l => l.method === message.method).forEach(l => l.resolve(message.params));
  });
  const send = (method, params = {}) => new Promise((resolve, reject) => {
    const id = ++nextId;
    pending.set(id, { resolve, reject });
    socket.send(JSON.stringify({ id, method, params }));
  });
  const evaluate = async expression => (await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true })).result.value;
  return {
    send, evaluate,
    once: method => new Promise(resolve => listeners.push({ method, resolve })),
    close: () => socket.close(),
    async waitFor(expression, what, timeout = 30000) {
      for (const end = Date.now() + timeout; Date.now() < end; await sleep(250)) if (await evaluate(expression)) return;
      throw new Error(`Timed out waiting for ${what}. Is the lab running offline at its usual port?`);
    },
  };
}

async function capture(page, shot) {
  const textPresent = text => `document.body.innerText.includes(${JSON.stringify(text)})`;
  await page.send('Emulation.setDeviceMetricsOverride', { width, height: 900, deviceScaleFactor: density, mobile: false });
  const loaded = page.once('Page.loadEventFired');
  await page.send('Page.navigate', { url: shot.url });
  await loaded;
  // Blazor Server pages become interactive after their circuit connects.
  await sleep(1500);
  if (shot.run) await shot.run(page);
  else {
    await page.waitFor(textPresent(shot.click), shot.click);
    await sleep(1500);
    const clicked = await page.evaluate(`(() => { const el = [...document.querySelectorAll('button, fluent-button, [role=button]')]
      .find(e => e.textContent.trim().startsWith(${JSON.stringify(shot.click)}) && !e.disabled); if (el) el.click(); return !!el; })()`);
    if (!clicked) throw new Error(`No button named ${shot.click} on ${shot.url}`);
  }
  await page.waitFor(textPresent(shot.done), `${shot.done} on ${shot.url}`);
  await sleep(800);
  // The labs scroll inside a layout container, so make the viewport as tall as the content: nothing scrolls, and the
  // region from the top of the page to the end of the first result card can be captured in one piece.
  const content = await page.evaluate(`Math.max(document.documentElement.scrollHeight, ...[...document.querySelectorAll('*')]
    .filter(e => /(auto|scroll)/.test(getComputedStyle(e).overflowY)).map(e => e.getBoundingClientRect().top + e.scrollHeight))`);
  await page.send('Emulation.setDeviceMetricsOverride', { width, height: Math.min(Math.ceil(content) + 100, 6000), deviceScaleFactor: density, mobile: false });
  await sleep(600);
  await page.evaluate(`document.querySelectorAll('*').forEach(e => { if (e.scrollTop) e.scrollTop = 0; }); window.scrollTo(0, 0)`);
  await sleep(600);
  const bottom = await page.evaluate(`(() => { const all = [...document.querySelectorAll('body *')];
    const el = all.find(e => e.textContent.trim() === ${JSON.stringify(shot.bottom)}) || all.find(e => e.children.length === 0 && e.textContent.includes(${JSON.stringify(shot.bottom)}));
    return el ? el.getBoundingClientRect().bottom : null; })()`);
  if (!bottom) throw new Error(`No element contains ${shot.bottom} on ${shot.url}`);
  const image = await page.send('Page.captureScreenshot', { format: 'png', clip: { x: 0, y: 0, width, height: Math.ceil(bottom + (shot.pad ?? 28)), scale: 1 } });
  const file = join(outDir, shot.file);
  writeFileSync(file, Buffer.from(image.data, 'base64'));
  console.log(`Saved ${file}`);
}

#!/usr/bin/env node
// Offline Chromium keyboard + touch interaction recovery runner (`ux-trace/1.0`) for Loupe Estate Cockpit.

import { readFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const root = resolve(here, '..');
const uxAssayRoot = resolve(process.env['UXASSAY_ROOT'] ?? '/home/arun/Developer/CanonFlow-Assay/UXAssay');

const { chromium } = await import(pathToFileURL(join(uxAssayRoot, 'node_modules', 'playwright-core', 'index.mjs')).href);
const { beginTrace } = await import(pathToFileURL(join(uxAssayRoot, 'dist', 'src', 'boundary', 'sdk.js')).href);
const { loadSubject } = await import(pathToFileURL(join(uxAssayRoot, 'dist', 'src', 'boundary', 'interaction-runner.js')).href);
const { buildDigest } = await import(pathToFileURL(join(uxAssayRoot, 'dist', 'src', 'boundary', 'producer.js')).href);
const { canonicalJson, sha256 } = await import(pathToFileURL(join(uxAssayRoot, 'dist', 'src', 'boundary', 'canonical.js')).href);
const { evaluateInteractions } = await import(pathToFileURL(join(uxAssayRoot, 'dist', 'src', 'domain', 'interactions.js')).href);
const { exitCodeForVerdict } = await import(pathToFileURL(join(uxAssayRoot, 'dist', 'src', 'domain', 'model.js')).href);

process.chdir(root);
const modelPath = 'cockpit.ux.json';
const browser = await chromium.launch({ headless: true });
const button = '#export-snapshot-btn';
const status = '#export-status';

const measure = async (page, input) => {
  const keyboard = input === 'keyboard';
  const control = page.locator(button);
  await page.addInitScript(() => {
    const create = URL.createObjectURL;
    URL.createObjectURL = () => {
      URL.createObjectURL = create;
      throw new DOMException('Synthetic snapshot export failure', 'NotSupportedError');
    };
  });
  await page.goto(pathToFileURL(resolve(root, 'ui', 'index.html')).href);

  if (keyboard) {
    for (let i = 0; i < 8 && !(await control.evaluate((el) => document.activeElement === el)); i += 1) {
      await page.keyboard.press('Tab');
    }
  }

  const activate = () => (keyboard ? page.keyboard.press('Enter') : control.tap());
  const adapted = () =>
    page.evaluate(
      () =>
        document.documentElement.scrollWidth <= innerWidth &&
        Array.from(document.querySelectorAll('button')).every((el) => el.scrollWidth <= el.clientWidth + 1)
    );

  await activate();
  const message = await page.innerText(status);
  const notified = (await page.locator(status).isVisible()) && /try again/i.test(message);
  const first = {
    action: 'export',
    label: await control.innerText(),
    to: notified ? 'blocked' : 'unknown',
    feedback: notified ? ['visual'] : [],
    reported: notified ? 'error' : 'active',
    operable: notified,
    adapted: await adapted()
  };

  const [download] = await Promise.all([page.waitForEvent('download'), activate()]);
  const payload = JSON.parse(readFileSync(await download.path(), 'utf8'));
  const received =
    typeof payload === 'object' &&
    payload !== null &&
    payload.schemaVersion === 'loupe-cockpit-snapshot/1.0' &&
    payload.authoritative === false &&
    payload.zoomFilter === (await page.inputValue('#zoom-filter'));
  const cleared = !(await page.innerText(status));
  const retry = {
    action: 'retry',
    label: await control.innerText(),
    to: received ? 'downloaded' : 'unknown',
    feedback: cleared ? ['visual'] : [],
    reported: cleared ? 'complete' : 'error',
    operable: received,
    adapted: await adapted()
  };

  return {
    profile: keyboard ? 'wide' : 'narrow',
    input,
    conditions: ['offline', keyboard ? 'wide' : 'narrow'],
    steps: [first, retry]
  };
};

const capture = async (input) => {
  const touch = input === 'touch';
  const context = await browser.newContext({
    offline: true,
    hasTouch: touch,
    viewport: { width: touch ? 320 : 1280, height: 900 }
  });
  try {
    const page = await context.newPage();
    page.setDefaultTimeout(5000);
    return await measure(page, input);
  } finally {
    await context.close();
  }
};

try {
  const finish = beginTrace(
    modelPath,
    'Chromium ' + browser.version() + ' ux-capture.mjs ' + sha256(readFileSync(new URL(import.meta.url)))
  );
  const trace = finish([await capture('keyboard'), await capture('touch')]);
  const after = loadSubject(modelPath);
  const result = evaluateInteractions(
    { ...after, trace, nodeVersion: process.version, buildSha256: buildDigest() },
    sha256
  );
  process.stdout.write(canonicalJson(trace));
  process.exitCode = exitCodeForVerdict(result.verdict);
} finally {
  await browser.close();
}
